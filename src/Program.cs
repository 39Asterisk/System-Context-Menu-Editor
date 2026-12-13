using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

[assembly: AssemblyTitle("新建菜单改名")]
[assembly: AssemblyDescription("Windows 资源管理器新建菜单名称设置")]
[assembly: AssemblyProduct("NewMenuNames")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: ComVisible(false)]

namespace NewMenuNames
{
    internal static class Program
    {
        [STAThread]
        private static int Main()
        {
            try
            {
                var application = new Application();
                var editor = new MainWindow(MenuService.ForCurrentUser());
                return application.Run(editor.Window);
            }
            catch (Exception error)
            {
                MessageBox.Show(error.GetBaseException().Message, "新建菜单改名 · 运行错误",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }
}
