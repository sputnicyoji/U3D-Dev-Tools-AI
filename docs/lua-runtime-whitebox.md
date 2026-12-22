# Lua 运行时白盒化设计方案 (Lua Runtime Whitebox)

Date: 2026-10-14  
Package: `com.sputnicyoji.u3d-dev-tools-ai`  
Status: Draft。2026-10-14 评审后修订：能力收敛为宿主保留命令，不新增 C# 接口与 HTTP 端点。

下文路径相对包根 `Packages/com.sputnicyoji.u3d-dev-tools-ai/`。"原 spec" 指 commit `06814e8` 的
`docs/superpowers/specs/2026-06-13-lua-device-debug-design.md`（已在 `ee3403c` 移出工作区，用 `git show 06814e8:<path>` 查看）。

## 1. 背景

C# 做引擎底层、Lua 承载重度业务的 U3D 项目里，Agent 改完 Lua 后的调试闭环有三处断点：

1. **缺少免重启的显式热载入口**。改 `.lua` 后只能重进 Play 或重新导航到场景，单次 30~60 秒。
2. **错误定位与源文件割裂**。Lua 异常被 C# pcall 包装淹没，缺少结构化的文件与行号。
3. **业务状态是黑盒**。金币、建筑等级、坐标、任务进度都在 Lua 内存里，Agent 改完无法断言因果。

| 车道 | 职责 |
|---|---|
| Pipeline CLI | 静态检查、编译门禁、批处理测试 |
| Agent MCP | 交互式指令、代码分析与改写 |
| U3D Dev Tools AI | 驻留 Editor/Player 的白盒桥：显式热载、业务状态只读探针 |

## 2. 设计决策

### 2.1 复用命令通道，不加接口，不加端点

`reload` 与 `inspect` 定义为**宿主注册的保留命令** `lua.reload` / `lua.inspect`，经现有 `/commands` 发现、`/execute` 执行。
`ILuaDeviceDebugHost` 不变，不新增 `ILuaHotReloadHost` / `ILuaInspectHost` / `LuaReloadResult`，不新增 `/reload` / `/inspect`。

依据：

- `/execute` 已提供完整通道（`Runtime/LuaDeviceDebug/LuaDeviceDebugServer.cs:244-270`）：descriptor 查找、未注册返回 `COMMAND_NOT_FOUND`（:260）、
  写命令未授权返回 `MUTATION_DENIED`（:262）、主线程派发、JsonGuard、统一信封。
- 独立 `/reload` 会成为第一个绕过 `mutating` + `allowMutation` 双重授权的写操作。
- 强类型 DTO 进公共 API 违反原 spec:195 "接口以 JSON 字符串作为边界"。
- 能力发现就是 `/commands`。宿主没注册某命令，`COMMAND_NOT_FOUND` 即"无此能力"，不需要 capability 位。
- 跨项目统一 schema 靠 `references/protocol.md` 钉死保留命令名与参数；`CommandDescriptor.ArgsSchemaJson` / `ResultSchemaJson`
  （`Runtime/LuaDeviceDebug/CommandDescriptor.cs:8-9`）承载机器可读的 schema。

代价：所有命令共用全局超时 5s（`LuaDeviceDebugServer.cs:77`）。单模块热载远低于此。实测不够时，再给 descriptor 加 `timeoutMs` 字段，不开新端点。

### 2.2 错误日志不进本传输

不做 `/errors` 端点，也不做 `lua.errors` 命令。

- 命令走 `RequireReadyHost`（`LuaDeviceDebugServer.cs:272-278`），宿主未就绪返回 409。Lua 启动失败时宿主恰好未就绪，命令形态在最需要它时不可用。
- 现成工具已覆盖两个目标：
  - Editor：`unity-editor-debug-mcp` 的 `console --filter error --include-stack`。
  - Android：`adb logcat -d -s Unity`。
- 原 spec:48 "不支持实时日志"、:398 "HTTP 响应不返回完整 Lua/C# 堆栈" 继续有效。

只有 logcat 实测不够用时，才加一个与 Lua 无关的传输层 `/logs`，约束见第 8 节。

### 2.3 热载是显式调用，不做文件监听

