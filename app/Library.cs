using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public class Tool
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    public string Keywords { get; set; }
    public string Kind { get; set; }
    public int Port { get; set; }
    public bool NeedsSettings { get; set; }
    public string FileName { get; set; }

    [ScriptIgnore] public bool Pinned { get; set; }
    [ScriptIgnore] public long LastUsed { get; set; }
    [ScriptIgnore] public bool MissingSettings { get; set; }
    [ScriptIgnore] public bool Exists { get; set; }
    [ScriptIgnore] public ImageSource Icon { get; set; }
    [ScriptIgnore] public string Badge { get; set; }
    [ScriptIgnore] public bool Listening { get; set; }
    [ScriptIgnore] public string Dot
    {
        get
        {
            if (!Exists || MissingSettings || Badge=="端口占用" || Badge=="端口未监听") return "#D5963B";
            return Listening || Port==0 ? "#149E83" : "#99A9B6";
        }
    }
    [ScriptIgnore] public string Caption
    {
        get
        {
            if (Port>0) return "本机服务  ·  " + Port;
            return Kind=="built" ? "内置工具" : "本机程序";
        }
    }
    [ScriptIgnore] public string PinFill { get { return Pinned ? "#087968" : "Transparent"; } }
    [ScriptIgnore] public string PinColor { get { return Pinned ? "#087968" : "#7C8A9B"; } }
    [ScriptIgnore] public string PinHint { get { return Pinned ? "取消置顶" : "置顶"; } }
    [ScriptIgnore] public string Action { get { return MissingSettings ? "配置" : !Exists ? (Kind=="built" ? "查看" : "选择 EXE") : Listening ? "打开" : "启动"; } }

    public Process FindWindowProcess()
    {
        if (!Exists) return null;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(FileName)))
        {
            try
            {
                if (String.Equals(p.MainModule.FileName, FileName, StringComparison.OrdinalIgnoreCase))
                    return p;
            }
            catch (Exception) { /* A different session or an exiting process. */ }
            p.Dispose();
        }
        return null;
    }

    public void Check()
    {
        Exists = Library.IsExe(FileName);
        Listening = false;
        Badge = MissingSettings ? "待配置" : !Exists ? "未找到程序" : NeedsSettings ? "已配置" : "就绪";
        if (Port == 0 || !Exists) return;
        try
        {
            using (var process = FindWindowProcess())
            {
                bool bound = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                    .Any(x => x.Port == Port && IPAddress.IsLoopback(x.Address));
                Listening = process != null && bound;
                Badge = Listening ? "本机端口已监听" : bound ? "端口占用" : process == null ? "未启动" : "端口未监听";
            }
        }
        catch (Exception) { Badge = "状态未知"; }
    }
}

public class Preferences
{
    public bool Compact;
    public List<Tool> Added = new List<Tool>();
    public Dictionary<string,string> Paths = new Dictionary<string,string>();
    public List<string> Pinned = new List<string>();
    public Dictionary<string,long> Recent = new Dictionary<string,long>();
}

public class Library
{
    public readonly string Root;
    public readonly string StatePath;
    public Preferences State;
    public List<Tool> Tools = new List<Tool>();
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();

    public Library(string root, string statePath)
    {
        Root = root;
        StatePath = statePath;
        State = File.Exists(statePath) ? json.Deserialize<Preferences>(File.ReadAllText(statePath)) : new Preferences();
        Reload();
    }

    public static bool IsExe(string path)
    {
        return !String.IsNullOrEmpty(path) && Regex.IsMatch(path, @"^[a-zA-Z]:\\") &&
            String.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path);
    }

    public void Reload()
    {
        var tools = json.Deserialize<List<Tool>>(File.ReadAllText(Path.Combine(Root, "catalog.json")));
        foreach (var t in tools)
        {
            if (!Regex.IsMatch(t.Id, @"\A[A-Za-z][A-Za-z0-9_-]{0,47}\z") || (t.Kind!="external" && t.Kind!="built"))
                throw new InvalidDataException("无效的工具清单。");
            string folder = Path.Combine(Root, "tools", t.Id);
            string settings = Path.Combine(folder, "settings.local.json");
            if (t.Kind == "built")
            {
                t.FileName = Path.Combine(folder, t.Id + ".exe");
                t.MissingSettings = t.NeedsSettings && !File.Exists(settings);
            }
            else
            {
                string path;
                if (!State.Paths.TryGetValue(t.Id, out path) && File.Exists(settings))
                    json.Deserialize<Dictionary<string,string>>(File.ReadAllText(settings)).TryGetValue("path", out path);
                t.FileName = path;
            }
        }
        tools.AddRange(State.Added);
        foreach (var t in tools)
        {
            t.Pinned = State.Pinned.Contains(t.Id);
            long ticks;
            State.Recent.TryGetValue(t.Id, out ticks);
            t.LastUsed = ticks;
            t.Check();
            string icon = t.Kind != "local" ? Path.Combine(Root,"tools",t.Id,"app.ico") : "";
            try
            {
                if (File.Exists(icon))
                {
                    using (var file = File.OpenRead(icon))
                        t.Icon = BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
                            .Frames.OrderByDescending(frame => frame.PixelWidth).First();
                }
                else
                {
                    using (var img = System.Drawing.Icon.ExtractAssociatedIcon(t.Exists ? t.FileName : Path.Combine(Root,"WinToolbox.exe")))
                        t.Icon = Imaging.CreateBitmapSourceFromHIcon(img.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                }
                t.Icon.Freeze();
            }
            catch (Exception) { t.Icon = null; }
        }
        Tools = tools;
    }

    public List<Tool> Filter(string query, string tab)
    {
        var q = Tools.Where(t => String.Join(" ",t.Id,t.Name,t.Description,t.Keywords,Path.GetFileName(t.FileName))
             .IndexOf(query.Trim(),StringComparison.OrdinalIgnoreCase) >= 0);
        if (tab=="recent") return q.Where(t => t.LastUsed>0).OrderByDescending(t => t.LastUsed).ToList();
        if (tab=="pins") q=q.Where(t => t.Pinned);
        return q.OrderByDescending(t => t.Pinned).ThenBy(t => t.Name).ToList();
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode, SetLastError=true)]
    private static extern bool MoveFileEx(string source, string destination, int flags);

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath));
        string temp = StatePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp,json.Serialize(State));
            // Same-directory atomic rename with MOVEFILE_REPLACE_EXISTING.
            if (!MoveFileEx(temp,StatePath,1))
                throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public void SetPath(Tool current, string path)
    {
        if (!IsExe(path)) throw new IOException("请选择本机上的 EXE 文件。");
        if (Tools.Any(t => t!=current && String.Equals(t.FileName,path,StringComparison.OrdinalIgnoreCase)) ||
            String.Equals(Path.Combine(Root,"WinToolbox.exe"),path,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("程序已经在工具箱中。");
        if (current == null)
            State.Added.Add(new Tool { Id=Guid.NewGuid().ToString("N"), Name=Path.GetFileNameWithoutExtension(path),
                FileName=path, Kind="local", Description=path });
        else if (current.Kind=="external") State.Paths[current.Id]=path;
        else if (current.Kind=="local") current.Description=current.FileName=path;
        else throw new InvalidOperationException("内置程序由构建脚本管理。");
        Save();
        Reload();
    }

    public void Remove(Tool tool)
    {
        if (tool.Kind!="local") throw new InvalidOperationException("仓库工具由清单管理。");
        State.Added.Remove(tool);
        State.Pinned.Remove(tool.Id);
        State.Recent.Remove(tool.Id);
        Save();
        Reload();
    }
}
