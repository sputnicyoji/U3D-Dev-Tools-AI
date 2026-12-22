# U3D-Dev-Tools-AI 随仓 / 随包 Skill 完备度与缺口调研报告

Date: 2026-12-03  
Package: `com.sputnicyoji.u3d-dev-tools-ai` (`v0.2.27`, commit `e3ba5cb`)  
Status: Research  

路径约定：`<repo-root>` 为本仓库根目录；`<pkg-root>` 为 `Packages/com.sputnicyoji.u3d-dev-tools-ai`；`<consumer-repo>` 为接入本 UPM 包的下游业务仓库根目录（其 Unity 子工程路径记作 `<project-root>`，例如 `<consumer-repo>/client`）。

---

## 核心结论

针对「本工程合集工具增多后，是该再做一组轻量 skill 随仓走，还是已有但存在不完善与缺口」，一手源码核查结论拆为两层：

1. **下游消费侧（提供给接入本包的 Unity 工程使用）：不需要重造一套新 skill，也不应叠加单一总控 router skill**（延续 `docs/superpowers/specs/2026-06-25-targeted-agent-skills-design.md:10-12` 结论）。`<pkg-root>/Agent~/skills/` 与 `Agent~/fragments/` 配合 `Editor/U3DAILinker` 已经构成一套完整的「随包走」轻量操作型 skill 体系（4 个 `SKILL.md` 均控制在 52–77 行，长协议下沉 `references/`）。真正阻碍实战落地的不是缺乏新 skill，而是 **5 处具体工程缺口、同步 Bug 与文档陈旧漂移**。
2. **本仓维护侧（开发、测试与发版 `U3D-Dev-Tools-AI` 自身）：确实缺少随仓走的轻量维护者 skill**，同时根 `AGENTS.md` / `CLAUDE.md` 索引滞后，且本机 `<repo-root>/.claude/skills/`（及 `<pkg-root>/.claude/skills/`）混入了 8 个与本包无关的通用美术/策划预设 Junction，反而漏掉了本仓 4 个核心技能中的 3 个。

---

## 一、既有随包轻量技能与 `U3DAILinker` 分发链路现状

### 1.1 `Agent~/` 资产清点与度量

`<pkg-root>/Agent~/` 当前随包分发 **4 个靶向技能** 与 **4 组托管规则片段**（均包含 `SKILL.md`、Python CLI `client.py`、跨 OS `port_resolver.py`、`references/*` 以及全局复制脚本 `install.ps1` / `install.sh`）：

| 目录（相对 `<pkg-root>/Agent~/`） | 文件与职责 | 行数 / 字节 | `description` 长度（上限 260） |
|---|---|---|---|
| `skills/test-runner-mcp/` | `SKILL.md` (`1-55`)、`client.py` (`1-179`)、`port_resolver.py` (`1-467`)、`references/{protocol.md,troubleshooting.md,run-e2e.py}` | `SKILL.md`: 55 行 / 2,782 B | `167` chars (`SKILL.md:3`) |
| `skills/unity-editor-debug-mcp/` | `SKILL.md` (`1-58`)、`client.py` (`1-313`)、`port_resolver.py` (`1-467`)、`references/{api-cookbook.md,manual-verification.md,protocol.md,troubleshooting.md,run-e2e.py}` | `SKILL.md`: 58 行 / 3,257 B | `164` chars (`SKILL.md:3`) |
| `skills/unity-lua-device-debug/` | `SKILL.md` (`1-52`)、`client.py` (`1-339`)、`port_resolver.py` (`1-467`)、`references/{protocol.md,android-adb-forwarding.md}` | `SKILL.md`: 52 行 / 2,418 B | `177` chars (`SKILL.md:3`) |
| `skills/unity-ui-observe/` | `SKILL.md` (`1-77`)、`client.py` (`1-249`)、`evidence.py` (`1-297`)、`port_resolver.py` (`1-467`)、`{act.ps1,shot.ps1}`、`references/{protocol.md,troubleshooting.md}` | `SKILL.md`: 77 行 / 6,134 B | `243` chars (`SKILL.md:3`) |
| `fragments/test-runner-mcp/` | `AGENTS.md` / `CLAUDE.md`（字节完全一致） | 5 行 / 380 B | — |
| `fragments/unity-editor-debug-mcp/` | `AGENTS.md` / `CLAUDE.md`（字节完全一致） | 7 行 / 724 B | — |
| `fragments/unity-lua-device-debug/` | `AGENTS.md` / `CLAUDE.md`（字节完全一致） | 5 行 / 482 B | — |
| `fragments/unity-ui-observe/` | `AGENTS.md` / `CLAUDE.md`（字节完全一致） | 5 行 / 534 B | — |

