# UDA 工程与本工具集互补强化方向调研报告

Date: 2026-12-02  
Package: `com.sputnicyoji.u3d-dev-tools-ai` (`v0.2.23`, commit `1307392`)  
Status: Research  

路径约定：本包内路径相对 `<repo-root>/Packages/com.sputnicyoji.u3d-dev-tools-ai/`；目标工程（简称 UDA）路径相对 `<uda-repo>/`（Unity 工程位于 `<uda-repo>/client/`，简称 `<uda-client>/`）。

---

## 一、目标工程（UDA）一手画像与工具链互补边界

### 1.1 技术栈与架构事实（与 Cargo 的本质差异）

UDA 是基于 Unity `2022.3.62f3c1`（Built-in Render Pipeline）开发的竖屏 2D 二合（Merge-2）休闲游戏（`<uda-repo>/AGENTS.md:5,15`、`<uda-client>/ProjectSettings/ProjectVersion.txt:1-2`）。其工程形态与重度 SLG（如 Cargo）在语言、渲染、输入与发布目标上存在根本差异：

1. **纯 C#、零 Lua，面向 HybridCLR 的 5 程序集分层**  
   `<uda-client>/Assets/Scripts/` 下无任何 Lua 运行时代码，亦未引入 xLua/ToLua/sLua（`<uda-client>/Packages/manifest.json` 无 Lua 依赖；APP 线热更新方案为延后接入 HybridCLR，见 `<uda-repo>/AGENTS.md:15,20`）。工程通过 `LayeringTests.cs` 强制守护 5 层程序集边界（`<uda-client>/Assets/Tests/EditMode/LayeringTests.cs:25-177`）：
   - `U2611.Contracts`、`U2611.Bootstrap`（AOT 启动与安全区适配，通过反射实例化玩法入口，见 `BootstrapEntry.cs:13,121-147`）
   - `U2611.Logic`（开启 `noEngineReferences: true` 与 `references: []`，纯 C# 核心规则，可在 .NET 10 下脱离引擎运行与求解）
   - `U2611.Config`（Luban 生成表与加载器）
   - `U2611.Presentation`（uGUI 视图、输入、协程动画与诊断）

2. **100% 程序化 uGUI，挂在单一 `ScreenSpaceCamera` Canvas**  
   - 场景 `<uda-client>/Assets/Scenes/Main.unity` 由 `ProjectCommands.EnsureMainScene` 确定性生成（`ProjectCommands.cs:238-320`）：仅包含正交 `Main Camera` 与一个 `Canvas_Main`（`RenderMode.ScreenSpaceCamera`，`worldCamera = Main Camera`，`planeDistance = 10`，`CanvasScaler` 基准 `1080x1920`，`CanvasMatchFitter` 每帧按宽高比 `<= 9:16` / `> 0.56251` 切换 `matchWidthOrHeight` 为 `0` 或 `1`，见 `CanvasMatchFitter.cs:8-25`、`BoardScreenLayout.cs:16,54-59`），下挂 `SafeArea` 与 4 个层级容器 `Layer_Board` / `Layer_Hud` / `Layer_Popup` / `Layer_Guide`（`ProjectCommands.cs:274-281`、`BootstrapContext.cs:8-35`）。
   - `<uda-client>/Assets/Scripts/` 内没有任何 `SpriteRenderer`、`Tilemap` 或 `Physics2D`。包括 `7x9` 棋盘格（`Cell_{x}_{y}`，见 `BoardScreen.cs:68-239`）、订单队列（`OrderViewport` `RectMask2D` + 水平 `ScrollRect` + `Order_{id}`，见 `BoardOrderPanel.cs:54-122`）、农场建造场景（`FarmSceneView.cs:12-177`）、商店/弹窗/设置面板（`ShopScreen.cs:35-118`、`FeedbackSettingsPanel.cs:17-60`）全部在运行时用 C# 程序化构建为 uGUI `RectTransform` 与 `Image`/`RawImage`/`Button`。

