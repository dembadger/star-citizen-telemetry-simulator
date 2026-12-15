# Star Citizen Telemetry Simulator

A standalone Windows x64 application for testing Star Citizen telemetry displays without starting the game. It serves synthetic frames over gRPC at `127.0.0.1:2942`.

Download the ZIP from [Releases](../../releases), extract it and run `StarCitizenTelemetrySimulator.exe`. Close Star Citizen first so the simulator can use the telemetry port. Start your telemetry client, choose On foot, EVA or Ship, and use the controls to change ships, randomise readings or exercise player alerts.

Select **Manufacturer**, then **Ship / vehicle**. Changing the selection while seated updates the streamed vehicle immediately. On foot or in EVA the selection applies when you choose **Ship**. To extend the fleet, edit `ships.json` beside the executable and restart. Each entry is keyed by telemetry class and supplies a name and manufacturer. The Command Module can be selected independently for testing.

## Test FleetLink on a local KFSC stack

Use **Elevated radiation**, **Intoxicated**, and **Low pressure / gravity** to change specific readings. **Missing readings** clears their protobuf presence, and **Recover** restores the synthetic baseline, including explicit zero radiation and intoxication. These are synthetic values, and the simulator does not assign units to the raw radiation, pressure or gravity fields.

**Exercise all fields** emits a synthetic frame covering every telemetry field in the checked-in KFSC 5.0 PTU descriptor. It includes vehicle systems, weapons, countermeasures, actor readings, events, turret and force feedback. It does not emulate game-action RPCs or claim that the live client emits every field. Events in that fixture are delivered once per stream. The same scenario is available with `--headless --schema-coverage` and checked by the stream probe.

The simulator starts with **25,000 aUEC**. Use **+1,500 aUEC** and **−400 aUEC** to exercise the wallet. The shard, location, armistice, downed, recovery and quantum controls append fresh synthetic events to the test Game.log shown in the window. The simulator creates a separate file each run and refuses an existing path.

Set `SCMOBIGLAS_GAME_LOG` to that test file before launching a parity build of MobiGlass or the Forwarder. Pair against the local KFSC stack. In org sharing, enable **Share aUEC with the org**, exercise the wallet and turn the setting off. For fleet sharing, join a fleet and trigger fresh events to check the fleet view and the org view separately.

For automated tests, launch with `--headless --parity-log <new-path-ending-in-Game.log>`. The simulator runs the event sequence once and keeps the final wallet balance available over gRPC.

## Development

Use the .NET 10 SDK on Windows. Run `dotnet run --project src/TelemetrySimulator` to launch the simulator. Feature branches target main through pull requests. CI starts the simulator and checks a frame with a separate gRPC client. Use Actions → Release simulator on main to publish a self-contained build and its SHA-256 checksum.

## Licence

The simulator's original code is available under the [MIT License](LICENSE). The [protocol definition](proto/star_citizen_telemetry.proto) records the source used for its wire identifiers. Third-party materials retain their own terms.
