using TSharpWorkbench.Tests.Infrastructure;
using Xunit;

namespace TSharpWorkbench.Tests.Core;

public class PrivateUserFoldersTests
{
    private static readonly string[] Own = new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.MyDocuments }
        .Select(Environment.GetFolderPath).Where(p => p.Length > 0).ToArray();
    // The temporary folder may be inside the user's data folder; what counts is the folder that Workbench itself would use there.
    private static void IsPrivate(string path)
    {
        Assert.StartsWith(PrivateUserFolders.Root, path);
        foreach (string own in Own) foreach (string name in new[] { "TSharpVision", "TSharpWorkbench" })
            Assert.False(Path.GetFullPath(path).StartsWith(Path.Combine(own, name) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), path);
    }

    [Fact]
    public void SettingsWithoutAPathAreNotTheUsers()
    {
        IsPrivate(WorkbenchPreferences.SettingsPath); IsPrivate(PreparationStore.Root); IsPrivate(ProjectLocation.SuggestedFile("Orders")); IsPrivate(WorkbenchPreferences.Load().Output);
        Assert.Empty(WorkbenchPreferences.Load().RecentProjects);
        string project = Path.Combine(PrivateUserFolders.Home, "Orders.tsw");
        WorkbenchPreferences.Update(null, p => p.WithRecent(project));
        Assert.True(File.Exists(PrivateUserFolders.Settings)); Assert.Equal([project], WorkbenchPreferences.Resolve([]).RecentProjects.Concat(WorkbenchPreferences.Load().RecentProjects));
        File.Delete(PrivateUserFolders.Settings);
    }

    [Fact]
    public void TheWorkingCopyOfAProjectIsNotAmongTheUsers()
    {
        string root = Path.Combine(PrivateUserFolders.Root, "copy"), work = NativeProject.WorkspaceRoot!;
        IsPrivate(work); Directory.CreateDirectory(root);
        using (var project = NativeProject.Create(Path.Combine(root, "Orders.tsw"), "Orders")) IsPrivate(project.Session.ResolveArtifact("scenarios/a.scenario.json"));
        Assert.NotEmpty(Directory.GetFileSystemEntries(work));
        Directory.Delete(root, true);
    }
}
