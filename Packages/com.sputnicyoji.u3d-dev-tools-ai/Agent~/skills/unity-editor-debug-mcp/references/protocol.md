# EditorDebugMCP 协议参考

## 请求结构（/invoke）

```json
{
  "type":      "UnityEditor.X" | "FullName, AssemblyName",
  "target":    null | { "instanceID": <int|string> }, // 6.4+ 的 EntityId 使用 UInt64 十进制字符串
  "member":    "MemberName",                        // 单步用
  "kind":      "get" | "set" | "call" | "index",   // 单步用
  "args":      [ ... ],                             // 调用实参
  "argTypes":  [ "System.Type", ... ],              // 重载决议；按参数个数无歧义时可省略
  "steps":     [ {member,kind,args,argTypes}, ... ], // 链式优先于单步
  "defer":     false                                // true 时响应先回，再于下一 EditorApplication.update 泵执行
}
```

`steps` 中每一步把上一步的返回值作为下一步的 currentTarget，自动按返回值类型继续访问。
`defer: true` 用于会触发 domain reload 或 play transition（`EnterPlaymode`、`ExitPlaymode`、强制重导入）的调用：先测一次主线程调度并返回 `{"ok": true, "elapsedMs": ..., "deferred": true, "result": {"queued": true}}`，待 HTTP 响应写回并关流后再入队执行，避免写回与 reload 互等。执行结果不回传，异常记入 Console（`Debug.LogError`）；客户端通过 `/ping` 或 `/console` 追认新状态。

## 响应信封（所有端点统一）

```json
{
  "ok":        true | false,
  "result":    <任意 JSON>,                         // ok=true 时
  "error":     {                                    // ok=false 时
    "type":    "System.XxxException",
    "message": "...",
    "stack":   "...",
    "inner":   { ... }                              // 嵌套异常
  },
  "elapsedMs": 12,
  "void":      true,                                // 仅 void 方法返回时
  "__truncated": true                               // 仅响应 body 超 4MB 被截断时（附 fullSize）
}
```

注：`__pending` 不是信封字段。返回值是 3s 内未完成的 Task 时，`result` 的值为 `{"__pending":true}`（见下方特殊占位符表）。

**HTTP 状态码恒为 200**。错误走 body 的 `error` 字段 —— 这样 Bash/Python 客户端不会因 4xx/5xx 状态码丢掉 body 内容。

## UnityEngine.Object 摘要

所有 `UnityEngine.Object` 派生（GameObject / Component / Texture / Material / ScriptableObject / EditorWindow / VisualTreeAsset / ...）自动降级为 ref：

```json
{
  "__ref":      true,
  "instanceID": -2978,
  "type":       "UnityEngine.GameObject",
  "name":       "Player",
  "path":       "Root/Player",                      // 仅 GameObject/Component
  "guid":       "abcdef01..."                       // 仅 asset，场景对象没有
}
```

拿到 `instanceID` 后用 `target:{instanceID}` 反查实例继续访问。Unity 6.3 及更早版本使用有符号整数；Unity 6.4+ 使用 `EntityId.ToULong` 产生的十进制字符串，服务端通过 `EntityId.FromULong` 还原。字段名保留为 `instanceID` 以兼容现有客户端。Unity fake null（destroyed object）会被检测并写 `null`。

## VisualElement 树摘要

VisualElement 派生类不走 ref 摘要，输出树状结构：

```json
{
  "name":        "GamePlayRoot",
  "type":        "VisualElement",
  "classList":   ["ux-td-gameplay"],
  "pickingMode": "Position",
  "visible":     true,
  "enabledSelf": true,
  "layout":      {"x":0,"y":0,"w":514,"h":926},     // 未 attach 到 panel 时 w/h="NaN"
  "text":        "...",                              // TextElement 派生才有
  "viewDataKey": "...",                              // 有值才出
  "bindingPath": "...",                              // IBindable 才有
  "childCount":  5,
  "children":    [ ... 递归同结构 ... ]
}
```

熔断：VisualElement 树独立计数，`maxDepth=16`、`maxNodes=500`；其余所有类型走全局熔断 `maxDepth=12`、`maxNodes=2000`。超限节点替换为 `{__truncated:true,reason:"maxDepth"|"maxNodes"}`。循环引用替换为 `{__cycle:"name"}`。

## 特殊占位符

| 占位 | 出现场景 |
|------|----------|
| `{"__skipped":"IntPtr"}` | IntPtr / SafeHandle 等 native 句柄 |
| `{"__delegate":true,"target":"TypeName.Method"}` | Action / Func / 事件 |
| `{"__enumerator":"TypeName"}` | IEnumerator / IAsyncEnumerable（不迭代避免副作用） |
| `{"__pending":true}` | Task 在 3s 超时内未完成 |
| `{"__error":"...","message":"..."}` | 单字段反射读取失败（其他字段不影响） |

