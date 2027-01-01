# Building from source

The projects target .NET 10. Package versions are centrally defined in `Directory.Packages.props`, that of TSharpVision in `Directory.Build.props`; `NuGet.Config` resolves packages from nuget.org. A separate TSharpVision source checkout is not required.

```sh
dotnet restore src/TSharpWorkbench/TSharpWorkbench.csproj
dotnet build src/TSharpWorkbench/TSharpWorkbench.csproj -c Release
```

The Workbench project builds its Storage, Testing, and Proxy dependencies. Its build targets stage the Proxy payload beside the application. Preserve that directory when copying the build output.

For an isolated output tree, pass `--artifacts-path <directory>` to restore/build commands consistently. Build diagnostic fixture projects separately when using them; the product build does not imply that every fixture has been built.

See [installation](installation.md) for first launch, [repository structure](structure.md) for project responsibilities, and [packaging and automation](release.md) for publishing and CI guidance.

## Unpublished TSharpVision

The normal build uses the published version in `Directory.Build.props`. To build against packages that are not published yet, name them explicitly:

```powershell
./scripts/use-local-tsharpvision.ps1 -Feed <folder with .nupkg files> -Version <exact version> -HashFile <SHA-256 list>
dotnet build TSharpWorkbench.slnx -c Release --artifacts-path artifacts/<fresh-name> -p:UseLocalTSharpVision=true
```

The override lives in ignored `artifacts/local-tsharpvision` with a checked copy of the packages and its own package folder, so nothing reaches the global NuGet cache or the checked-in locks. Run the script again after every change of the packages. Such a build cannot be published. `-Remove` deletes it. The help of the script describes the final update to a published version. Semantic steps are compiled in when the version is 2.0 or later.

## Running the whole test suite

The solution build does not run anything. The suite needs prepared targets, and one hanging class must not hide the others, so two scripts do it on the machine at hand (Windows for the console, SDL and TVDemo classes):

```powershell
dotnet build TSharpWorkbench.slnx -c Release --artifacts-path artifacts/suite/build
dotnet build diagnostics/SemanticTarget/SemanticTarget.csproj -c Release --artifacts-path artifacts/suite/build
./scripts/test-fixtures.ps1 -Build artifacts/suite/build -Output artifacts/suite/fixtures
. ./artifacts/suite/fixtures/environment.ps1
./scripts/test-classes.ps1 -Assembly (Get-ChildItem artifacts/suite/build/bin/*.Tests/release/*.Tests.dll) -Output artifacts/suite/run -Exclude '\.Manual\.' -RequireFixtures
```

`test-fixtures.ps1` prepares ProxyOrdinary, SemanticTarget and TVDemo (built against the published packages as for the release gate, and once more with its own project references; its pinned source is downloaded unless `-TvDemo` names the `tvdemo` folder of an earlier `Fixture` phase; `-SkipTvDemo` leaves its tests skipped) and writes the variables below. `test-classes.ps1` runs every class in its own bounded host and writes `ledger.json`, `not-passed.json` and the TRX files. A test whose input is missing is skipped with the reason, never passed; `-RequireFixtures` makes such a skip fail the run. The output directory may be deep; the temporary files of the tests are kept apart, in a short `tsw-<random-id>` directory of the run in the system's temporary folder, because SQLite opens no database with a path of 260 characters or more on Windows. They are deleted for a class that passed; for one that failed or hung they are kept, and `scratch.txt` beside its results names the place. A temporary folder that is itself too deep ends the run at once with a message. CI runs the headless, payload integrity and semantic subset of [release.md](release.md), not the whole suite.

## Targeted test inputs

Set only the inputs needed by the tests you select. Evidence and capture variables name output directories; target variables name prepared executables. Tests requiring an external application need a compatible deployment built separately.

