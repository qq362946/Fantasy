# Fantasy AI Skills

让 AI 编程助手按 Fantasy 最新版本（代号 Next）的规则写代码：知道 Scene 线程模型、协议怎么写和导出、处理器怎么注册，不会照着记忆写出旧版本的 API。适用于所有支持 Agent Skills（`SKILL.md`）的 AI 工具，比如 Claude Code、Codex、Cursor、GitHub Copilot。

## 包含的 skill

| skill | 什么时候用 |
|-------|-----------|
| `fantasy` | 核心知识：思维模型、最容易写错的地方、按任务索引的 29 篇文档。写任何 Fantasy 代码都会用到 |
| `fantasy-setup` | 从零搭服务器和 .NET 客户端，或者把 Fantasy 接进已有的解决方案 |
| `fantasy-add-message` | 新增一条消息：选接口类型、写 .proto、导出、写两端处理器和发送方 |
| `fantasy-unity` | Unity 客户端：安装、登记程序集、连接、处理推送、WebGL，以及可选的实体系统 |

> 四个 skill 要一起装：`fantasy-setup`、`fantasy-add-message`、`fantasy-unity` 都会读 `fantasy` 里的文档。

装好后不用手动调用：在 Fantasy 项目里提需求（比如“用 Fantasy 做个每日签到”），AI 会自动用上对应的 skill。

## 方式一：让 AI 自动安装（推荐）

把下面这段话发给你正在用的 AI 工具，它会自己下载并装到正确的位置：

```text
请帮我安装 Fantasy 的 AI skills：
1. 从 https://github.com/qq362946/Fantasy 下载仓库里 Plugins/fantasy/skills/ 目录下的四个文件夹：fantasy、fantasy-setup、fantasy-add-message、fantasy-unity。只需要这个目录，不用下载整个仓库。
2. 把这四个文件夹原样（保持文件夹名和里面的结构不变）一起复制到你自己的 skills 目录。装到当前项目还是用户目录，先问我。
3. 已经装过旧版本的，先删掉旧的四个文件夹再复制。
4. 完成后告诉我装到了哪个目录，以及要不要重启你才能生效。
```

## 方式二：手动安装

### 1. 下载

1. 打开 https://github.com/qq362946/Fantasy ，点 **Code → Download ZIP**，下载后解压。
2. 解压出来的目录里，`Plugins/fantasy/skills/` 下就是要安装的四个文件夹。

也可以用命令行只下载这个目录：

```bash
git clone --depth 1 --filter=blob:none --sparse https://github.com/qq362946/Fantasy.git
cd Fantasy
git sparse-checkout set Plugins/fantasy/skills
```

### 2. 复制到 AI 工具的 skills 目录

把四个文件夹**一起**复制到对应目录（目录不存在就新建），然后重启 AI 工具：

| 工具 | 只给当前项目用 | 所有项目都能用 |
|------|----------------|----------------|
| Claude Code | `<项目>/.claude/skills/` | `~/.claude/skills/` |
| Codex | — | `~/.codex/skills/` |
| Cursor | `<项目>/.cursor/skills/` | Cursor 也会读取 `~/.claude/skills/`、`~/.codex/skills/` |
| GitHub Copilot（VS Code、Copilot CLI） | `<项目>/.github/skills/` | `~/.copilot/skills/` |

其他支持 Agent Skills 的工具，复制到它的 skills 目录即可，位置见各工具的文档。

装好后的目录结构应该是这样（以 Claude Code 为例）：

```text
~/.claude/skills/
├── fantasy/
│   ├── SKILL.md
│   └── references/
├── fantasy-setup/
├── fantasy-add-message/
└── fantasy-unity/
```

### 3. 更新

重新下载，删掉旧的四个文件夹，再复制一次新的。

## 维护

`skills/fantasy/references/` 是从仓库的 `Docs/` 生成的，不要直接改。改了文档之后在仓库根目录运行：

```bash
python3 Plugins/fantasy/scripts/sync-references.py
```

新增文档时，要先在脚本的 `DOC_NAMES` 里给它起一个 reference 名字，否则脚本会报错。