Agent 知道自己何时写完文件。显式 `reload` 同步返回语法错误与行号。
文件监听会在半截写入或多文件编辑中途触发，并绕过写授权。文件监听列为非目标。

## 3. Supersedes

本方案修改原 spec 的以下决定：

| 原 spec | 原决定 | 新决定 | 理由 |
|---|---|---|---|
| :45、:290 | 不支持通用 Lua table 遍历 | `lua.inspect` 允许在宿主白名单根下按点路径读取 | 状态可见是本方案的核心价值；风险由根白名单 + rawget 读取器 + 预算控制 |
| :446、:452 | 每个模块显式 `DebugSnapshot()`；`data.get` 不接受任意 key 路径 | 白名单根以下允许任意 key 路径 | 同上；逐模块写 snapshot 的成本让探针形同虚设 |
| :412 | 首版项目命令全部为只读 | `lua.reload` 是第一个保留写命令，仅 Editor 注册 | 双重授权不变；设备上不注册 |

以下决定**保持不变**：

- :44 不支持任意 Lua eval。点路径读取器不是 eval，不执行表达式、不调用函数。
- :291 不返回 Unity 对象或 userdata。读取器输出占位符。
- :413 禁止返回 token、设备标识、本地存档等敏感信息。
- :48 不支持实时日志；:600 带游标的日志拉取仍为后续候选。

## 4. 保留命令契约

### 4.1 返回约定

- 信封沿用现有格式 `{ok, requestId, elapsedMs, result}`，错误码沿用 UPPER_SNAKE。
- 宿主无法抛出带状态码的异常（`LuaDeviceDebugException` 是 internal，宿主异常一律变成 500 `INTERNAL_ERROR`，`LuaDeviceDebugServer.cs:181`）。
  因此宿主层的语义失败放进 `result`：信封 `ok:true`，`result.ok:false`，`result.error = {code, message, ...}`。
- 每个保留命令的 `result` 都带 `ok` 字段。

| 层 | 例子 | client 退出码 |
|---|---|---|
| 成功 | 信封 `ok:true` 且 `result.ok:true` | 0 |
| 传输 / 信封错误 | `CONNECTION_FAILED`、`HOST_NOT_READY`、`COMMAND_NOT_FOUND`、`MUTATION_DENIED`、`EXECUTION_TIMEOUT` | 1 |
| 宿主语义拒绝 | `result.ok:false`，如 `LUA_SYNTAX_ERROR`、`INVALID_PATH` | 2 |

退出码 2 的语义与 `Agent~/skills/unity-ui-observe/client.py:165-170` 一致：请求成立，但目标拒绝。

### 4.2 `lua.inspect`（mutating=false，Editor 与 Android 都注册）

参数：

| 字段 | 默认 | 上限 | 说明 |
|---|---|---|---|
| `path` | 必填 | - | 语法 `^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*\|\[\d+\])*$`（`\|` 为表格转义，正则里是 `|`） |
| `maxDepth` | 3 | 5 | 超过上限按上限处理 |
| `maxNodes` | 500 | 2000 | 节点预算，远低于 JsonGuard 的 4096 成员上限 |

成功结果：

```json
{ "ok": true, "path": "PlayerModel.gold", "value": 1500, "truncated": false, "nodes": 1 }
```

宿主错误码：`INVALID_PATH`（语法不符）、`ROOT_NOT_ALLOWED`（根不在白名单）、`PATH_NOT_FOUND`。

宿主读取器要求（只读由读取器保证，词法检查保证不了：合法点路径同样会触发 `__index`）：

1. **根白名单**由宿主显式注册。`_G`、`CS`、`xlua`、`package`、`debug`、`io`、`os`、`require`、`load*` 永不入白名单。
2. **逐段 `rawget`**。字段缺失且 metatable 的 `__index` 是 table 时沿链 `rawget`；`__index` 是函数时停止，输出 `"[Opaque]"`。
3. **遍历用 `next`**，不用 `pairs`，不触发 `__pairs`。不调用 `tostring`，不触发 `__tostring`。
4. **占位符**：function 输出 `"[function]"`，userdata 输出 `"[userdata]"`，环引用输出 `"[Circular]"`，超深度输出 `"[Truncated]"`。
5. **预算先于 JsonGuard 截断**。JsonGuard 超限会整体拒绝（`Runtime/LuaDeviceDebug/JsonGuard.cs:56-57`），Agent 一个字节也拿不到；
   宿主必须自己在 `maxNodes` 处截断并置 `truncated:true`。
