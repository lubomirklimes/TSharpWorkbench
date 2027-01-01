using System.Text.Json;
using TSharpWorkbench.Storage;
using TSharpWorkbench.Testing;

/// <summary>A JSON project (.twproj) as a new native project (.tsw). Everything is read and checked before anything is created. The
/// source and its scenario files are only read; the new project has its own copies and does not follow later changes of them.</summary>
/// <remarks>The command line runs the selection of the .twproj; in the window Tests are run. So every scenario becomes one Test, and the
/// Tests of that same selection are the ones marked when the project opens. All others stay visible in their groups, not marked.</remarks>
internal sealed record WorkbenchProjectImport(string Source, WorkbenchProject Project, ScenarioDescriptor[] Scenarios, string[] Selected, string[] UnknownIds)
{
    private static readonly string[] usable = ["Ready", "Valid", "No target", "Bound", "Not bound", "Unbound"];

    /// <summary>Reads and checks; nothing is written and no program is started.</summary>
    /// <exception cref="InvalidDataException">The project or one of its scenario files cannot be used; the message names each.</exception>
    internal static WorkbenchProjectImport Read(string source)
    {
        source = Path.GetFullPath(source);
        WorkbenchProject project;
        try { project = WorkbenchProject.Load(source); }
        catch (Exception ex) when (ex is ArgumentException or JsonException) { throw new InvalidDataException($"{Path.GetFileName(source)} is not a usable project: {ex.Message}", ex); }
        // Checked without the target: whether it exists, or can run them, is a setting to correct later and no fault of the files.
        var attached = ScenarioFiles.Check(project.ScenarioFiles, "", null, false);
        string[] problems = attached.Where(a => !usable.Contains(a.Status)).Select(a => $"{Path.GetRelativePath(Path.GetDirectoryName(source)!, a.Path)}: {a.Status} - {a.Problem}").ToArray();
        if (problems.Length > 0)
            throw new InvalidDataException($"{problems.Length} of {attached.Length} scenario files of {Path.GetFileName(source)} cannot be imported; no project was created.\n"
                + string.Join('\n', problems.Take(8)) + (problems.Length > 8 ? $"\n... and {problems.Length - 8} more" : ""));
        var scenarios = attached.Select(a => a.Info.Document!.Scenario).ToArray();
        // What "run <project>" takes when no scenario is named.
        string[] selected = project.RunScope switch
        {
            "all" => scenarios.Select(s => s.Id).ToArray(),
            "group" when project.Group is { } group => scenarios.Where(s => ScenarioSelection.InGroup(s.Group, group)).Select(s => s.Id).ToArray(),
            _ => project.SelectedIds
        };
        // Compiled scenarios of a diagnostic target are known only to the target; they keep their place in the selection.
        bool proxy = attached.Any(a => a.Info.Proxy);
        var ids = scenarios.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        return new(source, project, scenarios, selected, proxy ? selected.Where(id => !ids.Contains(id)).ToArray() : []);
    }

    /// <summary>The new project, open and not saved yet: without a save nothing remains of it.</summary>
    internal NativeProject Create(string path)
    {
        if (File.Exists(path)) throw new IOException($"{path} already exists; an import never replaces a project. Choose a new name.");
        var native = NativeProject.Create(path, Project.Name);
        try
        {
            string[] files = native.Import(Project.ScenarioFiles);
            native.Store(Project with
            {
                ScenarioFiles = files, SelectedIds = Selected.Except(UnknownIds).ToArray(),
                RunScope = Project.RunScope == "group" ? "selected" : Project.RunScope   // the group itself is no setting of a native project
            });
            var environments = Environments();
            foreach (var environment in environments) native.Session.PutEnvironment(environment);
            native.Session.PutTests(Scenarios.Select(s =>
            {
                string[] fitting = environments.Where(e => s.Grid.Supports($"{e.Width}x{e.Height}")).Select(e => e.Id).ToArray();
                return new TestDefinition(Guid.NewGuid().ToString("N"), s.Name, s.Description, "", s.Id, fitting.Length > 0 ? fitting : environments.Select(e => e.Id).ToArray());
            }).ToArray());
            return native;
        }
        catch { native.Session.Close(CloseChoice.Discard); native.Dispose(); throw; }
    }

    // One environment for each screen size of the project, with its driver.
    private EnvironmentDefinition[] Environments()
    {
        bool proxy = Scenarios.Any(s => s.Backend == ScenarioSchemaV1.ProxyBackend);
        string driver = proxy ? Project.ProxyBackend : Project.Mode, capture = proxy ? Project.ProxyCapture : ProxyCaptureKinds.None;
        return Project.ScreenSizes.Distinct().Select(size =>
        {
            var (width, height) = ScenarioSelection.ParseSize(size);
            return driver == "NullDriver" && (width, height) == (80, 25) && capture == ProxyCaptureKinds.None
                ? new EnvironmentDefinition("local-headless", "Local headless", "host", driver, width, height, capture)
                : new EnvironmentDefinition($"{driver}-{size}".ToLowerInvariant(), $"{(driver == "NullDriver" ? "Headless" : driver)} {size}", "host", driver, width, height, capture);
        }).ToArray();
    }

    internal string Summary() => $"Imported {Scenarios.Length} scenario{(Scenarios.Length == 1 ? "" : "s")} of {Path.GetFileName(Source)} as Tests; "
        + $"{Selected.Length - UnknownIds.Length} of its default selection are marked. The .twproj and its files are unchanged and not followed."
        + (UnknownIds.Length == 0 ? "" : $" {UnknownIds.Length} selected IDs have no scenario file.");
    internal string Details() => "Imported from " + Source + "\n" + string.Join('\n', Scenarios.GroupBy(s => s.Group).OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => $"{g.Key}: {g.Count()} ({g.Count(s => Selected.Contains(s.Id))} marked)")) + (UnknownIds.Length == 0 ? "" : "\nWithout a scenario file: " + string.Join(", ", UnknownIds));
}
