# Smart Recorder

Smart Recorder records delivered input in an ordinary TSharpVision application and proposes checkpoints from meaningful captured states. Recording uses a visible target window; it is unavailable for a headless NullDriver target or a compiled diagnostic fixture.

| System | Target windows |
| --- | --- |
| Windows | Console window (Win32ConsoleDriver), SDL window (SDLDriver), SDL GPU window (SDLGpuDriver) |
| Linux, macOS | Terminal window (AnsiTerminalDriver), SDL window (SDLDriver), SDL GPU window (SDLGpuDriver) |

The display driver of the project is preselected when it is a window of this system. The target needs the package of the chosen driver; when it is missing, Start says so and offers **Fix Issues**, and Workbench never chooses another driver by itself. What has been verified where is in the [platform status](../README.md#platform-status).

## Record and review

1. Prepare a compatible target copy using Target Diagnostics and open an editable Black-Box scenario.
2. In Scenario Editor, choose **Record**, select a supported visible backend, and leave **Smart capture** enabled for checkpoint suggestions.
3. Choose **Start**, switch to the target, and perform a short interaction such as opening a dialog.
4. Return to Workbench and choose **Stop**. The owned target closes, and Review Proposals presents captured checkpoints and suggested assertions.
5. Review placement, confidence, evidence, and selected assertions. Accept, reject, or edit proposals, then append or insert the recording in the editor. Validate and save the scenario before replay.

![Recorder Review with a captured modal checkpoint and assertion suggestions](images/smart-recorder-review.png)

### Menus

Smart Capture proposes a checkpoint for an opened menu and for each title or item on which the selection comes to rest, whether it was reached with F10, the arrow keys or the mouse. Titles and items passed on the way, a return to a state that is already proposed while the menu is open, and closing the menu without a choice are not proposed. Every checkpoint is placed after the input that led to its state.

### Recording into a scenario that has steps

Every recording starts a fresh target. The steps already in the scenario may leave the application in a different state when it is replayed, so the appended steps can meet another screen than the recorded one. **Append** therefore asks before it adds a recording to a scenario with steps; Cancel changes nothing and keeps the recording. **Insert at selection** and **Replace selection** do not ask, although the same applies. Workbench does not restore the recorded start state: record the whole sequence again, or check the first appended steps with a checkpoint.

### Severity of suggested assertions

A new suggestion starts with the severity of what it checks. The rule is the same for automatic suggestions and for picks.

| Suggested check | Default |
| --- | --- |
| Dialog, control and its state; content; selected menu item, open submenu, state of a menu item; status line; every check of a picked control or region text | `error` |
| Depth of the open menus (`menu-depth`) | `warning` |
| Layout audit (`layout-audit`) | `warning` |

A failed `error` ends the scenario as Failed at that checkpoint. A failed `warning` lets it continue, and it ends as **Passed with warnings**. To change the severity, press Enter on the assertion in Review, or edit it later in the Scenario Editor. Your choice is kept; the defaults apply to new suggestions only and never change assertions that are already in a scenario.

## Evidence and picking

Smart Capture is enabled by default unless explicitly disabled in preferences or by configuration. A stale Proxy must be updated before Smart Capture can supply evidence. Missing evidence and unsupported proposals remain visible.

Use Ctrl+Shift+click/drag to pick controls or regions. This is verified with a real mouse in SDL and SDL GPU windows on Windows. Windows Terminal keeps these gestures for its own selection, so use Pick Mode there. In a terminal window on Linux and macOS it depends on the terminal application whether Ctrl+Shift with the mouse reaches the target; many keep Shift with the mouse for selecting text. **Pick** (`Alt+K`) works with a plain click, drag or key and does not need the modifiers. Input used for a pick never reaches the application and is never recorded. A suggestion reflects captured state; it does not establish that the intended behavior is correct or approve a baseline.

## Terminal window

On Linux and macOS the target opens in a new window of a terminal application, as [described for the Inspector](scenarios.md#semantic-inspector); a desktop session is needed. Only what the terminal application sends can be recorded: it may keep some keys for itself, and mouse input needs mouse reporting. The Command key on macOS belongs to the system and is not turned into Ctrl.

The window has the size its terminal application gives it. When it differs from the size of the scenario, the recording window shows the actual size, and Review warns that mouse coordinates belong to it. A run compares the size strictly: a terminal window of another size ends the run with an error that names both sizes.

Evidence from a terminal window is the logical screen of the application, not a picture of the terminal. There is no native capture for it.

## Pauses and additional checks

Input recorded during a pause is omitted, and pauses between actions are not converted to waits. Add checkpoint retry when replay must wait for a condition. Additional checks can be written manually with Smart Capture on or off.

See the [manual recording workflow](manual/Manual.md#nahravani), [scenario format](scenarios.md), and [platform status](../README.md#platform-status).
