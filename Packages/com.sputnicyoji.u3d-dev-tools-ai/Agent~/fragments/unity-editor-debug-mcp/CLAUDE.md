Use `unity-editor-debug-mcp` to inspect a live Unity Editor through HTTP+JSON.
Resolve with `python client.py --project <unity-project-root> ping` before inspection.
Loop: name the evidence target, describe uncertain types (`describe`), `invoke` or `batch`, verify with a second signal.
Prefer Console, Hierarchy, Selection, asset, profiler, and reflection evidence over GUI assumptions.
For live uGUI canvas state, occlusion (`hitTop`/`coveredBy`), guide masks, PlayMode UI clicks/drags, or scripted world pointer taps, use `unity-ui-observe`.
Before running tests prefer `test-runner-mcp recompile` (gated on `JobStore` Idle); use `unity-editor-debug-mcp recompile` for standalone script refresh/inspection.
Use `invoke --defer` for calls that trigger domain reload or play transition (EnterPlaymode, ExitPlaymode); a synchronous invoke races the reload and can stall the whole Editor, so poll `/ping` afterward.
`/eval` reads one-line member chains through the same reflection path as `invoke`; prefer `invoke` when the overload is uncertain.
