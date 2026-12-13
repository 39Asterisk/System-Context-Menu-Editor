using Microsoft.Win32;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.ComponentModel;
using NewMenuNames;

internal static class ShellProbe
{
    [ComImport, Guid("000214E8-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellExtInit
    {
        void Initialize(IntPtr folder, IntPtr data, IntPtr key);
    }
    [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        void InvokeCommand(ref Command command);
        [PreserveSig] int GetCommandString(IntPtr id, uint flags, IntPtr reserved, IntPtr output, uint size);
        void HandleMenuMsg(uint msg, IntPtr menu, IntPtr param);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Command
    {
        public int size, mask;
        public IntPtr window, verb, parameters, directory;
        public int show, hotkey;
        public IntPtr icon;
    }
    [DllImport("advapi32.dll")] static extern int RegOverridePredefKey(IntPtr root, IntPtr key);
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)] static extern IntPtr ILCreateFromPathW(string directory);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll")] static extern IntPtr GetSubMenu(IntPtr menu, int index);
    [DllImport("user32.dll")] static extern uint GetMenuItemID(IntPtr menu, int index);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetMenuStringW(IntPtr menu, int index, StringBuilder name, int max, uint flags);

    static void Map(int hive, RegistryKey key)
    {
        int result = RegOverridePredefKey(new IntPtr(hive), key == null ? IntPtr.Zero : key.Handle.DangerousGetHandle());
        if (result != 0) throw new Win32Exception(result);
    }

    static void Setup(RegistryKey profile, RegistryKey classes)
    {
        using (var cache = profile.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Discardable\PostSetup\ShellNew"))
            cache.SetValue("Classes", new [] { ".lnk", "Folder" });
        using (var folder = classes.CreateSubKey(@"Folder\ShellNew"))
        {
            folder.SetValue("Directory","");
            using (var config = folder.CreateSubKey("Config"))
                foreach (string v in new [] {"AllDrives","IsFolder","NoExtension"}) config.SetValue(v,"");
        }
        using (var link = classes.CreateSubKey(@".lnk\ShellNew"))
        {
            link.SetValue("NullFile", "");
            using (var config = link.CreateSubKey("Config")) config.SetValue("DontRename", "");
        }
        using (var key = classes.OpenSubKey("Folder",true)) key.SetValue("", "Folder");
        using (var key = classes.OpenSubKey(".lnk",true)) key.SetValue("", "lnkfile");
        using (var key = classes.CreateSubKey("lnkfile")) key.SetValue("", "Shortcut");
    }

    static void Probe(object shell, string dir, string[] expected, bool restored)
    {
        IntPtr pidl = ILCreateFromPathW(dir);
        if (pidl == IntPtr.Zero) throw new InvalidOperationException("No folder PIDL");
        IntPtr menu = CreatePopupMenu();
        try
        {
            ((IShellExtInit)shell).Initialize(pidl, IntPtr.Zero, IntPtr.Zero);
            var handler = (IContextMenu2)shell;
            int hr = handler.QueryContextMenu(menu, 0, 1, 0x7FFF, 0);
            Marshal.ThrowExceptionForHR(hr);
            IntPtr popup = GetSubMenu(menu, 0);
            if (popup == IntPtr.Zero) throw new InvalidOperationException("No popup " + hr);
            handler.HandleMenuMsg(0x0117, popup, IntPtr.Zero);
            bool folder = false, shortcut = false;
            for (int i = 0; i < GetMenuItemCount(popup); i++)
            {
                var buffer = new StringBuilder(512);
                GetMenuStringW(popup,i,buffer,buffer.Capacity,0x400);
                uint id = GetMenuItemID(popup,i);
                string label = Field.All[0].DisplayDefault(buffer.ToString());
                if (label == expected[0] || label == expected[2])
                {
                    if (id < 1 || id > 0x7FFF) throw new InvalidOperationException("Unexpected menu ID");
                    if (label == expected[0]) folder = true;
                    else shortcut = true;
                    Command command = new Command {size=Marshal.SizeOf(typeof(Command)), mask=0x400, verb=new IntPtr(id-1), show=1};
                    handler.InvokeCommand(ref command);
                }
            }
            string mode = restored ? "restored Windows" : "custom";
            Tests.Check(folder && shortcut, "Shell displays both " + mode + " menu labels");
            Tests.Check(Directory.Exists(Path.Combine(dir, expected[1])), "Shell created folder with " + mode + " name");
            Tests.Check(File.Exists(Path.Combine(dir, expected[3] + ".lnk")), "Shell created " + mode + " .lnk placeholder without wizard");
        }
        finally { DestroyMenu(menu); Marshal.FreeCoTaskMem(pidl); }
    }

    internal static void Run(RegistryKey profile, string dir, string[] expected, bool restored)
    {
        const int user = unchecked((int)0x80000001), root = unchecked((int)0x80000000);
        object shell = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("D969A300-E7FF-11D0-A93B-00A0C90F2719")));
        Directory.CreateDirectory(dir);
        using (var classes = profile.CreateSubKey(@"Software\Classes"))
        {
            Setup(profile,classes);
            try
            {
                Map(user, profile);
                Map(root, classes);
                Probe(shell,dir,expected,restored);
            }
            finally
            {
                Map(root,null);
                Map(user,null);
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }
}
