"""盘点附加工作树：哪些可以直接删，哪些里面有别处没有的内容。只读，不删除任何东西。

用法：python worktrees.py [--db <安装版 StarwardDatabase.db>]
给出 --db 时，把各工作树 Debug 数据库的副本与它逐表比较，列出安装版没有的记录数。
"""
import os
import shutil
import sqlite3
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")

TARGET = "rebase/develop"
# 长期工作树，永远不删
KEEP = {"gh-pages", "metadata"}
# 不算用户记录：SQLite 自带的表、Debug 版自己的设置、键值缓存、会重新下载的物品名
SKIP_TABLES = {"sqlite_sequence", "sqlite_stat1", "sqlite_stat4", "Setting", "KVT", "GachaItemName"}
# bin/obj 之外的被忽略文件里，这些目录是工具缓存
CACHE_DIRS = {"bin", "obj", ".vs", "node_modules", "dist"}


def git(*args, cwd=None):
    p = subprocess.run(["git", *args], cwd=cwd, capture_output=True, encoding="utf-8", errors="replace")
    return p.returncode, p.stdout.rstrip("\n")


def copy_db(db, temp):
    """把数据库复制到 temp 下的新目录并返回副本路径：直接打开 WAL 模式的数据库会改动原文件。"""
    folder = Path(tempfile.mkdtemp(dir=temp))
    for suffix in ("", "-wal"):
        if Path(f"{db}{suffix}").exists():
            shutil.copy2(f"{db}{suffix}", folder / f"db{suffix}")
    return folder / "db"


def extra_rows(db, installed, temp):
    """返回 {表名: 安装版没有的行数}，按主键比较；没有主键的表比较整行。"""
    con = sqlite3.connect(copy_db(db, temp))
    con.execute("ATTACH ? AS inst", (str(installed),))
    found = {}
    for (table,) in con.execute("SELECT name FROM main.sqlite_master WHERE type='table'").fetchall():
        if table in SKIP_TABLES:
            continue
        info = con.execute(f'PRAGMA main.table_info("{table}")').fetchall()
        theirs = {r[1] for r in con.execute(f'PRAGMA inst.table_info("{table}")')}
        keys = [r[1] for r in info if r[5]] or [r[1] for r in info]
        if not theirs:
            count = con.execute(f'SELECT COUNT(*) FROM main."{table}"').fetchone()[0]
        else:
            cols = ",".join(f'"{k}"' for k in keys if k in theirs)
            count = con.execute(f'SELECT COUNT(*) FROM (SELECT {cols} FROM main."{table}" '
                                f'EXCEPT SELECT {cols} FROM inst."{table}")').fetchone()[0]
        if count:
            found[table] = count
    con.close()
    return found


def inspect(path, branch, head, refs, installed, temp):
    """返回 (名称, 说明行列表, 不能直接删的原因列表)。"""
    path, notes, reasons = Path(path), [], []
    _, last = git("log", "-1", "--format=%h %ad %s", "--date=format:%m-%d %H:%M", head)
    notes.append(f"{branch or '游离 HEAD'}  {last}")
    if path.name in KEEP:
        return path.name, notes, ["长期工作树"]

    # 合并过的提交在现行分支上是新的提交号，所以备份分支也算；变基过的用补丁内容比
    if not any(git("merge-base", "--is-ancestor", head, r)[0] == 0 for r in refs):
        _, cherry = git("cherry", TARGET, head)
        lost = [line[2:10] for line in cherry.splitlines() if line.startswith("+")]
        if lost:
            reasons.append(f"有 {len(lost)} 个提交在 {TARGET} 里找不到相同改动：{' '.join(lost)}")
    if status := git("status", "--short", cwd=path)[1]:
        reasons.append("有未提交的改动：" + "；".join(s.strip() for s in status.splitlines()[:8]))

    _, ignored = git("ls-files", "--others", "--ignored", "--exclude-standard", cwd=path)
    files = ignored.splitlines()
    if loose := [f for f in files if not CACHE_DIRS & set(Path(f).parts[:-1])]:
        reasons.append("编译输出之外还有被忽略的文件：" + "；".join(loose[:8]))
    for f in files:
        if not f.endswith("StarwardDatabase.db"):
            continue
        if not installed:
            reasons.append(f"有 Debug 数据库 {f}，加 --db 与安装版比较")
        elif rows := extra_rows(path / f, installed, temp):
            reasons.append("Debug 数据库里有安装版没有的记录：" + "、".join(f"{t} {n}" for t, n in rows.items()))
        else:
            notes.append("Debug 数据库的记录安装版都有")
    return path.name, notes, reasons


def main():
    args = sys.argv[1:]
    if args and (len(args) != 2 or args[0] != "--db"):
        sys.exit(__doc__)

    trees, cur = [], {}
    for line in git("worktree", "list", "--porcelain")[1].splitlines() + [""]:
        if line:
            key, _, value = line.partition(" ")
            cur[key] = value
        elif cur:
            trees.append(cur)
            cur = {}
    _, backups = git("for-each-ref", "--format=%(refname)", "refs/heads/backup")
    refs = [f"refs/heads/{TARGET}", *backups.splitlines()]

    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as temp:
        temp = Path(temp)
        installed = copy_db(args[1], temp) if args else None
        if installed:
            # 先把 WAL 并进副本，后面多个线程同时读才不会互相锁住
            con = sqlite3.connect(installed)
            con.execute("PRAGMA journal_mode=DELETE").fetchone()
            con.close()
        # 第一个是主工作区
        with ThreadPoolExecutor(min(8, os.cpu_count() or 4)) as pool:
            jobs = [pool.submit(inspect, t["worktree"], t.get("branch", "").removeprefix("refs/heads/"),
                                t["HEAD"], refs, installed, temp) for t in trees[1:]]
            for name, notes, reasons in (j.result() for j in jobs):
                print(f"[{'保留' if reasons else '可删'}] {name}")
                for line in notes + reasons:
                    print(f"    {line}")


if __name__ == "__main__":
    main()
