# WinToolbox · 我的工具箱

把自己写的 Windows 小程序和已有 EXE 放在一个启动器里。支持卡片与列表视图、关键词搜索、置顶和最近使用。独立工具也能直接双击运行。

[快速开发与 Agent 指引](AGENTS.md) · [列表视图](docs/list.png) · [工具目录](tools)

![WinToolbox 卡片视图，展示工具箱中的部分工具](docs/preview.png)

## 本地运行

使用 64 位 Windows 10 或 11、.NET Framework 4.8 和 Windows PowerShell 5.1。构建使用系统 C# 编译器，无需还原 NuGet 包。

```powershell
git clone https://github.com/tt619252615/WinToolbox.git
cd WinToolbox
.\build.cmd -Open
```

之后双击 `dist\WinToolbox.exe`，或为它创建快捷方式。保留旁边的 `catalog.json` 和 `tools\`。首次构建不含个人配置，以下示例入口需要各自的运行环境。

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

### SSH 端口转发

从工具箱打开「SSH 端口转发」。首次使用请先在终端核对主机指纹，并配置好密钥或 ssh-agent 免交互登录。

在「SSH 主机」中输入关键词即可筛选 `%USERPROFILE%\.ssh\config` 主文件中明确列出的 `Host` 别名。按 ↑ 或 ↓ 浏览，Enter 确认，Esc 收起。输入 `dev@` 后再选择主机，会保留用户名。列表里找不到的主机也可以直接输入别名、IP 或 `user@host`。

1. 输入目标端口。本机端口默认在前面加 1，例如 3000 变成 13000。五位数端口加前缀会超过 65535，改用原端口。手动修改后点击「重算」可以恢复自动计算。
2. 默认转发 SSH 主机自己的 127.0.0.1。若服务位于另一台机器，在「更多设置」中填写从 SSH 主机可达的目标地址。可以选填 SSH 登录端口和名称，留空时沿用 SSH 配置和自动名称。
3. 点「保存并启动」，出现「监听中」后点「打开」或「复制地址」。HTTP 和 HTTPS 决定浏览器地址格式，普通 TCP 服务使用相应客户端连接。监听中表示本机 SSH 进程已绑定端口，目标应用是否可达需要实际访问确认。

| SSH 主机 | 目标地址 | 目标端口 | 本机访问 |
| --- | --- | --- | --- |
| thor | 默认 | 3000 | http://127.0.0.1:13000 |
| dev@lab-box | app.internal | 8080 | http://127.0.0.1:18080 |

**本机端口不可用时**，工具会检查端口是否已有程序监听，或是否落在 Windows 的 TCP 排除范围内。即使没有进程监听，系统也可能拒绝绑定。点「换用并启动」可改用经过试绑的本机端口，目标地址和目标端口保持不变。也可以点「手动修改」，或按 Esc 保留原规则。

多条规则可以同时运行，需使用不同的本机端口。SSH 服务器必须允许 TCP 转发。规则保存在 `%LOCALAPPDATA%\WinToolbox\forwards.json`，不保存密码或私钥。最小化窗口会保留连接，退出会停止本工具启动的转发，下次打开需手动启动。Cage 的临时入口和独立浏览器继续使用「Thor Cage」。

[查看目标地址和 SSH 登录端口的设置示例](docs/ssh-forward.advanced.png)

![使用示例数据的 SSH 转发窗口](docs/ssh-forward.png)

构建后可运行以下离线测试，覆盖主机筛选、端口计算、规则保存和端口冲突提示。

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy RemoteSigned -File .\tests\ssh-forward.ps1
```

### 网络切换

用于单张网卡、一个静态 IPv4 地址、一个默认网关和一个 DNS 的场景。先在当前手动网络下核对信息。

~~~powershell
Get-NetAdapter | Format-List Name, InterfaceGuid
Get-NetIPConfiguration
Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0'
~~~

按 [网络配置示例](tools/NetworkSwitch/settings.example.json) 创建同目录的 settings.local.json，再运行 **.\tool.cmd build NetworkSwitch**。网卡以 GUID 识别。切换前对照两列信息，点击后确认并按需允许 Windows 提权。仅修改指定网卡的 IPv4 和 DNS。原有静态信息与保存值不符、存在多个 IPv4 地址或网关等情况会停止操作。

切换可能断开远程连接，请在本机操作。命令执行后等待 DHCP 最多 30 秒，检查地址、网关和 DNS，失败时尝试恢复原模式。网络环境、系统权限或进程中断会影响恢复，工具不会测试外网连通性。请自行保留原配置。

### 启动 frpc

用 [本地路径示例](tools/FrpcStart/settings.example.json) 配置已有的 python.exe 和 run_frpc.py，再运行 **.\tool.cmd build FrpcStart**。脚本目录需要已有 frpc.exe 和 frpc.ini。仓库不分发客户端、脚本或隧道配置。

直接打开 FrpcStart.exe 可随时手动启动，检测到同一路径的 frpc 进程时跳过。仅确认进程启动，远端连接状态请查看原脚本日志。给 Windows 登录任务使用的参数为 **--on-logon**，启动器读取本机时间，严格早于 09:10 才执行。该开关不会停止已运行的客户端。构建脚本不会自动注册或修改计划任务。若计划任务使用独立部署的副本，更新时需同步其 EXE 和 settings.local.json。

两款工具支持 **--check** 只读自检。运行以下离线测试可以验证时间边界、模拟重复启动和 IPv4 命令生成，不会修改网络或连接真实 frpc 服务。

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\tests\launcher-tools.ps1
~~~

### Thor Cage

[启动器源码](tools/CageThor/Program.cs) 需要 Windows OpenSSH、Edge、可免密登录的 SSH 目标和远端 Cage。先通过命令行连接并核对 SSH 主机密钥。将 [示例配置](tools/CageThor/settings.example.json) 复制为同目录的 `settings.local.json`。填写 SSH 别名或 `user@host`，以及实际 HTTPS 源地址（协议、主机及端口，不带路径或凭证），再运行 `.\tool.cmd build CageThor`。

启动器会建立或复用本机 17779 端口的 SSH SOCKS 隧道，从远端 `~/.local/bin/cage` 获取新入口，在独立 Edge 窗口中打开。关闭浏览器后隧道可能继续运行。入口过期时重新点「启动」。「已配置」只表示配置文件存在。

### 微信 API

[微信 API](tools/Weixin/tool.json) 是手动打开本机已有控制程序的入口。服务实现、依赖和登录数据不随仓库分发。点击「选择 EXE」或「… → 更改程序路径」，选取已有的 `WeixinLoginControl.Host.exe`。也可以参照 [示例配置](tools/Weixin/settings.example.json) 写入同目录的 `settings.local.json` 后构建。界面设置优先。

工具箱不会为服务注册开机任务。点击启动时，已有同路径进程会尝试切换到其窗口。状态显示基于进程和本机回环端口 8765，不代表 API 已通过请求验证。

## 本机数据

个人列表、路径覆盖、置顶、视图偏好和最近记录保存在 `%LOCALAPPDATA%\WinToolbox\library.json`。Git 忽略 `*.local.json`、EXE 和构建目录。**本机构建的 dist 可能含个人配置，公开分发前请从干净副本构建。**