3. **输入模型、关键手势与时间窗口**  
   - 使用 Legacy Input（`activeInputHandler: 0`，见 `<uda-client>/ProjectSettings/ProjectSettings.asset:855`）+ uGUI `EventSystem` + `StandaloneInputModule`（`Main.unity:291-335`）。
   - 棋盘格子 `BoardScreenCellInput`（`<uda-client>/Assets/Scripts/Presentation/BoardScreenCellInput.cs:6-74`）实现了 `IPointerClickHandler`、`IBeginDragHandler`、`IDragHandler`、`IEndDragHandler`（未使用 `IDropHandler`/`IPointerDownHandler`/`IPointerUpHandler`）：
     - 单指锁限制并发拖拽（`BoardScreen.cs:43,354-366`），并通过 `Input.touchCount`/`TouchPhase.Canceled`、焦点丢失、暂停处理取消逻辑（`BoardScreenCellInput.cs:54-73`）。
     - 拖拽释放时通过 `data.pressEventCamera` + `RectTransformUtility.ScreenPointToLocalPointInRectangle`（`BoardScreen.cs:281-293,367-375`、`BoardOrderPanel.cs:123-130`）判定落入 `OrderViewport` 内订单卡或棋盘网格坐标 `(tx, ty)`。
   - 引导系统分两层：开局/棋盘引导由 `BoardWorld` 逻辑门控，视觉遮罩 `TutorialSpotlight`（`<uda-client>/Assets/Scripts/Presentation/Orders/TutorialSpotlight.cs:7-36`）为自定义 `MaskableGraphic, ICanvasRaycastFilter`，在 `BoardOrderPanel` 仅第 `15`/`77` 步开启 `raycastTarget = true`（`BoardOrderPanel.cs:205`），在后期引导 `LateTutorialOverlay` 上常驻开启 `raycastTarget = true` 以实现全屏挖洞拦截（`LateTutorialOverlay.cs:35`）。另存在一套基线组件 `GuideHoleRaycastFilter`（`<uda-client>/Assets/Scripts/Presentation/GuideHoleRaycastFilter.cs:5-26`），是挂在普通对象上的独立 `MonoBehaviour : ICanvasRaycastFilter`。
   - 逻辑状态同步提交，但表现层有明显的协程阻塞窗口：`BoardScreenMotion`（`0.22s–2.0s` 结算与等级揭晓遮挡，`BoardScreenMotion.cs:49`）、`BoardOrderPanel.settling`（飞金币 + 换客等待，约 `0.55s–1.1s`，`BoardOrderPanel.cs:135,157-189`）、`ShopScreen.animating`（`0.7s–6.0s`，`ShopScreen.cs:145-166`）。

4. **双端部署与跨 OS 研发拓扑**  
   - **目标平台**：首发 **微信小游戏（WebGL，微信转换 SDK）**，内部试玩 **Android APK**（`com.u2611.game`, IL2CPP ARM64，`ProjectCommands.cs:27-86`、`AGENTS.md:5,15`）。
   - **开发机与仓库布局**：主开发机为 macOS，辅以 Windows；仓库根目录 `<uda-repo>/` 存放 `.git/`、`AGENTS.md`/`CLAUDE.md`、`.claude/skills/`，Unity 工程位于子目录 `<uda-client>/`（`<uda-repo>/AGENTS.md:10,41`、`<uda-repo>/handoff.md:91,98`）。

5. **既有真机/模拟器测试基础设施与痛点**  
   - **EditMode 强，PlayMode/真机薄弱**：EditMode 已有 24 个文件 185 个用例（`progress.md:10`）；Editor PlayMode 仅 `BoardScreenLifecycleTests.cs` 1 个文件 3 个用例，且通过直接调用 `OnBeginDrag`/`OnDrag`/`OnEndDrag` 绕过 `EventSystem` 射线检测与引导遮罩（`BoardScreenLifecycleTests.cs:29-48`）。`progress.md:13` 明确记录多分辨率动态调整、订单飞币、高度上限等流程仍待实机/PlayMode 覆盖。
   - **真机观测自建补丁重**：为在 Android APK 上做自动化验证，UDA 自建了 `ReadOnlyLayoutObserver`（`<uda-client>/Assets/Scripts/Presentation/Diagnostics/ReadOnlyLayoutObserver.cs:12-163`），在 PlayMode 下每秒协程轮询 `Button`/`OrderViewport`/`BoardScreenCellInput` 并写盘 `ui-observation.json`，由 Python 驱动通过 `adb exec-out cat` 拉取并 `sleep` 1–15s 盲等动画（`tools/android-board-run/trace_driver.py:121-135`、`dynamic_driver.py:156`），同时额外维护了两套验证 APK（`tools/validation-android/`）。且 `ReadOnlyLayoutObserver` 硬编码控件清单，未覆盖设置弹窗、跳过按钮与 `TutorialSpotlight` 孔洞信息。
   - **微信小游戏自动化断档**：微信开发者工具 `automation_game_action` 对 Unity WebGL canvas 报 `canvas not found`（`progress.md:41`、`handoff.md:165`），目前无法在微信模拟器内做 Canvas 级点击/拖拽。

---

### 1.2 UDA 已装工具链能力边界与本工具集独占车道

UDA 当前已安装三套编辑器辅助包：

