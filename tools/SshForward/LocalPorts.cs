using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Linq;
using System.Text.RegularExpressions;

public sealed class PortUnavailable : IOException
{
    public readonly string Heading;
    public readonly int Code;

    public PortUnavailable(string heading,string reason,int code) : base(reason)
    {
        Heading=heading;
        Code=code;
    }
}

public static class LocalPorts
{
    // Binding a socket is enough to test a local reservation. Never open a listener here.
    private static int Probe(int port,out int assigned)
    {
        assigned=0;
        using (var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp))
        {
            socket.ExclusiveAddressUse=true;
            try
            {
                socket.Bind(new IPEndPoint(IPAddress.Loopback,port));
                assigned=((IPEndPoint)socket.LocalEndPoint).Port;
                return 0;
            }
            catch (SocketException e) { return e.NativeErrorCode; }
        }
    }

    public static string RangeFor(string output,int port)
    {
        foreach (Match match in Regex.Matches(output,@"(?m)^[ \t]*(\d{1,5})[ \t]+(\d{1,5})[ \t]*\*?[ \t]*\r?$"))
        {
            int start=Int32.Parse(match.Groups[1].Value),end=Int32.Parse(match.Groups[2].Value);
            if (start<=port && port<=end) return start+"–"+end;
        }
        return null;
    }

    private static string Exclusion(int port)
    {
        try
        {
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"netsh.exe"),
                "interface ipv4 show excludedportrange protocol=tcp") {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true
            };
            using (var p=Process.Start(info))
            {
                var output=p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(1600)) { if (!p.HasExited) p.Kill(); return null; }
                if (p.ExitCode==0 && output.Wait(300)) return RangeFor(output.Result,port);
            }
        }
        catch (Exception) { /* Lack of diagnostic access must not be mistaken for occupancy. */ }
        return null;
    }

    public static void Require(int port)
    {
        int assigned;
        int code=Probe(port,out assigned);
        if (code==0) return;
        if (code==10013)
        {
            string range=Exclusion(port);
            if (range!=null) throw new PortUnavailable("本机端口已被系统保留",
                "Windows 保留了 TCP 端口 "+range+"。\n即使没有程序监听，也无法使用 "+port+"。",code);
        }
        bool listening=false;
        try
        {
            listening=IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(
                p=>p.Port==port && (p.Address.Equals(IPAddress.Loopback) || p.Address.Equals(IPAddress.Any)));
        }
        catch (NetworkInformationException) {}
        if (listening || code==10048)
            throw new PortUnavailable("本机端口已被占用","端口 "+port+" 正在使用。换一个本机端口即可保留现有连接。",code);
        throw new PortUnavailable("本机端口不可用","Windows 无法绑定 127.0.0.1:"+port+"（错误 "+code+"）。请换一个本机端口。",code);
    }

    public static int Alternative(ForwardRule rule,IEnumerable<int> saved)
    {
        var avoid=new HashSet<int>(saved) { rule.LocalPort };
        int assigned;
        // Preserve the remote port as the suffix whenever a prefix fits.
        for (int prefix=1;prefix<=9;prefix++)
        {
            int candidate=Int32.Parse(prefix.ToString()+rule.RemotePort);
            if (candidate>65535) break;
            if (!avoid.Contains(candidate) && Probe(candidate,out assigned)==0) return candidate;
        }
        for (int i=0;i<8;i++)
            if (Probe(0,out assigned)==0 && !avoid.Contains(assigned)) return assigned;
        return 0;
    }
}
