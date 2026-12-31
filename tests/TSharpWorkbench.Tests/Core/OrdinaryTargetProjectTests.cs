using TSharpWorkbench.Testing;
using Xunit;
namespace TSharpWorkbench.Tests.Core;

public sealed class OrdinaryTargetProjectTests
{
    [Theory]
    [InlineData("", "\"\"")]
    [InlineData("left folder", "\"left folder\"")]
    [InlineData("C:\\left\\", "\"C:\\left\\\\\"")]
    [InlineData("a\"b", "\"a\\\"b\"")]
    public void OwnedConsoleQuotesArgumentsWithoutChangingTheirValue(string argument, string expected)
        => Assert.Equal(expected, OwnedConsoleProcess.QuoteArgument(argument));
    [Theory]
    [InlineData("TSHARPVISION_DRIVER")]
    [InlineData("tsharpvision_proxy_session")]
    [InlineData("APPDATA")]
    [InlineData("home")]
    public void ProjectCannotOverrideSessionAuthenticationOrProfileIsolation(string variable)
    {
        var project = new WorkbenchProject { TargetEnvironment = new() { [variable] = "unsafe" } };
        Assert.Throws<ArgumentException>(project.Validate);
    }

    [Fact]
    public void AcceptedTuiRequestRetainsIsolatedLaunchWhenOriginalProjectIsEdited()
    {
        var project = new WorkbenchProject
        {
            TargetArguments = ["{targetDir}/../workspace/left", "{targetDir}/../workspace/right"],
            TargetEnvironment = new() { ["TSHARPCOMMANDER_USER_STATE_ROOT"] = "{state}/commander-profile" },
            ProxyShutdownKey = "kbEnter"
        };
        var request = new WorkbenchRunRequest(project, [], "test");
        project.TargetArguments[0] = "unrelated";
        project.TargetEnvironment.Clear();
        var launch = request.Options();
        Assert.Equal("{targetDir}/../workspace/left", launch.TargetArguments[0]);
        Assert.Equal("{state}/commander-profile", launch.TargetEnvironment["TSHARPCOMMANDER_USER_STATE_ROOT"]);
        Assert.Equal("kbEnter", launch.ProxyShutdownKey);
        var first = TargetLaunch.Expand(launch.TargetEnvironment["TSHARPCOMMANDER_USER_STATE_ROOT"], "run-a/state", "run-a/fixture", "target");
        var second = TargetLaunch.Expand(launch.TargetEnvironment["TSHARPCOMMANDER_USER_STATE_ROOT"], "run-b/state", "run-b/fixture", "target");
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void UnexpectedShutdownConfirmationIsRejectedBeforeLaunch()
    {
        var project = new WorkbenchProject { ProxyShutdownKey = "kbAltX" };
        var error = Assert.Throws<ArgumentException>(project.Validate);
        // The CLI document and the native project share this validation, and it names the setting, the value and the choices.
        Assert.Contains("'kbAltX' (proxyShutdownKey)", error.Message, StringComparison.Ordinal);
        Assert.Contains("kbEnter, or none", error.Message, StringComparison.Ordinal);
        foreach (string? valid in new[] { null, "kbEnter" }) new WorkbenchProject { ProxyShutdownKey = valid }.Validate();
    }

    [Fact]
    public void NativeProjectKeepsTheShutdownKeyAndOlderArchivesHaveNone()
    {
        string root = Path.Combine(Path.GetTempPath(), "shutdown-key-" + Guid.NewGuid().ToString("N")[..8]), archive = Path.Combine(root, "Key.tsw"), copy = Path.Combine(root, "Copy.tsw");
        string? previous = NativeProject.WorkspaceRoot; NativeProject.WorkspaceRoot = Path.Combine(root, "work");
        Directory.CreateDirectory(root);
        try
        {
            using (var native = NativeProject.Create(archive, "Key"))
            {
                Assert.Null(native.Read().ProxyShutdownKey);
                native.Store(native.Read() with { ProxyShutdownKey = "kbEnter" });
                Assert.Throws<ArgumentException>(() => native.Store(native.Read() with { ProxyShutdownKey = "kbEsc" }));
                native.Session.SaveCopy(copy);
                // An archive written before the setting existed.
                var older = native.Session.Settings.Where(p => p.Key != "ProxyShutdownKey").ToDictionary(p => p.Key, p => p.Value);
                native.Session.PutSettings(older);
                Assert.Null(native.Read().ProxyShutdownKey);
                // A value no Workbench writes is refused by name instead of being sent to a target.
                native.Session.PutSettings(new Dictionary<string, string>(older) { ["ProxyShutdownKey"] = "\"kbEsc\"" });
                Assert.Contains("'kbEsc' (proxyShutdownKey)", Assert.Throws<ArgumentException>(() => native.Read()).Message, StringComparison.Ordinal);
                native.Session.Close(TSharpWorkbench.Storage.CloseChoice.Discard);
            }
            using var reopened = NativeProject.Open(copy);
            Assert.Equal("kbEnter", reopened.Read().ProxyShutdownKey);
            Assert.Equal("kbEnter", new WorkbenchRunRequest(reopened.Read(), [], "test").Options().ProxyShutdownKey);
            reopened.Session.Close(TSharpWorkbench.Storage.CloseChoice.Discard);
        }
        finally
        {
            NativeProject.WorkspaceRoot = previous;
            try { Directory.Delete(root, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

