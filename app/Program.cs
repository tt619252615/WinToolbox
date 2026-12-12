using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Collections.Generic;

[assembly: AssemblyTitle("WinToolbox")]
[assembly: AssemblyProduct("我的工具箱")]
[assembly: AssemblyVersion("1.0.0.0")]

public class Toolbox
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hWnd, int command);
    public readonly Window Window;
    private readonly Library library;
    private readonly TextBox search;
    private readonly ItemsControl rows;
    private readonly string repo;
    private readonly DispatcherTimer timer = new DispatcherTimer();
    private List<Tool> visible;
    private readonly ScrollViewer viewport;
    private readonly DispatcherTimer notice = new DispatcherTimer { Interval=TimeSpan.FromSeconds(2.5) };
    private T Get<T>(string name) where T:class { return (T)Window.FindName(name); }

    [STAThread]
    public static int Main()
    {
        bool first;
        using (var guard = new Mutex(true,@"Local\WinToolboxMain",out first))
        {
            if (!first)
            {
                using (var self = Process.GetCurrentProcess())
                foreach (var p in Process.GetProcessesByName(self.ProcessName))
                using (p)
                    if (p.Id!=self.Id && p.SessionId==self.SessionId && p.MainWindowHandle!=IntPtr.Zero)
                    { FocusWindow(p); break; }
                return 0;
            }
            try
            {
                var app = new Application();
                string state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "WinToolbox","library.json");
                var box = new Toolbox(new Library(AppDomain.CurrentDomain.BaseDirectory,state));
                return app.Run(box.Window);
            }
            catch (Exception e)
            {
                MessageBox.Show("请检查工具清单和本机配置。\n" + e.GetBaseException().Message,"工具箱启动失败");
                return 1;
            }
        }
    }

    public Toolbox(Library lib)
    {
        library=lib;
        repo=Path.GetFullPath(Path.Combine(lib.Root,".."));
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
            Window=(Window)XamlReader.Load(stream);
        // Reserve a second row for four cards while respecting the desktop work area.
        if (lib.Tools.Count>2)
        {
            double preferred=lib.State.Compact ? 568 : 654;
            Window.Height=Math.Max(Window.MinHeight,Math.Min(preferred,SystemParameters.WorkArea.Height-32));
        }
        search=Get<TextBox>("Search");
        rows=Get<ItemsControl>("Rows");
        viewport=Get<ScrollViewer>("Viewport");
        viewport.ScrollChanged += delegate { AdjustWidth(); };
        viewport.SizeChanged += delegate { AdjustWidth(); };
        Get<RadioButton>(lib.State.Compact ? "ListMode" : "GridMode").IsChecked=true;
        foreach (var mode in new[] {"GridMode","ListMode"})
            Get<RadioButton>(mode).Checked += delegate {
                library.State.Compact=Get<RadioButton>("ListMode").IsChecked==true;
                ChangeLayout();
                Safe(library.Save);
            };
        ChangeLayout();
        notice.Tick += delegate { notice.Stop(); Summary(); };
        Get<Button>("Clear").Click += delegate { search.Clear(); search.Focus(); };
        search.TextChanged += delegate { Render(); viewport.ScrollToTop(); };
        foreach (var name in new[] {"All","Pins","Recent"})
            Get<RadioButton>(name).Checked += delegate { Render(); viewport.ScrollToTop(); };
        Get<Button>("Add").Click += delegate { Safe(delegate { SelectExe(null); }); };
        Get<Button>("Refresh").Click += delegate { Safe(Reload); };
        Get<Button>("Source").Click += delegate { Safe(delegate { OpenFolder(repo); }); };
        rows.AddHandler(Button.ClickEvent,new RoutedEventHandler(RowClick));
        Window.PreviewKeyDown += delegate(object sender,KeyEventArgs e) {
            if (e.Key==Key.K && Keyboard.Modifiers==ModifierKeys.Control)
            { search.Focus(); search.SelectAll(); e.Handled=true; }
            else if (e.Key==Key.F5) { Safe(Reload); e.Handled=true; }
            else if (e.Key==Key.Escape) search.Clear();
            else if (e.Key==Key.Enter && search.IsKeyboardFocused && visible.Count!=0)
            { Safe(delegate { Launch(visible[0]); }); e.Handled=true; }
        };
        timer.Interval=TimeSpan.FromSeconds(5);
        timer.Tick += delegate {
            if (!Window.IsActive) return;
            bool changed=false;
            foreach (var t in library.Tools.Where(t => t.Port>0))
            {
                string before=t.Badge;
                t.Check();
                changed |= before != t.Badge;
            }
            if (changed) Render();
        };
        Window.Loaded += delegate { search.Focus(); timer.Start(); };
        Window.Closed += delegate { timer.Stop(); notice.Stop(); };
        Render();
    }

    private void Safe(Action action)
    {
        try { action(); }
        catch (Exception e) { MessageBox.Show(Window,e.Message,"工具箱",MessageBoxButton.OK,MessageBoxImage.Warning); }
    }

    private void AdjustWidth()
    {
        double w=viewport.ViewportWidth>0 ? viewport.ViewportWidth : viewport.ActualWidth;
        if (w<=0) return;
        int columns=library.State.Compact ? 1 : Math.Max(1, (int)(w/342));
        double itemWidth=Math.Floor(w/columns);
        if (!Object.Equals(rows.Tag,itemWidth)) rows.Tag=itemWidth;
    }

    private void ChangeLayout()
    {
        rows.ItemTemplate=(DataTemplate)Window.Resources[library.State.Compact ? "Compact" : "Cards"];
        AdjustWidth();
        viewport.ScrollToTop();
    }

    private void Notify(string message)
    {
        Get<TextBlock>("Summary").Text=message;
        notice.Stop();
        notice.Start();
    }

    private void Summary()
    {
        Get<TextBlock>("Summary").Text=search.Text.Length!=0
            ? String.Format("找到 {0} 个工具",visible.Count) + (visible.Count>0 ? "    ·    回车启动第一项" : "")
            : String.Format("{0} 个工具    ·    {1} 个已置顶", library.Tools.Count,library.Tools.Count(t=>t.Pinned));
    }

    private void Reload()
    {
        library.Reload();
        Render();
        Notify("已刷新工具清单");
    }

    private void Render()
    {
        bool pins=Get<RadioButton>("Pins").IsChecked==true;
        bool recent=Get<RadioButton>("Recent").IsChecked==true;
        bool filtering=search.Text.Length!=0;
        visible=library.Filter(search.Text,pins?"pins":recent?"recent":"all");
        rows.ItemsSource=visible;
        Get<TextBlock>("Count").Text=library.Tools.Count.ToString();
        Get<TextBlock>("Hint").Visibility=Get<Border>("Keycap").Visibility=filtering?Visibility.Collapsed:Visibility.Visible;
        Get<Button>("Clear").Visibility=filtering?Visibility.Visible:Visibility.Collapsed;
        Get<StackPanel>("Blank").Visibility=visible.Count==0?Visibility.Visible:Visibility.Collapsed;
        Get<TextBlock>("EmptyIcon").Text=filtering?"\uE721":pins?"\uE718":recent?"\uE823":"\uE710";
        Get<TextBlock>("Empty").Text=filtering?"没有匹配的工具":pins?"还没有置顶工具":recent?"还没有启动记录":"添加第一个工具";
        Get<TextBlock>("Tip").Text=filtering?"换个关键词，或按 Esc 清空搜索":pins?"点击工具旁的图钉，就能在这里找到它":recent?"从工具箱启动的程序会按时间排列在这里":"点击「添加工具」选择本机 EXE";
        notice.Stop();
        Summary();
    }

    private void SelectExe(Tool t)
    {
        var dialog=new OpenFileDialog { Title=t==null ? "添加本机工具" : "选择 " + t.Name + " 的程序",
            Filter="Windows 程序 (*.exe)|*.exe", CheckFileExists=true, Multiselect=false };
        if (dialog.ShowDialog(Window)!=true) return;
        library.SetPath(t,dialog.FileName);
        search.Clear();
        Get<RadioButton>("All").IsChecked=true;
        Render();
    }

    private static void FocusWindow(Process p)
    {
        if (p.MainWindowHandle==IntPtr.Zero) return;
        ShowWindowAsync(p.MainWindowHandle,9);
        SetForegroundWindow(p.MainWindowHandle);
    }

    private void Launch(Tool t)
    {
        t.Check();
        if (t.MissingSettings || !t.Exists)
        {
            if (t.Kind!="built") { SelectExe(t); return; }
            MessageBox.Show(Window,t.MissingSettings ?
                "请参照 settings.example.json 创建 settings.local.json，再运行仓库根目录的 build.cmd。" :
                "请在项目根目录运行 build.cmd 重新生成程序。", t.Name);
            OpenFolder(Path.Combine(repo,"tools",t.Id));
            return;
        }
        bool reused=false;
        if (t.Port>0)
        {
            using (var p=t.FindWindowProcess())
                if (p!=null) { FocusWindow(p); reused=true; }
            if (!reused && t.Badge=="端口占用") throw new IOException("该端口已由其他程序监听，请先检查端口占用。");
        }
        if (!reused)
        {
            using (Process.Start(new ProcessStartInfo(t.FileName) {
                UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(t.FileName)
            })) {}
        }
        t.LastUsed=library.State.Recent[t.Id]=DateTime.UtcNow.Ticks;
        library.Save();
        Render();
        Notify((reused ? "已切换到 " : "已发出启动请求 · ") + t.Name);
    }

    private static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException("找不到目录 " + path);
        using (Process.Start(new ProcessStartInfo(path) { UseShellExecute=true })) {}
    }

    private void RowClick(object sender,RoutedEventArgs e)
    {
        var b=e.OriginalSource as Button;
        if (b==null) return;
        var t=(Tool)b.DataContext;
        Safe(delegate {
            switch ((string)b.Tag)
            {
                case "launch": Launch(t); break;
                case "pin":
                    if (t.Pinned) library.State.Pinned.Remove(t.Id);
                    else library.State.Pinned.Add(t.Id);
                    t.Pinned=!t.Pinned;
                    library.Save(); Render(); break;
                case "more": CreateMenu(t,b).IsOpen=true; break;
            }
        });
    }

    // Prefer the right edge of the trigger. The outer 12 units hold the popup shadow.
    private static CustomPopupPlacement[] MenuPlacement(Size popup, Size target, Point offset)
    {
        double right=target.Width-popup.Width+12;
        double below=target.Height-8;
        double above=8-popup.Height;
        return new[] {
            new CustomPopupPlacement(new Point(right,below),PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(right,above),PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(-12,below),PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(-12,above),PopupPrimaryAxis.Horizontal)
        };
    }

    private ContextMenu CreateMenu(Tool t,Button button)
    {
        var menu=new ContextMenu {
            Style=(Style)Window.Resources["ToolActions"], PlacementTarget=button,
            Placement=PlacementMode.Custom, CustomPopupPlacementCallback=MenuPlacement
        };
        Action<string,string,Action> add=delegate(string icon,string name,Action callback) {
            var entry=new MenuItem {
                Style=(Style)Window.Resources["ActionItem"], Header=name,
                Tag=icon, Icon=Window.Resources[icon]
            };
            entry.Click += delegate { Safe(callback); };
            menu.Items.Add(entry);
        };
        Action divider=delegate {
            if (menu.Items.Count>0)
                menu.Items.Add(new Separator { Template=(ControlTemplate)Window.Resources["ActionDivider"] });
        };
        if (t.Exists) add("ProgramFolder","打开程序目录",delegate { OpenFolder(Path.GetDirectoryName(t.FileName)); });
        if (t.Kind!="local") add("ProjectFolder","打开项目目录",delegate { OpenFolder(Path.Combine(repo,"tools",t.Id)); });
        if (t.Kind!="built")
        {
            divider();
            add("ChangePath","更改程序路径",delegate { SelectExe(t); });
        }
        if (t.Kind=="local")
        {
            add("Rename","重命名",delegate {
                string name=Microsoft.VisualBasic.Interaction.InputBox("工具名称","重命名",t.Name).Trim();
                if (name.Length==0) return;
                t.Name=name; library.Save(); Render();
            });
            divider();
            add("Remove","从工具箱移除",delegate {
                if (MessageBox.Show(Window,"移除「"+t.Name+"」？原始 EXE 会保留。","移除工具",MessageBoxButton.OKCancel)==MessageBoxResult.OK)
                { library.Remove(t); Render(); }
            });
        }
        return menu;
    }
}
