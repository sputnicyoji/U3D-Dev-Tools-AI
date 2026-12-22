# Troubleshooting

## Every control has hitTop=false and coveredBy=null

Nothing was hit. Check `meta.screen`: the Game view size drives the hit test.
A hidden or zero-size Game view gives wrong results; open the Game view.
Controls under a `GraphicRaycaster`-less canvas are never hit, which matches real input.

## guide.active=false while a guide is visible

The mask is not a custom `ICanvasRaycastFilter` graphic covering 80% of the screen,
or it is not a raycast target. The detector does not know game-specific guide classes by name.

## Ids changed between calls

Same-name siblings get `[i]` by position, so reordering a list changes ids.
Prefer authored panel paths; for list cells match on `text` as well.

## World-space clicks

`act` targets uGUI controls via `GraphicRaycaster` and cannot click 3D/2D world objects or map cells directly.
Use `world --path <scene-path> [--iid <iid>]` for world objects, `world --cell <x> <y>` for map cells, and `world --at <x> <y> --action drag|scroll|pinch` for camera gestures; these drive the game's registered `IScriptedPointer` / `IScriptedPointerCells` in Play mode (refused with `no_scripted_pointer` or `no_cell_target` if unregistered).
`guide` reports `holeRect` with `targetId=null` under a world hole unless a world-space canvas button sits there (in which case `targetId` names that button; check its layer's `renderMode`).
If a `GraphicRaycaster` element or a non-uGUI/game input blocker (`IScriptedPointerInputBlocker`) intercepts the tap, `world` refuses with `covered` or `blocked` and surfaces the blocker in `coveredBy`.

## act refused

Read `reason` first; `covered` comes with `coveredBy`, the control on top.
A guide mask makes everything outside its hole `covered`: act on `guide.targetId` instead.
`not_found` after the UI changed means the id moved; take a fresh `snapshot`.
A control whose handler needs a held press or several frames reacts differently to `act` than to a finger.

## PlayMode observation waits or refuses

HTTP snapshot, hit and act (canvas act, and the start of a world act) run in an advancing player frame so Screen and native raycasts share the GameView viewport. Resume a paused Editor before observing or acting; a paused Editor makes these requests fail with `ok: false`. If no player frame arrives within ten seconds, the request fails instead of returning Editor-window coordinates. In Edit mode snapshot and hit run on the Editor thread and use the Game view's size, and act is refused with `not_playing`.
