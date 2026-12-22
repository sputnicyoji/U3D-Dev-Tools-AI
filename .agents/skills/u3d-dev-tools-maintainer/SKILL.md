---
name: u3d-dev-tools-maintainer
description: Maintainer workflow for editing, validating, testing, and releasing com.sputnicyoji.u3d-dev-tools-ai inside <repo-root>.
---

# U3D Dev Tools AI Maintainer

Use when maintaining `com.sputnicyoji.u3d-dev-tools-ai` in `<repo-root>` (not for consumer Unity projects).

## Package rules

- Product code lives in `Packages/com.sputnicyoji.u3d-dev-tools-ai/` (`PKG`); every `.cs` file requires a matching `.cs.meta`.
- `PKG/Agent~/skills/` holds the 4 consumer skills: `test-runner-mcp`, `unity-editor-debug-mcp`, `unity-lua-device-debug`, `unity-ui-observe`.
- After editing `test-runner-mcp/port_resolver.py` (the source copy), run `python tools/sync-agent-port-resolver.py` to keep all 4 copies byte-identical.
- Scripts are Python only; do not add `.ps1` or `.sh` files.
- Never commit credentials, private project names/data, device IDs, local machine paths, Unity caches (`Library/`, `Temp/`, `Logs/`, `TestResults/`), or `TestProjects/*/Packages/packages-lock.json`.

## Fast verification

```bash
python tools/verify-repo.py                # same command CI runs
python tools/check-u3d-linker-stable.py    # needs tags and history, so not in CI
```

## Unity batchmode suites

Run EditMode (and PlayMode when UI/runtime behavior changes) across all 5 `TestProjects` (`editor-core`, `editor-debug`, `test-runner`, `lua-device-debug`, `u3d-ai-linker`):

```bash
python tools/run-editmode.py --project <fixture> --unity <path-to-Unity>
python tools/run-editmode.py --project <fixture> --mode PlayMode --unity <path-to-Unity>
```

`--test-filter <names or regex>` narrows a run; a run in which no test ran exits 2.

## Release checklist (7-file lockstep)

1. Bump `version` in `PKG/package.json` (`X.Y.Z`).
2. Update `revision` to `u3d-dev-tools-ai-vX.Y.Z` in `Registry/stable.json` and `PKG/Registry/stable.json`.
3. Update `revision` to the 40-hex commit SHA in `Registry/dev.json` and `PKG/Registry/dev.json`.
4. Update `#u3d-dev-tools-ai-vX.Y.Z` in `README.md` and add `## [X.Y.Z]` in `changelog.md`.
5. Commit with GitHub noreply identity (`git -c user.name=sputnicyoji -c user.email=62004559+sputnicyoji@users.noreply.github.com commit`) and tag `git tag -a u3d-dev-tools-ai-vX.Y.Z -m ...`.
6. Run `python tools/check-u3d-linker-stable.py` (and `--require-remote-tags` after pushing).
7. Remind consumers to re-run `python <package>/Agent~/install_skills.py` (or `Sync Agent Skills`) when releasing skill changes.
