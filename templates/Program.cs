using System;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        MessageBox.Show("第一个工具已启动。请修改 Program.cs 实现你的功能。", "__TOOL__");
    }
}
