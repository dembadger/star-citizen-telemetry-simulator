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
        var actor = call.ResponseStream.Current.Actor;
        if (actor?.State?.Locomotion != ActorLocomotionState.OnFoot || actor.Vitals?.Health is null)
            throw new InvalidOperationException("Expected on-foot vitals at startup.");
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
