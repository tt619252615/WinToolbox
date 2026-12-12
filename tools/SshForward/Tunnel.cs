using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.ComponentModel;

public sealed class Tunnel : INotifyPropertyChanged, IDisposable
{
    public ForwardRule Rule { get; private set; }
    public bool Running { get { return child!=null; } }
    public bool Ready { get; private set; }
    public bool Web { get { return Ready && Rule.Protocol!="TCP"; } }
    public string Action { get { return Running ? "停止" : "启动"; } }
    public string Status { get; private set; }
    public string Detail { get; private set; }
    public string Color { get { return Detail.Length>0?"#AB4B28":Ready?"#007865":Running?"#376AAB":"#647989"; } }
    public event PropertyChangedEventHandler PropertyChanged;
    private Process child;
    private Stopwatch elapsed;
    private readonly object gate=new object();
    private string lastError="";
    public Tunnel(ForwardRule rule)
    {
        rule.Validate();
        Rule=rule;
        Update("未启动","",false);
    }
    private void Update(string status,string detail,bool ready)
    {
        Status=status; Detail=detail; Ready=ready;
        var changed=PropertyChanged;
        if (changed!=null) changed(this,new PropertyChangedEventArgs(""));
    }

    // Verify the owner PID rather than treating another process's listener as success.
    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sorted, int family, int kind, int reserved);
    private static bool OwnsPort(int port,int pid)
    {
        int size=0;
        GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,3,0);
        if (size<4) return false;
        IntPtr table=Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(table,ref size,false,2,3,0)!=0) return false;
            int count=Marshal.ReadInt32(table);
            // MIB_TCPROW_OWNER_PID has six DWORDs. Address and port use network order.
            for (int i=0;i<count;i++)
            {
                int offset=4+24*i;
                if (Marshal.ReadInt32(table,offset+20)==pid && Marshal.ReadInt32(table,offset+4)==0x0100007f &&
                    Marshal.ReadByte(table,offset+8)*256+Marshal.ReadByte(table,offset+9)==port) return true;
            }
            return false;
        }
        finally { Marshal.FreeHGlobal(table); }
    }

    public void Start()
    {
        if (Running) return;
        var ssh=Path.Combine(Environment.SystemDirectory,@"OpenSSH\ssh.exe");
        if (!File.Exists(ssh)) throw new FileNotFoundException("请先安装 Windows OpenSSH 客户端。");
        string args=Rule.Arguments();
        using (var probe=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp))
        {
            probe.ExclusiveAddressUse=true;
            try { probe.Bind(new IPEndPoint(IPAddress.Loopback,Rule.LocalPort)); }
            catch (SocketException) { throw new IOException("本机端口 "+Rule.LocalPort+" 已占用或不可用，请换一个端口。"); }
        }
        var p=new Process { StartInfo=new ProcessStartInfo(ssh,args) {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true, RedirectStandardInput=true
        }};
        p.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs e) {
            if (String.IsNullOrWhiteSpace(e.Data)) return;
            lock (gate) if (p==child) lastError=e.Data.Length>320?e.Data.Substring(0,320):e.Data;
        };
        try
        {
            p.Start();
            lock (gate) { child=p; lastError=""; }
            p.StandardInput.Close();
            p.BeginErrorReadLine();
            elapsed=Stopwatch.StartNew();
            Update("连接中","",false);
        }
        catch
        {
            if (child==p) Stop(); else p.Dispose();
            throw;
        }
    }

    private static string Explain(string error)
    {
        var s=error.ToLowerInvariant();
        if (s.Contains("permission denied")) return "SSH 认证失败，请检查账号、密钥或 ssh-agent。";
        if (s.Contains("host key verification") || s.Contains("identification has changed"))
            return "主机密钥尚未确认或已变化，请在终端核对 SSH 指纹。";
        if (s.Contains("could not resolve")) return "无法解析 SSH 主机，请检查别名和网络。";
        if (s.Contains("administratively prohibited")) return "SSH 服务器不允许这条转发。";
        if (s.Contains("connection refused")) return "连接被拒绝，请检查主机、端口及服务监听地址。";
        return error.Length==0?"SSH 连接已关闭，可以重新启动。":error;
    }

    public void Poll()
    {
        var p=child;
        if (p==null) return;
        if (p.HasExited)
        {
            p.WaitForExit();
            string error;
            lock (gate) { error=lastError; child=null; }
            p.Dispose();
            Update("已断开",Explain(error),false);
            return;
        }
        if (!Ready)
        {
            if (OwnsPort(Rule.LocalPort,p.Id)) Update("监听中","",true);
            else if (elapsed.Elapsed.TotalSeconds>35)
            {
                Stop();
                Update("超时","未确认 SSH 已成功监听，请检查登录配置和端口。",false);
            }
        }
        if (Ready)
        {
            string error;
            lock (gate) { error=lastError; lastError=""; }
            if (error.IndexOf("open failed",StringComparison.OrdinalIgnoreCase)>=0)
                Update("监听中","上次访问失败 · "+Explain(error),true);
        }
    }
    public void Stop()
    {
        var p=child;
        if (p==null) return;
        try { if (!p.HasExited) p.Kill(); }
        catch (InvalidOperationException) { if (!p.HasExited) throw; }
        if (!p.WaitForExit(2000)) throw new IOException("SSH 进程未退出，请稍后再试。");
        lock (gate) child=null;
        p.Dispose();
        Update("已停止","",false);
    }
    public void Dispose() { Stop(); }
}
