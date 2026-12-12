# WinToolbox 开发指引

在仓库根目录用 Windows PowerShell 或 PowerShell 7 执行命令。先看 `git status --short` 和 `Get-ChildItem tools`，确认用户已有的改动和同名工具。一个工具对应一个目录，日常新增工具只需改自己的目录、必要的测试和文档。

## 最短路径

以下用 `ClipText` 举例。实际开发时换成目标工具 ID 和名称。

```powershell
.\tool.cmd new ClipText "文本助手" -Description "清理文本两端的空白" -Keywords "文本 trim clipboard"
```

1. 打开 `tools\ClipText\Program.cs`，把示例弹窗替换为用户要求的功能。程序应支持单独双击启动。可将其他 C# 类放在同一目录，保留一个带 `[STAThread]` 的 Main。
2. 检查 `tools\ClipText\tool.json` 的中文名称、简短描述和搜索词。需要自定义图标时放入 `app.ico`。清单自动发现，无需修改主界面或手改 `dist\catalog.json`。
3. 运行下面的测试。检查退出码为 0，并确认清单中只有一个目标条目。
4. 验证新功能。对无副作用的工具，打开生成的 EXE，走通正常输入与一个边界情况。涉及远程操作、写入或服务的工具，优先用临时目录和测试数据，记录尚未验证的行为。
5. 工具箱已打开时按 F5 刷新。交付时说明改动、启动入口、测试结果与仍需的本机配置。

```powershell
.\tool.cmd test ClipText
Get-Item .\dist\tools\ClipText\ClipText.exe
git diff --check
git status --short
```

`new` 会生成模板、编译并登记。若目录已存在，直接修改，再用 `.\tool.cmd build ClipText`。修改工具箱本身后，先关闭工具箱再运行 `.\tool.cmd test` 进行全量构建。单工具模式保留已有的工具箱 EXE，并补建缺失的程序。遇到文件占用时先确认具体程序，不要批量结束进程。

## 选择工具类型

| 需求 | 入口 |
| --- | --- |
| 小型独立 Windows 程序 | 默认的 `built` 模板，使用 C# 5、.NET Framework 4.8、Windows Forms、x64 |
| 程序由其他构建系统维护 | `.\tool.cmd new LocalEditor "本机编辑器" -Kind external`，在界面中选择实际 EXE |
| 只在当前用户电脑使用现成 EXE | 在「添加工具」中选取，无需新增 Git 文件 |

**目录 ID** 以英文字母开头，最多 48 个字符，余下可用英文字母、数字、下划线和短横线，避开 Windows 保留名。ID 用于置顶和历史记录，改显示名称只改 `name`。

**清单字段** 包括 `name`、`description`、`keywords` 和 `kind`。仅当需要检查本机回环监听状态、复用已有进程时设置整数 `port`。工具箱不会替工具注册自启任务。

**编译范围** 为工具目录顶层的 `*.cs`。默认引用见 [build.ps1](scripts/build.ps1)。顶层包含 Main.xaml 时会自动添加 WPF 引用并以 Main.xaml 为名嵌入资源，可参考 [SshForward](tools/SshForward/Program.cs)。相对资源使用程序目录定位。如需配置，在源目录放无敏感信息的 `settings.example.json` 和被 Git 忽略的 `settings.local.json`。后者会复制到输出目录。添加示例配置意味着内置工具要求本机配置存在。

## 验证边界与公开仓库

- [smoke.ps1](tests/smoke.ps1) 使用临时偏好文件，检查清单、编译产物、搜索、视图切换、置顶和最近记录。它不会启动用户的业务程序。新算法的功能测试放在 `tests\`，避免把测试入口放到工具目录。
- 应用入口在 [app/Program.cs](app/Program.cs)，布局在 [app/Main.xaml](app/Main.xaml)，状态和工具发现逻辑在 [app/Library.cs](app/Library.cs)。模板在 [templates/Program.cs](templates/Program.cs)。
- 保持密钥、真实服务器地址、用户路径、登录数据、日志、个人设置和编译产物在 Git 之外。检查 `git diff --cached`，只提交相关文件。不要把个人 `dist\` 当成发行包。
- 添加工具时避免更改微信 API 的启动方式、Cage 的本机设置或操作系统登录任务。
