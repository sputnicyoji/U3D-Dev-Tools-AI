# 目标工程对照：v0.2.28 现状与工具缺口决议

Date: 2026-12-11
Package: `com.sputnicyoji.u3d-dev-tools-ai` `v0.2.28`
Status: Decided。取代 2026-12-02 基于 `v0.2.23` 的旧版调研（见本文件 git 历史）。

路径约定：本包路径相对 `<repo-root>/Packages/com.sputnicyoji.u3d-dev-tools-ai/`。目标工程仓库根记为 `<target-repo>/`，其 Unity 工程在 `<target-repo>/client/`，记为 `<project-root>/`。目标工程的项目代号与自定义符号前缀记为 `<Game>` / `<GAME>`。

---

## 结论

本包当前不为目标工程新增工具。

- Editor PlayMode 层：未发现缺口证据。
- 安卓真机层、微信小游戏层：缺口存在，但已记录的需求撑不起成本。
- 微信模拟器点击失败：根因在微信开发者工具一侧，关闭隔离上下文的配置实验无效。模拟器点击继续人手。

---

## 1. 影响决策的目标工程事实

| 事实 | 出处 |
|---|---|
| 纯 C#，零 Lua；100% 程序化 uGUI，Legacy Input + `StandaloneInputModule` | `<target-repo>/AGENTS.md` |
| 首发微信小游戏（Unity WebGL + 微信转换 SDK）；Android APK 只做内部试玩 | 同上 |
| 已装 `com.upipe.server` v0.3.5、`com.coplaydev.unity-mcp` v10.3.0、本包 v0.2.28 | `<project-root>/Packages/manifest.json` |
| 本包的 `unity-lua-device-debug` 已禁用；`AgentRootRelativePath: ".."` | `<project-root>/ProjectSettings/U3DAILinkerSettings.asset:12-14` |
| 试玩包：只加自定义 define（布局观测、GM），`BuildOptions.None` | `<project-root>/Assets/Editor/ProjectCommands.cs:124,197` |
| 发布包：Player Settings 带 `DEVELOPMENT_BUILD` 等符号即拒绝构建 | 同文件 `:130` |
| 微信导出：非 GM 导出遇到 Development 选项即拒绝；WebGL define 整串写死 | `<project-root>/Assets/Editor/WeChatExport.cs:35-42,85` |

结论：目标工程的试玩包和微信包都不是 Development Build。

---

## 2. 2026-12-02 版调研逐项现状

| 原项 | 现状 | 证据 |
|---|---|---|
| `/ui/act` 走 Play-mode game frame | 已做 | `Editor/EditorDebug/EditorDebugMCP.cs:218` |
| `/ui/act` `--to-id` / `--to-iid` 与 `dropHandler` | 已做 | `Editor/EditorDebug/Ui/UiActor.cs:37-38` |
| 引导探针识别独立 `ICanvasRaycastFilter` | 已做 | `Editor/EditorDebug/Ui/UiGuideProbe.cs:20` |
| 引导多洞 `holes[]` / `targetIds[]` | 未做 | 仍是单个 `holeRect`：`UiGuideProbe.cs:132` |
| `evidence.py` 支持 uGUI `act` 与 `--snapshot` | 已做 | `Agent~/skills/unity-ui-observe/evidence.py` |
| `port_resolver.py` 跨 OS 路径、子目录工程、结构化歧义错误 | 已做 | `port_resolver.py:69,254,276` |
| POSIX 链接、`AgentRootRelativePath` | 已做 | `Editor/U3DAILinker/Operations/PosixSymlinkManager.cs:36`、`Editor/U3DAILinker/Settings/U3DAILinkerSettings.cs:23` |
| snapshot 补 `safeArea` / 裁剪 / 文本溢出 | 已做 | `Editor/EditorDebug/Ui/UiObserver.cs:116,438,442` |
| `/ui/viewport` | 已做 | `Editor/EditorDebug/Ui/UiViewport.cs:13` |
| `/ui/wait` | 部分 | 有 7 种谓词（`Editor/EditorDebug/Ui/UiWaiter.cs:24-33`），无「连续 N 帧稳定」 |
| `Server.asmdef` 排除 WebGL | 已做 | `Runtime/LuaDeviceDebugServer/Yoji.LuaDeviceDebug.Server.asmdef` |
| uGUI 核心下沉 Runtime、设备端 `/ui/*` | 未做 | 设备端只有 `/ping`、`/commands`、`/execute`：`Runtime/LuaDeviceDebugServer/LuaDeviceDebugServer.cs:211-215` |
| WebGL `.jslib` 桥 | 未做 | 全仓无 `.jslib` |

