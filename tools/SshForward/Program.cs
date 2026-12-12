using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;

[assembly: AssemblyTitle("SSH 端口转发")]
[assembly: AssemblyProduct("WinToolbox")]

public sealed class ForwardWindow
{
    public readonly Window Window;
    private readonly string path;
    private readonly ComboBox host, protocol;
    private readonly TextBox remote,local,destination,loginPort,title;
    private readonly ObservableCollection<Tunnel> tunnels=new ObservableCollection<Tunnel>();
    private readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(450) };
    private Tunnel editing;
    private bool manual,setting;
    private T Get<T>(string name) where T:class { return (T)Window.FindName(name); }
    private Button Btn(string name) { return Get<Button>(name); }
    private TextBlock Label(string name) { return Get<TextBlock>(name); }
    private TextBox Field(string name) { return Get<TextBox>(name); }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr h,int mode);

    [STAThread]
    public static int Main()
    {
        bool first;
        using (var mutex=new Mutex(true,@"Local\WinToolbox.SshForward",out first))
        {
            if (!first)
            {
                using (var self=Process.GetCurrentProcess())
                foreach (var other in Process.GetProcessesByName(self.ProcessName))
                using (other)
                    if (other.Id!=self.Id && other.SessionId==self.SessionId && other.MainWindowHandle!=IntPtr.Zero)
                    {
                        ShowWindowAsync(other.MainWindowHandle,9);
                        SetForegroundWindow(other.MainWindowHandle);
                        break;
                    }
                return 0;
            }
            try
            {
                var app=new Application();
                var profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var config=Path.Combine(profile,".ssh","config");
                var state=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "WinToolbox","forwards.json");
                var ui=new ForwardWindow(state,config);
                return app.Run(ui.Window);
            }
            catch (Exception e)
            {
                MessageBox.Show(e.GetBaseException().Message,"无法启动 SSH 端口转发",MessageBoxButton.OK,MessageBoxImage.Warning);
                return 1;
            }
        }
    }

    public ForwardWindow(string statePath,string configPath)
    {
        path=statePath;
        using (var stream=typeof(ForwardWindow).Assembly.GetManifestResourceStream("Main.xaml"))
            Window=(Window)XamlReader.Load(stream);
        host=Get<ComboBox>("Host");
        protocol=Get<ComboBox>("Protocol");
        remote=Field("Remote");
        local=Field("Local");
        destination=Field("Destination");
        loginPort=Field("LoginPort");
        title=Field("TitleBox");
        var aliases=RuleStore.Aliases(configPath);
        host.ItemsSource=aliases;
        host.Text=aliases.FirstOrDefault(x=>String.Equals(x,"thor",StringComparison.OrdinalIgnoreCase))??"";
        protocol.ItemsSource=new[]{"HTTP","HTTPS","TCP"};
        protocol.SelectedIndex=0;
        foreach (var rule in RuleStore.Read(path)) tunnels.Add(new Tunnel(rule));
        var rows=Get<ItemsControl>("Rows");
        rows.ItemsSource=tunnels;
        rows.AddHandler(Button.ClickEvent,new RoutedEventHandler(RowClick));
        Btn("Advanced").Click+=delegate { Expand(Get<Grid>("Extra").Visibility!=Visibility.Visible); };
        Btn("Auto").Click+=delegate { manual=false; Suggest(); };
        Btn("Save").Click+=delegate { Safe(()=>Save(false)); };
        Btn("Start").Click+=delegate { Safe(()=>Save(true)); };
        Btn("Cancel").Click+=delegate { Reset(); };
        remote.TextChanged+=delegate { if (!setting) Suggest(); };
        local.TextChanged+=delegate { if (!setting) { manual=local.Text.Length>0; Preview(); } };
        local.LostKeyboardFocus+=delegate { if (!setting && !manual) Suggest(); };
        loginPort.TextChanged+=delegate { Preview(); };
        protocol.SelectionChanged+=delegate { Preview(); };
        Window.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
            if (e.Key==Key.Escape && editing!=null && !host.IsDropDownOpen && !protocol.IsDropDownOpen)
            { Reset(); e.Handled=true; }
            if (e.Key==Key.Enter && (Keyboard.Modifiers==ModifierKeys.Control || remote.IsKeyboardFocused || local.IsKeyboardFocused)
                && !host.IsDropDownOpen && !protocol.IsDropDownOpen)
            { Safe(()=>Save(true)); e.Handled=true; }
        };
        timer.Tick+=delegate {
            foreach (var t in tunnels.Where(x=>x.Running)) t.Poll();
            Summary();
        };
        Window.Loaded+=delegate {
            timer.Start();
            if (host.Text.Length==0) host.Focus(); else remote.Focus();
        };
        Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
            int n=tunnels.Count(t=>t.Running);
            if (n==0) return;
            if (MessageBox.Show(Window,"关闭会停止 "+n+" 条转发。若要继续使用，请取消并最小化窗口。",
                "停止转发并退出？",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)
            { e.Cancel=true; return; }
            foreach (var t in tunnels)
                try { t.Stop(); }
                catch (Exception ex) { e.Cancel=true; Warn(ex); }
        };
        Window.Closed+=delegate { timer.Stop(); };
        Preview();
        Summary();
    }

    private void Safe(Action a)
    {
        try { a(); }
        catch (Exception e) { if (!Window.IsVisible) throw; Warn(e); }
    }
    private void Warn(Exception e)
    {
        MessageBox.Show(Window,e.Message,"SSH 端口转发",MessageBoxButton.OK,MessageBoxImage.Warning);
    }
    private void Expand(bool open)
    {
        Get<Grid>("Extra").Visibility=open?Visibility.Visible:Visibility.Collapsed;
        Btn("Advanced").Content=open?"收起设置  ∧":"更多设置  ﹀";
    }
    private void Suggest()
    {
        if (!manual)
        {
            int n;
            setting=true;
            local.Text=Int32.TryParse(remote.Text,out n) && n>=1 && n<=65535 ? ForwardRule.Suggest(n).ToString():"";
            setting=false;
        }
        Preview();
    }
    private void Preview()
    {
        Label("PortHint").Visibility=remote.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        Label("SshHint").Visibility=loginPort.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        Btn("Auto").Content=manual?"重算":"自动";
        int n;
        var text="本机端口默认在目标端口前加 1，可手动修改。";
        if (Int32.TryParse(remote.Text,out n) && n>=1 && n<=65535)
        {
            if (local.Text.Length>0)
            {
                string prefix=protocol.SelectedIndex==2?"":protocol.SelectedIndex==1?"https://":"http://";
                text="本机  "+prefix+"127.0.0.1:"+local.Text;
                if (!manual && n>=10000) text+="   ·   加 1 超出范围，使用原端口";
            }
        }
        else if (remote.Text.Length!=0) text="目标端口应为 1 到 65535 的整数。";
        Label("Preview").Text=text;
        Label("Preview").ToolTip=text;
    }

    private ForwardRule FormRule()
    {
        int port=ForwardRule.Port(remote.Text,"目标端口");
        if (String.IsNullOrWhiteSpace(host.Text)) throw new ArgumentException("选择 SSH 主机或输入 user@host。");
        var rule=new ForwardRule {
            Name=title.Text, Host=host.Text, SshPort=String.IsNullOrWhiteSpace(loginPort.Text)?0:ForwardRule.Port(loginPort.Text,"SSH 登录端口"),
            Destination=String.IsNullOrWhiteSpace(destination.Text)?"127.0.0.1":destination.Text,
            RemotePort=port, LocalPort=manual ? ForwardRule.Port(local.Text,"本机端口") : ForwardRule.Suggest(port),
            Protocol=(string)protocol.SelectedItem
        };
        rule.Validate();
        return rule;
    }

    private void Save(bool start)
    {
        var r=FormRule();
        if (editing!=null && editing.Running) throw new InvalidOperationException("编辑前请先停止该转发。");
        var existing=tunnels.FirstOrDefault(t=>t!=editing && t.Rule.Host==r.Host && t.Rule.SshPort==r.SshPort &&
            t.Rule.LocalPort==r.LocalPort && t.Rule.Target==r.Target);
        if (existing!=null)
            throw new InvalidOperationException("这条转发已经保存，可以在下方直接启动或编辑。");
        var entry=new Tunnel(r);
        var list=tunnels.Select(t=>t.Rule).ToList();
        int index=editing==null?-1:tunnels.IndexOf(editing);
        if (index<0) list.Insert(0,r); else list[index]=r;
        RuleStore.Write(path,list);
        if (index<0) tunnels.Insert(0,entry); else tunnels[index]=entry;
        Reset();
        if (start) entry.Start();
        Summary();
    }
    private void Reset()
    {
        editing=null;
        setting=true;
        title.Clear();
        destination.Text="127.0.0.1";
        loginPort.Clear();
        remote.Clear();
        local.Clear();
        manual=false;
        setting=false;
        Expand(false);
        Label("Heading").Text="新建转发";
        Btn("Cancel").Visibility=Visibility.Collapsed;
        Preview();
        Summary();
        remote.Focus();
    }
    private void Edit(Tunnel t)
    {
        if (t.Running) throw new InvalidOperationException("请先停止这条转发，再进行编辑。");
        var r=t.Rule;
        editing=t;
        setting=true;
        host.Text=r.Host;
        loginPort.Text=r.SshPort==0?"":r.SshPort.ToString();
        remote.Text=r.RemotePort.ToString();
        local.Text=r.LocalPort.ToString();
        manual=r.LocalPort!=ForwardRule.Suggest(r.RemotePort);
        destination.Text=r.Destination;
        title.Text=r.Name==r.Host+" · "+r.RemotePort?"":r.Name;
        protocol.SelectedItem=r.Protocol;
        setting=false;
        Expand(true);
        Label("Heading").Text="编辑转发";
        Btn("Cancel").Visibility=Visibility.Visible;
        Preview();
        remote.Focus(); remote.SelectAll();
    }
    private void Summary()
    {
        Get<StackPanel>("Blank").Visibility=tunnels.Count==0?Visibility.Visible:Visibility.Collapsed;
        Label("Summary").Text=String.Format("{0} 条已保存    ·    {1} 条监听中",tunnels.Count,tunnels.Count(t=>t.Ready));
    }
    private void RowClick(object sender,RoutedEventArgs e)
    {
        var b=e.OriginalSource as Button;
        if (b==null) return;
        var t=(Tunnel)b.DataContext;
        Safe(delegate {
            switch ((string)b.Tag)
            {
                case "copy":
                    Clipboard.SetText(t.Rule.Access);
                    Label("Footer").Text="已复制  "+t.Rule.Access+"    ·    最小化可保持连接。";
                    break;
                case "open":
                    if (t.Web) Process.Start(new ProcessStartInfo(t.Rule.Access) { UseShellExecute=true });
                    break;
                case "toggle":
                    if (t.Running) t.Stop();
                    else if (editing==t) throw new InvalidOperationException("请先完成或取消编辑。");
                    else t.Start();
                    break;
                case "edit": Edit(t); break;
                case "delete":
                    if (MessageBox.Show(Window,"确定"+(t.Running?"停止并":"")+"删除「"+t.Rule.Name+"」？",
                        "删除转发",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK) return;
                    t.Stop();
                    RuleStore.Write(path,tunnels.Where(x=>x!=t).Select(x=>x.Rule));
                    tunnels.Remove(t);
                    if (editing==t) Reset();
                    break;
            }
            Summary();
        });
    }
}
