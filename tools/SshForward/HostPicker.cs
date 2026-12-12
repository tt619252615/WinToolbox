using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

// Keep free-form SSH addresses independent of the highlighted suggestion.
public sealed class HostPicker
{
    public sealed class Choice
    {
        public string Name { get; set; }
        public bool Current { get; set; }
    }

    private readonly TextBox field;
    private readonly Popup menu;
    private readonly ListBox list;
    private readonly TextBlock caption,count,empty;
    private readonly string[] aliases;
    private bool choosing;

    public HostPicker(Window window,string[] aliases)
    {
        this.aliases=aliases;
        field=(TextBox)window.FindName("Host");
        menu=(Popup)window.FindName("HostMenu");
        list=(ListBox)window.FindName("HostList");
        caption=(TextBlock)window.FindName("HostCaption");
        count=(TextBlock)window.FindName("HostCount");
        empty=(TextBlock)window.FindName("HostEmpty");
        var arrow=(FrameworkElement)window.FindName("HostArrow");
        field.Text=aliases.FirstOrDefault(x=>String.Equals(x,"thor",StringComparison.OrdinalIgnoreCase))??"";
        field.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e) {
            if (!field.IsKeyboardFocused)
            {
                field.Focus();
                e.Handled=true;
            }
            if (!menu.IsOpen) Show(false);
        };
        field.TextChanged+=delegate {
            if (!choosing && field.IsKeyboardFocused && field.IsVisible) Show(true);
        };
        field.LostKeyboardFocus+=delegate { Close(); };
        field.PreviewKeyDown+=KeyDown;
        ((Button)window.FindName("HostToggle")).Click+=delegate {
            field.Focus();
            if (menu.IsOpen) Close(); else { field.SelectAll(); Show(false); }
        };
        ((Button)window.FindName("HostClear")).Click+=delegate {
            field.Focus();
            field.Clear();
        };
        list.AddHandler(Button.ClickEvent,new RoutedEventHandler(delegate(object sender,RoutedEventArgs e) {
            var button=e.OriginalSource as Button;
            if (button!=null && button.DataContext is Choice) Choose((Choice)button.DataContext);
        }));
        field.GotKeyboardFocus+=delegate { field.SelectAll(); };
        menu.Opened+=delegate { arrow.RenderTransform=new RotateTransform(180); ScrollToSelection(); };
        menu.Closed+=delegate { arrow.RenderTransform=null; };
        window.PreviewMouseDown+=delegate {
            if (menu.IsOpen && !menu.PlacementTarget.IsMouseOver && !menu.Child.IsMouseOver) Close();
        };
        window.LocationChanged+=delegate { Close(); };
        window.SizeChanged+=delegate { Close(); };
        window.Deactivated+=delegate { Close(); };
    }

    public bool IsOpen { get { return menu.IsOpen; } }
    private void Close() { menu.IsOpen=false; }

    public static Choice[] Matches(string[] aliases,string text,bool filter)
    {
        text=text.Trim();
        int at=text.LastIndexOf('@');
        string prefix=text.Substring(0,at+1);
        string query=filter ? text.Substring(at+1) : "";
        return aliases.Where(x=>x.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)
            .OrderByDescending(x=>x.StartsWith(query,StringComparison.OrdinalIgnoreCase))
            .Select(x=>new Choice { Name=prefix+x,Current=String.Equals(text,prefix+x,StringComparison.OrdinalIgnoreCase) })
            .ToArray();
    }

    private void Show(bool filter)
    {
        string text=field.Text.Trim();
        var matches=Matches(aliases,text,filter);
        caption.Text=filter && text.Length!=0?"匹配的主机":"SSH 配置";
        count.Text=matches.Length==0?"":matches.Length+" 台";
        empty.Visibility=matches.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        empty.Text=text.Length==0?"可直接输入主机名、IP 或 user@host。":"没有匹配的别名，可直接使用输入的地址。";
        list.ItemsSource=matches;
        list.SelectedItem=matches.FirstOrDefault(x=>x.Current);
        menu.IsOpen=true;
        ScrollToSelection();
    }

    private void ScrollToSelection()
    {
        if (list.Items.Count>0) list.ScrollIntoView(list.SelectedItem??list.Items[0]);
    }

    private void Choose(Choice choice)
    {
        choosing=true;
        try { field.Text=choice.Name; field.CaretIndex=field.Text.Length; }
        finally { choosing=false; }
        Close();
        field.Focus();
    }

    private void KeyDown(object sender,KeyEventArgs e)
    {
        if ((e.Key==Key.System && e.SystemKey==Key.Down) || e.Key==Key.F4)
        {
            if (menu.IsOpen) Close(); else Show(false);
        }
        else if (e.Key==Key.Down || e.Key==Key.Up)
        {
            if (!menu.IsOpen) Show(false);
            int n=list.Items.Count;
            if (n>0)
            {
                int index=list.SelectedIndex;
                list.SelectedIndex=e.Key==Key.Down ? (index+1)%n : index<=0?n-1:index-1;
                ScrollToSelection();
            }
        }
        else if (!menu.IsOpen) return;
        else if (e.Key==Key.Enter)
        {
            if (list.SelectedItem!=null) Choose((Choice)list.SelectedItem);
            else Close();
            field.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
        else if (e.Key==Key.Escape || (e.Key==Key.System && e.SystemKey==Key.Up)) Close();
        else if (e.Key==Key.Tab) { Close(); return; }
        else return;
        e.Handled=true;
    }
}
