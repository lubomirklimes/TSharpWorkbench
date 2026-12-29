# Semantic automation target

An ordinary TSharpVision application whose views have automation names. It references neither Workbench nor its testing library. It needs TSharpVision 2.0 or later, the version in `Directory.Build.props`. It is not part of the solution; build it on its own (see [targeted test inputs](../../docs/build.md#targeted-test-inputs)).

```powershell
dotnet build diagnostics/SemanticTarget/SemanticTarget.csproj -c Release --artifacts-path artifacts/semantic -p:UseLocalTSharpVision=true
$cli = 'artifacts/semantic/bin/TSharpWorkbench/release/TSharpWorkbench.exe'   # built with the same options
& $cli prepare artifacts/semantic/bin/SemanticTarget/release/SemanticTarget.exe --root artifacts/semantic/prepared --execute
& $cli run diagnostics/SemanticTarget/semantic.twproj --target <prepared SemanticTarget.exe> --output artifacts/semantic/runs
```

| Scenario | Covers |
| --- | --- |
| `workflow` | Confirmed and cancelled dialog, edited fields, a value loaded in the background. |
| `nested-modal` | A button whose handler runs the dialog, a second dialog over it, a target behind the modal view. |
| `outcomes` | Disabled, ambiguous, missing, unsupported and unverifiable targets; a list row by position. |
| `mixed-input` | Keyboard input with semantic lookup. |
| `shared-provider` | A custom control whose provider the application shares: items by key, one without identity, one that is never the same again (`stale`). A second control whose provider the application keeps to itself stays `Unknown`. |

The buttons Fail, Leave and Busy throw, end the process and never settle; `SemanticSessionTests` uses them. `--gpu-backend vulkan` selects a GPU backend for this process.
