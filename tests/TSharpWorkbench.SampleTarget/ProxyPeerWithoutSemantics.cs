using System.Text;
using TSharpVision;
using TSharpVision.Drivers;

namespace TSharpWorkbench.SampleTarget;

/// <summary>A Black-Box peer of the time before semantic steps: it answers the real handshake and serves physical steps, and its
/// capabilities say nothing about semantics. It only runs when a test asks for it by <see cref="LogVariable"/>, where it writes
/// every operation it receives. It stands in for an application prepared with an older Workbench; it is not one.
/// With <see cref="SemanticVariable"/> it claims those semantic capabilities instead, and answers questions about the tree with nonsense.</summary>
internal static class ProxyPeerWithoutSemantics
{
    internal const string LogVariable = "TSWB_TEST_PEER_LOG", VersionVariable = "TSWB_TEST_PEER_FRAMEWORK", SemanticVariable = "TSWB_TEST_PEER_SEMANTIC";
    internal static bool IsRequested => Environment.GetEnvironmentVariable(LogVariable) is { Length: > 0 };

    internal static int Run()
    {
        string log = Environment.GetEnvironmentVariable(LogVariable)!, instance = Environment.GetEnvironmentVariable(TestTargetHost.InstanceVariable) ?? "",
            secret = Environment.GetEnvironmentVariable(TestTargetHost.SecretVariable) ?? "";
        var (width, height) = ScenarioSelection.ParseSize(Environment.GetEnvironmentVariable(TestTargetHost.SizeVariable) ?? "80x25");
        var driver = new NullDriver((ushort)width, (ushort)height);
        driver.Initialize(); TDisplay.driver = driver; TScreen.ScreenBuffer = driver.AllocateScreenBuffer();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var pipe = LocalPipe.Create("tsharp-diagnostics-" + instance);
        pipe.WaitForConnectionAsync(limit.Token).GetAwaiter().GetResult();
        while (true)
        {
            var request = Protocol.ReadAsync<Request>(pipe, limit.Token).GetAwaiter().GetResult();
            if (!Protocol.Authenticate(request, instance, secret)) return 3;
            File.AppendAllText(log, request.Operation + "\n", Encoding.ASCII);
            Reply Answer(string state, string? reason = null) => new(request.Id, state, Protocol.Schema, instance, reason);
            var identity = new TargetIdentity("ProxyPeerWithoutSemantics", "1.0.0", null, "1.5.0", "1.5.0", "NullDriver", width, height);
            Reply reply = request.Operation switch
            {
                Protocol.Operations.Handshake => Answer(Protocol.States.Ready) with
                {
                    Target = Environment.GetEnvironmentVariable(VersionVariable) is { Length: > 0 } version ? identity with { FrameworkVersion = version } : identity,
                    Capabilities = new("proxy-logical", [ScenarioStep.Key], Protocol.EvidenceKinds.All, false, "accepted-queue", "peer")
                    { Semantic = Environment.GetEnvironmentVariable(SemanticVariable) is { Length: > 0 } claimed ? claimed.Split(',') : [] }
                },
                Protocol.Operations.SemanticTree => Answer(Protocol.States.Inspected) with { Tree = new(1, []) },
                Protocol.Operations.Start => Answer(Protocol.States.Started),
                Protocol.Operations.Input => Answer(Protocol.States.Routed) with { Interaction = new(request.Input!.Kind, request.Input.Name, "peer", 1, "accepted-queue") },
                Protocol.Operations.Checkpoint => Answer(Protocol.States.Captured) with
                {
                    Capture = new(request.Checkpoint!, Convert.ToBase64String(ScreenSnapshot.CopyRoot().Serialize()), width, height, 1, DateTimeOffset.UtcNow, null)
                },
                Protocol.Operations.Complete => Answer(Protocol.States.Completed),
                Protocol.Operations.Shutdown => Answer(Protocol.States.ShutdownAccepted),
                _ => Answer(Protocol.States.Rejected, "Operation unavailable.")
            };
            Protocol.WriteAsync(pipe, reply, limit.Token).GetAwaiter().GetResult();
            if (request.Operation == Protocol.Operations.Shutdown) return 0;
        }
    }
}
