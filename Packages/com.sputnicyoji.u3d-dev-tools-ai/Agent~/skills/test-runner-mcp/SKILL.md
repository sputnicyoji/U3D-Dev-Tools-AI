---
name: test-runner-mcp
description: Run Unity Test Runner through the online Editor service. Use for EditMode/PlayMode tests, recompilation, listing tests, or TDD verification when Unity is already open.
---

# Test Runner MCP

Use this skill for the online Unity test loop.
Do not use it when the Editor is closed or the package is not installed.

## Operational loop

When automatic discovery has a project/PID scope (explicit or inferred from cwd), ping identity must match. Missing or mismatched identity is an error, not permission to use another Editor. Without a scope, legacy discovery remains available; `--port` explicitly overrides discovery.

1. Resolve the endpoint.
   Run `python client.py --project <unity-project-root> ping` when the project root is known.
   Use `--pid <editor-pid>` to disambiguate multiple Editors for the same project.
   Use `--port <port>` only to force a known endpoint.
   Completion: ping returns `service`, `state`, `projectName`, and port metadata.

2. Gate on Idle.
   If state is `Compiling` or `Running`, poll or report the blocking state.
   Completion: state is `Idle`, or the response proves why testing cannot start.

3. Recompile after code changes.
   Run `python client.py --project <unity-project-root> recompile`.
   An unfocused Editor does not auto-import external disk edits (git pull, branch switches, file writes); always run recompile before list-tests or run-tests when files changed outside Unity.
   Stop when `hasErrors=true`.
   Otherwise the reply arrives just before the domain reload, and requests can fail until it is done: poll ping until it returns `Idle` with a new `instanceId`. If it is still `Idle` with the old one after 30 s, no reload was needed; go on.
   Completion: compile response has `hasErrors=false`, or compile errors are reported.

4. Verify test filters.
   Run `list-tests --mode EditMode` or `list-tests --mode PlayMode` before exact filtered runs.
   Skip this only for intentional run-all.
   Completion: each requested test name or filter matches at least one discovered test.

5. Run and poll.
   Run `run-tests --mode <EditMode|PlayMode>` with explicit filters or run-all.
   Poll `python client.py --project <unity-project-root> status --job-id <jobId>` until the job is no longer running.
   Completion: final status is `completed` or `error`.

6. Report failures as edit targets.
   Include `name`, `message`, and the first useful stack frame from each failure.
   Completion: the next edit can start without parsing NUnit XML.

## Fallback

If ping cannot reach the service, report the exact command, timeout, and resolver path used.
Then fall back to Unity batchmode only when the task still requires tests.
Batchmode is outside this skill.

## References

- `references/protocol.md` for endpoints, request bodies, and response fields.
- `references/troubleshooting.md` for service failure cases.
- `references/run-e2e.py` for package-level smoke verification.