| 工具包 | 覆盖能力（一手源码核查） | 在 UDA 中的关键盲区 |
|---|---|---|
| `com.upipe.server` `v0.3.5` | `BuiltInCommands.cs:14-38` 共 21 命令：PlayMode 启停、Roslyn `script eval`（带两级 SHA-256 缓存）、外部 `.cs` `script run`、编译、Console 读写、EditMode/PlayMode 测试、GameView/SceneView 截图 | 零 uGUI 树观测、零 `EventSystem`/`GraphicRaycaster` 命中判定、零点击/拖拽输入注入、零真机（Android/WebGL）Runtime 传输 |
| `com.coplaydev.unity-mcp` `v10.3.0` | 35 Tools / 19 Resources：Scene/GameObject/Asset/Prefab/Material CRUD、`execute_code`、`manage_physics`、`manage_profiler` 等 | `ManageUI.cs:16-135` **仅支持 UI Toolkit**（`.uxml`/`.uss`/`UIDocument`），全包源码无任何 `EventSystem`/`GraphicRaycaster`/`PointerEventData`/`ExecuteEvents` 实现；无真机传输 |
| `com.sputnicyoji.u3d-dev-tools-ai` `v0.2.23` | `EditorDebug`（反射/Console/uGUI `/ui/snapshot`, `/ui/hit`, `/ui/act` + 引导探针）、`TestRunner`（在线测试）、`LuaDeviceDebug`（跨 Build/Android Dev HTTP 传输）、`U3DAILinker`（端口与技能管理） | 当前存在 uGUI `/ui/act` 视口派发错位、缺 `--to-id` 拖拽目标、引导探针只识别特定继承形态、无真机 uGUI 接入、以及若干 macOS/子目录布局假设 |

**结论**：对于 UDA，代码编辑、编译、测试、通用 C# Eval 和截图已有 `com.upipe.server` + `unity-mcp` 充分覆盖；**`com.sputnicyoji.u3d-dev-tools-ai` 不可替代的独占强化车道只有三条**：
1. **uGUI 语义观测、引导透视与高保真拖拽交互**（Editor PlayMode 的白盒闭环）。
2. **下沉到 Runtime Dev Build 的统一观测/交互通道**（直接替代项目内自建的 `ReadOnlyLayoutObserver` + 文件轮询，并前瞻对接微信小游戏 WebGL）。
3. **跨 OS（macOS + Windows）与子目录 Unity 工程（`<repo>/client/`）的一等工程化支持**。

---

## 二、高价值强化方向（按 ROI 分级）

### P0-1：修补 uGUI `/ui/act` 帧视口对齐缺陷、补齐语义拖拽目标（`--to-id`）与独立引导 Filter 识别

1. **修复 `/ui/act` 未走 `UiFrameDispatcher` 引起的视口尺寸失配**  
   - **现状证据**：`EditorDebugMCP.cs:183-190` 中，`/ui/snapshot`（`:184`）与 `/ui/hit`（`:186`）均使用 `RunOnMain(..., gameFrame: true)`（通过 `UiFrameDispatcher` 在 PlayMode `PlayerLoop` 内执行，保证 `Screen.width/height` 与 GameView 一致）；但 `:190` 的 uGUI `/ui/act` 仍调用默认的 `RunOnMain(() => UiActor.Act(req, live: true))`（`gameFrame: false`，走 `EditorApplication.update`）。`UiContext`（`UiContext.cs:22-23`）直接读取 `Screen.width`/`Screen.height`，当 GameView 预设分辨率（如 `1080x1920`）与 Editor 窗口不一致时，`/ui/act` 的 `ctx.Height - y` 坐标翻转与 `OnScreen` 检查会与 `/ui/snapshot` 产生错位。
   - **已核查的相机透传边界**：`UiRaycast.cs:96` 已将 `module = raycaster` 写入 `RaycastResult`，`UiActor.cs:118` 将 `data.pointerCurrentRaycast` 复制给 `data.pointerPressRaycast`，因此 UDA `ScreenSpaceCamera` Canvas 下 `BoardScreenCellInput.OnDrag`/`OnEndDrag` 依赖的 `data.pressEventCamera` 已可正常获取，只要修复 `gameFrame: true` 对齐视口坐标即可。