6. **敏感字段脱敏**。宿主维护字段黑名单（token、设备标识、存档路径），命中输出 `"[Redacted]"`。

### 4.3 `lua.reload`（mutating=true，仅 Editor 注册）

Android 上被改的 `.lua` 在 PC 侧。请求体携带源码等于远程下发任意 Lua，违反"不支持任意 eval"。宿主在 Player 上不注册此命令。

参数：`{ "module": "logic.city.city_view" }`。路径到模块名的规范化在 client 完成（第 5 节），宿主只收模块名。

成功结果：

```json
{ "ok": true, "module": "logic.city.city_view", "strategy": "table-merge", "swapped": ["CityView.Refresh", "CityView.OnClick"], "generation": 7 }
```

失败结果：

```json
{ "ok": false, "module": "logic.city.city_view", "error": { "code": "LUA_SYNTAX_ERROR", "message": "'end' expected near '<eof>'", "line": 42 } }
```

宿主错误码：`MODULE_NOT_FOUND`、`LUA_SYNTAX_ERROR`、`LUA_LOAD_ERROR`（顶层执行出错）。

宿主实现要求：

1. **先编译再替换**。`load` / `loadstring` 编译失败直接返回 `LUA_SYNTAX_ERROR`，旧模块不动。
2. **顶层执行出错回滚**。新 chunk 运行失败返回 `LUA_LOAD_ERROR`，`package.loaded` 恢复旧值。
3. **如实报告替换范围**。`package.loaded` 置空再 `require` 只换掉模块表，已捕获的 upvalue、已注册的回调与定时器、实例 metatable 仍指向旧代码。
   `strategy` 说明替换方式（如 `require-only`、`table-merge`），`swapped` 列出实际被替换的函数。不得用一个布尔值暗示"已全部生效"。
4. **幂等**。同一模块重复 reload 结果一致。
5. **`generation` 单调递增**。每次成功替换加一。宿主把它挂在一个白名单根下（如 `DebugReload.generation`），供 inspect 复核。

超时语义：`MainThreadDispatcher.cs:68-70` 只能取消还在排队的任务；已开始执行的 reload 会跑完，客户端却收到 408 `EXECUTION_TIMEOUT`。
因此 408 表示**结果未知**，Agent 先 inspect `DebugReload.generation` 再决定是否重试。

## 5. 客户端 CLI

`Agent~/skills/unity-lua-device-debug/client.py` 新增两个子命令，都是 `/execute` 的薄封装：

```powershell
# 状态探针
python client.py inspect PlayerModel.gold --depth 2

# 模块热载：必须显式授权，client 不代为添加
python client.py reload logic/city/city_view.lua --allow-mutation
```

