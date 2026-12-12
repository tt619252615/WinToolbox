using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Cage for thor")]
[assembly: AssemblyProduct("Cage 启动器")]
[assembly: AssemblyVersion("1.0.0.0")]

internal static class CageThor
{
    private const string SshOptions = "-o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=12 ";
    private const string Proxy = "127.0.0.1:17779";
    private static string Target;
    private static string Origin;

    private static void LoadSettings()
    {
        string path = Path.Combine(Path.GetDirectoryName(typeof(CageThor).Assembly.Location), "settings.local.json");
        if (!File.Exists(path))
            throw new IOException("请在 tools\\CageThor 中按 settings.example.json 配置 settings.local.json 并重新构建。");
        var settings = new System.Web.Script.Serialization.JavaScriptSerializer()
            .Deserialize<System.Collections.Generic.Dictionary<string,string>>(File.ReadAllText(path));
        Target = settings["target"];
        Origin = settings["origin"].TrimEnd('/');
        Uri address;
        if (!Regex.IsMatch(Target, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]*(?:@[A-Za-z0-9][A-Za-z0-9.-]*)?\z") ||
            !Uri.TryCreate(Origin, UriKind.Absolute, out address) || address.Scheme != "https" ||
            address.GetLeftPart(UriPartial.Authority) != Origin || address.UserInfo.Length != 0 ||
            !Regex.IsMatch(Origin, @"\Ahttps://[a-zA-Z0-9.-]+(?::\d+)?\z"))
            throw new InvalidDataException("请检查 Cage 配置中的 SSH 目标和 HTTPS 地址。");
    }
    private static readonly string Ssh = Path.Combine(Environment.SystemDirectory, @"OpenSSH\ssh.exe");
    private static readonly string Edge = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        @"Microsoft\Edge\Application\msedge.exe");

    [STAThread]
    private static int Main()
    {
        bool first;
        using (var single = new Mutex(true, @"Local\CageThorLauncher17779", out first))
        {
            if (!first) return 0;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var window = new Form {
                Text = "Cage · thor",
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath),
                StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                ControlBox = false,
                AutoScaleMode = AutoScaleMode.Dpi,
                ClientSize = new Size(336, 90)
            })
            {
                var status = new Label {
                    Text = "正在连接 thor …", AutoSize = true,
                    Font = SystemFonts.MessageBoxFont, Location = new Point(20, 17)
                };
                window.Controls.Add(status);
                window.Controls.Add(new ProgressBar {
                    Location = new Point(20, 53), Size = new Size(296, 10),
                    Style = ProgressBarStyle.Marquee
                });
                window.Shown += async delegate {
                    try
                    {
                        LoadSettings();
                        if (!File.Exists(Ssh)) throw new FileNotFoundException("找不到 Windows OpenSSH 客户端。");
                        if (!File.Exists(Edge)) throw new FileNotFoundException("找不到 Microsoft Edge。");
                        await Task.Run((Action)EnsureTunnel);
                        status.Text = "正在获取新的 Cage 入口 …";
                        string entry = await Task.Run((Func<string>)GetEntry);
                        string profile = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CageThorEdge");
                        var args = "--user-data-dir=\"" + profile + "\" --proxy-server=socks5://" + Proxy
                            + " --new-window \"" + entry + "\"";
                        Process.Start(new ProcessStartInfo(Edge, args) { UseShellExecute = false }).Dispose();
                    }
                    catch (Exception error)
                    {
                        Environment.ExitCode = 1;
                        MessageBox.Show(window, error.Message, "Cage 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    finally { window.Close(); }
                };
                Application.Run(window);
            }
            return Environment.ExitCode;
        }
    }

    private static Process StartSsh(string arguments, bool readOutput)
    {
        return Process.Start(new ProcessStartInfo(Ssh, SshOptions + arguments) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = readOutput
        });
    }

    private static int ListenerPid()
    {
        const string query = "SELECT OwningProcess FROM MSFT_NetTCPConnection "
            + "WHERE LocalPort=17779 AND LocalAddress='127.0.0.1' AND State=2";
        using (var search = new ManagementObjectSearcher(@"root\StandardCimv2", query))
        using (var rows = search.Get())
        {
            foreach (ManagementObject row in rows)
                return Convert.ToInt32(row["OwningProcess"]);
        }
        return 0;
    }

    private static bool IsThorTunnel(int pid)
    {
        using (var process = new ManagementObject("Win32_Process.Handle='" + pid + "'"))
        {
            process.Get();
            string args = Convert.ToString(process["CommandLine"]);
            return String.Equals(Convert.ToString(process["ExecutablePath"]), Ssh, StringComparison.OrdinalIgnoreCase)
                && Regex.IsMatch(args, @"(?:^|\s)-D\s*""?127\.0\.0\.1:17779""?(?:\s|$)")
                && Regex.IsMatch(args, @"\s""?" + Regex.Escape(Target) + @"""?\s*$");
        }
    }

    private static void EnsureTunnel()
    {
        int pid = ListenerPid();
        if (pid != 0)
        {
            if (IsThorTunnel(pid)) return;
            throw new InvalidOperationException("本机 17779 端口已被其他程序占用。请检查该端口后再试。");
        }

        using (var tunnel = StartSsh("-N -D " + Proxy + " -o ExitOnForwardFailure=yes "
            + "-o ServerAliveInterval=20 -o ServerAliveCountMax=3 " + Target, false))
        {
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed.TotalSeconds < 20 && !tunnel.WaitForExit(250))
            {
                // Leave the SSH process running for Edge and future launches.
                if (ListenerPid() == tunnel.Id) return;
            }
            if (!tunnel.HasExited) tunnel.Kill();
            throw new IOException("SSH 隧道连接失败。请在 PowerShell 中运行 ssh " + Target + " 检查连接和免密登录。");
        }
    }

    private static string GetEntry()
    {
        using (var process = StartSsh(Target + " ~/.local/bin/cage", true))
        {
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(25000))
            {
                process.Kill();
                throw new TimeoutException("等待 thor 返回 Cage 入口超时，请稍后重试。");
            }
            if (process.ExitCode != 0 || !output.Wait(2000))
                throw new IOException("无法获取 Cage 入口。请检查 thor 上的 ~/.local/bin/cage 能否正常运行。");
            string entry = output.Result.Trim();
            if (!Regex.IsMatch(entry, @"\A" + Regex.Escape(Origin) + @"/#[-A-Za-z0-9_]+\z"))
                throw new InvalidDataException("Cage 返回的入口格式或地址有变化，请确认 thor 的工作台地址。");
            return entry;
        }
    }
}