2. **为 uGUI `/ui/act` 增加语义拖拽终点 `--to-id` / `--to-iid` 与 `dropHandler` 回执**  
   - **现状证据**：`UiActor.cs:29-42` 与 `Agent~/skills/unity-ui-observe/client.py:81-84,124-130` 仅支持起点 `--id`，拖拽终点必须手传像素坐标 `--to x y`，且未校验 `ctx.OnScreen(to)`，返回体（`UiActor.cs:172-178`）也不包含 `dropHandler`。
   - **强化内容**：新增可选参数 `toId` / `toIid`（CLI `--to-id` / `--to-iid`），在 `UiActor.Act` 内按起点同套解析与可见/在屏规则定位目标控件中心作为终点，使 UDA 的“棋盘格 A 拖向棋盘格 B 二合”与“棋盘格拖向订单卡 `Order_{id}` 提交”成为纯语义调用，免去 Agent 心算或两次查询。同时补充 `to` 在屏校验与 `dropHandler` 字段回传（注明即使游戏像 `BoardScreenCellInput` 一样在 `OnEndDrag` 自行判定，返回 `release` 与 `dropHandler` 也便于区分两种实现）。

3. **修复 `UiGuideProbe` 对独立 `ICanvasRaycastFilter` 与多洞引导的盲区**  
   - **现状证据**：`UiGuideProbe.cs:15-21` 仅判定 `graphic is ICanvasRaycastFilter && !(ns.StartsWith("UnityEngine") || ...)`。这会漏掉挂载在标准 `Image` 上的独立 `ICanvasRaycastFilter` 组件（如 UDA 已含且带单测的 `GuideHoleRaycastFilter.cs:5`），同时会把任意继承自 `Image` 的自定义背景图（因 `Image` 实现 `ICanvasRaycastFilter`）误判为引导遮罩；此外 `Grow()`（`UiGuideProbe.cs:66-72`）将所有穿透点合并为单个 `holeRect`，遇到拖拽引导（起点孔 + 终点孔双洞）时会把中间被遮挡区域一起框成单一矩形，且 `targetId` 只返回面积最小的单个控件（`:51-52`）。
   - **强化内容**：扫描 `graphic.GetComponents<ICanvasRaycastFilter>()` 上所有非引擎命名空间的过滤组件（排除纯引擎 `Image` 本身），并扩展返回可选孔洞列表 `holes[]`（或 `targetIds[]`），同时保留向后兼容的 `holeRect`/`targetId`。

4. **打通 `evidence.py` 对 uGUI `act` 的取证与 `snapshot` 成对留档**  
   - **现状证据**：`Agent~/skills/unity-ui-observe/evidence.py:125-139` 的 `cmd_act` 硬编码调用 `client.py world *world`（`:129`），无法为纯 uGUI 工程的 `act` 操作生成 `<NNN>-<label>.json/.png/.frame.json` 证据包；且不采集 `/ui/snapshot`，导致事后复盘只有像素图没有同期 UI 树；`act.ps1:22` 用 `-split '\s+'` 拆字符串参数也会破坏含空格的节点路径；`invoke()`（`evidence.py:70-80`）忽略子进程失败码。
   - **强化内容**：让 `evidence.py act` 支持 uGUI `act`（默认或 `--mode ui|world`）并增加 `--snapshot` 开关（同步留存操作前/后或操作后 `/ui/snapshot`），检查 `invoke()` 返回码，提供跨平台的纯 Python 入口或补 `.sh` 包装脚本。

---

### P0-2：消除 Windows 与单层目录假设，一等支持 macOS 与 `<repo>/client/` 子目录工程

1. **修复 `port_resolver.py` 在 macOS/Linux 的全局实例表路径错误**  
   - **现状证据**：C# 端 `Editor/Core/Ports/ServiceInstanceRegistry.cs:29-30` 使用 `Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)` 写入 `Yoji/U3D-Dev-Tools-AI/instances.json`（在 macOS Mono/Unity 下通常落在 `~/.local/share/Yoji/U3D-Dev-Tools-AI/instances.json`）；而 Python 端 `port_resolver.py:142,221-225` 在 `LOCALAPPDATA` 环境变量为空时回退到 `Path.home() / "AppData" / "Local"`，导致 macOS/Linux 上全局实例表发现完全失效。同时 `port_resolver.py:67` 在多实例冲突时直接 `raise SystemExit(...)`，绕过了 `EndpointResolutionError` 的结构化 JSON 输出。
   - **强化内容**：按 `sys.platform` 解析 POSIX `XDG_DATA_HOME` / `~/.local/share`（并探查 `~/Library/Application Support`）对齐 C# `SpecialFolder.LocalApplicationData`，并将多实例冲突改为抛出 `EndpointResolutionError`。

