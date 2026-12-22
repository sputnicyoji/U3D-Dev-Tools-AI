Use `unity-ui-observe` to judge live uGUI state before taking a screenshot (display 0; screenshots are for visual checks only).
Resolve with `python client.py --project <unity-project-root> guide`, then `snapshot` (read `hitTop`/`coveredBy`, `guide.active`/`targetId`) or `hit --x --y` (top-left pixels).
Switch fixed GameView resolution with `viewport --size W H` and restore via `viewport --reset`.
In Play mode, click or drag controls with `act --id <id>` / `act --id <id> --to-id <dest-id>` (pass `--iid`/`--to-iid` on ambiguity); it refuses with `reason` when unreachable.
Synchronize on advancing PlayMode frames using `wait --id <id> --until clickable|visible|gone` (or `--text-contains`/`--text-equals`/`--guide active|inactive`).
For world objects, map cells, or camera pan/zoom, use `world --path <scene-path>` / `--cell <x> <y>` / `--action drag|scroll|pinch` (`IScriptedPointer`).
Capture numbered act/shot evidence pairs via `python evidence.py act|shot --snapshot`.
