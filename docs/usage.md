# CLI and TUI usage

## Interactive workbench

```sh
TSharpWorkbench tui
TSharpWorkbench tui --project path/to/Project.tsw
```

The Start Page opens or creates a project. Use Scenario Manager to edit scenario documents, Test Explorer to assign scenarios and environments, and Run Explorer to inspect executions. **F5** opens run configuration, **F6** opens Results, **F10** activates the menu, and **Alt+X** exits. **F1** opens help for the active window.

A native `.tsw` project stores project data and managed artifacts. The interactive workbench works with `.tsw` projects. A `.twproj` file is a JSON configuration for the command line; see the [version-1 format](../src/TSharpWorkbench/PROJECT-FORMAT.md). Follow the [illustrated manual](manual/Manual.md) for project, test, environment, and baseline workflows.

### Import a `.twproj` project

**Project → Import .twproj…**, or **Import…** on the Start Page, makes a new `.tsw` project from a `.twproj` file. Choose the file and then where to save the new project. Opening a `.twproj` with **Open** does the same.

- Every scenario file becomes a managed copy and gets a test with the same title and group. The `.twproj` and its scenarios are not changed.
- Test Explorer opens with the tests marked that `run` with only the project would run. Nothing is started.
- An existing file is never replaced. When something cannot be imported, no project is created and the message names the reason.
- The target and the results folder stay where the `.twproj` points, as full paths. Prepare the target in the project as usual.
- The filter, the search, and collapsed groups of the `.twproj` are not taken over.
- Later changes of the `.twproj` do not reach the project; import it again under another name.

A large suite takes a while: about 10 seconds for 100 scenarios.

## Command line

Run a saved JSON project configuration and select an explicit scenario:

```sh
TSharpWorkbench run path/to/project.twproj --scenario example/dialog --output runs
```

For a diagnostic target that advertises compiled scenarios:

```sh
TSharpWorkbench list --target path/to/Target.exe
TSharpWorkbench describe --target path/to/Target.exe --scenario sample/dialog/basic
TSharpWorkbench run --target path/to/Target.exe --scenario sample/dialog/basic --size 80x25 --output runs
```

A passed scenario with failed assertions of severity `warning` stays passed: the summary adds `Passed with warnings: 1 of the passed; failed warning assertions: 2 (they do not change the exit code).`, and `--verbose` lists those assertions.

Use IDs actually advertised by your target. Ordinary applications use attached [proxy-logical JSON scenarios](scenarios.md) rather than a compiled scenario catalog. `TSharpWorkbench help` lists command options.

Applications run through the proxy get an [isolated clipboard](scenarios.md#clipboard-dropped-files-and-restart). `--clipboard native` lets them use the clipboard of the computer instead.

## Shutdown confirmation key

At the end of a run, Workbench asks the application to quit. An application that then asks for a confirmation would wait for an answer until the run times out. For such an application, set **Settings → Project… (F4) → Shutdown confirmation key** to **kbEnter** and save the project. In a `.twproj` configuration the same setting is `"proxyShutdownKey": "kbEnter"`.

- The default is **None**: no key is sent.
- The key is sent once, only while the application is being closed after a completed scenario. It is not a scenario step, and it is not sent when a step fails or a run is cancelled.
- It answers the default button of the question, so use it only when that button confirms quitting and the scenario leaves no unsaved work.
- An application that still does not end is reported as timed out, as before.

A confirmation that the scenario itself is meant to test belongs in the scenario as an ordinary key step with a checkpoint.

## Results and baselines

A run writes a separate run directory containing structured results, a readable report, and checkpoint evidence. Inspect individual assertions in Results. **Passed with warnings** means that every assertion of severity error passed and at least one of severity warning failed. The **Problems only** filter in Results lists these executions together with the failed ones. Logical screen comparisons and native evidence have different capture boundaries; see [capture types](capture.md).

Baseline candidates require review and explicit approval. A new project needs no baseline manifest: approving its first candidate creates the store inside the project. A passing functional assertion does not approve a visual reference. The [manual](manual/Manual.md#reference) describes baseline comparison and approval.

See [recording](recorder.md), [layout audits](layout.md), and [CI execution](release.md#ci-and-release-events) for focused workflows.