---

## 3. 缺口与决议

| 候选 | 证据 | 决议 | 重开条件 |
|---|---|---|---|
| 安卓真机端只读 uGUI 观测（核心下沉 Runtime，设备端加 `/ui/snapshot`、`/ui/hit`） | 目标工程手工维护布局观测器，控件清单硬编码，每秒写盘（`<project-root>/Assets/Scripts/Presentation/Diagnostics/ReadOnlyLayoutObserver.cs:62,89`）。12-02 之后 6 次提交里 3 次是为新面板补控件。通用 snapshot 只能替代清单维护这一半；动画中、存档回执校验等游戏语义仍需观测器（`<target-repo>/tools/android-board-run/trace_driver.py:131,150`） | 不做 | 出现第二个消费工程；或目标工程把观测器维护记为摩擦 |
| 微信端游戏内 `act` / 命令通道 | `UiActor` 合成 `ExecuteEvents`，位于输入模块之上，跳过微信触摸层，保真度不高于目标工程自带的 GM 自动巡检。目标工程已定「v1 不做命令通道」 | 不做 | 无 |
| 微信端只读观测 | 唯一记录是安全区修了 3 次（2026-12-04、12-04、12-05），都在首次平台适配期间；微信线接入时间短，不足以判断是否复发。`simulator_screenshot` 与日志可替代 | 不做 | 安全区类问题在微信层复发 |
| 微信模拟器点击（`automation_game_action` 报 `canvas not found`） | 见第 5 节：开发者工具侧限制，配置开关无效 | 接受人手，本包不新增工具 | 开发者工具更新后 `automation_game_action` 能找到画布 |
| 引导多洞、`settledFrames` 谓词、viewport 矩阵一键巡检、截图像素对比、logcat 采集、性能读回 | 目标工程无 `/ui/wait`、`evidence.py` 的使用记录；后四项已有稳定自建工具或一行 adb 可解 | 不做 | 出现使用记录 |

本包对目标工程的冗余面不处置：`unity-editor-debug-mcp` 无使用记录（Upipe `script eval` 已覆盖）；`test-runner-mcp` 与 Upipe、命令行闸门重叠但在用；Lua skill 已禁用。

---

## 4. 若重开真机或微信方向，必须先解决的约束