## 类型名解析

`type` 字段的解析顺序：

1. `Type.GetType(typeName)`（含 AQN）
2. 遍历常用 Unity 程序集（UnityEngine.dll / UnityEditor.dll / UnityEngine.CoreModule.dll / UnityEditor.CoreModule.dll / 其它 UI / Animation / Profiling 模块）
3. 兜底全程序集扫描

internal 类型直接按 FullName 写即可（如 `UnityEditor.LogEntries`），无需手工指定 assembly —— 但写 `UnityEditor.LogEntries, UnityEditor` 也支持。

## 重载决议

`/invoke` 调用方法时：

- 提供 `argTypes` → 走严格签名匹配
- 不提供且方法名只有一个重载 → 直接用
- 不提供但方法名有多个重载 → 按 `args.Count` 与每个重载的参数个数过滤（考虑可选参数 `HasDefaultValue`）；过滤后唯一即用
- 仍歧义 → 抛 `AmbiguousMatchException`，错误消息列出所有候选签名

## 其它端点

### /describe —— 列出类型全部成员签名

请求 `{"type": "<Full.Type.Name>"}`。通过 `TypeResolver` 解析类型并返回其全部成员（含 `internal` / `private`、实例与静态）：

```json
{
  "FullName": "UnityEditorInternal.ProfilerDriver",
  "Assembly": "UnityEditor.CoreModule",
  "Methods": ["public static void ClearAllFrames()", "..."],
  "Properties": ["public Boolean enabled { get; set; }", "..."],
  "Fields": ["private static Int32 s_Count", "..."]
}
```

类型不存在时抛 `TypeAccessException`。

### /eval —— 轻量单行表达式求值

请求 `{"code": "<expression>"}`。只读/调用单行成员链（`Type.Member.Member(args)`），经 `EvalParser` 解析后逐段走 `/invoke` 同款 `ReflectionInvoker.ExecuteStep`（**不编译任意代码**；默认开启，可通过 `EditorDebugMCP.c_AllowEval = false` 关闭，关闭后返回 `NotSupportedException`）。

- 类型前缀按前导标识符段由长到短贪心解析。
- 实参仅支持字面量：字符串（`"..."`，支持 `\n` / `\t` / `\r` / `\"` / `\\`）、整数/浮点数、`true`、`false`、`null`、点分标识符（枚举字面量）。
- 不支持 `lambda`、`new`、`typeof`、运算符或嵌套调用作为参数；语法错误抛 `FormatException`，类型前缀无法解析抛 `TypeAccessException`。

### /recompile —— 触发脚本重编译

请求 `{}`。在主线程检查 `EditorApplication.isCompiling`：若已在编译中立即返回 `ok: false` 与 `error.type: "Conflict"`（`"a script compilation is already in progress"`）；否则执行 `AssetDatabase.Refresh()` 与 `CompilationPipeline.RequestScriptCompilation()` 并轮询完成（5s 内未开始编译视为无变更成功，编译最长等待 180s）。

返回 `result`: `{"success": true|false, "compilationTime": 1.2, "hasErrors": false}`。响应写回后若发生脚本变更会进入 Domain Reload，服务短暂下线，客户端需轮询 `/ping` 等待恢复。测试流程前请优先使用 `test-runner-mcp` 的 `/recompile`（带 `JobStore` Idle 门控）；`unity-editor-debug-mcp` 的 `/recompile` 用于独立刷新与调试检查。

### /console —— 读 Console 日志条目

请求 `{count?:int=50, filter?:'all'|'warning'|'error'='all', includeStack?:bool=false}`。
`filter` 是「该级别及以上」：`error`=仅错误，`warning`=警告+错误，`all`=全部。`result` 形如：

```json
{
  "count": 3, "total": 57,
  "entries": [
    {"message":"NullReferenceException: ...","type":"Error","file":"Assets/Foo.cs","line":42,"instanceID":0,"stackTrace":"..."}
  ]
}
```

`type` 由 LogEntry.mode 位掩码 best-effort 分类（Error/Warning/Log）。`stackTrace` 仅 `includeStack`
且当前 Unity 版本有可读 callstack 字段时出现，否则省略。内部 API 不可用时 `result` 为
`{"__unavailable":"<原因>"}`（不抛错，Console UI 不会被楔死）。只返回最近 `count` 条。

### /batch —— 一次主线程跳批量 invoke

请求 `{requests:[<invoke 请求>, ...]}`，最多 64 条（超出整批拒），全部在单次主线程跳内顺序执行。
信封顶层多一个 `results` 数组，逐条独立 `ok`（单条失败不中止整批）：

```json
{ "ok": true, "elapsedMs": 8, "results": [ {"ok":true,"result":1}, {"ok":false,"error":{...}} ] }
```

只放读类调用；4MB 信封上限对整批生效。