2. **支持 `<repo>/client/` 子目录 Unity 工程的端口发现与 Skill 链接**  
   - **现状证据**：
     - `port_resolver.py:195-210` 的 `_resolve_project_root` 仅沿 `[cwd, *cwd.parents]` 向上查找 `.u3d-ai-linker/ports.json` 或 `ProjectSettings/ProjectVersion.txt`。在 `<uda-repo>/` 根目录启动 Agent 时，必须每次手动传 `--project client`。
     - `U3DAILinkerProjectPaths.cs:8-9` 固定取 Unity 工程根（`<uda-client>/`），`AgentSyncOrchestrator.cs:39-74` 把 `CLAUDE.md`、`AGENTS.md`、`.gitignore` 块与 `.claude/skills/` 全部写入 `ProjectRoot`，导致与 UDA 仓库顶层的 `CLAUDE.md`/`.claude/skills/` 错位。
   - **强化内容**：
     - `port_resolver.py` 在向上查找未命中时，补充有限深度的子目录探测（如 `cwd / "client"` 或扫描直接子目录中含 `ProjectSettings/ProjectVersion.txt` 且唯一者，非唯一时仍显式报错）。
     - `U3DAILinkerSettings`（可提交配置）增加相对路径字段 `AgentRootRelativePath`（默认 `.`，在 UDA 类工程可配为 `..`；保持不存绝对路径的校验不变量），将 `.claude/skills/`、`CLAUDE.md`/`AGENTS.md` 片段与 `.gitignore` 管理块精准同步到 `<uda-repo>/` 根目录。

3. **补齐 macOS / POSIX 工程链路兼容**  
   - **现状证据**：`WindowsJunctionManager.cs:12-165` 通过 `kernel32.dll` P/Invoke 实现 `IJunctionManager`，且在 `U3DAILinkerSettingsProvider.cs:322,504,797` 与 `U3DAILinkerBootstrap.cs:83` 共 4 处直接 `new WindowsJunctionManager()`；在 macOS 打开 `Project Settings > U3D Dev Tools AI` 或同步技能会直接抛出 `DllNotFoundException`。此外 4 个技能均只有 `install.ps1` 无 `install.sh`；`EditorServiceEndpoint.cs:250-252` 仅识别 Win32 `HttpListenerException.ErrorCode` `32`/`87`/`183`；`AgentSkillStateModel.cs:42-47` 的 `KnownSkills` 漏列 `unity-ui-observe`；`LuaDeviceDebugEditorBootstrap.cs:31-61` 未像其他两个服务那样挂 `EditorApplication.update` 心跳刷新 `ports.json`。
   - **强化内容**：实现 `PosixSymlinkManager : IJunctionManager`（通过平台判断工厂实例化，替代 4 处硬编码 `new WindowsJunctionManager()`），补齐 `install.sh`、POSIX 端口占用错误码判定、`KnownSkills` 补全及心跳注册。

---

### P1-1：将 uGUI 观测/交互核心下沉至 Runtime Dev 程序集，接入真机 HTTP 传输（取代工程自建 `ReadOnlyLayoutObserver`）

- **可行性与一手代码证据**：
  1. 逐文件核查 `Editor/EditorDebug/Ui/` 下 uGUI 核心模块（`UiContext.cs`、`UiRaycast.cs`、`UiGuideProbe.cs`、`UiObserver.cs`、`UiActor.cs`）：除引用 `UnityEngine.UI` / `UnityEngine.EventSystems` 外，**全部代码对 `UnityEditor` 的依赖仅 2 处**：`UiObserver.cs:116`（`["playing"] = EditorApplication.isPlaying`）和 `UiActor.cs:45`（`if (live && !EditorApplication.isPlaying)`），在 Runtime 下均等价于 `Application.isPlaying`。
  2. 包内已有 `Yoji.LuaDeviceDebug.Server` 程序集（`Runtime/LuaDeviceDebugServer/Yoji.LuaDeviceDebug.Server.asmdef`），使用 `defineConstraints: ["UNITY_EDITOR || DEVELOPMENT_BUILD"]` 与 `[assembly: AlwaysLinkAssembly]`（`LuaDeviceDebugServer.cs:15`），且已在 `client.py:242-296` 打通 `adb forward` 通道。该传输层**本身没有任何 Lua 依赖**（`ILuaDeviceDebugHost.cs:3-8`、`LuaDeviceDebugRuntime.cs:5-37` 均只收发 JSON 字符串）。
  3. **当前 WebGL 编译隐患**：`Yoji.LuaDeviceDebug.Server.asmdef` 的 `excludePlatforms` 为空 `[]`，配合 `[assembly: AlwaysLinkAssembly]` 会导致面向微信小游戏的 WebGL Development Build 仍编译并链接基于 `TcpListener`/`Thread`/`ManualResetEventSlim` 的服务器代码（在 WASM WebGL 下无法运行）。

