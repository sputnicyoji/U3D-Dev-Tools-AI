# 0.3.0 发版前交接

更新：2026-12-22（macOS 侧）。给在 Windows 上接手的人或 agent。**打 0.3.0 tag 之前删掉本文件。**

仓库是公开的：回填结果时不要写消费工程的名字、本机绝对路径、设备号、密钥。

## 现状

- 待验证的代码在 `release/0.3.0-rc`。它等于 `origin/main`（v0.2.28 加一个文档提交）和 0.3.0 开发线的合并结果，并包含后续修复。
- `main` 和 tag 都没有推 0.3.0 的内容，`package.json` 仍是 `0.2.28`。
- macOS 上已通过（Unity 2022.3.62f3c1 和 6000.3.13f1）：EditMode 704 个 0 失败，PlayMode 5/5，agent sync 端到端，四个服务的实际调用。
- **Windows 上什么都没跑过**，这就是现在要做的事。
- 改了什么、哪些不兼容：看 `changelog.md` 的 Unreleased。

## Windows 检查清单

在仓库根目录执行。`<Unity>` 是 `Unity.exe` 的完整路径，带空格要加引号。

```bash
git fetch origin
git switch release/0.3.0-rc
git pull --ff-only
```

| # | 做什么 | 预期 | 结果 |
|---|---|---|---|
| 1 | `python tools/verify-repo.py` | 退出码 0 | 通过（exit 0：28 个 `.py`、10 个 `.json`、12 个 `test-*.py` 全过） |
| 2 | `python tools/run-editmode.py --project editor-debug --editor-version 2022.3.62f3c1 --unity <Unity>` | 退出码 0，`total=704 failed=0`，`all green` | 通过（2022.3.62f3c1：exit 0，`total=704 passed=693 failed=0 skipped=11`；6000.3.13f1：exit 0，`total=704 passed=693 failed=0 skipped=11`） |
| 3 | 同上，加 `--mode PlayMode` | 退出码 0，5/5 | 通过（2022.3.62f3c1：exit 0，5/5；6000.3.13f1：exit 0，5/5） |
| 4 | `python "Packages/com.sputnicyoji.u3d-dev-tools-ai/Agent~/install_skills.py" --home skills-test`，连跑两次 | 两次都成功；`skills-test` 下 `.agents/skills` 和 `.claude/skills` 各 4 个 skill。测完删掉 `skills-test` | 通过（两次均 exit 0，双目录各 4 个 skill 齐全，`skills-test` 已删） |
| 5 | Linker 同步，见下 | junction 正确，`CLAUDE.md` 不变 | 通过（2022.3.62f3c1 隔离 worktree：`e82f61f` 解析与 Sync 成功，`.claude/skills` 与 `.agents/skills` 下 3 个启用项均为指向 `<project-root>\.u3d-ai-linker\skills\<name>` 的 `<JUNCTION>`，禁用项未出现；二次同步 `status`/`diff` 幂等；单行 `@AGENTS.md` `CLAUDE.md` SHA-256 零字节变化，`AGENTS.md` 手写段保留；另原 3 行 `CLAUDE.md` 保留手写行并追加托管块） |
| 6 | 服务和请求守卫，见下 | 全部符合 | 通过（同步客户端 `ping`/`recompile`/`list-tests`/`eval`/`snapshot` 全通，重载后换新 `instanceId` 无 traceback；`Origin` 头 `ping` 返回 `403`，`GET /recompile` 返回 `400` 且未重编译；Scene 聚焦态 `viewport --size 1080 2400` 返回 `1080x2400` 并 `reset` 恢复 `886x1920`，注：`ShowTab()` 未改 `focusedWindow` 的 `SceneView`，tab 视觉前置待人工顺手一眼确认） |

第 2 步显示 `RESULT: Skipped:Ignored`、跳过约 11 个是正常的：2 个 `[Explicit]`，8 个 POSIX symlink 测试，1 个需要 Game 视图的测试。

机器上装了 6000.3 的话，第 2、3 步换版本号和路径再跑一遍。

### 第 5 步：Linker 同步（最重要，junction 只有 Windows 能测）

用一个真实消费工程，在**单独的分支或 worktree** 里做，因为同步会改它的 `AGENTS.md`。

1. 把 `Packages/manifest.json` 里本包的 `#u3d-dev-tools-ai-v0.2.28` 改成 `#release/0.3.0-rc`。以前拉过旧 rc 的，再删掉 `Packages/packages-lock.json` 里 `com.sputnicyoji.u3d-dev-tools-ai` 那一段，否则 Unity 会停在旧提交上。
2. 打开工程，进 **Project Settings > U3D Dev Tools AI**，点 `Sync Agent Skills`。Console 应出现 `[U3DAILinker] Sync Agent Skills succeeded`。
3. 在 agent 根目录（`AgentRootRelativePath` 指向的目录）跑 `cmd /c dir /AL .claude\skills` 和 `cmd /c dir /AL .agents\skills`：
   - 每个启用的 skill 都是 `<JUNCTION>`，指向 `<project-root>\.u3d-ai-linker\skills\<name>`；
   - `DisabledSkillIds` 里禁用的 skill 不出现。
