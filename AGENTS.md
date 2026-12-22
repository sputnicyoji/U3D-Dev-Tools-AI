# Repository Guidelines

## Purpose

This repository contains one Unity Package Manager package for AI-assisted Unity Editor automation.

Package:

- `com.sputnicyoji.u3d-dev-tools-ai`

Internal modules:

- `Editor/Core`: shared Editor-only infrastructure.
- `Editor/EditorDebug`: local HTTP+JSON Editor inspection and reflection service.
- `Editor/TestRunner`: local HTTP test runner and recompilation service.
- `Runtime/LuaDeviceDebug`, `Runtime/LuaDeviceDebugServer` and `Editor/LuaDeviceDebug`: Lua diagnostics transport for project-provided hosts. The host contract compiles in every build; the server assembly only under `UNITY_EDITOR || DEVELOPMENT_BUILD`.
- `Editor/U3DAILinker`: Project Settings UI for registry inspection and agent asset sync.

## Development rules

- Keep internal modules independently understandable inside the single package.
- Do not commit credentials, private project data, device identifiers, local machine paths, Unity caches, or generated logs.
- Prefer placeholders such as `<repo-root>` and `<project-root>` in docs.
- Keep `Registry/stable.json` and `Packages/com.sputnicyoji.u3d-dev-tools-ai/Registry/stable.json` synchronized.
- Keep `Registry/dev.json` and `Packages/com.sputnicyoji.u3d-dev-tools-ai/Registry/dev.json` synchronized.
- Run `python tools/sync-agent-port-resolver.py` whenever `port_resolver.py` changes so all 4 bundled skills stay byte-identical.
- If a protocol, CLI, or port changes, update the matching `README.md`, `SKILL.md`, and e2e reference script.

## Validation

```powershell
python tools/verify-repo.py
python tools/check-u3d-linker-stable.py
python tools/run-editmode.py --project <editor-core|editor-debug|test-runner|lua-device-debug|u3d-ai-linker> --unity <path-to-Unity>
python tools/run-editmode.py --project <fixture> --unity <path-to-Unity> --mode PlayMode
```

`tools/run-editmode.py` runs EditMode by default; `--mode PlayMode` and `--test-filter <regex>` select other tests. It accepts `--unity`, `UNITY_EXE`, or `UNITY_EDITOR_PATH`, and otherwise looks in the default Unity Hub folders.

## Package boundaries

- Unity code lives in `Editor/` or `Runtime/`.
- Agent assets live in `Agent~/`; Unity does not compile this folder.
- Test hosts live under `TestProjects/`.
- Unity generated folders such as `Library/`, `Temp/`, `Logs/`, and `TestResults/` are not source.

## Security

- Local debug services bind to loopback by default.
- Do not add remote listeners or telemetry without an explicit design review.
- Do not put tokens in Unity `manifest.json` examples.

## Agent skills

### Maintainer skill

- `u3d-dev-tools-maintainer`: repo-tracked maintainer workflow at `.agents/skills/u3d-dev-tools-maintainer/SKILL.md` and `.claude/skills/u3d-dev-tools-maintainer/SKILL.md`.

### Bundled consumer skills

Located under `Packages/com.sputnicyoji.u3d-dev-tools-ai/Agent~/skills/`:

- `test-runner-mcp`: Unity Test Runner and script recompilation.
- `unity-editor-debug-mcp`: Unity Editor reflection, console, hierarchy, selection, and profiler inspection.
- `unity-lua-device-debug`: Lua runtime command inspection and Android ADB forwarding.
- `unity-ui-observe`: semantic uGUI observation, interaction, wait predicates, viewport control, and scripted world clicks.

### Issue tracker

GitHub Issues on `sputnicyoji/U3D-Dev-Tools-AI`, via the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Triage labels

Default five-role vocabulary: `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: root `GLOSSARY.md` plus `docs/adr/`, both created lazily. See `docs/agents/domain.md`.