- **强化方案**：
  1. 将纯 `UnityEngine` / `UnityEngine.UI` 的 `UiContext`、`UiRaycast`、`UiGuideProbe`、`UiObserver`、`UiActor` 提取至 `Runtime/`（受 `UNITY_EDITOR || DEVELOPMENT_BUILD` 约束，供 `EditorDebug` 复用，同时可挂接到 `DeviceDebug` 玩家端 HTTP 服务）。
  2. 让真机 HTTP 服务直接提供 `/ui/snapshot`、`/ui/hit`、`/ui/act`，并向纯 C# 宿主提供语义更中性的 `IDeviceDebugHost` / `DeviceDebugRuntime` 兼容别名（保留 `ILuaDeviceDebugHost` 向后兼容），取消 `LuaDeviceDebugPlayerBootstrap.cs:13-14` 的仅限 Android 判断以顺带覆盖桌面/iOS Dev 包（同时在 `Yoji.LuaDeviceDebug.Server.asmdef` 的 `excludePlatforms` 排除 `WebGL`）。
  3. 同步修补 `docs/lua-runtime-whitebox.md:182-190` 已指出的 `LuaDeviceDebugServer.cs` 两处既有缺陷：补充 `Origin` 头拒绝与 POST `application/json` 校验（`:345-382`），并将 `JObject.Parse`/`JToken.Parse`（`:194,287`）改为 `DateParseHandling.None`（防止 `JsonGuard.cs:49-50` 误杀带 ISO 时间戳的载荷）。
  4. **对 UDA 的直接收益**：UDA 可彻底移除自建的 `ReadOnlyLayoutObserver.cs`（1Hz 轮询写盘）+ `adb exec-out cat` 链路；Android Dev APK 直接用 `unity-ui-observe` + `adb forward` 按需实时观测全部控件、`TutorialSpotlight` 孔洞与可点击性，并可通过 `IDeviceDebugHost` 只读查询 `BoardWorld.Capture()`（revision、tutorialStep、settling 状态等）而无需额外造轮子。

---

### P1-2：面向 2D 休闲布局与动态分辨率的观测增强 + GameView 视口控制 + 有界稳态等待（`/ui/wait`）

1. **`/ui/snapshot` 补全休闲 UI 常见布局与文本事实**  
   - **现状证据**：`UiObserver.cs` 仅输出基础 `rect`（未反映 `RectMask2D`/`Mask` 裁剪）、文本在 `UiObserver.cs:18` 硬截断 80 字符、无 `TMP_Text` 溢出指标、无 `Screen.safeArea` 与 `CanvasScaler` 状态、无基础控件状态（`Image.sprite` 名、`Toggle.isOn`、`ScrollRect.normalizedPosition`）。而 UDA 刚合入折叠屏/宽屏与 CJK 静态 SDF 字体支持，`progress.md:13` 明确待验“动态改分辨率与订单裁剪”。
   - **强化内容**：在 `meta` 增补 `safeArea`、`canvasScaler`（`matchWidthOrHeight`、`scaleFactor`）；按参数可选（避免默认膨胀）输出控件裁剪后可见区/裁剪标志（`clipped`）、`TMP_Text` 溢出指标（`overflow` / `lineCount`）、及轻量态（`sprite`、`checked`、`scrollNorm`）。

2. **开放可控的 GameView 视口查询与预设切换（`/ui/viewport`）**  
   - **现状证据**：`Tests/PlayMode/UiObserverHttpTests.cs:82-105` 本身已经用反射实现了 `GameViewSizes` + `GameView.selectedSizeIndex` 切换至 `1080x1920` 进行测试，但正式服务尚未暴露该能力。
   - **强化内容**：将这一能力产品化为 `/ui/viewport`（获取当前尺寸、切换预设或临时分辨率、支持还原），使 Agent 在 Editor PlayMode 下无需重启即可批量遍历 `9:16` 手机、`3:4` 平板、`>0.56251` 折叠屏与 `2520` 高度极限分辨率并配合 `/ui/snapshot` 断言布局不变形。

3. **Frame-level 有界单谓词等待 `/ui/wait`**  
   - **现状证据**：`evidence.py` 默认 `sleep(2)`（`:66`），UDA 的 `trace_driver.py` 与 `dynamic_driver.py` 为等 `BoardScreenMotion`（`0.22s–2.0s`）、`BoardOrderPanel.settling`（`0.55s–1.1s`）、`ShopScreen.animating`（`0.7s–6.0s`）被迫在脚本里硬编码 `1–15s` 等待循环。
   - **强化内容**：在 `UiFrameDispatcher` 内增加只读、单谓词、有界超时的 `/ui/wait`（如等待某 `id` 满足 `hitTop=true` / `visible=false` / 连续 N 帧 `rect` 与可见性未变化 `settledFrames`），事件达成即在当帧返回，超时明确失败，从根上消除盲等。

