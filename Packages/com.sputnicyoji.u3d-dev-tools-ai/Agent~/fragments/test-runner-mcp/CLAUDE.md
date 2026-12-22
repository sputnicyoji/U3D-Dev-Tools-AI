Use `test-runner-mcp` for Unity Test Runner work when the Editor is already open.
Resolve with `python client.py --project <unity-project-root> ping` before testing.
Loop: wait for Idle, `recompile`, poll `ping` until Idle with a new `instanceId` (30 s at most), `list-tests`, `run-tests` with explicit filters, poll `status`.
Run `recompile` after external disk edits so Unity imports and compiles them; it gates on `JobStore` Idle state before `list-tests` / `run-tests`.
Report failures as `name`, `message`, and first useful stack frame.
Do not guess from stale Unity logs when the service is unreachable.
