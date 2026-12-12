using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

internal sealed class Profile
{
    public Guid adapterId { get; set; }
    public string address { get; set; }
    public int prefix { get; set; }
    public string gateway { get; set; }
    public int gatewayMetric { get; set; }
    public string dns { get; set; }

    public static Profile Load()
    {
        string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"settings.local.json");
        if (!File.Exists(file)) throw new IOException("未找到本机配置。请先填写 settings.local.json 并重新编译。");
        var p=new JavaScriptSerializer().Deserialize<Profile>(File.ReadAllText(file));
        if (p==null || p.adapterId==Guid.Empty || p.prefix<1 || p.prefix>30 || p.gatewayMetric<1 || p.gatewayMetric>9999)
            throw new InvalidDataException("请检查网卡 ID、子网前缀和网关跃点数。");
        foreach (string value in new[]{p.address,p.gateway,p.dns})
        {
            IPAddress parsed;
            if (!IPAddress.TryParse(value,out parsed) || parsed.AddressFamily!=AddressFamily.InterNetwork ||
                value!=parsed.ToString() || parsed.GetAddressBytes()[0]==0 || parsed.GetAddressBytes()[0]>=224)
                throw new InvalidDataException("请检查配置中的 IPv4 地址。");
        }
        uint mask=UInt32.MaxValue << (32-p.prefix);
        uint ip=Number(p.address), gw=Number(p.gateway);
        if (ip==gw || (ip & mask)!=(gw & mask) || (ip & ~mask)==0 || (gw & ~mask)==0 ||
            (ip | mask)==UInt32.MaxValue || (gw | mask)==UInt32.MaxValue)
            throw new InvalidDataException("网关和静态 IP 必须是同网段内的两个有效主机地址。");
        return p;
    }

    private static uint Number(string ip)
    {
        var bytes=IPAddress.Parse(ip).GetAddressBytes();
        if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
        return BitConverter.ToUInt32(bytes,0);
    }

    public string[] Commands(int index,bool automatic)
    {
        if (index<1) throw new InvalidDataException("无效的网卡索引。");
        string target=" name="+index+" source=";
        return new[] {
            "interface ipv4 set address"+target+(automatic ? "dhcp" :
                "static address="+address+"/"+prefix+" gateway="+gateway+" gwmetric="+gatewayMetric)+" store=persistent",
            "interface ipv4 set dnsservers"+target+(automatic ? "dhcp" : "static address="+dns+" validate=no")
        };
    }
}

internal sealed class Link
{
    public int Index;
    public string Name, Description, Address, Gateway, Dns;
    public bool Dhcp, Connected, Simple, Preferred, AutoDns, Saved;
    public string Label { get { return Dhcp ? "自动获取 (DHCP)" : Saved ? "手动配置" : "其他手动配置"; } }

    public static Link Read(Profile p)
    {
        var adapter=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>
            String.Equals(n.Id.Trim('{','}'),p.adapterId.ToString(),StringComparison.OrdinalIgnoreCase));
        if (adapter==null) throw new IOException("未发现指定网卡，已停止。请核对网卡 ID。");
        var props=adapter.GetIPProperties();
        var v4=props.GetIPv4Properties();
        var ips=props.UnicastAddresses.Where(i=>i.Address.AddressFamily==AddressFamily.InterNetwork).ToArray();
        var gateways=props.GatewayAddresses.Where(g=>g.Address.AddressFamily==AddressFamily.InterNetwork).ToArray();
        var dns=props.DnsAddresses.Where(a=>a.AddressFamily==AddressFamily.InterNetwork).ToArray();
        var result=new Link {
            Index=v4.Index, Name=adapter.Name, Description=adapter.Description,
            Dhcp=v4.IsDhcpEnabled, Connected=adapter.OperationalStatus==OperationalStatus.Up,
            Simple=ips.Length<=1 && gateways.Length<=1,
            Address=String.Join(", ",ips.Select(i=>i.Address+"/"+i.PrefixLength)),
            Gateway=String.Join(", ",gateways.Select(g=>g.Address.ToString())),
            Dns=String.Join(", ",dns.Select(a=>a.ToString())),
            Preferred=ips.Length==1 && ips[0].DuplicateAddressDetectionState==DuplicateAddressDetectionState.Preferred &&
                !ips[0].Address.ToString().StartsWith("169.254.") && !ips[0].Address.Equals(IPAddress.Any)
        };
        using (var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\"+p.adapterId.ToString("B")))
        {
            if (key==null) throw new IOException("无法确认网卡的 DNS 设置。");
            result.AutoDns=String.IsNullOrWhiteSpace(Convert.ToString(key.GetValue("NameServer")));
        }
        result.Saved=!result.Dhcp && !result.AutoDns && result.Address==p.address+"/"+p.prefix
            && result.Gateway==p.gateway && result.Dns==p.dns;
        return result;
    }

    public bool Ready(bool automatic)
    {
        return Preferred && Connected && (automatic ?
            Dhcp && AutoDns && !String.IsNullOrEmpty(Gateway) && !String.IsNullOrEmpty(Dns) : Saved);
    }

    public void ValidateChange(bool automatic)
    {
        if (!Connected) throw new IOException("请先接通网线。");
        if (!Simple) throw new IOException("网卡有多个 IPv4 地址或网关，已停止以免覆盖其他设置。");
        if (!Dhcp && !Saved) throw new IOException("当前手动配置已变化，请重新核对已保存的设置。");
        if (Dhcp && !AutoDns) throw new IOException("当前 DHCP 使用自定义 DNS，请先核对，避免覆盖。");
        if (automatic==Dhcp) throw new IOException("当前已经是所选模式。");
    }
}

internal static class NetworkChange
{
    private static void Netsh(string args)
    {
        using (var proc=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"netsh.exe"),args) {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true
        }))
        {
            var output=proc.StandardOutput.ReadToEndAsync();
            if (!proc.WaitForExit(40000))
            {
                if (!proc.HasExited) proc.Kill();
                throw new TimeoutException("等待 Windows 网络设置超时。");
            }
            if (proc.ExitCode!=0) throw new IOException("Windows 网络设置失败。"+output.Result.Trim());
        }
    }

    private static void WriteAndVerify(Profile p,int index,bool automatic)
    {
        foreach (var command in p.Commands(index,automatic))
        {
            if (Link.Read(p).Index!=index) throw new IOException("网卡索引已改变。");
            Netsh(command);
        }
        var watch=Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < (automatic ? 30 : 12))
        {
            Thread.Sleep(500);
            if (Link.Read(p).Ready(automatic)) return;
        }
        throw new IOException(automatic ? "未及时获得有效的 DHCP 地址、网关和 DNS。" : "未确认手动配置已生效。");
    }

    public static void Apply(Profile profile,bool automatic)
    {
        var before=Link.Read(profile);
        before.ValidateChange(automatic);
        try { WriteAndVerify(profile,before.Index,automatic); }
        catch (Exception failure)
        {
            try { WriteAndVerify(profile,before.Index,before.Dhcp); }
            catch (Exception rollback)
            {
                throw new IOException(failure.Message+"\n无法确认恢复成功，请检查网卡。\n"+rollback.Message+
                    "\n已保存的手动配置为 "+profile.address+"/"+profile.prefix+"，网关 "+profile.gateway+"，DNS "+profile.dns);
            }
            throw new IOException(failure.Message+"\n已恢复之前的"+before.Label+"。");
        }
    }
}
