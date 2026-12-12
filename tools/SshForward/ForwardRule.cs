using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

public sealed class ForwardRule
{
    public string Name { get; set; }
    public string Host { get; set; }
    public int SshPort { get; set; }
    public string Destination { get; set; }
    public int RemotePort { get; set; }
    public int LocalPort { get; set; }
    public string Protocol { get; set; }

    public static int Port(string input,string field)
    {
        int n;
        if (!Int32.TryParse(input.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out n) || n<1 || n>65535)
            throw new ArgumentException(field+"应为 1 到 65535 的整数。");
        return n;
    }
    public static int Suggest(int remote)
    {
        if (remote<1 || remote>65535) throw new ArgumentOutOfRangeException("remote");
        return remote<10000 ? Int32.Parse("1"+remote,CultureInfo.InvariantCulture) : remote;
    }
    private static string Address(string raw)
    {
        string s=(raw??"").Trim();
        if (s.StartsWith("[") && s.EndsWith("]") && s.Contains(":")) s=s.Substring(1,s.Length-2);
        if (s.Length<=253 && Regex.IsMatch(s,@"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\z")) return s;
        IPAddress ip;
        if (Regex.IsMatch(s,@"\A[0-9a-fA-F:.]+\z") && IPAddress.TryParse(s,out ip)
            && ip.AddressFamily==AddressFamily.InterNetworkV6) return ip.ToString();
        throw new ArgumentException("地址请填主机名或 IP，端口请单独填写。");
    }
    public void Validate()
    {
        var parts=(Host??"").Trim().Split('@');
        if (parts.Length>2 || (parts.Length==2 && !Regex.IsMatch(parts[0],@"\A[a-zA-Z0-9_][a-zA-Z0-9_.-]*\z")))
            throw new ArgumentException("SSH 主机请填写别名或 user@host。");
        Host=(parts.Length==2?parts[0]+"@":"")+Address(parts.Last());
        Destination=Address(Destination);
        if (SshPort<0 || SshPort>65535 || LocalPort<1 || LocalPort>65535 || RemotePort<1 || RemotePort>65535)
            throw new ArgumentException("端口应在 1 到 65535 之间。");
        if (Protocol!="HTTP" && Protocol!="HTTPS" && Protocol!="TCP") throw new ArgumentException("访问方式无效。");
        Name=(Name??"").Trim();
        if (Name.Length==0) Name=Host+" · "+RemotePort;
        if (Name.Length>320 || Name.Any(Char.IsControl)) throw new ArgumentException("名称过长或含控制字符。");
    }
    [ScriptIgnore] public string Target { get { return (Destination.Contains(":")?"["+Destination+"]":Destination)+":"+RemotePort; } }
    [ScriptIgnore] public string Local { get { return "127.0.0.1:"+LocalPort; } }
    [ScriptIgnore] public string Access { get { return Protocol=="TCP"?Local:Protocol.ToLowerInvariant()+"://"+Local; } }
    [ScriptIgnore] public string Hop { get { return Host+(SshPort==0?"":" (SSH "+SshPort+")"); } }
    [ScriptIgnore] public string Route { get { return Access+"   →   "+Hop+"   →   "+Target; } }
    public ForwardRule WithLocalPort(int port)
    {
        var copy=(ForwardRule)MemberwiseClone();
        copy.LocalPort=port;
        return copy;
    }
    public string Arguments()
    {
        Validate();
        return "-N -T -o BatchMode=yes -o StrictHostKeyChecking=yes -o ExitOnForwardFailure=yes "+
            "-o ConnectTimeout=15 -o ServerAliveInterval=20 -o ServerAliveCountMax=3 -o ControlPath=none "+
            (SshPort==0?"":"-p "+SshPort+" ")+"-L "+Local+":"+Target+" "+Host;
    }
}

public static class RuleStore
{
    public static List<ForwardRule> Read(string path)
    {
        if (!File.Exists(path)) return new List<ForwardRule>();
        var rules=new JavaScriptSerializer().Deserialize<List<ForwardRule>>(File.ReadAllText(path));
        if (rules==null || rules.Any(r=>r==null)) throw new InvalidDataException("规则文件格式错误。");
        foreach (var r in rules) r.Validate();
        return rules;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    private static extern bool MoveFileEx(string source,string destination,int flags);
    public static void Write(string path,IEnumerable<ForwardRule> rules)
    {
        var list=rules.ToList();
        foreach (var r in list) r.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,new JavaScriptSerializer().Serialize(list));
            if (!MoveFileEx(temp,path,1))
                throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static string[] Aliases(string path)
    {
        if (!File.Exists(path)) return new string[0];
        return File.ReadLines(path).Select(line=>Regex.Match(line,@"^\s*Host(?:\s*=\s*|\s+)([^#]+)",RegexOptions.IgnoreCase))
            .Where(m=>m.Success).SelectMany(m=>Regex.Split(m.Groups[1].Value.Trim(),@"\s+"))
            .Select(s=>s.Trim('"')).Where(s=>Regex.IsMatch(s,@"\A[a-zA-Z0-9_][a-zA-Z0-9_.-]*\z"))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x).ToArray();
    }
}