### 1.2 现有同步与机械门禁机制

- **技能与片段动态发现**：`AgentPackageSourceResolver.Resolve`（`Editor/U3DAILinker/Settings/AgentPackageSourceResolver.cs:50-91`）扫描 `<resolvedPath>/Agent~/skills/*/SKILL.md` 并加载对应 `Agent~/fragments/<skillName>/{CLAUDE.md,AGENTS.md}`。由于 `Registry/stable.json:6-18`（及 `PKG/Registry/stable.json`）登记单一条目 `"id": "u3d-dev-tools-ai"`（`skillDirs.Length > 1`），解析器自动展开为 4 个独立的 `AgentSyncTarget`（`syncToolId = skillName`）。
- **分发与托管块合并**：`AgentSyncOrchestrator.Sync`（`Editor/U3DAILinker/Settings/AgentSyncOrchestrator.cs:31-79`）与 `AgentSyncService`（`Operations/AgentSyncService.cs:51,85-90,138-158`）将技能拷贝到 `<project-root>/.u3d-ai-linker/skills/<skillName>` 并写 `.u3d-ai-owner.json`（含 `SourceRevision` 与内容哈希），随后在 `.claude/skills/<skillName>` 与 `.agents/skills/<skillName>` 创建 Windows Junction 或 POSIX Symlink；同时通过 `FragmentMerger.Merge`（`Agents/FragmentMerger.cs:48-76`）、`ManagedBlockWriter`（`Agents/ManagedBlockWriter.cs:13-15,67-76`）和 `GitignoreBlockWriter`（`Agents/GitignoreBlockWriter.cs:19,84-89`）维护 `AGENTS.md`、`CLAUDE.md` 与 `.gitignore` 中的标记块。
- **既有自动化检查**：
  - `tools/test-agent-skill-shape.py:1-138`：校验 4 个技能目录完备性、`frontmatter.name == skill`、`40 <= len(description) <= 260`、6 步操作循环、8 份 `references/*.md`、`git ls-files` 无已跟踪 `__pycache__/*.pyc`、以及 `install.sh`（纯 LF）/ `install.ps1` 向 `.agents/skills` 与 `.claude/skills` 安装行为。
  - `tools/test-single-package-layout.py:83-95`：校验 `Agent~/skills/<skill>/SKILL.md` 与 `Agent~/fragments/<skill>/{CLAUDE.md,AGENTS.md}` 全部在位。
  - `tools/test-agent-port-resolvers.py:144-155`：校验 4 个技能目录下的 `port_resolver.py` 字节完全一致。

---

## 二、下游消费侧已证实的 5 大缺口与代码/文档缺陷

### C1. 子目录 Unity 工程（`<consumer-repo>/client`）路径错位：CLI 通、Linker 盲