4. 只含一行 `@AGENTS.md` 的 `CLAUDE.md` 应当一个字节都没变；`AGENTS.md` 里手写的内容还在。
5. 再点一次同步，`git status` 不应出现新的变化。

### 第 6 步：服务和守卫

保持上一步的编辑器开着，用**这次同步出来的**客户端，在 agent 根目录执行。`<project>` 是 Unity 工程目录。

```bash
python .agents/skills/test-runner-mcp/client.py --project <project> ping
python .agents/skills/test-runner-mcp/client.py --project <project> recompile
python .agents/skills/test-runner-mcp/client.py --project <project> list-tests
python .agents/skills/unity-editor-debug-mcp/client.py --project <project> eval --code "UnityEngine.Application.unityVersion"
python .agents/skills/unity-ui-observe/client.py --project <project> snapshot
```

- `recompile` 之后马上发请求，得到一条 JSON 错误（提示编辑器在重载）是正常的；`ping` 到新的 `instanceId` 再继续。不应出现 Python traceback。
- 不进 Play，把 Game 标签页藏到 Scene 后面，跑 `viewport --size 1080 2400`：返回的 `screen` 应为 1080x2400，Game 标签页自动切到前面。再跑 `viewport --reset` 恢复。
- 守卫，`<port>` 取 test-runner `ping` 返回的端口：
  - `curl.exe -i -H "Origin: http://evil.example" http://127.0.0.1:<port>/ping` 返回 403；
  - `curl.exe -i http://127.0.0.1:<port>/recompile` 返回 400，并且编辑器没有重编译。

## 遇到问题

- 先记下命令、完整输出、Unity 版本，写进上表的「结果」列。
- 要改代码就从 rc 开新分支，改完重跑第 1 到 3 步。
- Unity 2022.3 偶尔在退出时卡死。`run-editmode.py` 会在结果写完后自动结束它，不是测试失败。
- **不要推 `main`，不要打 tag，不要强推。** 发版要维护者明确同意。

## 清单全过之后：发版

步骤以 `.agents/skills/u3d-dev-tools-maintainer/SKILL.md` 的 Release checklist 为准。这次另外注意：

1. 用 Claude Code 和 Codex 各确认一次，同步出来的 skill 能被加载。**Windows 已验证（2026-12-22，隔离探针仓库，NTFS `<JUNCTION>` 指向 `client\.u3d-ai-linker\skills\<name>`）：**
   - Claude Code `2.1.355`：启动 `system.init` 发现并可用 `Skill` 工具加载 `.claude/skills` 下的 `<JUNCTION>` skill（`junc-claude-only` 与改名加 canary 的 `unity-ui-observe` 副本），禁用全部文件/Shell 工具后仍准确返回正文 token；未发现 `.agents/skills` 专属项。
   - Codex `0.179.0`：零工具调用时目录已列出 `.agents/skills` 下的 `<JUNCTION>` skill（`junc-agents-only` 与 `unity-ui-observe` 副本，未列出 `.claude/skills` 专属项），随后可按 `.agents/skills/<name>/SKILL.md` 读取并准确返回描述与正文 token。
   - 另注：本次探针用 `mklink /J`（同 `IO_REPARSE_TAG_MOUNT_POINT`）；macOS 侧仍可按需复核一次符号链接加载。
2. 删掉本文件。
3. 版本号是 `0.3.0`，因为有不兼容改动。`changelog.md` 的 Unreleased 改成 `## [0.3.0] - <日期>`。
4. 提交用 GitHub noreply 身份。
5. 发版后，消费工程要重新 `Sync Agent Skills`：旧客户端用 GET 调 `/recompile`，新版本会返回 400。

## 已知但不在 0.3.0 里

- 没有实测：通过 HTTP 操作世界物体（需要注册了 `IScriptedPointer` 的真实游戏）；Linux。
- Unity 6000.4 及以上没验证；6000.5 已知编译不过，要先把 `InstanceID` 迁到 `EntityId`。
- UI 接口的拒绝格式不统一：未进 Play 是 `ok:true` 加 `reason`，暂停或超时是 `ok:false`。
- Lua 服务没有 token 鉴权，和 Lua 白盒（`docs/lua-runtime-whitebox.md`）一起设计。
- `/console` 会原样返回日志。编辑器如果从带密钥的终端启动，日志里可能有环境变量，读之前留意。

背景资料：`docs/research/2026-11-28-tooling-review-unity6.md`（审查和实测），`docs/research/2026-12-22-consumer-strengthening-review.md`（消费工程视角，以及为什么不加新功能）。
