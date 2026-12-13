using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

namespace NewMenuNames
{
    internal sealed class Snapshot
    {
        internal readonly Value Revision;
        internal readonly Value[] Stored = new Value[Field.All.Length];
        internal readonly string[] Names = new string[Field.All.Length];
        internal readonly string[] Defaults = new string[Field.All.Length];
        internal readonly bool Ready;
        internal bool Broken;

        internal Snapshot(Value revision)
        {
            Revision = revision;
            Guid id;
            Ready = Guid.TryParseExact(revision.Text, "N", out id);
        }
    }

    internal enum Change { Initialize, Apply, Restore }

    internal sealed class OperationResult
    {
        internal readonly string Message;
        internal readonly bool Warning;

        internal OperationResult(string message, bool warning = false)
        {
            Message = message;
            Warning = warning;
        }
    }

    internal sealed class MenuService
    {
        private readonly StringResources resources;
        private readonly Action notify;

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        internal static MenuService ForCurrentUser()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(local)) throw new IOException("无法找到当前用户的本地应用数据目录。");
            return new MenuService(Path.Combine(local, "NewMenuNames", "Strings"),
                () => SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero));
        }

        internal MenuService(string directory, Action notify)
        {
            resources = new StringResources(directory);
            this.notify = notify;
        }

        internal Snapshot Read()
        {
            using (var store = new RegistryStore(false))
            {
                var view = new Snapshot(store.Revision);
                foreach (Field field in Field.All)
                {
                    int i = field.Index;
                    view.Stored[i] = store.Get(field);
                    view.Names[i] = view.Defaults[i] = StringResources.DefaultName(field);
                    string reference = view.Stored[i].Text;
                    if (!view.Ready || !resources.Owns(reference, field)) continue;
                    string custom = resources.ReadCustom(reference, field);
                    if (custom == null) view.Broken = true;
                    else view.Names[i] = custom;
                }
                return view;
            }
        }

        internal OperationResult Execute(Change action, Snapshot view, string[] input)
        {
            if (view == null) throw new ArgumentNullException("view");
            if (!Enum.IsDefined(typeof(Change), action)) throw new ArgumentOutOfRangeException("action");
#if TESTS
            string mutexName = @"Local\" + RegistryStore.TestId;
#else
            string sid;
            using (WindowsIdentity user = WindowsIdentity.GetCurrent()) sid = user.User.Value;
            string mutexName = @"Global\NewMenuNames-" + sid;
#endif
            using (var mutex = new Mutex(false, mutexName))
            {
                bool entered;
                try { entered = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { entered = true; }
                if (!entered) throw new InvalidOperationException("另一个窗口正在保存，请稍后重新读取。");
                try { return ChangeLocked(action, view, input); }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private OperationResult ChangeLocked(Change action, Snapshot view, string[] input)
        {
            var changed = new bool[Field.All.Length];
            var custom = new string[Field.All.Length];
            if (action == Change.Apply)
            {
                if (!view.Ready) throw new InvalidOperationException("请先初始化。");
                if (input == null || input.Length != Field.All.Length) throw new ArgumentException("名称数量不正确。");
                foreach (Field field in Field.All)
                {
                    int i = field.Index;
                    string problem = field.Problem(input[i]);
                    if (problem != null) throw new ArgumentException(problem);
                    changed[i] = input[i] != view.Names[i];
                    if (changed[i] && input[i] != view.Defaults[i]) custom[i] = input[i];
                }
                if (!Array.Exists(changed, flag => flag)) return new OperationResult("没有需要应用的更改。");
            }
            else if (action == Change.Restore)
            {
                foreach (Field field in Field.All) changed[field.Index] = true;
            }

            string[] previous = Array.ConvertAll(view.Stored, v => v.Text);
            string[] next = (string[])previous.Clone();
            string file = null;
            try
            {
                if (Array.Exists(custom, name => name != null)) file = resources.Create(custom);
                using (var store = new RegistryStore(true))
                {
                    if (!store.Revision.Same(view.Revision)) throw Conflict();
                    if (action == Change.Initialize && view.Ready) return new OperationResult("已经初始化，已保留本工具保存的名称。");
                    foreach (Field field in Field.All)
                    {
                        int i = field.Index;
                        Value current = store.Get(field);
                        if (!view.Stored[i].Same(current)) throw Conflict();
                        if (!changed[i]) continue;
                        // Use the machine value only when it actually is the Windows
                        // default. Never restore a previous user or vendor nickname.
                        if (custom[i] != null) next[i] = "@" + file + field.Suffix;
                        else next[i] = store.MachineName(field) == field.Standard ? null : field.Standard;
                        if (next[i] == null ? current != Value.Missing : current.Text != next[i])
                            store.Put(field, next[i]);
                    }
                    store.SetRevision(action == Change.Restore ? null : Guid.NewGuid().ToString("N"));
                    store.Commit();
                }
            }
            catch
            {
                // Clean only the unpublished file, never a prior or currently live one.
                if (file != null)
                {
                    var staged = new string[custom.Length];
                    foreach (Field field in Field.All)
                        if (custom[field.Index] != null) staged[field.Index] = "@" + file + field.Suffix;
                    resources.Retire(staged, previous);
                }
                throw;
            }

            if (action == Change.Initialize) return new OperationResult("已解锁编辑。修改名称后，点击“应用更改”。");
            // Commit is final. Never report rollback for a post-commit warning.
            try
            {
                notify();
                resources.Retire(previous, next);
                using (var store = new RegistryStore(false))
                {
                    foreach (Field field in Field.All)
                    {
                        int i = field.Index;
                        if (changed[i] && store.EffectiveName(field) != (next[i] ?? field.Standard))
                            return new OperationResult("已保存，但系统合并视图中的" + field.Label + "与预期不同，请检查系统关联或策略。", true);
                    }
                }
            }
            catch (Exception ex) { return new OperationResult("更改已提交，刷新或核对时出现问题。" + ex.Message, true); }
            return new OperationResult(action == Change.Restore
                ? "已还原 Windows 默认名称。再次初始化即可编辑。"
                : "已应用。请重新打开右键菜单查看效果。");
        }

        private static InvalidOperationException Conflict()
        {
            return new InvalidOperationException("设置已在其他位置更改。请点击“重新读取”后再试。");
        }
    }
}
