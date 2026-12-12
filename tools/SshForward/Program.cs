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
using System.Windows.Media;
using System.Windows.Threading;

[assembly: AssemblyTitle("SSH 端口转发")]
[assembly: AssemblyProduct("WinToolbox")]

public sealed class ForwardWindow
{
    public readonly Window Window;
    private readonly string path;
    private readonly ComboBox protocol;
    private readonly HostPicker picker;
    private readonly TextBox host;
    private readonly TextBox remote,local,destination,loginPort,title;
    private readonly ObservableCollection<Tunnel> tunnels=new ObservableCollection<Tunnel>();
    private readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(450) };
    private Tunnel editing;
    private Button copied;
    private DateTime copiedUntil;
    private string footer;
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
        host=Field("Host");
        protocol=Get<ComboBox>("Protocol");
        remote=Field("Remote");
        local=Field("Local");
        destination=Field("Destination");
        loginPort=Field("LoginPort");
        title=Field("TitleBox");
        picker=new HostPicker(Window,RuleStore.Aliases(configPath));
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
        protocol.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e) { if (!protocol.IsDropDownOpen) e.Handled=true; };
        protocol.SelectionChanged+=delegate { Preview(); };
        Btn("Dismiss").Click+=delegate { Dismiss(); };
        Btn("Secondary").Click+=delegate { FinishDialog(secondaryAction); };
        Btn("Primary").Click+=delegate { FinishDialog(primaryAction); };
        Window.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
            if (DialogOpen)
            {
                if (e.Key==Key.Escape) { Dismiss(); e.Handled=true; }
                return;
            }
            if (e.Key==Key.Escape && editing!=null && !picker.IsOpen && !protocol.IsDropDownOpen)
            { Reset(); e.Handled=true; }
            if (e.Key==Key.Enter && (Keyboard.Modifiers==ModifierKeys.Control || remote.IsKeyboardFocused || local.IsKeyboardFocused)
                && !picker.IsOpen && !protocol.IsDropDownOpen)
            { Safe(()=>Save(true)); e.Handled=true; }
        };
        footer=Label("Footer").Text;
        timer.Tick+=delegate {
            if (copied!=null && DateTime.UtcNow>=copiedUntil)
            {
                copied.Content="复制地址";
                copied=null;
                Label("Footer").Text=footer;
            }
            foreach (var t in tunnels.Where(x=>x.Running)) t.Poll();
            Summary();
        };
        Window.Loaded+=delegate {
            timer.Start();
            if (host.Text.Length==0) host.Focus(); else remote.Focus();
        };
        Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
            if (DialogOpen) { e.Cancel=true; Dismiss(); return; }
            int n=tunnels.Count(t=>t.Running);
            if (n==0) return;
            e.Cancel=true;
            ShowDialog("停止转发并退出？","关闭窗口会停止 "+n+" 条转发。最小化窗口可以保持连接。",
                "停止并退出",delegate {
                    foreach (var t in tunnels) t.Stop();
                    Window.Close();
                },"取消");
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
    private Action primaryAction,secondaryAction;
    private IInputElement priorFocus;
    private bool DialogOpen { get { return Get<Grid>("Overlay").Visibility==Visibility.Visible; } }

    private void ShowDialog(string heading,string body,string accept,Action confirm,
        string other=null,Action secondary=null,bool danger=false)
    {
        priorFocus=Keyboard.FocusedElement;
        primaryAction=confirm;
        secondaryAction=secondary;
        Label("DialogTitle").Text=heading;
        Label("DialogText").Text=body;
        Btn("Primary").Content=accept;
        Btn("Secondary").Content=other;
        Btn("Secondary").Visibility=other==null?Visibility.Collapsed:Visibility.Visible;
        Get<Grid>("Comparison").Visibility=Visibility.Collapsed;
        Get<System.Windows.Shapes.Path>("NoticeIcon").Visibility=danger?Visibility.Collapsed:Visibility.Visible;
        Get<System.Windows.Shapes.Path>("TrashIcon").Visibility=danger?Visibility.Visible:Visibility.Collapsed;
        Get<Border>("SymbolBox").Background=danger ? Brushes.MistyRose : new SolidColorBrush(Color.FromRgb(255,242,218));
        Btn("Primary").Background=new SolidColorBrush(danger?Color.FromRgb(177,56,65):Color.FromRgb(8,125,110));
        Get<Grid>("Overlay").Visibility=Visibility.Visible;
        Get<DockPanel>("Workspace").IsEnabled=false;
        Btn(other==null?"Primary":"Dismiss").Focus();
    }

    private void Dismiss()
    {
        Get<Grid>("Overlay").Visibility=Visibility.Collapsed;
        Get<DockPanel>("Workspace").IsEnabled=true;
        primaryAction=null;
        secondaryAction=null;
        if (priorFocus!=null) Keyboard.Focus(priorFocus);
        priorFocus=null;
    }

    private void FinishDialog(Action action)
    {
        Dismiss();
        if (action!=null) Safe(action);
    }

    private void Warn(Exception e)
    {
        ShowDialog(e is ArgumentException?"请检查转发设置":"无法完成操作",e.Message,"知道了",null);
    }

    private void PortDialog(PortUnavailable issue,ForwardRule rule,Tunnel original,bool fromForm)
    {
        Action edit=delegate {
            if (!fromForm) Edit(original);
            local.Focus();
            local.SelectAll();
        };
        int suggested=LocalPorts.Alternative(rule,tunnels.Select(t=>t.Rule.LocalPort));
        if (suggested==0)
        {
            ShowDialog(issue.Heading,issue.Message,"手动修改",edit,"取消");
            return;
        }
        ShowDialog(issue.Heading,issue.Message,"换用并启动",delegate {
            var replacement=rule.WithLocalPort(suggested);
            Commit(replacement,original,true,fromForm);
        },"手动修改",edit);
        Label("OldPort").Text=rule.LocalPort.ToString();
        Label("NewPort").Text=suggested.ToString();
        Get<Grid>("Comparison").Visibility=Visibility.Visible;
    }

    private void StartExisting(Tunnel t)
    {
        try { t.Start(); }
        catch (PortUnavailable e) { PortDialog(e,t.Rule,t,false); }
    }
    private void Expand(bool open)
    {
        Get<Grid>("Extra").Visibility=open?Visibility.Visible:Visibility.Collapsed;
        Label("AdvancedLabel").Text=open?"收起设置":"更多设置";
        Get<FrameworkElement>("AdvancedArrow").RenderTransform=open?new RotateTransform(180):null;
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
        Commit(FormRule(),editing,start,true);
    }

    private void Commit(ForwardRule r,Tunnel original,bool start,bool fromForm)
    {
        if (original!=null && original.Running) throw new InvalidOperationException("编辑前请先停止该转发。");
        if (tunnels.Any(t=>t!=original && t.Rule.Host==r.Host && t.Rule.SshPort==r.SshPort &&
            t.Rule.LocalPort==r.LocalPort && t.Rule.Target==r.Target))
            throw new InvalidOperationException("这条转发已经保存，可以在下方直接启动或编辑。");
        var entry=new Tunnel(r);
        var list=tunnels.Select(t=>t.Rule).ToList();
        int index=original==null?-1:tunnels.IndexOf(original);
        if (index<0) list.Insert(0,r); else list[index]=r;
        if (start)
        {
            try { entry.Start(); }
            catch (PortUnavailable e) { PortDialog(e,r,original,fromForm); return; }
        }
        try { RuleStore.Write(path,list); }
        catch { entry.Dispose(); throw; }
        if (index<0) tunnels.Insert(0,entry); else tunnels[index]=entry;
        if (fromForm) Reset();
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
                    if (copied!=null) copied.Content="复制地址";
                    copied=b;
                    copied.Content="已复制";
                    copiedUntil=DateTime.UtcNow.AddSeconds(2);
                    Label("Footer").Text="已复制  "+t.Rule.Access+"    ·    最小化可保持连接。";
                    break;
                case "open":
                    if (t.Web) Process.Start(new ProcessStartInfo(t.Rule.Access) { UseShellExecute=true });
                    break;
                case "toggle":
                    if (t.Running) t.Stop();
                    else if (editing==t) throw new InvalidOperationException("请先完成或取消编辑。");
                    else StartExisting(t);
                    break;
                case "edit": Edit(t); break;
                case "delete":
                    ShowDialog("删除转发规则？","将"+(t.Running?"停止并":"")+"删除「"+t.Rule.Name+"」。此操作无法撤销。",
                        t.Running?"停止并删除":"删除规则",delegate {
                            t.Stop();
                            RuleStore.Write(path,tunnels.Where(x=>x!=t).Select(x=>x.Rule));
                            tunnels.Remove(t);
                            if (editing==t) Reset();
                            Summary();
                        },"取消",null,true);
                    break;
            }
            Summary();
        });
    }
}
