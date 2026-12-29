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

Assertions cover screen text and attributes, view existence/focus, modal state, menu and status information, geometry, and composite [layout audits](layout.md). View-based checks need view-tree evidence. A checkpoint can specify `retry` with `attempts` and `intervalMilliseconds` to wait for an observable condition; elapsed pauses in a recording are not synchronization.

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
| `completion` | `settled` (default): the action ended and the event loop became idle. `accepted`: it may still run, as an action that opens a dialog itself does. The scenario passes only when every accepted action has ended successfully. |

| Field of `expect` | Meaning |
| --- | --- |
| `outcome` | `found` (default), `notFound`, `ambiguous`, or `incomplete`. |
| `value`, `states` | The exact value, and state names that must hold, or must not hold after `!`, such as `["enabled", "!focused"]`. |
| `modal` | `any` or `none`: whether a modal view is running. |
| `timeoutMilliseconds` | How long to look again; default 0. The settled event loop does not know about work in the background, so give a time for its results. At most the operation timeout of the run less one second. An application that never becomes idle ends the step by the operation timeout. |

What each step found is saved in `<scenario>--semantic--<grid>.semantic.json`, apart from screen cells and native captures; bounds in it are screen cells. The text of `setText` and values found in fields are not recorded, except a `value` the document itself states and what checkpoints show on the screen; the same holds for the `key` of an item. The displayed text of the element that was found, such as the label of a row, is recorded: treat the file as data of the application. A target without this support fails at start, and no input is sent in its place. The Scenario Editor shows, checks, and keeps these steps, but they are written in JSON. The [SemanticTarget](../diagnostics/SemanticTarget/README.md) application has examples.

## Diagnostic fixtures

Fixture-bound scenarios use the target's advertised fixture contract and may invoke named actions or checkpoints. They are distinct from proxy-logical scenarios; a project cannot mix those two execution kinds. The [sample target](../tests/TSharpWorkbench.SampleTarget/README.md) documents the repository fixture catalog.

See [CLI usage](usage.md#command-line) for execution and [capture types](capture.md) for evidence limits.
