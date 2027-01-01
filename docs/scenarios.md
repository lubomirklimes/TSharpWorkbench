# Scenarios

A scenario is a sequence of input steps and checkpoints. Checkpoints capture state and evaluate assertions. The [Scenario Editor](manual/Manual.md#editor) edits these documents; the runner validates them before execution.

## Ordinary applications

Use schema version 1 and `backend: "proxy-logical"` for an ordinary application with compatible Proxy support. This example checks a modal dialog after F3; use a key and title that match your target:

```json
{
  "schema": "tsharpworkbench.scenario",
  "version": 1,
  "id": "example/dialog",
  "title": "Open a dialog",
  "description": "Verify the dialog reached after F3.",
  "backend": "proxy-logical",
  "expectedOutcome": "passed",
  "steps": [
    { "kind": "key", "key": "kbF3" },
    {
      "kind": "checkpoint",
      "id": "dialog-open",
      "evidence": ["view-tree"],
      "assertions": [
        { "id": "title", "kind": "screen-contains", "text": "Ordinary modal" },
        { "id": "layout", "kind": "layout-audit", "profile": "geometry" }
      ]
    }
  ]
}
```

Attach the document through Scenario Manager. For CLI use, put its path in the `.twproj` configuration's `scenarioFiles` array; paths resolve relative to the project file. See the [project format](../src/TSharpWorkbench/PROJECT-FORMAT.md#external-json-scenarios).

## Steps and assertions

Supported step kinds include key, text, mouse, resize, checkpoint, and fixture action, with explicit key-down/up, modifier, and release steps where supported. Mouse coordinates refer to character cells, so choose a compatible grid.

Assertions cover screen text (`screen-contains`, and `screen-not-contains` for a text that must be gone) and attributes, view existence/focus, modal state, menu and status information, geometry, and composite [layout audits](layout.md). View-based checks need view-tree evidence. A checkpoint can specify `retry` with `attempts` and `intervalMilliseconds` to wait for an observable condition; elapsed pauses in a recording are not synchronization.

Use unique scenario/checkpoint/assertion IDs, validate in the editor, and inspect the measured result after replay. [Smart Recorder](recorder.md) can suggest checks from captured states, but they still need review.

## Semantic steps

An application built with TSharpVision 2.0 or later can also be driven through the framework's automation instead of keys and coordinates. The steps `perform` and `expect` need `backend: "proxy-logical"`; they can be mixed with input steps and checkpoints.

```json
{ "kind": "perform", "target": { "name": "customer" }, "action": "setText", "text": "Ada" },
{ "kind": "perform", "target": { "name": "details" }, "action": "invoke" },
{ "kind": "expect", "target": { "name": "details-dialog" }, "modal": "any" },
{ "kind": "perform", "target": { "role": "Button", "text": "OK", "within": { "name": "details-dialog" } }, "action": "invoke" },
{ "kind": "expect", "target": { "name": "status", "text": "Saved" }, "timeoutMilliseconds": 3000 }
```

A target gives `name` (assigned by the application with `SetAutomationName`, and the best choice), `role`, `text` (as displayed, so it depends on the language), `type`, or the application's `key` of an item, and may be limited to a part of the tree by `within`. Everything given must match exactly one element. There is no position and no run-time identifier.

The framework describes its own controls. An application makes its other controls, tables, and hex views known by sharing a provider with its program, which is also what gives rows and items their `key`:

```csharp
app.RegisterSharedAutomationProvider<TTableView>(new TableViewAutomationProvider(row => (row.Tag as Order)?.Id));
```

A provider registered only on a `TAutomation` of the application stays private to it. Without a shared provider such a control has the role `Unknown` and no items; Workbench does not guess.

| Field of `perform` | Meaning |
| --- | --- |
| `action` | `invoke`, `focus`, `select`, `toggle`, `setText` (with `text`), `expand`, `collapse`. |
| `outcome` | What must happen; default `success`. Others: `notFound`, `ambiguous`, `incomplete` (the tree was cut, so the answer is unknown), `unverifiable` (the item has nothing that proves which one it is), `stale` (it had, and is not the same any more; `focus` and `select` look it up once more first, the other actions do not, because an application's own control may have acted already), `unsupported` (it has no such action), `disabled`, `hidden`, `blocked` (behind a modal view), `refused`, `invalidArgument`. |
| `identity` | `exact` (default) acts only on an element that is proven to be the one found. Check boxes and plain list rows have no such identity and give `unverifiable`; `position` finds and acts on them in one pass of the event loop. That is a positional action: it does not prove that the element is the one seen before. |
| `completion` | `settled` (default): the action ended and the event loop became idle; an action that still runs when the loop is idle gets 2 seconds to end. `accepted`: it may still run, as an action that opens a dialog itself does. The scenario passes only when every accepted action has ended successfully. |

| Field of `expect` | Meaning |
| --- | --- |
| `outcome` | `found` (default), `notFound`, `ambiguous`, or `incomplete`. |
| `value`, `states` | The exact value, and state names that must hold, or must not hold after `!`, such as `["enabled", "!focused"]`. |
| `modal` | `any` or `none`: whether a modal view is running. |
| `items` | What the element lists: see [Items of a list](#items-of-a-list). |
| `timeoutMilliseconds` | How long to look again; default 0. The settled event loop does not know about work in the background, so give a time for its results. At most the operation timeout of the run less one second. An application that never becomes idle ends the step by the operation timeout. |

What each step found is saved in `<scenario>--semantic--<grid>.semantic.json`, apart from screen cells and native captures; bounds in it are screen cells. The text of `setText` and values found in fields are not recorded, except a `value` the document itself states and what checkpoints show on the screen; the same holds for the `key` of an item. The displayed text of the element that was found, such as the label of a row, is recorded: treat the file as data of the application. A target without this support fails at start, and no input is sent in its place. The [SemanticTarget](../diagnostics/SemanticTarget/README.md) application has examples.

### Items of a list

`items` of an `expect` step checks the items of the one element that was found:

```json
{ "kind": "expect", "target": { "name": "cities" }, "items": { "count": 20, "scope": "visible", "sequence": ["Berlin", "Bratislava"], "focusedIndex": 1 } },
{ "kind": "expect", "target": { "name": "trace" }, "items": { "scope": "all", "occurrences": [{ "text": "item focused 1", "times": 1 }] } }
```

| Field | Meaning |
| --- | --- |
| `count` | How many items the control itself says it has, also those that are not displayed. |
| `scope` | `visible`: the displayed rows of a list box. `all`: every item; the check is not met while the application describes only a part of them. Needed by the next three fields. |
| `listed` | How many items the scope has. |
| `occurrences` | Texts with the exact number of items that have this text; `times: 0` means none. |
| `sequence` | Texts that follow each other without a gap, in this order. |
| `focused`, `focusedIndex`, `selected` | The text or the zero-based index of the focused item, and the text of the selected one. |

The application describes only the visible rows of a list box and its focused item. A list that is longer than its window therefore cannot meet `scope: "all"`: scroll it and check `visible`, or enlarge the window. Messages give numbers and positions, not the texts of the items.

### Semantic steps in the Scenario Editor

`Ctrl+A` adds a **Semantic action** (`perform`) and `Ctrl+E` a **Semantic expectation** (`expect`); both are also in **Add Step** (`Ins`). The scenario must be in Black-Box Mode. The other commands of the editor work as for every step, `F1` explains the dialogs, and nothing but the changed property is rewritten: explicit defaults, the order of properties and properties the editor does not know stay in the file.

1. **Selector...** (`Alt+S`) names the element. The list shows the element and then the scopes it is in; the fields belong to the marked line. **Add within** and **Remove within** change the scopes. The dialog says when what is given is seldom enough for one element, such as a role alone.
2. For an action choose **Action**, and for `setText` the **Text**. For an expectation choose what to compare: tick **Value is** (ticked and empty expects an empty value), and set states with Space: `+` must hold, `!` must not hold, blank is not checked.
3. **Outcome**, **Identity**, **Completion** and **Wait** are written only when they are changed from the default. **Identity** `position` shows a warning, because it acts on whatever is in that place.

The first example above is made with `Ctrl+A`, `Alt+S`, `customer`, `Enter`, `Alt+A`, `S` twice (`setText`), `Alt+X`, `Ada`, `Enter`.

Mistakes are named by their place, such as `$.steps[2].target.within.role`. Whether the target supports semantic steps is known only when a run starts it. A run started in the Workbench window has an operation timeout of 10 seconds, so **Wait** can be at most 9000 ms there; the editor warns about more, which needs `--timeout` of the command line.

The text of `setText` is masked in the dialog until **Show** is ticked, and the step list, the messages and the reports give only its length or nothing. The scenario file keeps it as plain text, so do not use real passwords.

### Semantic Inspector

`Ctrl+K` in the Scenario Editor opens the **Semantic Inspector**: the live elements of the project's target, from which steps are made without looking up names. It needs Black-Box Mode and a target prepared by this version of Workbench and built with TSharpVision 2.0 or later. A target prepared earlier still runs semantic steps, but has to be prepared again to be inspected.

1. **Start target** (`Alt+T`) opens the target in a window of its own. Use it there, for example to open the dialog you need, and read its elements with **Refresh** (`Alt+R`). The Inspector itself only looks: it sends no input and carries out no action, and it does not join a running test or a recording. The target ends with the Inspector. Its display driver is the one of the project when that is a window; otherwise it is a console window on Windows and a terminal window on Linux and macOS.
2. Select an element in the tree, or find it with **Filter** (`Alt+F`). **Details** show what the application tells about it; of a value only that there is one.
3. A selector is proposed and checked by the application at once: the assigned `name`, then the `key` of an item within its control, then `role` and `text` within a named element. Only *found: exactly the selected element* can be used. When it is ambiguous, refine it with **Selector...** (`Alt+S`), or better, give the control a name in the application.
4. **Add Action...** (`Alt+A`) and **Add Expectation...** (`Alt+E`) open the step dialog with the target filled in. The element is looked for again before the step is inserted after the selected step; if it is gone or another one is found, nothing is inserted. The Inspector stays open with the same target, so go on with the next element; every step follows the one added before.
5. **Close** or `Esc` returns to the editor, where the last added step is selected. The added steps stay. They have been written only, not carried out in the target, and not saved: save the scenario as usual.

If the target ends, the steps added so far stay in the scenario; **Start target** opens a new one.

On Linux and macOS a terminal window is opened by the terminal application of the system: on Linux the one named in the `TERMINAL` variable, else the first one found (`xdg-terminal-exec`, `x-terminal-emulator`, GNOME Terminal, Ptyxis, Konsole, Xfce and MATE terminals, kitty, foot, Alacritty, xterm); on macOS the application set for `.command` files, normally Terminal. The application needs the package `TSharpVision.Drivers.Terminal` for it. The window has the size its terminal application gives it, which can differ from the screen size of the project. On macOS the window may stay open after the target has ended, as set in the profile of Terminal. A desktop session is needed for any window. The Recorder and runs in a terminal window use the same window; see [Smart Recorder](recorder.md#terminal-window).

## Clipboard, dropped files, and restart

These steps need `backend: "proxy-logical"` too, and a target prepared with this version of Workbench.

```json
{ "kind": "clipboard", "action": "set", "text": "first\nsecond" },
{ "kind": "clipboard", "action": "expect", "text": "first\nsecond" },
{ "kind": "dropFiles", "files": ["a.txt", "b.txt"], "x": 20, "y": 12 },
{ "kind": "restart" }
```

**`clipboard`.** Every proxy session has a clipboard of its own, which starts empty. The application uses it through the `ClipboardService` of TSharpVision; the clipboard of the computer is neither read nor written. `set` puts a text in, `clear` empties it, `disable` makes it unavailable, and `expect` compares the whole text (`""` means empty). Line ends are `\n`; at most 4096 characters. Texts are left out of messages and of `run.json`, but the scenario file holds them as plain text. An application that installs a clipboard service of its own keeps it, and the steps then fail. `--clipboard native` gives the application the real clipboard; scenarios with `clipboard` steps are refused in such a run.

**`dropFiles`.** Workbench creates up to 16 small files in a private folder of the session and delivers them to the application as if they had been dropped on the cell `x`, `y`. Only names are given, never paths, so no file of the user can be handed over. It is a simulation: it tests the application from `IFileDropDriver` on, not the operating system or the window. On a driver without file drop the proxy offers it only to scenarios that use this step.

**`restart`.** Ends the application in the usual way and starts it again with the same settings and the same private folders, so the scenario can check what was saved. The clipboard starts empty and the size is that of the run again. Each start has the full scenario timeout; at most 4 restarts. What an application saves elsewhere, such as next to its program, is not private to the scenario and stays for the next one.

## Capabilities of the driver

The proxy offers the application exactly the optional interfaces of the driver it runs on: themes, physical palettes, display effects, pixel graphics, dragging files out and dropping them, pointer leaving the window, grid size, and waiting for input. `driver is IPixelGraphicsDriver` thus gives the same answer as without Workbench. NullDriver has none of them, so commands that depend on them stay disabled or hidden in a headless run; use `--proxy-backend SDLGpuDriver` to test them. Code that casts the driver to a concrete class, such as `SDLGpuDriver`, still does not work behind the proxy.

## Diagnostic fixtures

Fixture-bound scenarios use the target's advertised fixture contract and may invoke named actions or checkpoints. They are distinct from proxy-logical scenarios; a project cannot mix those two execution kinds. The [sample target](../tests/TSharpWorkbench.SampleTarget/README.md) documents the repository fixture catalog.

See [CLI usage](usage.md#command-line) for execution and [capture types](capture.md) for evidence limits.
