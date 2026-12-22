# Unity Lua Device Debug protocol

This transport exposes registered diagnostic commands.
It requires the target project to provide `ILuaDeviceDebugHost`.
It does not expose arbitrary Lua eval.

## Commands

- `ping`: verifies the Lua debug service and host state.
- `commands`: returns registered command descriptors.
- `execute`: runs one registered command by id with descriptor-defined arguments.
- `adb-forward`: creates an Android device port forward for a Development Build.
- `adb-remove`: removes the adb forward created by this CLI.

## Descriptor contract

Each command descriptor defines id, label, argument schema, and `mutating`.
Execute only command ids returned by `commands`.
Mutating commands require descriptor `mutating=true` and CLI `--allow-mutation`.
Without both gates, do not execute the mutation.

## HTTP rules

`client.py` already follows these; they matter for hand-written requests.

- `/ping` accepts GET or POST. `/commands` and `/execute` are POST only; GET gets 400 `INVALID_REQUEST`.
- Every POST needs `Content-Type: application/json`, otherwise 403 `INVALID_CONTENT_TYPE`.
- Any `Origin` header gets 403 `CROSS_ORIGIN_REJECTED`.
- The `Host` name must be `127.0.0.1`, `localhost` or `[::1]` (any port, so adb forwards work), otherwise 403 `HOST_REJECTED`.

## Endpoint resolution

Editor diagnostics should use `python client.py --project <unity-project-root> ping`.
Android diagnostics should create the adb forward, then use `--port <local-forward-port>` for every HTTP command.
Automatic discovery verifies the Editor project/PID; Android Players do not carry that Editor identity.
Use `--port` only for a forced endpoint.