- **Python CLI 已支持嵌套布局**：`port_resolver.py:219-258`（4 个技能共用同字节实现）在 `_resolve_project_root` 中会先沿 `[cwd, *cwd.parents]` 查找，未命中时再向下探测直接子目录（`lines 233-258`），因此从 `<consumer-repo>` 根目录执行 CLI 能自动发现 `<consumer-repo>/client/.u3d-ai-linker/ports.json`。
- **C# `U3DAILinker` 仍写死 `Application.dataPath/..`**：`U3DAILinkerProjectPaths.cs:8-9`、`U3DAILinkerSettingsProvider.cs:1077-1078` 与 `U3DAILinkerBootstrap.cs:84,99-100` 均将 `ProjectRoot` 硬编码为 Unity 工程目录（`<project-root>`），`U3DAILinkerSettings.cs:18-23` 至今**没有实现**此前 2026-12-02 目标工程调研提出的 `AgentRootRelativePath`（该项已在 v0.2.28 实现，见 `docs/consumer-tool-gap-review.md`）。
- **实际后果**：
  1. 在 `<consumer-repo>/client/` 形态工程中，`U3DAILinker` 把 `.claude/skills/*`、`.agents/skills/*`、`AGENTS.md`、`CLAUDE.md` 和根锚定规则（`/.u3d-ai-linker/` 等）全部生成在 `<consumer-repo>/client/` 内部，而 `<consumer-repo>/AGENTS.md` 与 `<consumer-repo>/.claude/skills/` 完全不可见。
  2. 在全新克隆或协作者机器上，若 Agent 从 `<consumer-repo>` 根启动，既扫不到 `client/.claude/skills` 与 `client/.agents/skills`，也不会自动加载 `client/AGENTS.md`；本机之所以常能“跑通”，只是因为曾经手动运行过 `install.ps1:11-26`，在 `<user-home>/.agents/skills` 与 `<user-home>/.claude/skills` 放置了**无版本、不随 `U3DAILinker` 自动更新**的静态全局副本，掩盖了项目级分发断层（且容易与包内版本产生字节漂移）。
  3. 即便读到了 `client/AGENTS.md` 片段，里面的命令写成 `python client.py --project <unity-project-root> ...`，缺少相对 `<consumer-repo>` 的脚本路径（实际位于 `client/.u3d-ai-linker/skills/<skill>/client.py` 或 `client/.claude/skills/<skill>/client.py`）。

### C2. 运行一次 `client.py` 即因 `__pycache__` 导致 Settings 面板误报 `Stale`（代码 Bug）

- `.claude/skills/<skill>` 与 `.agents/skills/<skill>` 的 Junction 直接指向 `.u3d-ai-linker/skills/<skill>`（`AgentSyncOrchestrator.cs:61-65`, `AgentSyncService.cs:140-157`）。
- 任意 Agent 执行 `python client.py ...` 时，`from port_resolver import ...` 会在 `.u3d-ai-linker/skills/<skill>/__pycache__/` 生成 `.pyc` 字节码。
- `ContentHash.OfDirectory`（`Operations/ContentHash.cs:18-26`）遍历全目录却**仅排除 `.u3d-ai-owner.json`**（`lines 22-23`），未忽略 `__pycache__/`、`*.pyc` 与 `*.meta`；`AgentSyncService.CopyTree`（`Operations/AgentSyncService.cs:234-240`）同样全量复制。
- 结果：`AgentSkillStateModel.BuildRow`（`Settings/AgentSkillStateModel.cs:158,184-189`）重算 `generatedHash` 与 `.u3d-ai-owner.json` 中的 `OwnershipHash` 必然不一致，Settings 面板在第一次执行 CLI 后立刻把全部 4 个技能标为 `Stale`；在 Local `file:` 通道下，`PKG/Agent~/skills/*` 本机产生的 `__pycache__` 还会被直接拷贝到下游工程。
- **附带 UI 死状态**：`U3DAILinkerSettingsProvider.cs:81,124,395-396,774` 中的 `_agentStates` 字典从未填充任何数据，导致 `DrawToolList()`（`:156`, `PanelStateModel.cs:158-164`）的 `Agent` 状态列永久显示 `NotApplicable`。

### C3. 缺少包内 per-skill 开关（纯 C# 工程强制挂载 `unity-lua-device-debug`）