- `reload` 的路径规范化在 client 完成，写成纯函数：
  - `\` 转 `/`，去掉 `.lua` / `.lua.txt` 后缀，`/` 转 `.`。
  - 已是模块名（不含 `/` 且无后缀）原样传递。
  - 拒绝绝对路径、盘符、`..`，返回 `INVALID_ARGUMENT`，退出码 1。
  - 放在 client 而不是 C#：传输层不知道 Lua 的加载根目录。
- 退出码按 4.1 节；`exit_code`（`client.py:138`）扩展为识别 `result.ok:false`。
- 输出沿用 `{httpStatus, body}`。

### Agent 调试循环

1. 改写 `.lua`。
2. `client.py reload <file> --allow-mutation`。退出码 2 且 `LUA_SYNTAX_ERROR`：按行号修复，旧模块仍在运行。
3. `client.py inspect <path>` 断言业务数据。
4. 行为不符时查错误日志：Editor 用 `unity-editor-debug-mcp console --filter error --include-stack`，Android 用 `adb logcat -d -s Unity`。
5. reload 只替换 `swapped` 里列出的函数。不在其中的旧引用需要重进场景才会更新。

## 6. 前置修复（先于任何写命令上线）

两处是现有缺陷，与新功能无关，但 reload 上线会放大其影响：

1. **缺少 Origin 校验**。`ReadRequest`（`LuaDeviceDebugServer.cs:342-379`）只解析 Content-Length。
   网页可以向 `127.0.0.1:21894/execute` 发 POST 并带 `allowMutation:true`。
   对齐 editor-debug（`Editor/EditorDebug/EditorDebugMCP.cs:141`）：带 `Origin` 头一律拒绝，POST 要求 `application/json`。
2. **ISO 时间字符串被拒**。`JObject.Parse`（:191）与 `JToken.Parse`（:284）默认把 ISO-8601 字符串解析为 `JTokenType.Date`，
   `JsonGuard.cs:49-50` 对该类型抛 400 `INVALID_JSON_TYPE`。业务数据里的时间字段会让 inspect 整体失败。改用 `DateParseHandling.None`。

## 7. 测试与验收

仓库里没有 Lua VM（`TestProjects/lua-device-debug` 只依赖 test-framework 与本包）。深度截断、环引用、语法错误这些 Lua 语义用 Mock 只能测到 Mock 自己。验收按归属分层：

**本仓库**

- EditMode（扩展现有 `Tests/Editor/LuaDeviceDebug/FakeHost.cs`，不新建 Mock）：
  - 带 `Origin` 头的请求被拒；非 JSON Content-Type 的 POST 被拒。
  - 含 ISO 时间字符串的请求体与宿主返回值能通过。
  - `lua.reload` 未带 `allowMutation` 返回 `MUTATION_DENIED`。
  - 宿主返回 `result.ok:false` 时信封仍为 `ok:true`。
- Python：路径规范化与退出码映射的纯函数测试。
- 命令：
  ```powershell
  python -m py_compile Packages/com.sputnicyoji.u3d-dev-tools-ai/Agent~/skills/unity-lua-device-debug/client.py
  python tools/run-editmode.py --project lua-device-debug --unity <path-to-Unity>
  ```

**宿主工程**（自查清单，由宿主工程验收，不算本包已测能力）

- inspect：根白名单生效；`__index` 函数不被调用；`[Circular]`、`[Truncated]`、`[Redacted]` 正确；`maxNodes` 截断先于 JsonGuard。
- reload：语法错误不替换；顶层错误回滚；`swapped` 与实际一致；`generation` 递增；Player 上未注册。

## 8. 交付物与上线顺序

1. **前置修复**：第 6 节两处 + 对应 EditMode 测试。
2. **inspect**：`protocol.md` 写入 `lua.inspect` 契约；`client.py inspect`。C# 零改动，只读，同时是核实 reload 的手段。
3. **reload**：`protocol.md` 写入 `lua.reload` 契约；`client.py reload` + 路径规范化。
4. **errors**：只改 `SKILL.md`，写明 Editor 与 Android 的日志查看方式。

随交付同步修改：

- `SKILL.md:10`、`references/protocol.md:5`：保留"不支持任意 Lua eval"，补充"支持宿主白名单内的只读路径读取"与"`lua.reload` 是仅 Editor 的写命令"。
- `references/protocol.md:17`：descriptor 字段写的是 `id, label`，代码读的是 `name` / `description`（`LuaDeviceDebugServer.cs:297`），按代码修正。
- `references/run-e2e.py`：仅覆盖传输层与 CLI（FakeHost）；真实 Lua 语义由宿主清单覆盖。

若 logcat 实测不够用，再加传输层 `/logs`：

- POST + JSON body，走现有信封；不带查询串（`LuaDeviceDebugServer.cs:378` 把整段请求目标当 path 精确匹配，查询串会 404）。
- 有界环形缓冲，`Application.logMessageReceivedThreaded` 在 `AfterAssembliesLoaded` 阶段订阅，不依赖宿主就绪，不进主线程。
- 游标用单调 `seq` + `bufferId`，不用帧号（日志回调在任意线程，读不到 `Time.frameCount`，帧号也会随 Play 重置）。
- 返回原始 message 与 stackTrace；文件与行号由 client 解析。chunkname 以 `@` 开头时格式是 `path:line`，不是 `[string "..."]:line`，解析规则要可配置。
- 仅 Editor 与 Development Build；带脱敏钩子。
