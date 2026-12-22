# 目标工程视角：本包还有没有明显的强化方向

Date: 2026-12-22
对照对象：`origin/main`（目标工程在用的 `u3d-dev-tools-ai-v0.2.28` 加一个文档提交）与本地 `main`（`8f41e88`，`release/0.3.0-rc`）。
承接 `docs/consumer-tool-gap-review.md`（2026-12-11，位于 `origin/main`）。
后续（同日）：两条线已合并，正文描述的是合并前的状态。第 5 节的 1、2、4、5 已随合并完成；第 4 节列出的能力都保留；第 3 项（编辑态屏幕尺寸）已在 2022.3.62f3c1 和 6000.3.13f1 上复现并修复，根因与推断一致，实际影响更大：编辑态下 `rect.y` 可能为负，可点的控件 `hitTop` 也可能是 `false`。Game 标签页被别的标签盖住时 `viewport` 不生效却返回成功的问题一并修复。

路径约定同该文：`<target-repo>/`、`<project-root>/`；`P/` 指 `Packages/com.sputnicyoji.u3d-dev-tools-ai/`。

## 结论

- **不需要新功能。** 上次决议的重开条件没有一项明确触发。
- **明显该做的是收拢两条分叉的线。** 本地线缺少目标工程正在依赖的能力，现状直接发 0.3.0 会造成回退。
- 本地线有几项修复在 v0.2.28 上仍然缺失，都是小改，应移植到 `origin/main` 之上。
- 另发现一个两条线都有的缺陷：编辑态下 snapshot/guide 报的屏幕尺寸是某个编辑器窗口的尺寸（见第 2 节）。
- 目标工程固定在 tag 上，分叉目前没有给它造成损失；损失发生在它升级到现状 rc 的那一刻。

## 1. 重开条件（2026-12-11 至 12-22）

| 候选 | 条件 | 判定 | 依据 |
|---|---|---|---|
| 安卓真机端只读观测 | 第二个消费工程，或观测器维护被记为摩擦 | 摩擦：未触发。消费工程：待维护者裁定，非新变化 | 观测器又有 3 次为新面板补控件（`e49b0e4`、`a46aeed`、`6c1e345`），进度与交接记录未见抱怨。本机另有一个工程早在 12-11 之前就引用本包 v0.2.23，字面上条件当时已成立；推断原文指"有同类真机观测需求的工程"，请维护者裁定 |
| 微信端 `act` / 命令通道 | 无 | 不适用 | |
| 微信端只读观测 | 安全区类问题在微信层复发 | 无法判定，偏未触发 | `d64aae7`（12-17）改了微信安全区：接口返回降级值时限次重试。提交无正文，进度记录无运行时症状；它直接落在 main 上，夹在同日一批加固提交里（推断为审查扫出，非实机复发） |
| 微信模拟器点击 | 开发者工具更新后能找到画布 | 未触发（记录范围内） | `<target-repo>/archived/progress-2026-12-13-1810.md:14` 仍报 `canvas not found`；`<target-repo>/dev-env.md:83` 记的版本仍是 2.02.2611301；之后无新测 |
| 引导多洞、稳定帧、viewport 矩阵、截图对比、logcat、性能 | 出现使用记录 | 未触发 | 评审之后（12-13 至 12-16）`Docs` 子仓库新增的设计文档把 `unity-ui-observe` 写进验证层（提交日期可在该子仓库查到），但那是计划，不是执行记录；本机 `/ui/wait`、`evidence.py` 调用为 0。截图矩阵目标工程用 PlayMode 测试加 `RenderTexture` 自做（`<project-root>/Assets/Tests/PlayMode/BoardScreenshotTests.cs:406,647`、同目录 `OrderAreaVisualReviewTests.cs:117`） |

## 2. 实际使用与摩擦

口径：只统计**本机 Mac 上 Claude Code** 的会话记录（2026-11-25 至 12-22，含子代理，按调用 id 去重，脚本提取 Bash 命令）。目标工程大量工作在 Windows 机器和其他代理上完成，这里的"没有"不证明别处不用。

| 通道 | 次数 | 时间与说明 |
|---|---|---|
| `unity-ui-observe/client.py` | 25 | 全在 12-04（3）、12-05（22）：`viewport` 13、`act` 4、`guide` 4、`snapshot` 2、`world` 1、未解析 1 |
| `evidence.py`、`/ui/wait`、`--to-id`、`--snapshot` | 0 | |
| `test-runner-mcp`、`unity-editor-debug-mcp`、Lua skill | 0 | |
| Upipe（含 `unity command` / `capture` 的 Bash 调用） | 332 | 12-01 至 12-05（其中 12-04 为 14、12-05 为 73），之后为 0 |
| `client/check.sh` | 约 119 | 主要在 12-02 至 12-04；12-07 至 12-11 共 8；之后为 0 |

