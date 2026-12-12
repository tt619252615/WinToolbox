# WinToolbox

一个轻量的 Windows 工具箱。把常用 EXE 和自己开发的小工具放在一起，随时搜索、置顶和启动。

[使用与配置](docs/guide.md) · [开发指南](AGENTS.md) · [工具源码](tools/)

![WinToolbox 工具列表](docs/list.png)

## 快速开始

适用于 64 位 Windows 10 / 11，需要 .NET Framework 4.8 和 Windows PowerShell 5.1。

```powershell
git clone https://github.com/tt619252615/WinToolbox.git
cd WinToolbox
.\build.cmd -Open
```

下次直接打开 `dist\WinToolbox.exe`。点击「添加工具」即可加入本机已有的 EXE。

## 创建小工具

```powershell
.\tool.cmd new ClipText "文本助手" -Description "清理每行首尾的空格"
```

编辑 `tools\ClipText\Program.cs`，运行 `.\tool.cmd test ClipText`，然后在工具箱按 F5 刷新。
