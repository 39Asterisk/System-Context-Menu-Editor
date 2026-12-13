#if !TESTS
#error Test programs require the isolated registry layout.
#endif
using Microsoft.Win32;
using NewMenuNames;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

internal static class Tests
{
    private static int count;
    internal static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("FAIL - " + message);
        Console.WriteLine("PASS - " + message);
        count++;
    }

    private static void Reject<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, message); return; }
        throw new Exception("FAIL - " + message);
    }

    private static void Validation()
    {
        var folder = Field.All[1];
        string[] invalidNames = { "", "   ", ".", "..", "CON", "con.txt", "LPT¹", "Com3 .dll", "PRN", "nul",
            "CONOUT$", "坏:名字", "x/y", "a\\b", "a.", "x ", " x", "x*", "a\0b", "a\nb", "a\u202eb", "\ud801", "\u200b", new string('x',121) };
        Check(invalidNames.All(n => folder.Problem(n) != null), "invalid file names and malformed UTF-16 rejected");
        Check(new [] { "草稿 😊", "A & B", "COM10", "CONtents", ".notes", new string('文',120) }
            .All(n => folder.Problem(n) == null), "legal Unicode and boundary names accepted");
        Check(Field.All[3].Problem("打开.LnK") != null && folder.Problem("打开.lnk") == null, "extension check only for shortcuts");
        Check(Field.All[0].Problem("A/B: 新建?") == null && Field.All[0].Problem(new string('文',61)) != null, "menu-specific limits");
        Check(Field.All[0].DisplayDefault("文件夹(&F)") == "文件夹" && Field.All[2].DisplayDefault("&Shortcut") == "Shortcut", "localized accelerators");
        Check(Field.All[0].Decode(Field.All[0].Encode("A&B && C")) == "A&B && C", "literal ampersands round trip");
        Check(Field.All.Select(f => f.SystemId).SequenceEqual(new[]{30317,30396,30318,30397}), "Windows resource IDs");
    }

    private static int InterruptedChild()
    {
        Console.WriteLine(RegistryStore.TestId);
        Console.Out.Flush();
        using (var store = new RegistryStore(true))
        {
            store.SetRevision("earlier");
            store.Put(Field.All[0], "old");
            store.Commit();
        }
        // Deliberately leave the transaction uncommitted at process exit.
        using (var store = new RegistryStore(true))
        {
            store.Put(Field.All[0], "pending");
            store.Put(Field.All[3], "pending");
            store.SetRevision("pending");
            Environment.Exit(23);
        }
        return 1;
    }

    private static void InterruptedProcess()
    {
        var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--exit-before-commit")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
        };
        using (var process = Process.Start(info))
        {
            if (!process.WaitForExit(15000)) throw new TimeoutException("Transaction test child timed out");
            string id = process.StandardOutput.ReadLine();
            const string prefix = "NewMenuNamesTest_";
            Guid suffix;
            if (id == null || !id.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(id.Substring(prefix.Length), "N", out suffix))
                throw new Exception("Invalid test namespace");
            string state = @"Software\" + prefix + suffix.ToString("N");
            string classes = @"Software\Classes\" + prefix + suffix.ToString("N");
            try
            {
                Check(process.ExitCode == 23, "test process exited during an open transaction");
                using (var marker = Registry.CurrentUser.OpenSubKey(state + @"\Software\NewMenuNames"))
                using (var folder = Registry.CurrentUser.OpenSubKey(classes + "\\" + Field.All[0].UserPath))
                using (var shortcut = Registry.CurrentUser.OpenSubKey(classes + "\\" + Field.All[3].UserPath))
                {
                    Check(marker != null && (string)marker.GetValue("Revision") == "earlier" &&
                        folder != null && (string)folder.GetValue("MenuText") == "old" &&
                        (shortcut == null || shortcut.GetValue("ItemName") == null), "OS rolled both hives back after process exit");
                }
            }
            finally
            {
                Registry.CurrentUser.DeleteSubKeyTree(classes, false);
                Registry.CurrentUser.DeleteSubKeyTree(state, false);
            }
        }
    }

    private static void Run(RegistryKey root, string dir)
    {
        int notices = 0;
        string strings = Path.Combine(dir, "字符串 目录");
        var service = new MenuService(strings, () => notices++);
        string[] custom = { "项目归档", "待归档", "打开入口", "新入口" };
        Snapshot locked = service.Read();
        Check(!locked.Ready && locked.Stored.All(v => v == Value.Missing), "clean launch is locked and read-only");
        Reject<InvalidOperationException>(() => service.Execute(Change.Apply, locked, custom), "initialization required");

        using (var folder = root.CreateSubKey(Field.All[0].UserPath))
        {
            folder.SetValue("MenuText", "User menu");
            folder.SetValue("ItemName", "%userprofile%", RegistryValueKind.ExpandString);
            folder.SetValue("IconPath", "kept");
        }
        using (var link = root.CreateSubKey(Field.All[2].UserPath))
            link.SetValue("MenuText", 123, RegistryValueKind.DWord);
        using (var machine = root.CreateSubKey(@"Machine\" + Field.All[2].UserPath))
        {
            machine.SetValue("ItemName", Field.All[3].Standard);
            machine.SetValue("MenuText", "Vendor shortcut");
        }
        locked = service.Read();
        Check(locked.Names.SequenceEqual(locked.Defaults), "old preferences ignored");
        service.Execute(Change.Initialize, locked, null);
        Snapshot ready = service.Read();
        Check(ready.Ready && notices == 0 && !Directory.Exists(strings) &&
            Field.All.All(f => ready.Stored[f.Index].Same(locked.Stored[f.Index])), "initialize only unlocks");
        using (var held = new Mutex(true, @"Local\" + RegistryStore.TestId))
        {
            Exception conflict = null;
            var worker = new Thread(() =>
            {
                try { service.Execute(Change.Apply, ready, custom); }
                catch (Exception ex) { conflict = ex; }
            });
            worker.Start();
            bool completed = worker.Join(5000);
            held.ReleaseMutex();
            Check(completed && conflict is InvalidOperationException && service.Read().Revision.Same(ready.Revision),
                "overlapping save refused without writing");
        }
        service.Execute(Change.Initialize, ready, null);
        Check(service.Read().Revision.Same(ready.Revision), "repeated initialization is idempotent");
        Reject<ArgumentException>(() => service.Execute(Change.Apply, ready, new []{"valid","CON","ok","ok"}), "whole batch validated first");
        Reject<InvalidOperationException>(() => service.Execute(Change.Restore, locked, null), "outdated window rejected");

        RegistryStore.AfterWrite = name => { if (name == "ItemName") throw new IOException("Injected failure"); };
        try { Reject<IOException>(() => service.Execute(Change.Apply, ready, custom), "failure in a multi-value transaction"); }
        finally { RegistryStore.AfterWrite = null; }
        Snapshot afterFailure = service.Read();
        Check(afterFailure.Revision.Same(ready.Revision) && Field.All.All(f => afterFailure.Stored[f.Index].Same(ready.Stored[f.Index])) &&
            notices == 0 && Directory.GetFiles(strings).Length == 0, "rollback includes registry values, state and unpublished file");

        string[] partial = (string[])ready.Names.Clone();
        partial[0] = "影像 & 文档 😊";
        service.Execute(Change.Apply, ready, partial);
        Snapshot single = service.Read();
        Check(single.Names.SequenceEqual(partial) && Field.All.Skip(1).All(f => single.Stored[f.Index].Same(ready.Stored[f.Index])), "one edit preserves unrelated preferences");
        Check(!single.Broken && notices == 1, "change notification only after commit");
        service.Execute(Change.Apply, single, single.Names);
        Check(notices == 1 && single.Revision.Same(service.Read().Revision), "unchanged names cause no writes");
        var applyResult = service.Execute(Change.Apply, single, custom);
        Check(!applyResult.Warning, "actual HKCR view exposes all four isolated HKCU overrides");
        Snapshot all = service.Read();
        Check(all.Names.SequenceEqual(custom) && Directory.GetFiles(strings).Length == 1, "four names persist and obsolete file retired");
        ShellProbe.Run(root, Path.Combine(dir, "Shell"), custom, false);

        var edit = (string[])all.Names.Clone();
        edit[1] = "副本 二";
        service.Execute(Change.Apply, all, edit);
        Snapshot two = service.Read();
        Check(two.Names.SequenceEqual(edit) && Directory.GetFiles(strings).Length == 2, "shared resource retained on partial update");
        using (var key = root.OpenSubKey(Field.All[2].UserPath, true)) key.SetValue("ItemName","External change");
        Reject<InvalidOperationException>(() => service.Execute(Change.Restore, two, null), "concurrent external modification rejected");
        Snapshot external = service.Read();
        Check(external.Names[3] == external.Defaults[3] && external.Names[1] == edit[1], "unmanaged external reference ignored");
        foreach (string file in Directory.GetFiles(strings)) File.Delete(file);
        Check(service.Read().Broken, "missing resources detected");
        RegistryStore.AfterWrite = name => { if (name == "Revision") throw new IOException("Simulated interruption"); };
        try { Reject<IOException>(() => service.Execute(Change.Restore, external, null), "restore failure before commit"); }
        finally { RegistryStore.AfterWrite = null; }
        Check(service.Read().Ready && service.Read().Stored[3].Text == "External change", "failed restore leaves user state intact");
        var result = service.Execute(Change.Restore, service.Read(), null);
        Snapshot reset = service.Read();
        Check(!reset.Ready && reset.Names.SequenceEqual(reset.Defaults) && !result.Warning, "restore to Windows defaults and lock");
        Check(reset.Stored[0].Text == Field.All[0].Standard && reset.Stored[1].Text == Field.All[1].Standard
            && reset.Stored[2].Text == Field.All[2].Standard && reset.Stored[3] == Value.Missing, "missing, custom and default machine values handled");
        using (var key = root.OpenSubKey(Field.All[0].UserPath))
            Check((string)key.GetValue("IconPath") == "kept" && (string)key.GetValue("Directory") == "", "other shell values intact");
        service.Execute(Change.Restore, reset, null);
        Check(!service.Read().Ready, "restore also available before initialization");
        using (var store = new RegistryStore(false))
            Reject<InvalidOperationException>(() => store.SetRevision("no"), "read-only mode cannot write");
        service.Execute(Change.Initialize, service.Read(), null);
        var warning = new MenuService(strings, () => { throw new IOException("Notification failed"); });
        Check(warning.Execute(Change.Apply, warning.Read(), custom).Warning
            && service.Read().Names.SequenceEqual(custom), "post-commit failure distinguished from rollback");
        string[] standard = service.Read().Names;
        standard[1] = service.Read().Defaults[1];
        service.Execute(Change.Apply, service.Read(), standard);
        Check(service.Read().Stored[1].Text == Field.All[1].Standard && service.Read().Names[0] == custom[0],
            "single field can return to its Windows default independently");
        // Simulate absent machine defaults for all four values. This also gives
        // the process-local Shell view a complete set of restored references.
        using (var key = root.OpenSubKey(@"Machine\" + Field.All[2].UserPath, true)) key.DeleteValue("ItemName");
        service.Execute(Change.Restore, service.Read(), null);
        Check(Directory.GetFiles(strings).Length == 0, "last owned resource retired after restore");
        ShellProbe.Run(root, Path.Combine(dir, "Restored"), reset.Defaults, true);
        WindowTests.Run(service);
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--exit-before-commit") return InterruptedChild();
        string path = RegistryStore.TestPath;
        string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Path.GetFileName(path));
        bool opened = false;
        try
        {
            System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            Validation();
            Directory.CreateDirectory(dir);
            using (var root = Registry.CurrentUser.CreateSubKey(path))
            {
                opened = true;
                Run(root, dir);
                InterruptedProcess();
            }
            Console.WriteLine("All {0} checks passed.", count);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            if (opened)
            {
                Registry.CurrentUser.DeleteSubKeyTree(path, false);
                Registry.CurrentUser.DeleteSubKeyTree(RegistryStore.TestStatePath, false);
            }
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
