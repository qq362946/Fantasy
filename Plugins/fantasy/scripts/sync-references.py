#!/usr/bin/env python3
"""从仓库的 Docs/ 重新生成 fantasy skill 的 references/。

文档是唯一的内容来源，references 只是它的副本：改文档，再运行这个脚本，不要手改 references。

    python3 Plugins/fantasy/scripts/sync-references.py

做的事：
  - 按 DOCS 表把每篇文档复制成 references/<名字>.md；
  - 文档之间的链接改成 references 里的文件名（保留 #锚点）；
  - 指向仓库其他位置（Demo/、Tests/、Docs/README.md、目录）的相对链接，改成纯文本，skill 安装到别处后这些路径不存在；
  - 每个文件开头加一行来源说明。
"""

import re
import sys
from pathlib import Path

PLUGIN = Path(__file__).resolve().parent.parent
REPO = PLUGIN.parent.parent
DOCS = REPO / "Docs"
OUT = PLUGIN / "skills" / "fantasy" / "references"

# 文档路径（相对 Docs/）→ references 里的文件名
DOC_NAMES = {
    "00-Installation/01-Package.md": "install-package.md",
    "00-Installation/02-Source.md": "install-source.md",
    "01-Startup/01-Server.md": "startup-server.md",
    "01-Startup/02-DotNetClient.md": "startup-dotnet-client.md",
    "01-Startup/03-Unity.md": "startup-unity.md",
    "02-Server/01-Configuration.md": "configuration.md",
    "02-Server/02-CommandLine.md": "command-line.md",
    "02-Server/03-SceneAndLifecycle.md": "scene-lifecycle.md",
    "02-Server/04-Logging.md": "logging.md",
    "02-Server/05-Database.md": "database.md",
    "03-Networking/01-Protocol.md": "protocol.md",
    "03-Networking/02-ProtocolExport.md": "protocol-export.md",
    "03-Networking/03-Session.md": "session.md",
    "03-Networking/04-MessageHandler.md": "message-handler.md",
    "03-Networking/05-InnerMessaging.md": "inner-messaging.md",
    "03-Networking/06-Roaming.md": "roaming.md",
    "03-Networking/07-Http.md": "http.md",
    "03-Networking/08-ClientMessage.md": "client-message.md",
    "04-CoreSystems/01-Entity.md": "entity.md",
    "04-CoreSystems/02-Event.md": "event.md",
    "04-CoreSystems/03-EventAwaiter.md": "event-awaiter.md",
    "04-CoreSystems/04-Timer.md": "timer.md",
    "04-CoreSystems/05-FTask.md": "ftask.md",
    "04-CoreSystems/06-CoroutineLock.md": "coroutine-lock.md",
    "04-CoreSystems/07-ObjectPool.md": "object-pool.md",
    "04-CoreSystems/08-UnityEntity.md": "unity-entity.md",
    "05-Advanced/01-SceneDiscovery.md": "scene-discovery.md",
    "05-Advanced/02-Assembly.md": "assembly.md",
    "05-Advanced/03-SourceGenerator.md": "source-generator.md",
    "05-Advanced/04-HotReload.md": "hot-reload.md",
}

LINK = re.compile(r"\[([^\]]+)\]\(([^)\s]+)\)")
FENCE = re.compile(r"^\s*```")


def rewrite_link(match, doc_dir):
    text, target = match.group(1), match.group(2)
    if target.startswith(("http://", "https://", "mailto:")):
        return match.group(0)

    path, _, anchor = target.partition("#")
    if not path:  # 同一篇里的锚点
        return match.group(0)

    resolved = (doc_dir / path).resolve()
    try:
        key = resolved.relative_to(DOCS.resolve()).as_posix()
    except ValueError:
        key = None

    if key in DOC_NAMES:
        return f"[{text}]({DOC_NAMES[key]}{'#' + anchor if anchor else ''})"
    return text  # 仓库里的其他位置：只留文字


def convert(source: Path) -> str:
    lines, in_code = [], False
    for line in source.read_text(encoding="utf-8").splitlines():
        if FENCE.match(line):
            in_code = not in_code
        elif not in_code:
            line = LINK.sub(lambda m: rewrite_link(m, source.parent), line)
        lines.append(line)
    relative = source.relative_to(REPO).as_posix()
    header = f"<!-- 由 {relative} 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->"
    return header + "\n\n" + "\n".join(lines) + "\n"


def main() -> int:
    missing = [name for name in DOC_NAMES if not (DOCS / name).exists()]
    extra = sorted(
        p.relative_to(DOCS).as_posix()
        for p in DOCS.rglob("*.md")
        if p.name != "README.md" and p.relative_to(DOCS).as_posix() not in DOC_NAMES
    )
    if missing or extra:
        # 文档增删或改名后，先更新上面的 DOC_NAMES 和 SKILL.md 里的索引
        for name in missing:
            print(f"DOC_NAMES 里的文档不存在：{name}", file=sys.stderr)
        for name in extra:
            print(f"新文档没有加进 DOC_NAMES：{name}", file=sys.stderr)
        return 1

    OUT.mkdir(parents=True, exist_ok=True)
    for old in OUT.glob("*.md"):
        old.unlink()
    for name, target in DOC_NAMES.items():
        (OUT / target).write_text(convert(DOCS / name), encoding="utf-8")
    print(f"已生成 {len(DOC_NAMES)} 篇 references 到 {OUT.relative_to(REPO)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