- 12-11 之后本机没有任何 Unity 侧调用，所以"没人用"在这段时间没有信息量。
- 12-05 之前的绕过情况：反射、控制台、测试走 Upipe，闸门走 `check.sh`。
- 上次决议说 `test-runner-mcp`"在用"：本机记录不支持也不否定。
- 唯一一条报错命令是调用方自己的管道脚本抛 `TypeError`。但工具输出里有异常值，见下。

**编辑态屏幕尺寸错误（观测到）。** 本机三次输出的 `meta.screen` 明显不是 Game 视图尺寸：两次 `guide` 带 `playing: false`，分别是 3024x40 和 1276x1048；一次紧接着 `viewport --size 1080 2400` 返回成功之后的 `snapshot` 是 747x1584（该次未打印 `playing`）。代码原因（推断）：`P/Editor/EditorDebug/Ui/UiFrameDispatcher.cs` 在非 Play 时直接在编辑器 update tick 上执行，`UiContext.cs` 取 `Screen.width/height`，此时读到的是某个编辑器窗口；本地线同样如此（`UiFrameDispatcher.cs:28-29`）。`SKILL.md:20` 允许编辑态观测，`offscreen`、像素坐标会跟着错。目标工程 UI 由代码搭建，编辑态可看的内容少，实际影响偏小。未在 Unity 里复现。

## 3. v0.2.28 上的缺陷对照

`diff -rq` 确认目标工程 `Library/PackageCache` 内容与 v0.2.28 一致。下表行号：左列 `origin/main`，右列本地 `main`，路径省略 `P/`。

| 项 | v0.2.28 现状 | 本地线 | 判定 |
|---|---|---|---|
| 拒绝 `Origin` | 三个服务都有：`Editor/EditorDebug/EditorDebugMCP.cs:151`、`Editor/TestRunner/TestRunnerMCP.cs:189`、`Runtime/.../LuaDeviceDebugServer.cs:415` | `Editor/Core/RequestGuard.cs` | 上游已独立修好 |
| 有副作用路由只收 POST | `/run-tests`、`/ui/act`、`/ui/wait`、`/ui/viewport` 写操作已限。两个服务的 `/recompile` 不查方法（`EditorDebugMCP.cs:209`、`TestRunnerMCP.cs:237`） | `TestRunnerMCP.cs:30`、`EditorDebugMCP.cs` 的 `MutatingRoutes` | **仍缺**，低危：网页 `<img>` GET 可触发一次刷新加重编译（推断）。`/invoke` 等因 GET 无 body 而报错（推断） |
| Lua 服务 `Host` 校验 | 无。服务在 Editor 里无条件启动（`Editor/LuaDeviceDebug/LuaDeviceDebugEditorBootstrap.cs` 的 `[InitializeOnLoad]`），与是否禁用 skill、有无 host 无关（代码推断） | `LuaDeviceDebugServer.cs:198` | **仍缺**，低危：DNS rebinding 只够读 `GET /ping`（工程绝对路径、进程号）；`POST` 带 `Origin` 会被拒 |
| `/ui/act` 走 game frame | `EditorDebugMCP.cs:218` | `:196` | 上游已独立修好 |
| 域重载后任务卡在 `running` | `JobStore.cs:146` 的 `SweepStale` 只扫内存中的当前任务；`StartJob` 把 `running` 记录落盘（`:87`），重载后 `/test-status` 经 `:188` 读回它，一直是 `running` | `JobStore.cs:164`，`TestRunnerMCP.cs:76` | **仍缺** |
| 崩溃后 Play Mode 选项不还原 | 快照只在内存字段（`TestRunService.cs:29,168`） | `PlayModeSettingsScope.cs:20` 落盘备份 | **仍缺**。目标工程当前 `EditorSettings.asset` 为未覆盖状态，没有发生过的痕迹 |
| `git ls-remote` 无超时 | `GitLsRemoteResolver.cs:57`；且先 `ReadToEnd` 再等待 | `:79`，并禁用凭据提示 | **仍缺**。在主线程上跑：首次打开设置面板（`U3DAILinkerSettingsProvider.cs:782`）、点 `Refresh Registry`（`:471`）或切通道时。目标工程 Windows 机器记录过连 GitHub 被重置 |
| Sync 先写托管块、后装 skill | `AgentSyncOrchestrator.cs:81` 早于 `:99`，装 skill 失败会留下悬空指引 | 提交 `365e641` 调整了顺序 | **仍缺** |
| `AtomicTextFile` 先删后移 | `AtomicTextFile.cs:19` | `:20` `File.Replace` | **仍缺**，窗口很小 |
| PlayMode 测试 TearDown 泄漏分辨率 | `Tests/PlayMode/UiObserverHttpTests.cs:34` 用自定义序号当总序号 | `:31-32` | 仍缺，对目标工程不适用（`manifest.json` 无 `testables`） |
| `PackageShapeTests` bootstrap 断言 | `:64-65` | 已删 | 仍缺，同上不适用 |
| macOS 符号链接 | `PosixSymlinkManager.cs`：syscall 可注入测试、解析相对链接、拒绝覆盖 | `UnixSymlinkManager.cs`：直接 P/Invoke，返回原始链接值 | 两边都可用。实际差别只在手工建的相对链接；上游版本保留即可 |
| `port_resolver.py` 注册表路径 | 查 XDG、`~/.local/share`、`~/Library/Application Support`，含子工程推断和结构化歧义错误（`:254,270`） | 只查 XDG 或 `~/.local/share`（`:222`） | 上游是超集 |
| PowerShell 改 Python；CI | 仍是 `.ps1`，无 `.github` | 已改，有 CI | 对目标工程不适用；对维护者有价值 |

