using System.Runtime.CompilerServices;

namespace TSharpWorkbench.Tests.Infrastructure;

// Settings, recent projects, working copies, prepared targets and new projects of this test process are below its temporary folder,
// never in the user's own folders, also where a test gives no path. Children find the prepared targets there too.
internal static class PrivateUserFolders
{
    internal static readonly string Root = Path.Combine(Path.GetTempPath(), "tswb-user-" + Environment.ProcessId);
    internal static readonly string Settings = Path.Combine(Root, "TSharpVision", "TestWorkbench", "settings.json"), Work = Path.Combine(Root, "work"), Home = Path.Combine(Root, "home"),
        Prepared = Path.Combine(Root, "prepared");

    [ModuleInitializer]
    internal static void Use()
    {
        WorkbenchPreferences.SettingsPath = Settings; NativeProject.WorkspaceRoot = Work; ProjectLocation.Home = Home;
        Environment.SetEnvironmentVariable(PreparationStore.EnvironmentOverride, Prepared);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(Root, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } };
    }
}