| Variables | Purpose |
| --- | --- |
| `TSWB_PROXY_TARGET`, `TSWB_PROXY_SCENARIO`, `TSWB_PROXY_RESULTS`, `TSWB_PROXY_CONTROLLER` | Ordinary Proxy deployment, scenario JSON, result directory, and optional ConsoleController executable. See the [Proxy fixture workflow](../diagnostics/ProxyOrdinary/README.md). |
| `TSWB_SEMANTIC_TARGET` | Prepared [SemanticTarget](../diagnostics/SemanticTarget/README.md) built with TSharpVision 2.0; without it the semantic session tests are skipped. |
| `TSWB_PRODUCT_TARGET`, `TSWB_PROXY_PAYLOAD` | Prepared ordinary recording target and Proxy payload directory. |
| `TSWB_ORDINARY_TARGET` | Unprepared ProxyOrdinary build: preparation, diagnostics, repair and editor tests copy it. |
| `TSWB_TVDEMO_LOCAL`, `TSWB_TVDEMO_ORIGINAL`, `TSWB_DIAGNOSTICS_TVDEMO_TARGET` and `TSWB_TVDEMO_TARGET`, `TSW_TVDEMO_PROJECT` | Unprepared TVDemo with project references, unprepared TVDemo with packages, a prepared copy (both names), and a project whose target is such a copy. |
| `TSWB_COMMANDER_PILOT_PROJECT`, `TSWB_RESULTS_COMMANDER_ROOT` | TSharpCommander project and result root of the external pilot tests; another repository, optional. |
| `TSWB_DIAGNOSTIC_TEST_TARGET`, `TSWB_DIAGNOSTIC_TEST_OUTPUT` | Explicit diagnostic Commander TUI smoke target and output directory. |
| `TSWB_FIXTURE_RESULTS`, `TSWB_FIXTURE_COMMANDER_SCENARIOS` | Fixture qualification output directory and external Commander scenario directory. |
| `TSWB_FIXTURE_REVISION`, `TSWB_FIXTURE_CLEANUP_MARKER` | SampleTarget child-process test inputs for contract drift and cleanup verification; normally supplied by the tests themselves. |
| `TSWB_EXTERNAL_DOCUMENT_EVIDENCE` | External scenario freshness evidence. |
| `TSWB_PROJECT_CREATION_EVIDENCE`, `TSWB_SCENARIO_MANAGEMENT_EVIDENCE` | Project creation and Scenario Manager logical evidence. |
| `TSWB_PROJECT_INFORMATION_CAPTURE`, `TSWB_SCENARIOS_MENU_CAPTURE`, `TSWB_START_PAGE_CAPTURE` | Logical captures for Project Information, the Scenarios menu, and the Start page. |
| `TSWB_RECORDER_INTEGRATION_EVIDENCE`, `TSWB_LAYOUT_EVIDENCE` | Recording review integration and layout assertion evidence. |

Capture comparisons retain their `before`/`after` selectors: `TSWC1_PHASE` for Project Information and related editor tests, `TSWSC1_PHASE` for the Scenarios menu, and `TSWUXC1_PHASE` for the Start page. These select evidence states rather than execution backends. Logical captures do not qualify native rendering.

## CI commands

The checked-in `global.json` permits stable .NET 10 feature-band roll-forward. GitHub Actions installs a stable `10.0.x` SDK and uses the same PowerShell 7 entry points as local candidates:

```powershell
./scripts/test-ci-workbench.ps1
./scripts/ci-workbench.ps1 -Phase Restore
./scripts/ci-workbench.ps1 -Phase Build
./scripts/ci-workbench.ps1 -Phase Test
./scripts/ci-workbench.ps1 -Phase Semantic
./scripts/ci-workbench.ps1 -Phase Package
```

These commands use ignored `artifacts/github` output and preserve checked-in NuGet locks. Pass `-OutputRoot artifacts/<fresh-name>` for another isolated candidate. See [CI/release events, matrix, release blockers and distribution requirements](release.md).

On Linux/macOS, each CI script invocation creates a private `0700` directory under `/tmp/tsw-<random-id>` and sets `TMPDIR`, `TMP` and `TEMP` before launching .NET, testhost, the Workbench or its targets. This keeps Unix diagnostic socket filenames below macOS limits even when the runner's default temp or checkout path is long. Compiler/session scratch and sockets are the ephemeral exception to checkout-local output; build artifacts and evidence remain under `artifacts/`. The script restores the environment and removes only its marked temporary directory in `finally`. Windows retains the checkout-local temp directory. Extracted-package smoke must run the real SampleTarget scenario and record nonzero passing checkpoints/assertions; it cannot succeed with help-only or missing-target evidence.
