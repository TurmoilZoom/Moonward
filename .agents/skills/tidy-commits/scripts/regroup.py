"""按分组方案合并未推送的提交。只操作 git 对象，不检出文件，不动工作区和暂存区。

用法：
  python regroup.py <plan.json>            试算：重放、核对，输出新提交号，不改分支
  python regroup.py <plan.json> --apply    核对通过后建备份分支，再移动分支

plan.json（UTF-8）：
  {
    "branch": "rebase/develop",
    "base": "origin/rebase/develop",
    "groups": [
      {"commits": ["99651a13", "2ecb88f6"], "message": "feat: 标题\n\n- 正文"},
      {"commits": ["ecebff65"]}
    ]
  }
groups 按合并后的先后顺序写；只有一个提交的组不写 message 时沿用原信息。
"""
import json
import os
import re
import subprocess
import sys

sys.stdout.reconfigure(encoding="utf-8")


def git(*args, stdin=None, env=None, check=True):
    """运行 git，返回 (退出码, 标准输出)；check 为真时失败即退出。"""
    p = subprocess.run(["git", *args], input=stdin, capture_output=True, encoding="utf-8",
                       env={**os.environ, **(env or {})})
    if check and p.returncode != 0:
        sys.exit(f"git {' '.join(args)} 失败：\n{p.stdout}{p.stderr}")
    return p.returncode, p.stdout.strip()


def rev(name):
    return git("rev-parse", "--verify", name)[1]


def short(commit):
    return git("rev-parse", "--short=8", commit)[1]


def subject(commit):
    return git("log", "-1", "--format=%s", commit)[1]


def main():
    args = [a for a in sys.argv[1:] if a != "--apply"]
    apply = "--apply" in sys.argv[1:]
    if len(args) != 1:
        sys.exit(__doc__)
    with open(args[0], encoding="utf-8-sig") as f:
        plan = json.load(f)

    ref = f"refs/heads/{plan['branch']}"
    old_head, base = rev(ref), rev(plan["base"] + "^{commit}")
    if git("merge-base", base, old_head)[1] != base:
        sys.exit(f"{plan['base']} 不是 {plan['branch']} 的祖先：远程有本地没有的提交，先处理分叉")
    if git("rev-list", "--merges", f"{base}..{old_head}")[1]:
        sys.exit("范围内有合并提交，脚本只处理线性历史")

    pending = git("rev-list", "--reverse", f"{base}..{old_head}")[1].split()
    groups = [[rev(c + "^{commit}") for c in g["commits"]] for g in plan["groups"]]
    listed = [c for g in groups for c in g]
    if sorted(listed) != sorted(pending):
        missing = [f"{short(c)} {subject(c)}" for c in pending if c not in listed]
        extra = [f"{short(c)} {subject(c)}" for c in listed if c not in pending]
        sys.exit(f"方案与 {plan['base']}..{plan['branch']} 对不上（也可能有重复）\n漏掉：{missing}\n多出：{extra}")

    # 改写已发布的提交会造成分叉，也会让 tag 指向不在分支上的提交
    for c in pending:
        if published := git("for-each-ref", "--contains", c, "--format=%(refname:short)", "refs/remotes", "refs/tags")[1]:
            sys.exit(f"{short(c)} {subject(c)} 已在 {published.split()} 里，不能改写")

    parent, result = base, []
    for spec, commits in zip(plan["groups"], groups):
        message = spec.get("message")
        if not message:
            if len(commits) > 1:
                sys.exit(f"{[short(c) for c in commits]} 合并后需要 message")
            message = git("log", "-1", "--format=%B", commits[0])[1]
        tip = parent
        for c in commits:
            code, out = git("merge-tree", "--write-tree", "--name-only", f"--merge-base={c}^", tip, c, check=False)
            if code != 0:
                sys.exit(f"重放 {short(c)} {subject(c)} 时冲突，换一下组的先后顺序：\n{out}")
            tip = git("commit-tree", out.split()[0], "-p", tip, "-m", "tmp")[1]
        name, mail, date = git("log", "-1", "--format=%an%n%ae%n%aI", commits[-1])[1].split("\n")
        parent = git("commit-tree", tip + "^{tree}", "-p", parent, "-F", "-", stdin=message.strip() + "\n",
                     env={"GIT_AUTHOR_NAME": name, "GIT_AUTHOR_EMAIL": mail, "GIT_AUTHOR_DATE": date})[1]
        result.append((commits, parent))

    if rev(parent + "^{tree}") != rev(old_head + "^{tree}"):
        sys.exit(f"合并后的代码与原来不同，已放弃。差异：git diff {old_head} {parent}")

    print(f"{len(pending)} 个提交 → {len(result)} 个，代码树与合并前一致（{short(old_head)} → {short(parent)}）")
    for commits, new in result:
        print(f"{'、'.join(short(c) for c in commits)} → {short(new)}  {subject(new)}")
    if not apply:
        print("以上是试算，分支没有改动；加 --apply 生效")
        return

    prefix = f"backup/{plan['branch'].split('/')[-1]}-before-squash"
    used = git("for-each-ref", "--format=%(refname:short)", "refs/heads/backup")[1].split()
    # 接在最大编号后面，编号顺序就是时间顺序；第一次的备份没有编号
    numbers = [int(b.removeprefix(prefix).lstrip("-") or 1) for b in used if re.fullmatch(re.escape(prefix) + r"(-\d+)?", b)]
    backup = f"{prefix}-{max(numbers, default=0) + 1}"
    git("branch", backup, old_head)
    # 带旧值更新：期间有别的会话提交过就会失败，不会盖掉对方的提交
    git("update-ref", "-m", "tidy-commits: 合并同类提交", ref, parent, old_head)
    print(f"{plan['branch']} 已移到 {short(parent)}，合并前的状态在 {backup}")


if __name__ == "__main__":
    main()
