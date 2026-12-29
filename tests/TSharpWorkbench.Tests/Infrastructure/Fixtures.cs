using TSharpWorkbench.Tests.Core;
using Xunit;

namespace TSharpWorkbench.Tests;

// External inputs a test cannot run without. Every one has a TSWB_*/TSW_* variable (docs/build.md) and scripts/test-fixtures.ps1
// provisions them all. A missing input is a visible skip with the reason, never a silent success; scripts/test-classes.ps1
// -RequireFixtures turns such a skip into a failure of the run.
[Flags]
public enum Needs
{
    Payload = 1,          // the Workbench Proxy payload
    Ordinary = 2,         // the unprepared ProxyOrdinary build
    TvDemoLocal = 4,      // TVDemo built with project references: another build of the framework version
    TvDemoPackage = 8,    // TVDemo built against the published packages, unprepared
    TvDemoPrepared = 16,  // a prepared copy of TVDemo
    TvDemoProject = 32,   // a project of tests/fixtures/tvdemo whose target is such a copy
    OlderFramework = 64,  // TSharpVision 1.0.0 in the NuGet package cache
    Windows = 128,
    LoadExperiment = 256, // evidence only, on request
}

internal static class Fixtures
{
    // Why the inputs are incomplete; null when everything is there.
    public static string? Missing(Needs needs)
    {
        if (needs.HasFlag(Needs.Windows) && !OperatingSystem.IsWindows()) return "Runs on Windows only.";
        var missing = new List<string>();
        void Check(Needs need, string? path, string name) { if (needs.HasFlag(need) && path is null) missing.Add(name); }
        Check(Needs.Payload, TvDemoDeploymentUxTests.Payload(), "the Proxy payload (TSWB_PROXY_PAYLOAD)");
        Check(Needs.Ordinary, FixIssuesTests.Original(), "the unprepared ProxyOrdinary (TSWB_ORDINARY_TARGET)");
        Check(Needs.TvDemoLocal, CompatibilityTests.LocalTvDemo(), "the TVDemo project-reference build (TSWB_TVDEMO_LOCAL)");
        Check(Needs.TvDemoPackage, TvDemoDeploymentUxTests.Original(), "the unprepared TVDemo package build (TSWB_TVDEMO_ORIGINAL)");
        Check(Needs.TvDemoPrepared, TargetDiagnosticsUxTests.PreparedTvDemo(), "a prepared TVDemo (TSWB_DIAGNOSTICS_TVDEMO_TARGET)");
        Check(Needs.TvDemoProject, TvDemoProject, "a project with a prepared TVDemo (TSW_TVDEMO_PROJECT)");
        Check(Needs.OlderFramework, CompatibilityTests.OlderFramework(), "TSharpVision 1.0.0 in the NuGet package cache");
        if (needs.HasFlag(Needs.LoadExperiment) && Environment.GetEnvironmentVariable("TSWB_PUBLISH_LOAD_EXPERIMENT") != "1")
            return "Evidence only, on request: TSWB_PUBLISH_LOAD_EXPERIMENT=1.";
        return missing.Count == 0 ? null : $"Missing {string.Join(", ", missing)}. See scripts/test-fixtures.ps1.";
    }

    public static string? NotRequested(string variable, string purpose) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } ? null : $"On request only: set {variable} ({purpose}).";

    // The first line of a test with fixtures: the payload override the product reads, and a failure if an input disappeared.
    public static void Use(Needs needs)
    {
        if (Missing(needs) is { } reason) throw new InvalidOperationException(reason);
        if (needs.HasFlag(Needs.Payload)) Environment.SetEnvironmentVariable(ProxyPayload.EnvironmentOverride, TvDemoDeploymentUxTests.Payload());
    }

    public static string? TvDemoProject
    {
        get
        {
            string path = Environment.GetEnvironmentVariable("TSW_TVDEMO_PROJECT") is { Length: > 0 } custom ? custom
                : Path.Combine(TargetDiagnosticsUxTests.RepositoryRoot(), "artifacts", "tvdemo", "current", "tvdemo.twproj");
            return File.Exists(path) ? Path.GetFullPath(path) : null;
        }
    }
    // Checked-in documents for TVDemo (ids tvdemo/<name>).
    public static string TvDemoDocument(string name) =>
        Path.Combine(TargetDiagnosticsUxTests.RepositoryRoot(), "tests", "fixtures", "tvdemo", name);
}

// A test that only writes evidence, or checks an artifact the caller names, when its variable is set.
public sealed class OnRequestFactAttribute : FactAttribute
{
    public OnRequestFactAttribute(string variable, string purpose) => Skip = Fixtures.NotRequested(variable, purpose);
}
public sealed class OnRequestTheoryAttribute : TheoryAttribute
{
    public OnRequestTheoryAttribute(string variable, string purpose) => Skip = Fixtures.NotRequested(variable, purpose);
}

public sealed class FixtureFactAttribute : FactAttribute
{
    public FixtureFactAttribute(Needs needs) => Skip = Fixtures.Missing(needs);
}

public sealed class FixtureTheoryAttribute : TheoryAttribute
{
    public FixtureTheoryAttribute(Needs needs) => Skip = Fixtures.Missing(needs);
}
