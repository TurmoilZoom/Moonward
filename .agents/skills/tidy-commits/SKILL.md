---
name: tidy-commits
description: >
  把本地未推送的同类提交合并成一个，并清理已经用完的 git 工作树；合并前后代码完全一致，
  不动工作区和暂存区，不推送。
  Use when the user runs /tidy-commits, or asks to 合并同类提交、整理提交、压缩提交、squash 本地提交、
  清理工作树、删除无用的工作树 / worktree.
---

# Tidy Commits（合并同类提交 + 清理工作树）

用户只要求其中一半时，只做那一半。两半都做时**先合并提交，再删工作树**：待删的工作树正好用来编译中间提交。

## 边界

- 只改写**未推送、未打 tag** 的提交。已推送的不改，因此从不需要 `--force`。
- 只移动本地分支，**不推送**；推送用 `/commit-push`。
- 工作树删除后，**分支和备份分支都保留**；用户要求时才删分支。
- 有别处没有的内容时不删，列给用户决定。

## 1. 盘点

```powershell
git fetch origin rebase/develop
git status -sb
git worktree list
git stash list
git log --reverse --stat --format='%n%h %ad %s%n%b' --date=short origin/rebase/develop..HEAD
```

- 落后于 `origin/rebase/develop` 时先处理分叉，不要直接合并。
- 看有没有别的会话正在同一分支上提交。脚本移动分支时会校验旧值，对方刚提交过就会失败，不会盖掉；失败后重新盘点。

## 2. 定分组

按「用户看到的同一个功能」分组，读提交内容判断，不只看标题。

| 情况 | 处理 |
|------|------|
| 同一功能的新增、后续改进，以及对这些未发布内容的修复 | 合成一个。性能监控面板的提交用户明确要求合成一个 |
| 修复的是**已发布**版本里的问题 | 单独保留，发布说明要单独写 |
| 移除旧功能与新增功能 | 分开，即使在同一个页面 |
| 只是改到同一批文件（如 `Lang.*.resx`） | 不算同类 |

拿不准就分开。不必先问用户分组是否合适：有备份分支，在汇报里列出新旧对照即可。

合并后的提交信息：

- 类型和标题写合并后的结果，格式见 `commit-push` skill。同组里有 `feat` 就用 `feat`。
- 正文写**最终状态**：保留各提交里的原因、限制和坑，去掉中途改掉的做法，以及只在这批未推送提交之间出现又修好的问题。内容多时按「显示：」「样式：」分段。
- 不加 `Co-Authored-By`，不引用其他仓库的 issue / PR。

## 3. 合并

把方案写成 `plan.json`（放在临时目录，不要放进仓库），格式见 `scripts/regroup.py` 开头。先试算，再生效：

```powershell
python .agents/skills/tidy-commits/scripts/regroup.py <plan.json>
python .agents/skills/tidy-commits/scripts/regroup.py <plan.json> --apply
```

脚本在 git 对象上重放提交，核对最终代码树与合并前相同，建备份分支 `backup/develop-before-squash-N`，再移动分支。代码树没变，所以有未提交或已暂存的改动也能运行，并且不会影响它们。不要改用 `git rebase -i`（需要交互编辑器）或 `git reset --soft`（会混进暂存区的改动）。

- **报冲突**：调整组的先后顺序再试。让大部分提交留在原位，只把要并入的那几个往后挪；把跨度最大的一组放到最后通常就行。
- **顺序变过**：被挪动的提交之间形成了从没编译过的中间状态。在 `--apply` 之前，用试算输出的新提交号逐个编译并跑测试。

  ```powershell
  # 在一个即将删除的干净工作树里（没有就新建一个，见 .agents/rules/worktree.md）
  git checkout --detach <新提交号>
  dotnet build src/Starward/Starward.csproj -c Debug -p:Platform=x64
  dotnet test tests/Starward.Tests/Starward.Tests.csproj
  ```

  几个提交可以在不同工作树里同时编译，一次最多 3 个，加 `-m:4`。`--apply` 会重新生成提交号，内容与试算的相同。

生效后确认 `git status` 与合并前相同，并在主工作区编译一次。

## 4. 清理工作树

```powershell
python .agents/skills/tidy-commits/scripts/worktrees.py --db <安装版数据目录>\StarwardDatabase.db
```

脚本只读，逐个标出「可删」或「保留」和原因。安装版的数据目录记在注册表 `HKCU\Software\Moonward` 的 `UserDataFolder`。

- **可删**：提交都已并入日常分支或备份分支，没有未提交的改动，也没有安装版缺少的数据。再确认没有程序在用（进程路径或命令行含 `Starward.worktrees`），然后删除：

  ```powershell
  git worktree remove ../Starward.worktrees/<name>
  ```

  **不加 `--force`**：git 拒绝说明盘点后又有了改动，回头再看。
- **保留**：先看清里面是什么，再连同原因一起问用户，不要自行删除。
  - 「找不到相同改动」的提交可能是改写过才合入的，用标题在 `rebase/develop` 里搜一下，把结果告诉用户。
  - Debug 数据库的记录数是按主键比较的，说明安装版没有这些记录，不代表用户需要它们。
- `gh-pages`、`metadata` 是长期工作树，永远不删。
- 不要手动删目录。目录已经没了、只剩登记时，用 `git worktree prune`。

## 5. 汇报

- 合并前后的提交数，新旧提交号对照。
- 备份分支名，以及撤销方法：`git update-ref refs/heads/rebase/develop <备份分支> <当前提交>`。之后又有新提交时不能这样撤销。
- 删掉的工作树；保留的逐个写原因，请用户决定。
- 哪些提交编译和测试过。
- 尚未推送。

有持久记忆的助手：把新旧提交号对照写进记忆，旧记录里的提交号才能换算。