1. **门控**。设备端程序集约束是 `UNITY_EDITOR || DEVELOPMENT_BUILD`，bootstrap 另有 `#if DEVELOPMENT_BUILD && !UNITY_EDITOR` 且只认 Android（`Runtime/LuaDeviceDebugServer/LuaDeviceDebugPlayerBootstrap.cs:7,13`）。在目标工程两类包里都为假，需要一个包自有的 define。
2. **目标工程配套**。发布包 define 禁用清单要加新符号；微信导出要能追加 WebGL define；目标工程的剔除闸门只认 `Gm` 前缀与 `<Game>.Gm.dll`，覆盖不到本包程序集。
3. **可搬性**。`UiContext`、`UiRaycast`、`UiGuideProbe`、`UiObserver`、`UiActor` 共 1652 行，`UnityEditor` 依赖 2 处（`UiObserver.cs:114`、`UiActor.cs:55`），均可换成 `Application.isPlaying`。`UiWaiter`、`UiFrameDispatcher` 需拆出运行时调度；`UiViewport`、`UiBackgroundScope`、`UiWorldActor` 留在 Editor。
4. **WebGL**。WASM 下没有 socket（[Unity 2022.3 WebGL Networking](https://docs.unity3d.com/2022.3/Documentation/Manual/webgl-networking.html)）。开发者工具 `automation_evaluate` 所在上下文看不到游戏挂的 `GameGlobal.canvas`、`GameGlobal.manager`、`GameGlobal.unityNamespace`（目标工程 `dev-env.md:169` 实测；挂载点在微信 SDK 模板 `wechat-default/game.js:186`、`unity-namespace.js:123`）。所以「jslib 暴露全局函数，外部 evaluate 调用」这条路不成立。
5. **依赖边界**。本包不得依赖微信 SDK。微信侧最多提供字符串进出的 Runtime 核心，传输由工程接。

---

## 5. 微信模拟器点击：机制与实验

**机制（读开发者工具 `resources/app.asar` 里的驱动代码）**

- 游戏驱动处理 tap、swipe、touch 等命令前，先在自身窗口的 `document` 里按 id `myCanvas` 找 DOM 节点，找不到就返回 `canvas not found`。它不看 `GameGlobal.canvas`。
- `Driver.game.evaluate` 在同一窗口对象上执行代码。
- 源码里设置游戏 `appType` 的同一处写死了 `isIsolateContext` 为真。
- 目标工程导出开着隔离上下文：`project.config.json` 与 `project.private.config.json` 都是 `"useIsolateContext": true`；`game.json` 把 Unity 插件声明为 `isolatedContext`，`game.js` 用 `requirePlugin` 加载。

**推断**：驱动所在窗口不是游戏窗口。「找不到画布」与「evaluate 看不到游戏全局对象」是同一原因的两个表现。「执行时机早于赋值」不成立，因为同步写入的 `GameGlobal.canvas` 也看不到。

**实验（2026-12-11，Windows，开发者工具 2.02.2611301，Unity 插件 1.3.14）**：在本地冒烟导出副本上，先在隔离开启时测一次，再把两处 `useIsolateContext` 改为 `false`，关窗重开工程、刷新模拟器，待游戏启动日志出现后重测。结束后两处配置从备份还原，逐字节比对一致。

| 探针 | 隔离开启 | 两处改为 `false` |
|---|---|---|
| `automation_game_action tap` | `canvas not found` | `canvas not found` |
| `automation_evaluate`：`GameGlobal` 存在 | 是 | 是 |
| `GameGlobal.canvas` / `.manager` / `.unityNamespace` | 均不可见 | 均不可见 |
| evaluate 里的裸标识符 `document`（未探 `this.document`） | 不可见 | 不可见 |

重开后两处文件仍为 `false`，未被开发者工具改回；游戏启动日志的时间晚于改动时间。

**判定**：改这两处配置修不好。实验没有正对照，不能证明开关曾经生效；结合源码里对游戏写死隔离，判为开发者工具侧的限制。模拟器点击继续人手，本包不为此新增工具。

---

## 6. 给目标工程的建议（不在本包实现）

GM 自动巡检在微信端只能靠人点面板：启动参数只读安卓 Intent（`<project-root>/Assets/Scripts/Presentation/GameEntryPoint.cs:108`）。可改为启动时读一个由外部写入的 wx 存储键。前提是 `automation_evaluate` 能写入并被游戏读到，目前未验证。巡检结果已以 `[GmAutoTest]` 前缀打到日志（`<project-root>/Assets/Scripts/Gm/GmAutoRunner.cs:293`），`get_simulator_console` 可读。

---

## 未解决

- `minium`、真机自动化、真机 `wx.connectSocket` 连局域网：官方文档正文未读到。
- 第 5 节「驱动窗口不是游戏窗口」仍是推断；实验只证明配置开关无效，没读到开发者工具里哪个窗口应答驱动命令。
- 微信端 `System.IO` 是否落到 `USER_DATA_PATH`、`PlayerPrefs` 预加载后能否读到外部写入：未验证。
- macOS 侧流程未在本次验证。