---

### P2-1：面向微信小游戏（WebGL）的轻量 JS-Bridge 观测与交互通道（前瞻）

- **现状与必要性**：微信小游戏是 UDA 首发渠道，但微信开发者工具 `automation_game_action` 无法识别 Unity WebGL `<canvas>` 内 uGUI 控件（`progress.md:41`、`handoff.md:165`），而传统基于 `TcpListener` 的调试服务在单线程 WASM WebGL 下不可用。
- **强化方案**：在 P1-1 将 `UiObserver`/`UiActor`/`IDeviceDebugHost` 下沉为无 Editor 依赖的 Runtime 模块后，针对 `#if UNITY_WEBGL && DEVELOPMENT_BUILD` 补充几十行级 `.jslib` 桥（暴露全局只读查询/受控交互 JS 入口，序列化复用已有紧凑 JSON），使外部微信调试脚本或 Playwright/DevTools 得以按控件语义 `id` 在小游戏真机/模拟器内完成观测与点击拖拽。建议在 UDA 正式将微信转换 SDK 合入 `<uda-client>/Packages/manifest.json` 后按真机实测需求推进。

---

## 三、明确不做的方向（Non-Goals）

为避免与 UDA 已安装的 `com.upipe.server`、`com.coplaydev.unity-mcp` 功能重叠或引入过度设计，以下方向明确**不做**：
1. **不扩写 EditorDebug `/eval` 为完整 C# 编译器、不重做场景/资产 CRUD 或 UI Toolkit**：`upipe` 的 `script eval`/`script run` 与 `unity-mcp` 已完整覆盖，且 UDA 无 UI Toolkit 业务界面。
2. **不向 UDA 推广 Lua 专项诊断**：UDA 为纯 C# 架构（`docs/lua-runtime-whitebox.md` 的 `lua.reload`/`lua.inspect` 仅面向 Cargo 等 Lua 重度项目）。
3. **不向 UDA 强推 3D/2D `IScriptedPointer` 世界空间指针接口**：UDA 全界面（含棋盘与农场）均走 uGUI + `EventSystem`，强行套用 `world` 接口只会增加多余适配层。
4. **不在服务端引入多步骤自动化测试 DSL 引擎**：保持动作原语原子化（`act` + `--to-id`）与单谓词 `/ui/wait`，由上层 Agent 或 NUnit PlayMode 用例编排逻辑。

---

## 四、分阶段实施建议

| 阶段 | 聚焦事项 | 预期效果 |
|---|---|---|
| **Stage 1（P0 速赢）** | ① `/ui/act` 切 `gameFrame: true` + 新增 `--to-id`/`--to-iid` + `dropHandler`；② `UiGuideProbe` 扫描独立 `ICanvasRaycastFilter` 组件 + 多洞支持；③ `evidence.py` 支持 uGUI `act` 与 `--snapshot`；④ 修复 `port_resolver.py` macOS 路径与 `<repo>/client/` 发现；⑤ `PosixSymlinkManager` + `AgentRootRelativePath`；⑥ `Server.asmdef` 排除 WebGL | UDA 在 macOS/Windows Editor PlayMode 下即可跑通“二合拖拽 + 订单拖拽 + 引导遮罩验证 + 自动留证”全链路，Skill 与端口零手工参数 |
| **Stage 2（P1 核心跃升）** | ① uGUI Core 下沉 Runtime Dev 程序集并接入真机 HTTP 服务（同步修 `Origin` 与 `DateParseHandling.None` 并提供 `IDeviceDebugHost`）；② `/ui/snapshot` 补 `safeArea`/裁剪/TMP 溢出；③ 暴露 `/ui/viewport`；④ 新增 `/ui/wait` 有界稳态等待 | 淘汰 UDA 工程内手写的 `ReadOnlyLayoutObserver` 文件轮询与固定 `sleep`，一套 `unity-ui-observe` 同时打通 Editor 与 Android APK，且支持多比例/折叠屏自动巡检 |
| **Stage 3（P2 首发闭环）** | 等 UDA 正式接入微信小游戏转换 SDK 后，在 Runtime Core 上挂接 WebGL Dev Build `jslib` 桥 | 补齐微信开发者工具无法定位 WebGL Canvas uGUI 控件的最后一公里 |

---

## 五、一手源码引用索引

