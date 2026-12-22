# Changelog

Notable changes to `com.sputnicyoji.u3d-dev-tools-ai`.
This log starts with the single-package release, 0.2.0. Release dates follow Git tag timestamps (UTC+8).

## [0.3.2] - 2026-12-22

### Fixed
- U3D AI Linker: `Sync Agent Skills` no longer writes the managed block into a `CLAUDE.md` that imports `@AGENTS.md` near its top, and removes a block an earlier sync put there. Only a file with nothing but `@AGENTS.md` was recognised, so one added note made Claude Code load the same rules twice. Only an import above the first code, HTML or comment counts: Claude Code does not import from those, and a file wrongly taken for an importing one would leave it without any rules.
- lua-device-debug: stopping the server, for example on a domain reload, no longer logs an occasional `NullReferenceException` from its accept thread.

## [0.3.1] - 2026-12-22

### Fixed
- U3D AI Linker: `AtomicTextFile.ReplaceOrMove` retries transient Windows `File.Replace` errors (`ERROR_SHARING_VIOLATION`, `ERROR_LOCK_VIOLATION`, `ERROR_ACCESS_DENIED`, `ERROR_UNABLE_TO_REMOVE_REPLACED`, `ERROR_UNABLE_TO_MOVE_REPLACEMENT`, and `UnauthorizedAccessException`) with backoff, falls back to an in-place truncated write when a reader holds `FileShare.ReadWrite` without `FileShare.Delete`, and always deletes leftover `.u3dtmp`/`.tmp` files in `finally` (preserving the target if both retry and fallback fail). Shared across `AtomicTextFile.Write`, `ManifestTransaction`, `ManifestRollback`, and `OperationLogStore`.

## [0.3.0] - 2026-12-22

### Added
- `tools/run-editmode.py --test-filter <regex>` also filters EditMode runs; before, only `run-playmode.ps1` had a filter.
- CI: a GitHub Actions workflow (`.github/workflows/ci.yml`, on push and pull request) runs `python tools/verify-repo.py`. Unity tests still run locally.
- Tests: PlayMode `UiObserverHttpTests.HttpAct_ClicksOffCentreButtonInGameFrame` posts `/ui/act` over HTTP with a 1080x1920 Game view and checks that an off-centre button is clicked once at its snapshot centre and that a button past the right edge is refused as `offscreen`.

### Changed
- **Breaking:** test-runner `/recompile` and editor-debug `/recompile`, `/invoke`, `/batch` and `/eval` accept POST only. Before, a plain GET `/recompile` (for example from an `<img>` tag on a web page) recompiled scripts on both services. test-runner answers a GET with 400, editor-debug with its `ok: false` envelope. Read-only routes still accept GET, and these editor-debug routes still accept any Content-Type.
- The bundled test-runner client (`client.py recompile`) and `references/run-e2e.py` call `/recompile` with POST. Copies from 0.2.28 and earlier use GET and now get 400, so sync or reinstall the skills with the package.
- **Breaking:** lua-device-debug rejects requests whose Host name is not `127.0.0.1`, `localhost` or `[::1]` with 403 `HOST_REJECTED`. Any port is accepted, so adb forwarding keeps working. This blocks DNS rebinding, which the Editor services already got from `HttpListener`.
- **Breaking:** the PowerShell and shell scripts are replaced by Python 3.8+ scripts that run on Windows, macOS and Linux:
  - `tools/run-editmode.py` replaces `run-editmode.ps1` and, with `--mode PlayMode`, `run-playmode.ps1`, and also finds Editors in the macOS Unity Hub folder.
  - `tools/check-u3d-linker-stable.py` replaces `check-u3d-linker-stable.ps1` with the same checks.
  - `Agent~/install_skills.py [skill ...]` replaces the per-skill `install.ps1` and `install.sh`. It installs into `~/.agents/skills` and `~/.claude/skills` as they did; `--home <dir>` picks another home folder and `--dest <dir>` a single skills folder.
  - `unity-ui-observe` evidence is saved with `python evidence.py act|shot` on every platform.
