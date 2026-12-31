# Architecture

The TUI and CLI share scenario loading and execution. The runner launches an owned target session, sends input steps, captures checkpoints, and evaluates assertions. Results and evidence can be inspected independently of how the run was started.

<img src="images/tsharpworkbench-architecture.png" alt="Workbench frontend, scenario engine, project workspace, target channel, and captured evidence" width="600">

## Projects and execution

A native `.tsw` workspace groups scenarios, tests, environments, and stored results. `.twproj` JSON configurations describe target execution and external scenario files for the command line. The frontend's project model and the target application's UI are separate processes and state.

## Proxy sessions

An ordinary compatible application runs through a prepared driver-decorator Proxy. Preparation deploys the current Proxy/Testing payload to a separate copy by default. The original application does not need to register test steps. The runner owns the target lifetime and communicates over a local authenticated session.

With TSharpVision 2.0 the Proxy also carries out [semantic steps](scenarios.md#semantic-steps). The automation API works inside the application's own process and on its event loop, so the Proxy is its client there and only the step and its result cross the session's channel. The framework needs no transport or knowledge of the Workbench. A target advertises the feature in its handshake; without it such a scenario is refused.

The Semantic Inspector reads the live elements by a second, separately advertised feature, `semantic-tree/1`. Its only operation, `SemanticTree`, answers from a new capture of the automation API: either the tree (at most 4,000 elements, texts of at most 256 characters, within the message limit of the session, with what was left out marked), or what one selector finds and whether that is the element asked about. It carries out no action, sends no values, and waits at most 2 seconds; a busy application is reported and the session goes on. The last tree is kept to compare elements, nothing is saved. Protocol version and scenario schema are the same with and without it: an older Workbench never asks, and an older prepared target does not advertise it and still runs semantic steps.

The target of the Inspector and of the Recorder always has a window; a run has one when its display driver is not headless. On Windows and with SDL the runner starts it directly. On Linux and macOS a terminal target gets a window of a terminal application that is there: the runner writes the launch to a file only the user can read, in the temporary folder of the session, and asks that application to run a fixed script. The script starts the Workbench executable, which takes the launch, starts the target on the new terminal, tells the runner its process and its exit code, and ends with it. No path, argument or variable of the target goes through a shell or stands on a command line. A launch that is given up is taken back first; only the target itself is ever ended by force, never a terminal.

A diagnostic target instead exposes explicit compiled fixtures and their supported actions. These contracts are distinct from ordinary proxy-logical scenarios; backend selection does not make an unsupported scenario executable.

## Evidence boundaries

Logical screen cells and semantic inspection describe application state. Native captures have an explicit boundary, such as console cells or renderer pixels. A native screenshot of the Workbench itself does not qualify the target's backend. See [capture types](capture.md) and [platform status](../README.md#platform-status).

See [repository structure](structure.md) for implementation responsibilities and [scenario documents](scenarios.md) for input/checkpoint structure.
