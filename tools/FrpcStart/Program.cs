using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Drawing;

internal class Launcher
{
    public string python { get; set; }
    public string script { get; set; }
    internal string Folder { get { return Path.GetDirectoryName(script); } }
    internal string Client { get { return Path.Combine(Folder,"frpc.exe"); } }

    public static Launcher Load()
    {
        var file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"settings.local.json");
        if (!File.Exists(file)) throw new IOException("未找到本机设置，请参照 settings.example.json 配置后重新构建。");
        var cfg=new JavaScriptSerializer().Deserialize<Launcher>(File.ReadAllText(file));
        if (cfg==null || !Path.IsPathRooted(cfg.python) || !Path.IsPathRooted(cfg.script)
            || !String.Equals(Path.GetFileName(cfg.python),"python.exe",StringComparison.OrdinalIgnoreCase)
            || !String.Equals(Path.GetFileName(cfg.script),"run_frpc.py",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请检查 Python 和 run_frpc.py 的绝对路径。");
        foreach (var path in new[]{cfg.python,cfg.script,cfg.Client,Path.Combine(cfg.Folder,"frpc.ini")})
            if (!File.Exists(path)) throw new FileNotFoundException("找不到文件\n"+path);
        return cfg;
    }

    private int FindClient()
    {
        foreach (var p in Process.GetProcessesByName("frpc"))
        using (p)
        {
            try
            {
                if (String.Equals(p.MainModule.FileName,Client,StringComparison.OrdinalIgnoreCase)) return p.Id;
            }
            catch (InvalidOperationException) { /* Process has already exited. */ }
            catch (System.ComponentModel.Win32Exception)
            {
                if (!p.HasExited) throw new IOException("无法确认已有 frpc 的路径，已跳过重复启动。");
            }
        }
        return 0;
    }

    public string Start()
    {
        bool first;
        using (var guard=new Mutex(true,@"Local\WinToolbox.FrpcStart",out first))
        {
            if (!first) return "正在启动，请勿重复点击。";
            var id=FindClient();
            if (id!=0) return "frpc 已在运行，PID "+id+"。";
            using (var process=Process.Start(new ProcessStartInfo(python,"\""+script+"\"") {
                WorkingDirectory=Folder, UseShellExecute=false, CreateNoWindow=true
            }))
            {
                var timer=Stopwatch.StartNew();
                while (timer.Elapsed.TotalSeconds<15)
                {
                    Thread.Sleep(300);
                    id=FindClient();
                    if (id!=0)
                    {
                        Thread.Sleep(1200);
                        if (FindClient()==id) return "已启动 frpc 进程，PID "+id+"。";
                    }
                    if (process.HasExited) break;
                }
            }
            throw new IOException("未确认 frpc 持续运行，请检查日志。\n"+Path.Combine(Folder,"frp_client_launcher.log"));
        }
    }
}

internal static class Program
{
    internal static bool Morning(TimeSpan localTime) { return localTime < new TimeSpan(9,10,0); }

    [STAThread]
    static int Main(string[] args)
    {
        bool login=args.Length==1 && args[0]=="--on-logon";
        bool check=args.Length==1 && args[0]=="--check";
        if (args.Length>0 && !login && !check) return 2;
        if (login && !Morning(DateTime.Now.TimeOfDay)) return 0;
        if (login || check)
        {
            try
            {
                var config=Launcher.Load();
                if (login) config.Start();
                return 0;
            }
            catch (Exception) { return 1; }
        }
        Application.EnableVisualStyles();
        using (var form=new Form {
            Text="启动 frpc", StartPosition=FormStartPosition.CenterScreen,
            FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false,
            AutoScaleMode=AutoScaleMode.Dpi, BackColor=Color.White, ClientSize=new Size(344,98),
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath)
        })
        {
            var status=new Label { Text="正在检查 frpc 进程…", AutoSize=true, Location=new Point(20,19),
                ForeColor=Color.FromArgb(19,59,65), Font=new Font("Microsoft YaHei UI",10) };
            var bar=new ProgressBar { Style=ProgressBarStyle.Marquee, Location=new Point(20,60),Size=new Size(300,7) };
            form.Controls.AddRange(new Control[]{status,bar});
            form.Shown+=async delegate {
                try
                {
                    var message=await Task.Run(()=>Launcher.Load().Start());
                    if (form.IsDisposed) return;
                    status.Text=message;
                    bar.Style=ProgressBarStyle.Continuous;
                    bar.Value=100;
                    await Task.Delay(2000);
                }
                catch (Exception ex)
                {
                    Environment.ExitCode=1;
                    if (!form.IsDisposed) MessageBox.Show(form,ex.Message,"frpc 启动失败",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
                finally { if (!form.IsDisposed) form.Close(); }
            };
            Application.Run(form);
        }
        return Environment.ExitCode;
    }
}