- `Registry/stable.json:4-19` 与 `Registry/dev.json:5-20` 仅暴露单一工具 `"id": "u3d-dev-tools-ai"`。`AgentPackageSourceResolver.cs:38,50-78` 只要看到 `"u3d-dev-tools-ai"` 启用，就会无条件同步全部 4 个技能，`DrawAgentSkillsSection`（`U3DAILinkerSettingsProvider.cs:267-287`）未提供单技能停用开关。
- 对纯 C#、零 Lua 的下游项目，每次同步都会把 `unity-lua-device-debug` 链接进 `.claude/skills/` / `.agents/skills/` 并写入 `AGENTS.md` / `CLAUDE.md` 托管块（手动删除 Junction 会被 `AgentSkillStateModel.cs:168-175` 判为 `Missing` 并在下次同步恢复）。`unity-lua-device-debug/SKILL.md:8-10,46-47` 也没有声明“若确认工程无 Lua 宿主应立即跳过”。

### C4. 包内 4 技能间路由断链（单向引用与 `/recompile` 重叠）

- `unity-ui-observe/SKILL.md:9-10,62` 与 `fragments/unity-ui-observe/{AGENTS,CLAUDE}.md:1,4` 均明确声明它与 `unity-editor-debug-mcp` 共用底层服务且应先于截图执行。
- **但反向分流完全缺失**：`unity-editor-debug-mcp/SKILL.md:1-58` 与 `fragments/unity-editor-debug-mcp/{AGENTS,CLAUDE}.md:1-7` 全文没有出现过 `unity-ui-observe` 或 `uGUI` 字样（`:3,23` 仅列出 `Hierarchy, Selection, assets, UI Toolkit, profiler...`）。当 Agent 先通过 `unity-editor-debug-mcp` 入口进入时，没有规则提示把 uGUI 面板遮挡、射线命中与拖拽操作分流给 `unity-ui-observe`。
- 此外，`test-runner-mcp/SKILL.md:26-27` 与 `unity-editor-debug-mcp/SKILL.md:33` 均提供 `/recompile`，但未在片段或 `SKILL.md` 说明“跑测试前优先走 `test-runner-mcp recompile`（带 JobStore 忙闲门禁），纯检查/未装 TestRunner 场景走 `editor-debug`”。

### C5. 托管片段、`references/*.md` 与早期设计稿存在多处陈旧漂移与直接矛盾

1. **`Agent~/fragments/unity-ui-observe/{AGENTS,CLAUDE}.md:1-5` 严重滞后**：仍停留在早期能力描述（`guide`、`snapshot`、`hit --x --y`、`act --id` / `--to X Y`），遗漏了 `v0.2.24`–`v0.2.26` 新增的 `--to-id` / `--to-iid` 语义拖拽、`wait`、`/ui/viewport`、`world --path/--cell` 以及 `evidence.py --snapshot`。
2. **`unity-ui-observe/references/troubleshooting.md:19-21` 与主文档直接矛盾**：`## World-space clicks` 一节仍写着 *“Physics raycasters and world objects are out of scope; `act` cannot click a world object”*，与 `unity-ui-observe/SKILL.md:3,50-58` 及 `unity-ui-observe/references/protocol.md:123-201`（`:163`）支持的物理射线兜底与 `world --path/--cell` 交互完全冲突。
3. **`unity-editor-debug-mcp/references/` 缺口与占位符违规**：
   - `protocol.md:1-152` 仅写 `/invoke`、`/console`、`/batch`、`/ping`，遗漏 `EditorDebugMCP.Route`（`Editor/EditorDebug/EditorDebugMCP.cs:191-230`）实际提供的 `/describe`、`/eval`、`/recompile`、`defer: true`、全部 `/ui/*` 端点与 `Origin` 头拒止（`:151-152`），且 `:149-152` 仅写 legacy 端口回退而未提 `--project` / `.u3d-ai-linker/ports.json`。
   - `manual-verification.md:7,20,29` 残留硬编码路径示例（违反本仓 `AGENTS.md:23` 使用 `<repo-root>` 占位符规范）、裸调 `python client.py ping`、以及旧版本号 `"0.1.0"`（`EditorDebugMCP.cs:22` 实际为 `"0.1.5"`）。