`EditorDebugMCP.cs` 注释称非 `127.0.0.1` 的 `Host` 会被 `HttpListener` 回 400：macOS 上已在 6000.3.13f1 实测成立，见 `docs/research/2026-11-28-tooling-review-unity6.md` 2.6 节；2022.3 未测。

## 4. 分叉的代价

- `git merge-tree --write-tree main origin/main`：30 处冲突，其中 22 处内容冲突、8 处"一边删一边改"（`.ps1`）。
- 重复实现至少 5 组：HTTP 防护、POSIX 链接、端口解析、`/ui/act` game frame、Lua 服务请求校验。
- 版本号混乱：本地 `P/package.json` 仍是 `0.2.23`，上游已发 `0.2.28`，计划中的 `0.3.0` 在语义上暗示包含后者，实际不含。

### 现状 rc 会丢掉的能力

逐条对照 `origin/main:changelog.md` 的 0.2.24 至 0.2.28。本地侧证据：路由表 `EditorDebugMCP.cs:171-193`（到 `/ui/act` 为止）；`Ui/` 目录没有 `UiViewport.cs`、`UiWaiter.cs`、`UiBackgroundScope.cs`；`client.py:108-132` 的子命令只有 `snapshot`、`guide`、`hit`、`act`、`world`；设置类只有 `U3DAILinkerSettings.cs:20-22` 三个字段。

| 能力（`origin/main` 证据） | 目标工程依赖处（`<target-repo>/AGENTS.md` 托管块，另注者除外） | 本地 `main` |
|---|---|---|
| `viewport`（`EditorDebugMCP.cs:219`，`client.py:203`） | 点名；本机用过 13 次 | 无 |
| `wait`（`EditorDebugMCP.cs:225`） | 点名 | 无 |
| `act --to-id` / `--to-iid`（`client.py:181-182`） | 点名 | 只有坐标拖拽 `--to X Y`（`client.py:128`） |
| `evidence.py --snapshot`、uGUI `act --id`（`evidence.py:218,272`） | 点名 | 无 |
| `AgentRootRelativePath`（`U3DAILinkerSettings.cs:23`） | `<project-root>/ProjectSettings/U3DAILinkerSettings.asset:12-14` 设为 `".."` | 无字段；推断 Sync 写到 `<project-root>`，保存设置丢字段 |
| `DisabledSkillIds`（`:24`） | 同一资产禁用 Lua skill | 无字段；推断 Lua skill 重新装上 |
| 托管块路径特化（`AgentSyncOrchestrator.cs:216-231`） | 现有 `--project client` | 无；推断退回 `<unity-project-root>` 占位符 |
| 保留只含 `@AGENTS.md` 的 `CLAUDE.md`（`ManagedFileSync.cs:34,55`） | `<target-repo>/CLAUDE.md` 就是这一行 | 无；推断会往里写托管块 |
| 稀疏 snapshot：`safeArea`、裁剪、文本溢出（`UiObserver.cs:116,321`） | 布局判断 | 无 |
| 失焦时临时开 `runInBackground`（`UiBackgroundScope.cs:11`） | 代理后台驱动编辑器 | 无 |
| `invoke --defer` 走 `update` 泵（`EditorDebugMCP.cs:71`） | 点名用 `--defer` 进出 Play | 仍是 `delayCall`（`:302`） |
| editor-debug `/recompile` 先 `AssetDatabase.Refresh`（`RecompileHandler.cs:44`） | 点名 | 无 |
| `POST /run-tests`、Lua `POST` 要求 `application/json`（`TestRunnerMCP.cs:189`） | 安全加固 | 无 |
| macOS/Linux 端口占用码 48/98（`EditorServiceEndpoint.cs:253`） | 同机多开编辑器 | 无（`:251`）；`SocketException` 分支能否兜住未实测 |
| `ContentHash` 忽略 `__pycache__`（`ContentHash.cs:70`） | skill 目录已有 `__pycache__` | 无；推断误报 `Stale` |
| `unity-ui-observe` 列入 `KnownSkills`（`AgentSkillStateModel.cs:48`） | 设置面板状态 | 无 |
| Lua 服务端口记录周期心跳（`LuaDeviceDebugEditorBootstrap.cs`） | 不用 Lua | 无，影响可忽略 |
| Lua Server asmdef 排除 WebGL | 非 Development 的 WebGL 包本就不编 | 无，影响可忽略 |
| 子工程目录推断（`port_resolver.py:254`） | 命令显式带 `--project` | 无，影响可忽略 |

