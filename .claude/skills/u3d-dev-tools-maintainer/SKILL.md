---
name: u3d-dev-tools-maintainer
description: Maintainer workflow for editing, validating, testing, and releasing com.sputnicyoji.u3d-dev-tools-ai inside <repo-root>.
---

# U3D Dev Tools AI Maintainer

Use when maintaining `com.sputnicyoji.u3d-dev-tools-ai` in `<repo-root>` (not for consumer Unity projects).

## Package rules

- Product code lives in `Packages/com.sputnicyoji.u3d-dev-tools-ai/` (`PKG`); every `.cs` file requires a matching `.cs.meta`.
- `PKG/Agent~/skills/` holds the 4 consumer skills: `test-runner-mcp`, `unity-editor-debug-mcp`, `unity-lua-device-debug`, `unity-ui-observe`.
- After editing any `port_resolver.py`, run `python tools/sync-agent-port-resolver.py` to keep all 4 copies byte-identical.
- Never commit credentials, private project names/data, device IDs, local machine paths, or Unity caches (`Library/`, `Temp/`, `Logs/`, `TestResults/`).

## Fast verification

```powershell
python tools/verify-repo.py
pwsh -NoProfile -File tools/check-u3d-linker-stable.ps1
```

## Unity batchmode suites

Run EditMode (and PlayMode when UI/runtime behavior changes) across all 5 `TestProjects` (`editor-core`, `editor-debug`, `test-runner`, `lua-device-debug`, `u3d-ai-linker`):

```powershell
pwsh -File tools/run-editmode.ps1 -Project <fixture> -Unity <path-to-Unity.exe>
pwsh -File tools/run-playmode.ps1 -Project <fixture> -Unity <path-to-Unity.exe>
```

Delete any generated `TestProjects/*/Packages/packages-lock.json` afterwards.

## Release checklist (7-file lockstep)

1. Bump `version` in `PKG/package.json` (`X.Y.Z`).
2. Update `revision` to `u3d-dev-tools-ai-vX.Y.Z` in `Registry/stable.json` and `PKG/Registry/stable.json`.
3. Update `revision` to the 40-hex commit SHA in `Registry/dev.json` and `PKG/Registry/dev.json`.
4. Update `#u3d-dev-tools-ai-vX.Y.Z` in `README.md` and add `## [X.Y.Z]` in `changelog.md`.
5. Commit with GitHub noreply identity (`git -c user.name=sputnicyoji -c user.email=62004559+sputnicyoji@users.noreply.github.com commit`) and tag `git tag -a u3d-dev-tools-ai-vX.Y.Z -m ...`.
6. Run `pwsh -NoProfile -File tools/check-u3d-linker-stable.ps1` (and `-RequireRemoteTags` after pushing).
7. Remind consumers to re-run `install.ps1` / `install.sh` (or `Sync Agent Skills`) when releasing skill changes.