- U3D AI Linker: the `Run Windows Junction Smoke` menu item uses the platform link manager instead of always using Windows junctions.
- Test projects: every `TestProjects/*/Packages/packages-lock.json` is ignored, and the editor-debug one is no longer tracked (this reverses 0.2.19), because Unity rewrites the lock for each Editor version.
- README: list the validated Editor versions, and state that 6000.4 and newer are unverified and 6000.5 is known incompatible until the `InstanceID` to `EntityId` migration.
- Docs: removed local repo paths and downstream project names from `docs/`, the `unity-ui-observe` protocol reference and test comments. `docs/superpowers/` is no longer in `.gitignore`, since its files are tracked.

### Fixed
- editor-debug: the planning step of a world or cell `/ui/act` runs in the Play Mode game frame, as canvas acts have since 0.2.24, so its screen-bounds and UI-cover checks use the Game view's size. A world gesture started while the Editor is paused now fails at once instead of returning `timeout` after 20 s.
- editor-debug: `/ui/snapshot`, `/ui/hit` and `/ui/viewport` use the Game view's size in Edit mode. They read `Screen`, which outside a player frame is whichever Editor window is current (for example 3024x60), so `meta.screen` and `safeArea` were wrong, `rect.y` could be negative and `hitTop` `false` for a clickable control.
- editor-debug: `/ui/viewport` brings the Game view's tab to the front. Behind another tab (the default layout puts it behind the Scene view) it never applied the new size, and the request still answered `ok` with the old one.
- editor-debug: `/ui/act` world targets resolved by `iid` use the same version-branched object lookup as `/invoke`, removing a CS0618 warning on Unity 6000.3.
- test-runner: jobs still `running` when the service starts after a domain reload are marked `error` ("orphaned: a domain reload dropped this run's tracking before it reported a result"). Before, `/test-status` reported them as `running` forever.
- test-runner: a PlayMode run saves the Enter Play Mode settings it overrides to `Library/TestRunnerMCP/playmode-settings-backup.json`, and the next service start restores them if the override is still live. A domain reload or Editor crash during the run no longer leaves `DisableDomainReload` in the project settings. The override is also no longer saved to `ProjectSettings/EditorSettings.asset`; before, it stayed in the file after the run until the Editor next saved its settings.
- Bundled clients: a reply that is not JSON is reported as a JSON error with exit code 1 instead of a Python traceback. The Editor sends an empty reply to requests that arrive when a domain reload starts, for example `list-tests` right after `recompile`. The test-runner skill now says to poll `ping` for a new `instanceId` after `recompile`.
- U3D AI Linker: `Sync Agent Skills` installs skills and links before it writes the `CLAUDE.md`/`AGENTS.md` managed blocks, so a failed skill sync no longer leaves blocks that point at skills that were never installed. Fragment order and duplicate-skill checks still run before any file is touched.
- U3D AI Linker: rewriting an existing `CLAUDE.md`, `AGENTS.md` or `.gitignore` uses `File.Replace` instead of delete and move, so a crash between the two steps can no longer leave the file missing.
- U3D AI Linker: the managed `.gitignore` block ends with a newline. Before, a line appended to the file joined the end marker, was not ignored, and made every later sync fail with "Unbalanced u3d-ai-linker gitignore markers". The next sync adds the newline to existing files.
- U3D AI Linker: `git ls-remote` lookups (Refresh, Install, channel switches) give up after 15 s and run with `GIT_TERMINAL_PROMPT=0`. Before, a stalled remote or a credential prompt could freeze the Editor.
- `tools/run-editmode.py` reports a missing result XML as a license failure (exit 5) only for exit code 199 or a licensing timeout/abort line. The PowerShell script also matched the `LicensingClient` handshake that every log contains, so compile failures were reported as license failures.
- `tools/run-editmode.py` kills an Editor that hangs in shutdown after writing its results, in EditMode as well as PlayMode, and reports the results. `run-editmode.ps1` waited for the timeout and discarded them (seen with Unity 2022.3).
- `tools/run-editmode.py` stops (exit 3) when a running Unity holds `Temp/UnityLockfile`. The PowerShell scripts always tried to delete the file.
- `tools/run-editmode.py` no longer reports a green run as failed because a test was ignored (Unity's overall result is then `Skipped:Ignored`).
- `tools/run-editmode.py` exits 2 when no test ran, so a `--test-filter` that matches nothing no longer looks green.
- U3D AI Linker: on macOS and Linux an `AgentRootRelativePath` that resolves to `/` is refused with "cannot resolve to filesystem root" instead of a bare `ArgumentException` from `Path.GetPathRoot`.
- Tests: `UiObserverHttpTests` TearDown removes the Game view size it added by its total index, as `GameViewSizeGroup.RemoveCustomSize` expects, instead of failing with `Invalid index` and leaving the size in the user's Unity preferences.
- Tests: `UiObserverHttpTests.HttpWait_EvaluatesDelayedCoroutinesAndBoundedTimeouts` flips its cover after real time instead of 4 frames; in batch mode the frames had passed before the HTTP request arrived.

### Removed
- `tools/run-editmode.ps1`, `tools/run-playmode.ps1`, `tools/check-u3d-linker-stable.ps1`, the four `Agent~/skills/*/install.ps1` and `install.sh`, and `unity-ui-observe` `act.ps1` and `shot.ps1`. Use the Python scripts listed under Changed.

## [0.2.28] - 2026-12-03

### Added
- `u3d-ai-linker`: add relative `AgentRootRelativePath` (for Unity projects nested under a repository subdirectory), automatic relative CLI/project path specialization in managed fragments, `@AGENTS.md` import-stub preservation for `CLAUDE.md`, and `DisabledSkillIds` per-skill toggles with safe managed link/cache cleanup.
- `maintainer` & `tools`: add repo-tracked `u3d-dev-tools-maintainer` skill (`.agents/skills` and `.claude/skills`), add unified `tools/verify-repo.py` gate, and expand `tools/check-u3d-linker-stable.ps1` to validate `Registry/dev.json`, 40-hex commit existence, `README.md` tag references, and `changelog.md` headers.

### Fixed
- `u3d-ai-linker`: exclude `__pycache__/`, `*.pyc`, `*.pyo`, and `*.meta` in `ContentHash` and `AgentSyncService.CopyTreeRecursive` so running Python clients no longer triggers false `Stale` status, wire `PanelStateModel` `_agentStates`, show `Package Version`, and remove duplicated Settings UI action buttons.
- `Agent~`: refresh all four `Agent~/fragments/*`, add bidirectional `unity-editor-debug-mcp` <-> `unity-ui-observe` and `/recompile` routing, add pure-C# fast-skip guidance in `unity-lua-device-debug`, and fix contradictions/omissions in `references/*.md`.

## [0.2.27] - 2026-12-03

### Fixed
- `editor-debug`: call `AssetDatabase.Refresh()` before `CompilationPipeline.RequestScriptCompilation()` in `RecompileHandler.Run()` so `/recompile` imports external disk edits when the Editor window is unfocused, and document unfocused refresh workflows in `test-runner-mcp` and `unity-editor-debug-mcp` skills.
- `test-runner`, `editor-debug`, and `lua-device-debug`: reject cross-origin requests carrying a non-empty `Origin` header (`403`), enforce `Content-Type: application/json` on `POST /run-tests` and `LuaDeviceDebugServer` `POST` endpoints (and reject `GET /commands` and `GET /execute`) while preserving `GET /ping` probe compatibility, and parse JSON payloads with `DateParseHandling.None` so ISO-8601 strings round-trip without `Date` token conversion.

## [0.2.26] - 2026-12-02

### Fixed
- `unity-ui-observe`: add refcounted `UiBackgroundScope` in `UiFrameDispatcher`, `UiWaiter`, and `UiWorldActor` plus `background_play_scope` in `evidence.py` to temporarily enable runtime `Application.runInBackground` while the Editor is unfocused and `runInBackground` is `false`, restoring the original value when operations complete or PlayMode exits.

## [0.2.25] - 2026-12-02

### Fixed
- `editor-debug`: enqueue `/invoke --defer` requests after the HTTP response stream closes and drain them on `EditorApplication.update` instead of `EditorApplication.delayCall`, so deferred calls such as `EnterPlaymode` and `ExitPlaymode` run reliably when the Editor window is unfocused.
- `unity-ui-observe`: pump `EditorApplication.QueuePlayerLoopUpdate` and `InternalEditorUtility.RepaintAllViews` during `evidence.py` `CaptureScreenshot` polling and `UiWorldActor` live frame stepping so screenshots and multi-frame world gestures advance when the Editor is unfocused and `Application.runInBackground` is `false`.
- `unity-ui-observe`: parse arguments explicitly in `act.ps1` so `-File` callers using `--` separators and negative coordinates (such as `--by -120 -40`) forward cleanly without PowerShell parameter-binding ambiguity.
- `u3d-ai-linker`: lazy-load `_project` and `_user` settings across action handlers such as `RequestSyncAgents`, and seed `defaultEnabled` ready tools in memory when `ProjectSettings/U3DAILinkerSettings.asset` does not yet exist on disk.

## [0.2.24] - 2026-12-02

### Added
- `unity-ui-observe`: Play-mode `POST /ui/wait` (`client.py wait`) for deterministic frame-settled predicates (`clickable`, `visible`, `gone`, `textContains`, `textEquals`, `guide`).
- `unity-ui-observe`: `GET|POST /ui/viewport` (`client.py viewport --size W H` / `--reset`) to query, switch, and restore a single reusable `u3d-ai-viewport` `GameView` resolution preset with 2-frame Play-mode layout settle.
- `unity-ui-observe`: `/ui/act` `--to-id` / `--to-iid` semantic destination drag with pre-press destination validation (`to_not_found`, `to_ambiguous`, `to_not_ui`, `to_offscreen`, `to_covered` with `toCoveredBy`) and `dropHandler` readback.
- `unity-ui-observe`: sparse `/ui/snapshot` layout and state facts (`meta.safeArea`, per-layer `scaler`, masked `clipped` / `visibleRect`, `TMP_Text` and `UI.Text` `textOverflow`, control `value`, and opt-in `?detail=visual` / `--detail visual` for `sprite` and `fontSize`).
- `unity-ui-observe`: `evidence.py act` uGUI `--id` / `--to-id` support (`--mode auto|ui|world`), `--snapshot` sidecar pairing (`.snapshot.json`), and optional `--project`.
- `u3d-ai-linker` & skills: POSIX symlink support (`PosixSymlinkManager` via `JunctionManagerFactory`) on macOS/Linux, `install.sh` plus dual-root (`~/.agents/skills` and `~/.claude/skills`) `install.ps1` across all four skills, and `tools/run-playmode.ps1`.

### Changed
- agent `port_resolver.py`: cross-OS global registry discovery (`LOCALAPPDATA`, `XDG_DATA_HOME`, `~/.local/share`, `~/Library/Application Support`), unique direct-child Unity project inference (`AMBIGUOUS_PROJECT_ROOT` when multiple), and structured `AMBIGUOUS_ENDPOINT` errors when multiple live Editors match without scoping.
- `Runtime/LuaDeviceDebugServer`: exclude `WebGL` from `Yoji.LuaDeviceDebug.Server.asmdef` while keeping `[AlwaysLinkAssembly]` discoverable in EditMode.

### Fixed
- `unity-ui-observe`: dispatch live uGUI `/ui/act` through the Play-mode `gameFrame` so raycast coordinates match `/ui/snapshot`, guard paused Play mode before mutating `GameView` viewport presets, and inspect all active `ICanvasRaycastFilter` components via `GetInterfaceMap` during guide-mask probing while ignoring un-overridden `Image` subclasses.
- `u3d-ai-linker` & `lua-device-debug`: include `unity-ui-observe` in `AgentSkillStateModel.KnownSkills`, refresh `LuaDeviceDebugEditorBootstrap` port-registry heartbeats on `EditorApplication.update`, recognize POSIX `EADDRINUSE` (`48`, `98`) in `EditorServiceEndpoint`, and check `evidence.py` `invoke()` subprocess exit codes and `ok: false` payloads.

## [0.2.23] - 2026-11-27

### Fixed
- lua-device-debug: mark `Yoji.LuaDeviceDebug.Server` with `[assembly: AlwaysLinkAssembly]` so IL2CPP preserves `LuaDeviceDebugPlayerBootstrap` and the HTTP debug server in Development builds without requiring consuming projects to add a `link.xml`, while still excluding the assembly from Release builds via `defineConstraints`.

## [0.2.22] - 2026-11-24

### Fixed
- editor-debug: sample HTTP UI snapshots and hit tests from the active Play Mode game frame so viewport dimensions and raycasts agree.

## [0.2.21] - 2026-10-27

### Changed
- lua-device-debug: the HTTP server, Player bootstrap, main-thread dispatcher and JSON guard move to a new assembly `Yoji.LuaDeviceDebug.Server` with define constraint `UNITY_EDITOR || DEVELOPMENT_BUILD`, so release builds no longer contain them. `ILuaDeviceDebugHost`, `LuaDeviceDebugRuntime`, `CommandDescriptor`, `LuaDeviceDebugPackage` and `LuaDeviceDebugRuntimeConfig` stay in `Yoji.LuaDeviceDebug.Runtime` (same name and GUID), so host code compiles in every build without `#if`. Code that used `LuaDeviceDebugServer` directly must reference `Yoji.LuaDeviceDebug.Server` and compile under the same define.
- `Yoji.LuaDeviceDebug.Runtime` no longer references `Newtonsoft.Json.dll`.

## [0.2.20] - 2026-10-27

### Changed
- editor-debug `/eval` is on by default (service 0.1.5). It parses one-line member chains and runs each step through the same reflection path as `/invoke`, so keeping it off removed no attack surface; `c_AllowEval = false` stays as an emergency switch. A syntax error returns `System.FormatException`.

### Added
- EditMode test for a static member declared on a generic base and read through the derived type (`Xxx.I` singletons) via `/eval`.

## [0.2.19] - 2026-10-14

### Added
- `unity-ui-observe` evidence helper: `evidence.py act|shot` (`act.ps1` / `shot.ps1` wrappers) saves the act result, a Game view screenshot and a `.frame.json` sidecar (`Time.frameCount` before the capture request and after the file appeared) under one auto-incremented number. Existing evidence is never overwritten unless `--force` / `-Force`.
- `/ui/act` world `drag` reads the camera back like `scroll` and `pinch`: `cameraBefore` before the first frame and `cameraAfter` after the game ran the last frame, so a map pan is verified from `position` instead of a separate camera read.

### Changed
- `tools/run-editmode.ps1` takes `-EditorVersion` (writes it into ProjectVersion.txt for the run), restores every ProjectSettings file afterwards, and reports exit code 199 / licensing-client errors as a license failure (exit 5) instead of a compile failure.
- The editor-debug test project commits its `packages-lock.json`; `.u3d-ai-linker/` and `YojiDevToolPorts.json` are ignored.

### Fixed
- `/invoke` results format NaN, Infinity, enums, numeric dictionary keys and UI Toolkit picking modes with the invariant culture (floats and doubles round-trip with `R`); on a Chinese (zh-TW) system NaN used to come back as `非數值`.
- `EditorServiceEndpoint` tests no longer probe the real port 29980: `StartForTests` takes an optional `IPortProbe`, and the fixed-port conflict test is deterministic.

## [0.2.18] - 2026-10-14

### Added
- `install.ps1` for the `unity-lua-device-debug` skill, matching the other three skills: copies `SKILL.md`, `client.py`, `port_resolver.py` and `references/*.md` to `~/.claude/skills/unity-lua-device-debug`.

## [0.2.17] - 2026-10-13

### Added
- Optional `IScriptedPointerInputBlocker`: when the game reports that it is swallowing world input as a whole (for example an open panel that makes the map ignore taps even where it does not cover the press point), `/ui/act` world and cell gestures (click, drag, scroll, pinch) are refused with `blocked` and the blocker in `coveredBy` before any frame is fed. A UI graphic on the press point still answers `covered` first; a null or destroyed blocker does not block.

### Fixed
- Apply scripted world-pointer frames before the game's `Update` methods instead of from the Editor update loop; completion and cancellation remove only the gesture's PlayerLoop node.
- Terminate world gestures with `pointer_error` when pointer callbacks fail, without turning a failed game hit report into a physics-verified success. Interrupted gestures can have partial effects and are not safe to retry automatically.
- Require primary-display, non-RenderTexture cameras on every world/cell camera-selection path, and require an object camera to render the target's layer.
- Point the README installation URL at the current 0.2.16 release and document the `world --cell` command.

## [0.2.16] - 2026-10-13

### Added
- `/ui/act` cell targets: `target: {cell: {x, y}}` clicks a map cell through a registered pointer that also implements `IScriptedPointerCells`; the cell is round-tripped through the game before pressing (`ambiguous_cell`), refusals include `no_cell_target`, `no_camera`, `out_of_map`, `behind_camera`, `offscreen` and `covered` with `coveredBy`, and the click is verified against the cell the game reports (`cell_mismatch`, `unverified`) with the reported unit merged in as `unit {path, iid}`. The UI client `world` command gains `--cell`.
- World `scroll` and `pinch` results carry `cameraBefore` and `cameraAfter` (`orthographic`, `orthographicSize` or `fieldOfView`, `position`).

### Changed
- World targets with a screen-space depth of zero or less are refused as `behind_camera` for perspective and orthographic cameras; targets nearer than the near clip plane are `offscreen`.

### Fixed
- Verify project/PID identity during automatic endpoint discovery instead of falling back to a different Editor or an unverified port; explicit `--port` remains an override.
- Refresh UI hits before release so targets revealed by the final drag step receive drop events.
- Resolve click/drag handlers after pointer-down callbacks, including handlers enabled or disabled by those callbacks.
- Select the topmost guide mask within the same Canvas layer.
- Respect `overrideSorting` boundaries for inherited raycast blocking without changing alpha/interactable inheritance.
- Exclude non-primary display canvases consistently from UI observation and interaction.

## [0.2.15] - 2026-10-13

### Added
- World-object `/ui/act` through a game-registered `IScriptedPointer`, with click verification against the game's reported hit and the UI client's `world` command.
- Frame-based world drag, scroll and two-finger pinch gestures, with pre-input refusal for behind-camera, offscreen and UI-covered targets.
- Optional 3D/2D physics fallback for unreported object clicks; physics modules are used only when installed by the project.

## [0.2.14] - 2026-10-13

### Added
- `/ui/act` and the UI client `act` command for clicking or dragging uGUI controls by ID, with optional instance-ID disambiguation.
- Fresh hit testing before interaction, with explicit refusal reasons for covered, offscreen, non-interactable, or otherwise unreachable targets.
- POST-only, `application/json` validation for `/ui/act`.

Interactions require Play mode and an active EventSystem. Events are injected in one frame; device input, long presses, double clicks, and frame-timed handlers are not emulated.

## [0.2.13] - 2026-10-13

### Fixed
- Skip Graphics without a CanvasRenderer during UI observation instead of failing the snapshot.

## [0.2.12] - 2026-10-12

### Added
- Semantic uGUI observation through `/ui/snapshot` and `/ui/hit`, including layer stacks, control state, hit targets, occlusion, and sampled guide-mask/hole detection.
- The `unity-ui-observe` skill, Python client, and managed Claude Code / Codex rule fragments.

### Changed
- Reject Editor Debug requests carrying an `Origin` header.
- Add the uGUI package dependency and include the UI skill in agent sync and package checks.

## [0.2.11] - 2026-10-12

### Changed
- Set the package author to `Yoji` so Package Manager groups it with the author's other packages.

## [0.2.10] - 2026-09-11

### Changed
- Drive TestRunner running-job heartbeats through `EditorApplication.update` instead of a background timer.

### Fixed
- Update Unity compatibility source checks to use the merged package's `Editor/TestRunner` paths.

## [0.2.9] - 2026-09-11

### Fixed
- Refresh running test-job heartbeats so stale-job cleanup does not reap long-running tests.

## [0.2.8] - 2026-08-28

### Fixed
- Include missing package folder `.meta` files and `package.json.meta` for Unity imports.

## [0.2.7] - 2026-07-14

### Fixed
- Retry additional recoverable Windows file-replacement errors when persisting port settings and registries.

## [0.2.6] - 2026-07-14

### Fixed
- Prevent Editor services from starting in Unity asset-import worker processes.

## [0.2.5] - 2026-07-06

### Added
- Editor Debug `invoke --defer` for calls that trigger domain reload or Play mode transitions after the HTTP response is sent.

### Fixed
- Avoid Editor Debug shutdown deadlocks during domain reload by draining pending main-thread work.
- Repair missing live-service registry entries and remove dead-process records from project and global port registries.
- Keep live processes discoverable when their recorded heartbeat is stale.

## [0.2.4] - 2026-06-25

### Fixed
- Include missing Unity metadata for the agent skill state model and its tests.
- Resolve annotated Git tags to their peeled commit SHA, with fallback for lightweight tags.

## [0.2.3] - 2026-06-25

### Fixed
- Keep Agent Skills visible above the tool list and add a top-level Settings page scroll view with independent tool-list scrolling.

## [0.2.2] - 2026-06-25

### Added
- Per-skill sync status in Project Settings: `Synced`, `Stale`, `Missing`, `Conflict`, and `SourceMissing`.

### Changed
- Refine bundled skills into project-aware operational loops with protocol and troubleshooting references.
- Document the package-update and `Sync Agent Skills` workflow.

## [0.2.1] - 2026-06-25

### Fixed
- Retry transient sharing and lock failures during atomic port-persistence writes without deleting the existing file on failure.
- Report heartbeat persistence failures as warnings rather than errors.

## [0.2.0] - 2026-06-25

### Changed
- Merge Core, Editor Debug, TestRunner, Lua Device Debug, and U3D AI Linker into one UPM package, `com.sputnicyoji.u3d-dev-tools-ai`.
- Preserve independent internal assemblies while bundling Python clients, skills, and managed agent rule fragments under `Agent~`.
- Migrate stable/dev registries, test hosts, installation examples, and agent sync to the single package.

[0.3.2]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.3.1...u3d-dev-tools-ai-v0.3.2
[0.3.1]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.3.0...u3d-dev-tools-ai-v0.3.1
[0.3.0]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.28...u3d-dev-tools-ai-v0.3.0
[0.2.28]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.27...u3d-dev-tools-ai-v0.2.28
[0.2.27]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.26...u3d-dev-tools-ai-v0.2.27
[0.2.26]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.25...u3d-dev-tools-ai-v0.2.26
[0.2.25]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.24...u3d-dev-tools-ai-v0.2.25
[0.2.24]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.23...u3d-dev-tools-ai-v0.2.24
[0.2.23]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.22...u3d-dev-tools-ai-v0.2.23
[0.2.22]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.21...u3d-dev-tools-ai-v0.2.22
[0.2.21]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.20...u3d-dev-tools-ai-v0.2.21
[0.2.20]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.19...u3d-dev-tools-ai-v0.2.20
[0.2.19]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.18...u3d-dev-tools-ai-v0.2.19
[0.2.18]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.17...u3d-dev-tools-ai-v0.2.18
[0.2.17]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.16...u3d-dev-tools-ai-v0.2.17
[0.2.16]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.15...u3d-dev-tools-ai-v0.2.16
[0.2.15]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.14...u3d-dev-tools-ai-v0.2.15
[0.2.14]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.13...u3d-dev-tools-ai-v0.2.14
[0.2.13]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.12...u3d-dev-tools-ai-v0.2.13
[0.2.12]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.11...u3d-dev-tools-ai-v0.2.12
[0.2.11]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.10...u3d-dev-tools-ai-v0.2.11
[0.2.10]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.9...u3d-dev-tools-ai-v0.2.10
[0.2.9]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.8...u3d-dev-tools-ai-v0.2.9
[0.2.8]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.7...u3d-dev-tools-ai-v0.2.8
[0.2.7]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.6...u3d-dev-tools-ai-v0.2.7
[0.2.6]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.5...u3d-dev-tools-ai-v0.2.6
[0.2.5]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.4...u3d-dev-tools-ai-v0.2.5
[0.2.4]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.3...u3d-dev-tools-ai-v0.2.4
[0.2.3]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.2...u3d-dev-tools-ai-v0.2.3
[0.2.2]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.1...u3d-dev-tools-ai-v0.2.2
[0.2.1]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/compare/u3d-dev-tools-ai-v0.2.0...u3d-dev-tools-ai-v0.2.1
[0.2.0]: https://github.com/sputnicyoji/U3D-Dev-Tools-AI/tree/u3d-dev-tools-ai-v0.2.0
