using System.IO;
using System.Net;
using System.Text.Json;
using Grpc.Core;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using StarCitizenMobiGlass.Telemetry.Generated;
using StarCitizenMobiGlass.TelemetryHarness;

namespace StarCitizenMobiGlass.TelemetrySimulator;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool headless = args.Contains("--headless", StringComparer.OrdinalIgnoreCase);
        int logArg = Array.IndexOf(args, "--parity-log");
        if (logArg >= 0 && logArg + 1 == args.Length)
            throw new ArgumentException("Use --parity-log with a new test Game.log path.");
        var logPath = logArg >= 0 ? args[logArg + 1] :
            Path.Combine(Path.GetTempPath(), "StarCitizenTelemetrySimulator", Guid.NewGuid().ToString("N"), "Game.log");
        var parity = new ParityScenario(logPath);
        SimulatorShip[] fleet;
        try
        {
            fleet = SimulatorShip.LoadFleet();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            MessageBox.Show($"Could not load ships.json. {ex.Message}", "Telemetry simulator",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var state = new SimulatorState();
        bool schemaCoverage = args.Contains("--schema-coverage", StringComparer.OrdinalIgnoreCase);
        if (schemaCoverage) state.ShowSchemaCoverage();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 2942,
            listener => listener.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(state);
        var host = builder.Build();
        host.MapGrpcService<ManualTelemetryService>();
        try
        {
            host.StartAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not start the simulator on 127.0.0.1:2942. Close Star Citizen or any other simulator using that port.\n\n{ex.GetBaseException().Message}",
                "Telemetry simulator", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
            return;
        }

        try
        {
            if (headless)
            {
                if (!schemaCoverage)
                    parity.PlayAsync(state.ChangeBalance, host.Lifetime.ApplicationStopping).GetAwaiter().GetResult();
                host.WaitForShutdownAsync().GetAwaiter().GetResult();
            }
            else Application.Run(new SimulatorWindow(state, fleet, parity, Path.GetFullPath(logPath)));
        }
        finally
        {
            host.StopAsync().GetAwaiter().GetResult();
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}

public sealed class ManualTelemetryService(SimulatorState state) : GameTelemetryService.GameTelemetryServiceBase
{
    public override async Task TelemetryStream(TelemetryStreamRequest request,
        IServerStreamWriter<TelemetryStreamResponse> stream, ServerCallContext context)
    {
        TelemetryStreamResponse? previous = null;
        while (!context.CancellationToken.IsCancellationRequested)
        {
            var frame = state.Current;
            var message = frame;
            if (ReferenceEquals(frame, previous) && frame.Events is not null)
            {
                message = frame.Clone();
                message.Events = null;
            }
            await stream.WriteAsync(message);
            previous = frame;
            await Task.Delay(250, context.CancellationToken);
        }
    }
}

public sealed record SimulatorShip(string Name, string ClassName, string Manufacturer, long Instance)
{
    private sealed record Entry(string Name, string Manufacturer, long Instance = 1);

    public static SimulatorShip[] LoadFleet()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ships.json");
        var catalog = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (catalog is null || catalog.Count == 0)
            throw new JsonException("The fleet must contain at least one vehicle.");

        return catalog.Select(pair =>
        {
            var entry = pair.Value;
            if (string.IsNullOrWhiteSpace(pair.Key) || entry is null ||
                string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.Manufacturer))
                throw new JsonException($"Vehicle '{pair.Key}' requires a class, name and manufacturer.");
            return new SimulatorShip(entry.Name, pair.Key, entry.Manufacturer, entry.Instance);
        }).OrderBy(ship => ship.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}

public sealed class SimulatorState
{
    private readonly IReadOnlyList<TelemetryStreamResponse> _examples = SyntheticScenarios.Frames();
    private TelemetryStreamResponse _current;
    public TelemetryStreamResponse Current => Volatile.Read(ref _current);

    public SimulatorState()
    {
        _current = _examples[0].Clone();
        _current.Actor.State.UecBalance = ParityScenario.StartingBalance;
    }

    public void ChangeBalance(int amount)
    {
        var frame = Current.Clone();
        frame.Actor.State.UecBalance = Math.Max(1, frame.Actor.State.UecBalance + amount);
        Volatile.Write(ref _current, frame);
    }

    public void ToggleMasterMode()
    {
        var frame = Current.Clone();
        if (frame.Vehicle is null) return;
        var mode = frame.Vehicle.State.MasterMode;
        mode.Mode = mode.Mode == VehicleMasterMode.Scm ? VehicleMasterMode.Navigation : VehicleMasterMode.Scm;
        Volatile.Write(ref _current, frame);
    }

    public void ShowSchemaCoverage() => Volatile.Write(ref _current, SchemaCoverage.Create());

    public void ApplyPreset(AlertPreset preset) => Volatile.Write(ref _current, PresetFrames.Apply(Current, preset));

    public void Select(ActorLocomotionState mode, SimulatorShip ship)
    {
        var frame = _examples.Single(example => example.Actor.State.Locomotion == mode).Clone();
        frame.Actor.State.UecBalance = Current.Actor.State.UecBalance;
        var random = Random.Shared;
        var vitals = frame.Actor.Vitals;
        vitals.Health.Current = random.Next(40, 101);
        vitals.Oxygen.Current = random.Next(10, 101);
        vitals.Hunger.Current = random.Next(1, 101);
        vitals.Thirst.Current = random.Next(1, 101);
        vitals.BodyTemperature.Current = random.Next(345, 391) / 10f;
        vitals.HeartRate = random.Next(55, 141);
        if (frame.Vehicle is { } vehicle)
        {
            vehicle.State.Name = $"{ship.ClassName}_{ship.Instance}";
            if (Current.Vehicle?.State is { MasterMode: { } previousMode } previous && previous.ClassName == ship.ClassName)
                vehicle.State.MasterMode.Mode = previousMode.Mode;
            vehicle.State.ClassName = ship.ClassName;
            vehicle.State.Manufacturer = ship.Manufacturer;
            var instruments = vehicle.State.Flight.Instruments;
            instruments.Speed = random.Next(0, 501);
            instruments.VerticalSpeedIndicator = random.Next(-25, 26);
            vehicle.State.Flight.State.Gear = random.Next(2) == 0 ? VehicleComponentDeploymentState.Retracted : VehicleComponentDeploymentState.Deployed;
            instruments.Heading = random.Next(360);
            instruments.RadarAltitude = random.Next(1, 2001);
            instruments.Altitude = instruments.RadarAltitude + random.Next(0, 501);
            instruments.HydrogenFuel = random.Next(0, 101) / 100f;
            if (ship.ClassName is "AEGS_Gladius" or "RSI_Polaris")
                instruments.ClearQuantumFuel();
            else
                instruments.QuantumFuel = random.Next(0, 101) / 100f;
            vehicle.State.Shields.Level = random.Next(0, 101) / 100f;
        }

        Volatile.Write(ref _current, frame);
    }
}

internal sealed class SimulatorWindow : Form
{
    private readonly Button _masterMode = new() { Text = "Toggle SCM / NAV", AutoSize = true };
    private readonly SimulatorState _state;
    private readonly ComboBox _ships = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly Label _readings = new() { AutoSize = true, Margin = new Padding(4, 12, 4, 4) };

    public SimulatorWindow(SimulatorState state, SimulatorShip[] fleet, ParityScenario parity, string logPath)
    {
        _state = state;
        Text = "Star Citizen telemetry simulator";
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MaximizeBox = false;
        var layout = new FlowLayoutPanel
        {
            AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Padding = new Padding(16)
        };
        Controls.Add(layout);
        layout.Controls.Add(new Label { AutoSize = true, Text = "Streaming locally on 127.0.0.1:2942" });
        var picker = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var manufacturers = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
        picker.Controls.Add(new Label { AutoSize = true, Text = "Manufacturer" });
        picker.Controls.Add(manufacturers);
        picker.Controls.Add(new Label { AutoSize = true, Text = "Ship / vehicle" });
        picker.Controls.Add(_ships);
        layout.Controls.Add(picker);

        _ships.DisplayMember = nameof(SimulatorShip.Name);
        _ships.SelectedIndexChanged += (_, _) =>
        {
            if (_ships.SelectedItem is SimulatorShip && _state.Current.Actor.State.Locomotion == ActorLocomotionState.Seated)
                SetState(ActorLocomotionState.Seated);
        };
        manufacturers.SelectedIndexChanged += (_, _) =>
        {
            _ships.Items.Clear();
            _ships.Items.AddRange(fleet.Where(ship => ship.Manufacturer == (string?)manufacturers.SelectedItem).ToArray());
            _ships.SelectedIndex = 0;
        };
        manufacturers.Items.AddRange(fleet.Select(ship => ship.Manufacturer).Distinct()
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray());
        var initialShip = fleet.FirstOrDefault(ship => ship.ClassName == "ANVL_C8R_Pisces") ?? fleet[0];
        manufacturers.SelectedItem = initialShip.Manufacturer;
        _ships.SelectedItem = initialShip;
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        layout.Controls.Add(buttons);
        foreach (var (caption, mode) in new[] { ("On foot", ActorLocomotionState.OnFoot),
            ("EVA", ActorLocomotionState.Eva), ("Ship", ActorLocomotionState.Seated) })
        {
            var button = new Button { Text = caption, AutoSize = true };
            button.Click += (_, _) => SetState(mode);
            buttons.Controls.Add(button);
        }

        var randomise = new Button { Text = "Randomise readings", AutoSize = true };
        randomise.Click += (_, _) => SetState(_state.Current.Actor.State.Locomotion);
        buttons.Controls.Add(randomise);
        _masterMode.Click += (_, _) => { _state.ToggleMasterMode(); ShowReadings(); };
        buttons.Controls.Add(_masterMode);
        var presets = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        foreach (var (label, preset) in new[] { ("Low hunger", AlertPreset.LowHunger), ("Low thirst", AlertPreset.LowThirst),
            ("Low oxygen", AlertPreset.LowOxygen), ("Unbreathable", AlertPreset.Unbreathable), ("Recover", AlertPreset.Recover) })
        {
            var button = new Button { Text = label, AutoSize = true };
            button.Click += (_, _) => { _state.ApplyPreset(preset); ShowReadings(); };
            presets.Controls.Add(button);
        }
        layout.Controls.Add(presets);
        var environment = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        foreach (var (label, preset) in new[] { ("Elevated radiation", AlertPreset.Radiation),
            ("Intoxicated", AlertPreset.Intoxicated), ("Low pressure / gravity", AlertPreset.LowPressureGravity),
            ("Missing readings", AlertPreset.MissingReadings) })
        {
            var button = new Button { Text = label, AutoSize = true };
            button.Click += (_, _) => { _state.ApplyPreset(preset); ShowReadings(); };
            environment.Controls.Add(button);
        }
        var coverage = new Button { Text = "Exercise all fields", AutoSize = true };
        coverage.Click += (_, _) => { _state.ShowSchemaCoverage(); ShowReadings(); };
        environment.Controls.Add(coverage);
        layout.Controls.Add(environment);
        var wallet = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        foreach (int amount in new[] { ParityScenario.Earn, -ParityScenario.Spend })
        {
            var button = new Button { Text = $"{amount:+#,0;-#,0} aUEC", AutoSize = true };
            button.Click += (_, _) => { _state.ChangeBalance(amount); ShowReadings(); };
            wallet.Controls.Add(button);
        }
        layout.Controls.Add(wallet);

        var events = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        foreach (var (label, body) in ParityScenario.Events)
        {
            var button = new Button { Text = label, AutoSize = true };
            button.Click += (_, _) => parity.Append(body);
            events.Controls.Add(button);
        }
        layout.Controls.Add(events);
        layout.Controls.Add(new TextBox { ReadOnly = true, Text = logPath, Width = 590 });
        layout.Controls.Add(_readings);
        SetState(ActorLocomotionState.OnFoot);
    }

    private void SetState(ActorLocomotionState mode)
    {
        if (_ships.SelectedItem is not SimulatorShip ship) return;
        _state.Select(mode, ship);
        ShowReadings();
    }

    private void ShowReadings()
    {
        var frame = _state.Current;
        _masterMode.Enabled = frame.Vehicle != null;
        var vitals = frame.Actor.Vitals;
        var air = frame.Actor.Environment;
        static string Reading(bool present, float value) => present ? $"{value:G4}" : "—";
        _readings.Text = $"{frame.Actor.State.Locomotion}    Health {vitals.Health.Current}%    Oxygen {vitals.Oxygen.Current}%\n" +
            $"Hunger {vitals.Hunger.Current}%    Thirst {vitals.Thirst.Current}%    Heart rate {Reading(vitals.HasHeartRate, vitals.HeartRate)} bpm" +
            $"\nWallet: {frame.Actor.State.UecBalance:N0} aUEC\nAtmosphere: {(frame.Actor.Environment.BreathableAtmosphere ? "breathable" : "not breathable")}";
        _readings.Text += $"\nExternal temperature: {Reading(air.HasExternalTemperature, air.ExternalTemperature)} °C\nRadiation: {Reading(air.HasAmbientRadiationRate, air.AmbientRadiationRate)}    " +
            $"Pressure (atm): {Reading(vitals.HasPressure, vitals.Pressure)}    Gravity (G): {Reading(vitals.HasGravity, vitals.Gravity)}    " +
            $"Intoxication: {(vitals.HasIntoxicationLevel ? vitals.IntoxicationLevel.ToString() : "—")}";
        if (frame.Vehicle is { } vehicle)
            _readings.Text += $"\n{(_ships.SelectedItem as SimulatorShip)?.Name}    {(vehicle.State.MasterMode.Mode == VehicleMasterMode.Scm ? "SCM" : "NAV")}    Speed {vehicle.State.Flight.Instruments.Speed} m/s    Heading {vehicle.State.Flight.Instruments.Heading}°";
    }
}
