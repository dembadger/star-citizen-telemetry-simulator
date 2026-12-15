using Google.Protobuf;
using Google.Protobuf.Reflection;
using System.Text.Json;
using Grpc.Core;
using Grpc.Net.Client;
using StarCitizenMobiGlass.Telemetry.Generated;

using var channel = GrpcChannel.ForAddress("http://127.0.0.1:2942");
var client = new GameTelemetryService.GameTelemetryServiceClient(channel);
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var expectedBalances = new Queue<long>([25_000, 26_500, 26_100]);
while (true)
{
    try
    {
        using var call = client.TelemetryStream(new TelemetryStreamRequest(), cancellationToken: timeout.Token);
        if (!await call.ResponseStream.MoveNext(timeout.Token))
            throw new InvalidOperationException("Stream ended before a frame arrived.");
        if (args.Contains("--schema-coverage"))
        {
            using var frame = JsonDocument.Parse(JsonFormatter.Default.Format(call.ResponseStream.Current));
            VerifyFields(TelemetryStreamResponse.Descriptor, frame.RootElement);
            if (!await call.ResponseStream.MoveNext(timeout.Token) || call.ResponseStream.Current.Events is not null)
                throw new InvalidOperationException("Schema coverage events must be sent once per connection.");
            Console.WriteLine("Received every declared telemetry field over gRPC.");
            break;
        }
        var actor = call.ResponseStream.Current.Actor;
        if (actor?.State?.Locomotion != ActorLocomotionState.OnFoot || actor.Vitals?.Health is null)
            throw new InvalidOperationException("Expected on-foot vitals at startup.");
        if (!actor.Environment.HasAmbientRadiationRate || actor.Environment.AmbientRadiationRate != 0 ||
            !actor.Vitals.HasIntoxicationLevel || actor.Vitals.IntoxicationLevel != 0 ||
            !actor.Vitals.HasPressure || !actor.Vitals.HasGravity)
            throw new InvalidOperationException("Expected explicit zero and baseline environmental readings on foot.");
        if (args.Length == 1 && args[0] == "--parity")
        {
            do
            {
                if (call.ResponseStream.Current.Actor?.State?.UecBalance == expectedBalances.Peek())
                    expectedBalances.Dequeue();
                if (expectedBalances.Count == 0) break;
            }
            while (await call.ResponseStream.MoveNext(timeout.Token));
            if (expectedBalances.Count != 0) throw new InvalidOperationException("Incomplete wallet sequence.");
        }
        Console.WriteLine("Received on-foot vitals and the expected synthetic wallet frames.");
        break;
    }
    catch (RpcException ex) when (ex.StatusCode == StatusCode.Unavailable && !timeout.IsCancellationRequested)
    {
        await Task.Delay(250, timeout.Token);
    }
}

static void VerifyFields(MessageDescriptor descriptor, JsonElement message)
{
    foreach (var field in descriptor.Fields.InFieldNumberOrder())
    {
        if (!message.TryGetProperty(field.JsonName, out var value))
            throw new InvalidOperationException($"Coverage fixture omitted {field.FullName}.");
        if (field.IsRepeated)
        {
            if (value.GetArrayLength() == 0)
                throw new InvalidOperationException($"Coverage fixture left {field.FullName} empty.");
            if (field.FieldType == FieldType.Message)
                foreach (var item in value.EnumerateArray()) VerifyFields(field.MessageType, item);
        }
        else if (field.FieldType == FieldType.Message) VerifyFields(field.MessageType, value);
    }
}