4. **`2026-06-25` 设计稿（`docs/superpowers/specs/2026-06-25-targeted-agent-skills-design.md`）与现状主要偏差**：
   - 技能由 3 个扩为 4 个（增加 `unity-ui-observe`）；
   - `/eval` 从“默认关闭 / Step 6 禁用”（`:198-200`）已在 `v0.2.20` 改为 `c_AllowEval = true`（`EditorDebugMCP.cs:23-25`，作为受限单行读取前端）；
   - `DrawAgentSkillsSection`（`U3DAILinkerSettingsProvider.cs:255-287`）省略了设计稿 `:264-278` 要求的 UI 内版本号/git hash 与源/生成路径展示（仅输出到剪贴板诊断报告 `:821-830,920-936`），而 `Sync Agent Skills` / `Repair Skill Links` 按钮在 `:292-299` 与 `:348-353` 重复渲染，且 `Repair Skill Links`（`:538-541`）实际直接转发给全量 `RequestSyncAgents()`。
   - **潜在跨包扩展陷阱**：虽然 `AgentPackageSourceResolver` 循环读取 Registry，但 `TryLoadBundledRegistry`（`U3DAILinkerSettingsProvider.cs:958-960`）、`RegistryValidator`（`com.sputnicyoji.*` 前缀限制，`RegistryValidator.cs:66-69,112-116`）、`ToolUrlBuilder`（写死单一 GitHub URL，`ToolUrlBuilder.cs:8`）以及 1-skill 包 `syncToolId`（`AgentPackageSourceResolver.cs:61` 用 `entry.Id` 而 `AgentSkillStateModel.cs:97,144-149` 按 `skillName` 比对引发假 `Conflict`）目前都锁定了本仓库单包模式。

---

## 三、本仓维护侧（`<repo-root>` 自身）的缺口与环境污染

### M1. 缺少随仓跟踪的轻量维护者 Skill 与统一门禁/发版脚本

目前本仓迭代测试与发版依赖多条未串联的手工仪式，仓库内没有任何维护者 skill 约束它们：
- **跨文件同步**：改 `port_resolver.py` 需手动跑 `tools/sync-agent-port-resolver.py` 并运行 `tools/test-agent-port-resolvers.py` 才能保证 4 份解析器同步。
- **测试套件覆盖面未收口**：`tools/` 下有 9 个 `test-*.py` 脚本，但 `AGENTS.md:30-34` 与 `README.md:183-191` 仅提及 `test-single-package-layout.py`；`AGENTS.md:33` 与 `tools/run-editmode.ps1:22-24` 注释还漏列了真实存在的 `TestProjects/editor-core`（此外还有 `tools/run-playmode.ps1:1-193`）。
- **7 文件锁步发版全靠记忆**：对照提交 `36affba`（`v0.2.26`）与 `e3ba5cb`（`v0.2.27`），每次发版都必须手工同步修改 `(1) PKG/package.json`、`(2) Registry/stable.json`、`(3) PKG/Registry/stable.json`、`(4) Registry/dev.json`（40 位功能提交 SHA）、`(5) PKG/Registry/dev.json`、`(6) README.md:20`、`(7) changelog.md`，用 GitHub noreply 邮箱提交并打 annotated tag `u3d-dev-tools-ai-vX.Y.Z`，同时还需重跑 4 个 `install.ps1`/`install.sh` 刷新全局副本。
- **发版校验脚本缺口**：`tools/check-u3d-linker-stable.ps1:1-67` 目前只检查 `stable.json` 双份一致与 tag 存在，未校验 `Registry/dev.json` 与 `PKG/Registry/dev.json` 字节一致、未检查 `dev.json` 的 `revision` SHA 合法性、也未校验 `README.md:20` 与 `changelog.md` 版本号是否同步更新。

### M2. 根 `AGENTS.md` / `CLAUDE.md` 手写失步

- `<repo-root>/AGENTS.md`（`1-63`）与 `<repo-root>/CLAUDE.md`（`1-53`）未使用托管块，`CLAUDE.md:30-37` 漏掉了 `AGENTS.md:24-25` 的双 `Registry` 同步规则与 `unity-ui-observe` 端口信息；两文件中的 `## Agent skills`（`AGENTS.md:51-63`, `CLAUDE.md:41-53`）仅索引了 `docs/agents/{issue-tracker,triage-labels,domain}.md`（且 `GLOSSARY.md` 与 `docs/adr/` 尚未创建），完全没有索引本包自身的 4 个技能与本地校验/发版约定。

