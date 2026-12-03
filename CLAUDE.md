# CLAUDE.md

This repository is a single Unity Package Manager package for AI-assisted Unity Editor automation.

## Package

- `com.sputnicyoji.u3d-dev-tools-ai`

Internal modules:

- `Editor/Core`: shared Editor service primitives.
- `Editor/EditorDebug`: local Editor reflection/debug HTTP service.
- `Editor/TestRunner`: local Unity recompilation and test HTTP service.
- `Runtime/LuaDeviceDebug`, `Runtime/LuaDeviceDebugServer` and `Editor/LuaDeviceDebug`: transport for project-provided Lua diagnostics hosts. The host contract compiles in every build; the server assembly only under `UNITY_EDITOR || DEVELOPMENT_BUILD`.
- `Editor/U3DAILinker`: Project Settings linker for registry inspection and agent asset sync.

## Working rules

- Treat `Packages/com.sputnicyoji.*` as the product surface.
- Treat `TestProjects/*` as validation fixtures.
- Do not commit machine-specific paths, tokens, private project names, generated Unity caches, or device identifiers.
- Keep `Registry/stable.json` and `Packages/com.sputnicyoji.u3d-dev-tools-ai/Registry/stable.json` synchronized.
- Keep `Registry/dev.json` and `Packages/com.sputnicyoji.u3d-dev-tools-ai/Registry/dev.json` synchronized.
- Run `python tools/sync-agent-port-resolver.py` whenever `port_resolver.py` changes so all 4 bundled skills stay byte-identical.
- Keep README examples copyable. Use `<repo-root>` and `<project-root>` for placeholders.
- Use `UNITY_EXE` or `UNITY_EDITOR_PATH` instead of hard-coded local Unity paths.

## Validation

```powershell
python tools/verify-repo.py
pwsh -File tools/check-u3d-linker-stable.ps1
pwsh -File tools/run-editmode.ps1 -Project <editor-core|editor-debug|test-runner|lua-device-debug|u3d-ai-linker> -Unity <path-to-Unity.exe>
pwsh -File tools/run-playmode.ps1 -Project <editor-core|editor-debug|test-runner|lua-device-debug|u3d-ai-linker> -Unity <path-to-Unity.exe>
```

## Ports

- `test-runner`: legacy `21890/21896/21897`, project offset `+0`.
- `editor-debug` and `unity-ui-observe`: legacy `21891/21892/21893`, project offset `+1`.
- `lua-device-debug`: legacy `21894`, project offset `+4`.

All services are local-development tools and should bind to `127.0.0.1` by default.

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