### /ping 的编辑器态字段

`result` 包含服务身份与端口元数据（从缓存读，HTTP 线程零主线程跳）：
`service`（`"EditorDebugMCP"`）、`serviceId`（`"unity-editor-debug-mcp"`）、`instanceId`、`processId`、`projectId`、`projectRoot`、`version`（`"0.1.5"`）、`port`、`portSource`、`unityVersion`、`projectName`，以及缓存的编辑器态字段：
`isPlaying` / `isPaused` / `isCompiling` / `isUpdating` / `timeSinceStartup`。据此判断读到的是运行时态还是编辑态、或在 `isCompiling` 时退避轮询。

### /ui/* —— 语义 UI 观测与交互端点

Live uGUI 与世界指针观测/交互由同一 `EditorDebugMCP` 服务提供，仅覆盖 display 0（详细参数与响应契约见 [unity-ui-observe/references/protocol.md](../../unity-ui-observe/references/protocol.md)）：

- `GET|POST /ui/snapshot`：采样画布层级、交互控件状态（`hitTop`、`coveredBy`、裁剪与溢出）及引导遮罩 `guide`（PlayMode 下跑在 `UiFrameDispatcher` 游戏帧内）。
- `GET|POST /ui/hit`：按屏幕像素（左上角原点，`?x=&y=` 或 JSON body）返回顶层命中 `top`、`clickHandler` 与 `hits` 列表。
- `POST /ui/act`：PlayMode 下执行 uGUI 点击/拖拽（`id`、`iid`、`action`、`at`、`to`、`toId`、`toIid`、`steps`），或在传入 `target` / 无 `id` 的 `at` 时驱动 `IScriptedPointer` / `IScriptedPointerCells` 世界指针手势（`click`、`drag`、`scroll`、`pinch`）。
- `POST /ui/wait`：按 PlayMode 推进帧等待节点状态（`until`: `clickable` | `visible` | `gone`）、文本（`textContains` / `textEquals`）或 `guide`（`active` | `inactive`），`timeoutMs` 范围 `1..15000`（默认 `5000`）。
- `GET|POST /ui/viewport`：查询或切换 GameView 固定像素分辨率（`w` / `h` 或 `reset: true`），PlayMode 下等待 2 帧使布局稳定。

## HTTP 安全校验与 JSON 解析规则

- **仅监听 loopback**：`HttpListener` 前缀固定 `http://127.0.0.1:<port>/`，`Host` 非 `127.0.0.1` 时由监听器直接回 `400 Invalid host`（防 DNS rebinding）。
- **拒绝跨站 Origin**：任何携带非空 `Origin` 请求头的请求直接拒绝（`UnauthorizedAccessException: cross-origin request rejected`），防止浏览器跨站 CSRF。
- **写路由只收 POST**：`/invoke`、`/batch`、`/eval`、`/recompile`、`/ui/act`、`/ui/wait` 用其它方法请求时直接拒绝（`UnauthorizedAccessException`），防止不带 `Origin` 的跨站 `<img>` / 导航 GET 触发调用；前四个不校验 `Content-Type`，`curl -d` 的表单编码仍可用。
- **UI 写路由严格校验**：`/ui/act` 与 `/ui/wait` 只允许 `POST` 且 `Content-Type` 必须以 `application/json` 开头；`/ui/viewport` 只允许 `GET` 或带 `Content-Type: application/json` 的 `POST`；查询参数仅在 `/ui/snapshot` 与 `/ui/hit` 上合并到请求体（body 同名字段优先）。
- **请求体解析**：使用 `DateParseHandling.None`（ISO 日期字符串保留原文不转 `DateTime`），空 body 视为 `{}`；非 JSON 对象或 JSON 对象后存在非注释尾随内容将报错。
- **响应体上限**：单次响应最大 `4 MB`（`4 * 1024 * 1024` 字节），超限时 `result` 替换为 `{"__truncated":true,"reason":"bodySize"}` 并在顶层附 `__truncated: true` 与 `fullSize`。

## 端口与服务发现

- 优先按 `--project <unity-project-root>`（或从 cwd 向上/单层子目录自动探测）读取 `<project>/.u3d-ai-linker/ports.json` 与全局 `instances.json`（`serviceId: "unity-editor-debug-mcp"`），并通过 `/ping` 校验 `projectRoot` / `processId` 身份；多实例匹配报错 `AMBIGUOUS_ENDPOINT`（传 `--pid` 或 `--port`），多子工程报错 `AMBIGUOUS_PROJECT_ROOT`（传 `--project`）。
- 未限定工程/PID 作用域时，fallback 到 legacy 端口 `21891` → `21892` → `21893`。
- `/ping` 的 `result.port` 与 `result.portSource` 反映当前实际端口及来源。
- `client.py --port` 显式覆盖端口发现（默认走项目感知解析，legacy 默认 `21891`）。