### M3. 本机 `.claude/skills` 与 `<pkg-root>/.claude/skills` 的预设污染

- `.gitignore:25-26` 将所有深度的 `.agents/` 与 `.claude/` 一律忽略。
- 本机实查显示，`<repo-root>/.claude/skills/` 与 `<pkg-root>/.claude/skills/` 两处同时存在一份内容与时间戳完全相同的 8 个通用游戏预设 Junction（包含 `char-cutout`、`char-halfbody`、`game-design-core`、`game-ui-design`、`grfal-api`、`tripo-prop` 等与 Unity 自动化工具集完全无关的美术/策划 skill），而本仓 4 个核心技能里只有 `unity-ui-observe` 在列（且指向用户全局副本而非 `<pkg-root>/Agent~/skills/`），**`test-runner-mcp`、`unity-editor-debug-mcp`、`unity-lua-device-debug` 全部缺失**。
- 更隐蔽的问题是：当下游以 Local `file:` 通道挂载 `<pkg-root>` 时，`<pkg-root>/.claude/` 这个本地残留目录也会暴露在包目录树中。

---

## 四、演进与落地方案建议（最小收敛、不造重轮子）

严格局限在 `U3D-Dev-Tools-AI` 范围内，建议按 **P0 -> P1 -> P2** 顺序补齐，而非另起炉灶重写一批消费侧 skill：

1. **P0 — 修补现有 `Agent~` 文档与 `U3DAILinker` 同步 Bug（不新增 skill）**
   - `ContentHash.OfDirectory` 与 `AgentSyncService.CopyTree` 过滤 `__pycache__/`、`*.pyc`、`*.meta`，解决“运行一次 `client.py` 就永久变 `Stale`”问题；清理 `_agentStates` 死状态与 Settings UI 重复按钮。
   - 更新 `Agent~/fragments/unity-ui-observe/{AGENTS,CLAUDE}.md` 补齐 `--to-id`、`wait`、`viewport`、`world`、`evidence.py`；在 `unity-editor-debug-mcp` 的 `SKILL.md` 与 fragment 补上向 `unity-ui-observe` 的反向分流指引，并清理 `references/troubleshooting.md`、`protocol.md`、`manual-verification.md` 的矛盾与陈旧字段。

2. **P1 — 补齐子目录工程分发与 per-skill 裁剪（不新增 skill）**
   - 在 `U3DAILinkerSettings` 增加相对路径配置 `AgentRootRelativePath`（默认 `"."`，子目录工程如 `client/` 可配为 `".."`，校验禁止绝对路径）与 `DisabledSkillIds`（允许纯 C# 项目屏蔽 `unity-lua-device-debug` 的链接与片段注入）；当 `AgentRootRelativePath != "."` 时，托管片段直接生成相对外层仓库根的 `client.py` 路径，消除对全局静态 `install.ps1` 副本的隐式依赖。

3. **P2 — 为 `U3D-Dev-Tools-AI` 本仓补 1 个随仓轻量维护 Skill + 校验脚本收口（唯一需要新增的随仓 skill）**
   - 清理本机 `<repo-root>/.claude/skills/` 与 `<pkg-root>/.claude/` 中的无关美术预设 Junction。
   - 在仓库内（如 `tools/` 旁或通过 `.gitignore` 精准放行 `.agents/skills/<maintainer-skill>/`）放 **1 个** 50 行以内的维护者轻量 skill（覆盖：`port_resolver` 同步、9 个 Python 契约单测 + 5 个 `TestProjects` EditMode/PlayMode 门禁、双 `Registry` 校验、`changelog`/`package.json` 7 文件锁步发版及公开仓 GitHub noreply 署名约束），同时把 `check-u3d-linker-stable.ps1` 补全为同时校验 `dev.json`、`README.md` 与 `changelog.md`，并对齐 `<repo-root>/AGENTS.md` 与 `CLAUDE.md`。
