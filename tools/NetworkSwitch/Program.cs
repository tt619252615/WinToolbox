using System;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Principal;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool check=args.Length==1 && args[0]=="--check";
        bool helper=args.Length==1 && (args[0]=="--dhcp" || args[0]=="--manual");
        if (args.Length!=0 && !helper && !check) return 2;
        try
        {
            var config=Profile.Load();
            if (check)
            {
                var snapshot=Link.Read(config);
                return snapshot.Ready(snapshot.Dhcp) ? 0 : 3;
            }
            if (helper)
            {
                if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
                    throw new UnauthorizedAccessException("切换网络需要管理员权限。");
                bool first;
                using (var single=new Mutex(true,@"Local\WinToolbox.NetworkSwitch."+config.adapterId,out first))
                {
                    if (!first) throw new InvalidOperationException("另一个窗口正在切换此网卡。");
                    NetworkChange.Apply(config,args[0]=="--dhcp");
                }
                return 0;
            }
            using (var window=new NetworkWindow(config)) Application.Run(window);
            return 0;
        }
        catch (Exception ex)
        {
            if (!check) MessageBox.Show(ex.Message,"网络切换",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
    }
}

internal class NetworkWindow : Form
{
    private readonly Profile config;
    private readonly Label title, subtitle, mode, status;
    private readonly Label[] live=new Label[3];
    private readonly Button dhcp, manual, refresh;
    private bool busy;
    private static readonly Color Ink=Color.FromArgb(24,48,64), Muted=Color.FromArgb(83,105,120),
        Teal=Color.FromArgb(6,119,101), PanelColor=Color.FromArgb(243,247,249);

    private Label TextBoxAt(string text,int x,int y,int w,int h,float size,Color color,bool bold=false)
    {
        var label=new Label { Text=text, Bounds=new Rectangle(x,y,w,h), ForeColor=color,
            AutoEllipsis=true, BackColor=Color.Transparent, TextAlign=ContentAlignment.MiddleLeft,
            Font=new Font("Microsoft YaHei UI",size,bold ? FontStyle.Bold : FontStyle.Regular) };
        Controls.Add(label);
        return label;
    }

    private Button MakeButton(string text,int x,int y,int width,bool primary)
    {
        var b=new Button { Text=text, Bounds=new Rectangle(x,y,width,39), FlatStyle=FlatStyle.Flat,
            Font=new Font("Microsoft YaHei UI",10), BackColor=primary?Teal:Color.White,
            ForeColor=primary?Color.White:Teal, Cursor=Cursors.Hand };
        b.FlatAppearance.BorderColor=primary?Teal:Color.FromArgb(182,211,208);
        Controls.Add(b);
        return b;
    }

    public NetworkWindow(Profile p)
    {
        config=p;
        Text="网络切换 · IPv4";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        MaximizeBox=false;
        BackColor=Color.White;
        ClientSize=new Size(548,364);
        title=TextBoxAt("",22,14,342,35,15,Ink,true);
        subtitle=TextBoxAt("",23,49,485,24,9,Muted);
        mode=TextBoxAt("",353,21,168,28,10,Teal,true);
        mode.TextAlign=ContentAlignment.MiddleRight;
        TextBoxAt("IPv4",24,88,104,30,9,Muted,true);
        TextBoxAt("当前配置",130,88,184,30,9,Muted,true);
        TextBoxAt("已保存的手动配置",322,88,206,30,9,Teal,true);
        string[] names={"地址 / 前缀","默认网关","DNS"};
        string[] values={p.address+"/"+p.prefix,p.gateway,p.dns};
        for (int i=0;i<3;i++)
        {
            int y=119+36*i;
            TextBoxAt("  "+names[i],24,y,104,34,9,Muted).BackColor=PanelColor;
            live[i]=TextBoxAt("",128,y,192,34,10,Ink);
            live[i].BackColor=PanelColor;
            TextBoxAt("  "+values[i],320,y,204,34,10,Ink).BackColor=Color.FromArgb(234,247,244);
        }
        status=TextBoxAt("",23,234,502,52,9,Muted);
        refresh=MakeButton("刷新",24,301,80,false);
        dhcp=MakeButton("切换为自动 DHCP",135,301,183,true);
        manual=MakeButton("恢复手动配置",331,301,193,true);
        refresh.Click+=delegate { Reload(); };
        dhcp.Click+=delegate { Change(true); };
        manual.Click+=delegate { Change(false); };
        FormClosing+=delegate(object sender,FormClosingEventArgs e) { if (busy && e.CloseReason==CloseReason.UserClosing) e.Cancel=true; };
        Reload();
    }

    private void Reload()
    {
        dhcp.Enabled=manual.Enabled=false;
        try
        {
            var state=Link.Read(config);
            title.Text=state.Name;
            subtitle.Text=state.Description+"   ·   "+(state.Connected?"已连接":"未连接");
            mode.Text=state.Label;
            var values=new[]{state.Address,state.Gateway,state.Dns};
            for (int i=0;i<3;i++) live[i].Text="  "+(values[i].Length==0?"—":values[i]);
            state.ValidateChange(!state.Dhcp);
            dhcp.Enabled=!state.Dhcp;
            manual.Enabled=state.Dhcp;
            status.Text="只修改此网卡的 IPv4 和 DNS。切换时网络会短暂中断。";
        }
        catch (Exception ex) { status.Text=ex.Message; }
        foreach (var b in new[]{dhcp,manual})
        {
            b.BackColor=b.Enabled?Teal:PanelColor;
            b.FlatAppearance.BorderColor=b.BackColor;
        }
    }

    private async void Change(bool automatic)
    {
        if (busy) return;
        string target=automatic?"自动获取 IP 和 DNS（DHCP）":"手动配置 "+config.address+"/"+config.prefix;
        string detail=automatic?"若未取得有效租约，将尝试恢复原配置。":"网关 "+config.gateway+"，DNS "+config.dns+"。";
        if (MessageBox.Show(this,"将「"+title.Text+"」切换为"+target+"？\n"+detail+
            "\n切换会暂时断网，可能中断远程连接。","确认切换网络",MessageBoxButtons.OKCancel,
            MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
        busy=true;
        refresh.Enabled=manual.Enabled=dhcp.Enabled=false;
        status.Text="正在应用并核对设置，等待网络就绪…";
        string result=null;
        try
        {
            using (var process=Process.Start(new ProcessStartInfo(Application.ExecutablePath,automatic?"--dhcp":"--manual") {
                Verb="runas",UseShellExecute=true,WorkingDirectory=Environment.SystemDirectory
            }))
            {
                await Task.Run(()=>process.WaitForExit());
                if (process.ExitCode==0) result="已确认配置生效。";
            }
        }
        catch (System.ComponentModel.Win32Exception ex) { result=ex.NativeErrorCode==1223?"已取消切换。":ex.Message; }
        catch (Exception ex) { result=ex.Message; }
        finally
        {
            busy=false;
            refresh.Enabled=true;
            Reload();
            if (result!=null) status.Text=result;
        }
    }
}
