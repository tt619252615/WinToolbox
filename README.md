# WinToolbox · 我的工具箱

把自己写的 Windows 小程序和已有 EXE 放在一个启动器里。支持卡片与列表视图、关键词搜索、置顶和最近使用。独立工具也能直接双击运行。

[快速开发与 Agent 指引](AGENTS.md) · [列表视图](docs/list.png) · [工具目录](tools)

![WinToolbox 卡片视图，展示已配置的两个工具](docs/preview.png)

## 本地运行

使用 64 位 Windows 10 或 11、.NET Framework 4.8 和 Windows PowerShell 5.1。构建使用系统 C# 编译器，无需还原 NuGet 包。

```powershell
git clone https://github.com/tt619252615/WinToolbox.git
cd WinToolbox
.\build.cmd -Open
```

之后双击 `dist\WinToolbox.exe`，或为它创建快捷方式。保留旁边的 `catalog.json` 和 `tools\`。首次构建不含个人配置，以下两个示例入口需要各自的运行环境。

- **添加工具** 选择可信的本机 EXE。工具箱只记录路径，移除条目会保留原文件。
- **查找和启动** 按 Ctrl + K 搜索，回车启动第一项，Esc 清空搜索。点图钉置顶，右上角切换卡片或列表，选择会自动保存。
- **管理** 点「…」打开程序目录或项目目录。本机条目可重命名、改路径和移除。F5 重新读取清单。

## 快速创建一个工具

以下命令会创建目录、生成可编译的 C# 示例、编译 EXE 并更新清单。

```powershell
.\tool.cmd new ClipText "文本助手" -Description "清理文本两端的空白" -Keywords "文本 trim clipboard"
```

编辑 `tools\ClipText\Program.cs` 实现功能。名称和搜索词放在 `tool.json`，图标可放在同目录的 `app.ico`。执行下列命令重新编译并检查清单，然后在工具箱中按 F5。

```powershell
.\tool.cmd test ClipText
```

| 命令 | 用途 |
| --- | --- |
| `.\tool.cmd new LocalEditor "编辑器" -Kind external` | 为独立维护的 EXE 创建清单和示例配置 |
| `.\tool.cmd build ClipText` | 增量编译并更新清单，可保持工具箱打开 |
| `.\tool.cmd test` | 关闭工具箱后全量编译并运行基础测试 |
| `.\tool.cmd help` | 查看参数 |

使用 AI 编程助手时，可以直接告诉它「先读根目录 AGENTS.md，创建名为文本助手的工具，去除每行前后空格，保留空行。实现后运行测试并告诉我生成的 EXE 路径。」

## 随仓库提供的入口

### Thor Cage

[启动器源码](tools/CageThor/Program.cs) 需要 Windows OpenSSH、Edge、可免密登录的 SSH 目标和远端 Cage。先通过命令行连接并核对 SSH 主机密钥。将 [示例配置](tools/CageThor/settings.example.json) 复制为同目录的 `settings.local.json`。填写 SSH 别名或 `user@host`，以及实际 HTTPS 源地址（协议、主机及端口，不带路径或凭证），再运行 `.\tool.cmd build CageThor`。

启动器会建立或复用本机 17779 端口的 SSH SOCKS 隧道，从远端 `~/.local/bin/cage` 获取新入口，在独立 Edge 窗口中打开。关闭浏览器后隧道可能继续运行。入口过期时重新点「启动」。「已配置」只表示配置文件存在。

### 微信 API

[微信 API](tools/Weixin/tool.json) 是手动打开本机已有控制程序的入口。服务实现、依赖和登录数据不随仓库分发。点击「选择 EXE」或「… → 更改程序路径」，选取已有的 `WeixinLoginControl.Host.exe`。也可以参照 [示例配置](tools/Weixin/settings.example.json) 写入同目录的 `settings.local.json` 后构建。界面设置优先。

工具箱不会为服务注册开机任务。点击启动时，已有同路径进程会尝试切换到其窗口。状态显示基于进程和本机回环端口 8765，不代表 API 已通过请求验证。

## 本机数据

个人列表、路径覆盖、置顶、视图偏好和最近记录保存在 `%LOCALAPPDATA%\WinToolbox\library.json`。Git 忽略 `*.local.json`、EXE 和构建目录。**本机构建的 dist 可能含个人配置，公开分发前请从干净副本构建。**