另缺：`DateParseHandling.None`、独立 `ICanvasRaycastFilter` 识别（目标工程的遮罩由 `Graphic` 自己实现接口，不受影响）。`.ps1` 侧改动与设置面板的界面修整未逐项比对。

## 5. 值得做的事（按优先级）

| # | 方向 | 规模 | 改什么、哪些文件 | 验证 |
|---|---|---|---|---|
| 1 | **以 `origin/main` 为底收拢分叉**，本地修复逐个移植上去；不要反向合并。移植完成前不发 0.3.0 | M | 新分支从 `origin/main` 起。重复实现一律保留上游的；2 至 5 是主要移植内容 | 第 4 节表中各项仍在；`tools/verify-repo.py`、EditMode、PlayMode 通过；临时工程用目标工程同款设置跑 Sync，产物落在仓库根、Lua skill 未装、`CLAUDE.md` 不变 |
| 2 | TestRunner 恢复：孤儿任务置 `error`，Play Mode 设置落盘备份 | S | `JobStore.cs`、`TestRunnerMCP.cs`、`TestRunService.cs`，搬 `PlayModeSettingsScope.cs` 及测试 | 现成单测；PlayMode run 中强制重载后 `/test-status` 不再是 `running` |
| 3 | 编辑态屏幕尺寸：先复现，再让 snapshot/hit/guide 在非 Play 时取 Game 视图尺寸，做不到就明确拒绝 | S | `UiContext.cs`、`UiFrameDispatcher.cs` | 编辑态设 1080x2400，`meta.screen` 一致 |
| 4 | `/recompile` 限 POST；Lua 服务加 `Host` 校验 | S | 两个 `*MCP.cs`、`LuaDeviceDebugServer.cs`；客户端改用 POST（本地 `92d1424`） | GET 被拒；伪造 `Host` 返回 403；`client.py recompile` 仍成功 |
| 5 | linker：`ls-remote` 总超时且禁凭据提示、`File.Replace`、skill 先于托管块 | S | `GitLsRemoteResolver.cs`、`AtomicTextFile.cs`、`AgentSyncOrchestrator.cs` | 现成单测 |

第 1 项是其余各项的前提。2 至 5 对目标工程的实际收益都偏小（本机没有它用 `test-runner-mcp` 的记录）；2、4、5 代码已写好。

本地线的 CI 与 Python 工具对目标工程无影响，属维护者事项：收拢时顺手带上，并决定上游 0.2.24 之后改过的 `.ps1` 是否删除。

## 否决的想法

| 想法 | 理由 |
|---|---|
| 安卓真机端 uGUI 观测 | 条件未按原意触发；define 与剔除闸门的约束未变 |
| 微信端游戏内 `act`、只读观测 | 无新证据；上次第 4 节的技术约束仍在 |
| 绕过模拟器点击限制 | 根因在开发者工具 |
| 引导多洞、稳定帧谓词、viewport 矩阵、截图对比、logcat、性能读回 | 无使用记录，截图矩阵目标工程已自建 |
| 为替代 Upipe 强化 `unity-editor-debug-mcp` | 目标工程不用它 |
| 删掉冗余 skill | 本机口径不足以证明没人用，留着无成本 |

## 未核实

- Windows 机器和其他代理的实际使用情况与报错。
- `d64aae7` 是否源于实机症状。
- 编辑态屏幕尺寸问题的根因（未在 Unity 里复现）。
- 微信开发者工具在 12-13 之后是否更新过。
- 本报告全部是静态阅读：未启动 Unity，未调用任何运行中的服务，两条线的测试都没有跑。