### 本工具集（`<repo-root>/Packages/com.sputnicyoji.u3d-dev-tools-ai/`）
- `package.json:1-24`
- `Editor/EditorDebug/EditorDebugMCP.cs:143-194,265-276`
- `Editor/EditorDebug/Ui/UiObserver.cs:14-127,172-292`
- `Editor/EditorDebug/Ui/UiContext.cs:12-50,170-213`
- `Editor/EditorDebug/Ui/UiRaycast.cs:20-140`
- `Editor/EditorDebug/Ui/UiGuideProbe.cs:10-75`
- `Editor/EditorDebug/Ui/UiActor.cs:17-227`
- `Editor/EditorDebug/Ui/UiFrameDispatcher.cs:28-85`
- `Editor/EditorDebug/Ui/UiWorldActor.cs:35-542,761-885`
- `Editor/EditorDebug/Ui/ScriptedPointer.cs:36-115`
- `Editor/Core/Ports/ServiceInstanceRegistry.cs:29-30`
- `Editor/Core/Ports/EditorServiceEndpoint.cs:250-252`
- `Editor/U3DAILinker/Operations/WindowsJunctionManager.cs:12-165`
- `Editor/U3DAILinker/Operations/U3DAILinkerBootstrap.cs:83`
- `Editor/U3DAILinker/Settings/U3DAILinkerSettingsProvider.cs:322,504,797`
- `Editor/U3DAILinker/Settings/U3DAILinkerProjectPaths.cs:8-9`
- `Editor/U3DAILinker/Settings/AgentSyncOrchestrator.cs:39-74`
- `Editor/U3DAILinker/Settings/AgentSkillStateModel.cs:42-47`
- `Runtime/LuaDeviceDebug/ILuaDeviceDebugHost.cs:3-8`、`LuaDeviceDebugRuntime.cs:5-37`
- `Runtime/LuaDeviceDebugServer/Yoji.LuaDeviceDebug.Server.asmdef:1-14`、`LuaDeviceDebugServer.cs:15,194,198-208,261-265,287,300,345-382`、`LuaDeviceDebugPlayerBootstrap.cs:13-14`、`MainThreadDispatcher.cs:18,43,66`、`JsonGuard.cs:8-11,49-50`
- `Editor/LuaDeviceDebug/LuaDeviceDebugEditorBootstrap.cs:31-61`
- `Agent~/skills/unity-ui-observe/client.py:81-84,124-130,165-170`、`evidence.py:66-139`、`act.ps1:3,22`、`install.ps1:6`、`port_resolver.py:67,142,195-225`
- `Tests/PlayMode/UiObserverHttpTests.cs:82-105`

### 目标工程（`<uda-repo>/`）
- `AGENTS.md:5,10,15,18,20,41,45-48`、`progress.md:9-14,38,41,74,76,104,110`、`handoff.md:91-98,165,172-203`
- `client/Packages/manifest.json`、`client/ProjectSettings/ProjectVersion.txt:1-2`、`client/ProjectSettings/ProjectSettings.asset:855`、`client/check.sh:1-20`
- `client/Assets/Scenes/Main.unity:138-335,519-580`
- `client/Assets/Editor/ProjectCommands.cs:27-86,238-320`
- `client/Assets/Scripts/Bootstrap/BootstrapEntry.cs:13,121-147`、`client/Assets/Scripts/Contracts/BootstrapContext.cs:8-35`
- `client/Assets/Scripts/Presentation/BoardScreen.cs:43,68-239,281-293,347-375,473-490`、`BoardScreenCellInput.cs:6-74`、`BoardScreenMotion.cs:15-49`、`BoardScreenLayout.cs:16,54-59`、`CanvasMatchFitter.cs:8-25`
- `client/Assets/Scripts/Presentation/Orders/BoardOrderPanel.cs:54-257`、`TutorialSpotlight.cs:6-36`、`LateTutorialOverlay.cs:9-100`
- `client/Assets/Scripts/Presentation/Shop/ShopScreen.cs:35-224`、`ShopScreenMotion.cs:8-46`、`FarmSceneView.cs:12-177`
- `client/Assets/Scripts/Presentation/FeedbackSettingsPanel.cs:17-60`、`GuideHoleRaycastFilter.cs:5-26`、`GameEntryPoint.cs:33-57,137-165`
- `client/Assets/Scripts/Presentation/Diagnostics/ReadOnlyLayoutObserver.cs:12-163`
- `client/Assets/Tests/EditMode/LayeringTests.cs:25-177,215-247`、`client/Assets/Tests/PlayMode/BoardScreenLifecycleTests.cs:29-48`
- `tools/android-board-run/trace_driver.py:121-135`、`dynamic_driver.py:156`
- 第三方包对照：`client/Library/PackageCache/com.upipe.server@f084df96f2/Editor/BuiltInCommands.cs:14-38`、`client/Library/PackageCache/com.coplaydev.unity-mcp@aa5fc638d6/Editor/Tools/ManageUI.cs:16-135`
