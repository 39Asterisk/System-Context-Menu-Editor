using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace NewMenuNames
{
    // Compare even non-string external values exactly. They are never imported as
    // preferences. Missing and empty values must not compare equal.
    internal sealed class Value
    {
        private readonly int type;
        private readonly byte[] data;
        internal static readonly Value Missing = new Value(-1, new byte[0]);

        internal Value(int type, byte[] data) { this.type = type; this.data = data; }

        internal string Text
        {
            get
            {
                if (type != 1 || data.Length < 2 || (data.Length & 1) != 0) return null;
                string text = Encoding.Unicode.GetString(data);
                return text.IndexOf('\0') == text.Length - 1 ? text.Substring(0, text.Length - 1) : null;
            }
        }

        internal bool Same(Value other)
        {
            if (type != other.type || data.Length != other.data.Length) return false;
            for (int i = 0; i < data.Length; i++) if (data[i] != other.data[i]) return false;
            return true;
        }
    }

    // All writes require an active KTM transaction. HKLM and HKCR are read only.
    internal sealed class RegistryStore : IDisposable
    {
        private const string StateKey = @"Software\NewMenuNames", StateValue = "Revision";
        private static readonly IntPtr User = new IntPtr(unchecked((int)0x80000001));
        private static readonly IntPtr Machine = new IntPtr(unchecked((int)0x80000002));
        private static readonly IntPtr Classes = new IntPtr(unchecked((int)0x80000000));
        private const int Query = 1, Set = 2, NotFound = 2, PathNotFound = 3, MoreData = 234;
#if TESTS
        // Test binaries can never target the real settings, including in child processes.
        internal static readonly string TestId = "NewMenuNamesTest_" + Guid.NewGuid().ToString("N");
        internal static readonly string TestPath = @"Software\Classes\" + TestId;
        internal static readonly string TestStatePath = @"Software\" + TestId;
        internal static Action<string> AfterWrite;
#endif
        private static string UserPath(string path)
        {
#if TESTS
            // Exercise a real cross-hive transaction (NTUSER.DAT and UsrClass.dat)
            // but always stay below a fresh, unregistered test namespace.
            return (path == StateKey ? TestStatePath : TestPath) + "\\" + path;
#else
            return path;
#endif
        }
        private readonly SafeFileHandle transaction;
        private bool committed;

        [DllImport("ktmw32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern SafeFileHandle CreateTransaction(IntPtr security, IntPtr id, int options,
            int isolation, int flags, int timeout, string description);
        [DllImport("ktmw32.dll", SetLastError = true)]
        private static extern bool CommitTransaction(SafeFileHandle transaction);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegOpenKeyExW(IntPtr hive, string path, int options, int access, out SafeRegistryHandle key);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegOpenKeyTransactedW(IntPtr hive, string path, int options, int access,
            out SafeRegistryHandle key, SafeFileHandle transaction, IntPtr reserved);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegCreateKeyTransactedW(IntPtr hive, string path, int reserved,
            IntPtr cls, int options, int access, IntPtr security, out SafeRegistryHandle key, IntPtr disposition,
            SafeFileHandle transaction, IntPtr extended);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegQueryValueExW(SafeRegistryHandle key, string name, IntPtr reserved,
            out int kind, [Out] byte[] data, ref int size);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegSetValueExW(SafeRegistryHandle key, string name, int reserved,
            int type, byte[] data, int size);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegDeleteValueW(SafeRegistryHandle key, string name);

        internal RegistryStore(bool writable)
        {
            if (!writable) return;
            transaction = CreateTransaction(IntPtr.Zero, IntPtr.Zero, 0, 0, 0, 0, "NewMenuNames");
            if (transaction.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        internal void Commit()
        {
            EnsureWritable();
            if (!CommitTransaction(transaction)) throw new Win32Exception(Marshal.GetLastWin32Error());
            committed = true;
        }

        public void Dispose()
        {
            // Closing the last handle to an uncommitted transaction rolls it back.
            if (transaction != null) transaction.Dispose();
        }

        private void EnsureWritable()
        {
            if (transaction == null || committed || transaction.IsClosed)
                throw new InvalidOperationException("写入需要有效的注册表事务。");
        }

        private static void Check(int code, string path)
        {
            if (code != 0) throw new Win32Exception(code, path + " 访问失败（" + code + "）" + new Win32Exception(code).Message);
        }

        private Value Read(IntPtr hive, string path, string name)
        {
#if TESTS
            if (hive == Machine) return Read(User, @"Machine\" + path, name);
#endif
            if (hive == User) path = UserPath(path);
            SafeRegistryHandle key;
            int result = transaction != null && hive == User
                ? RegOpenKeyTransactedW(hive, path, 0, Query, out key, transaction, IntPtr.Zero)
                : RegOpenKeyExW(hive, path, 0, Query, out key);
            using (key)
            {
                if (result == NotFound || result == PathNotFound) return Value.Missing;
                Check(result, path);
                byte[] data = new byte[1024];
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    int type, size = data.Length;
                    result = RegQueryValueExW(key, name, IntPtr.Zero, out type, data, ref size);
                    if (result == NotFound) return Value.Missing;
                    if (result == MoreData && size > data.Length && size <= 1024 * 1024)
                    {
                        data = new byte[size];
                        continue;
                    }
                    Check(result, path + "\\" + name);
                    Array.Resize(ref data, size);
                    return new Value(type, data);
                }
                throw new IOException("注册表内容正在变化，请重新读取。");
            }
        }

        private void Write(string path, string name, string text)
        {
            EnsureWritable();
            string relative = path;
            path = UserPath(path);
            SafeRegistryHandle key;
            int result = text == null
                ? RegOpenKeyTransactedW(User, path, 0, Query | Set, out key, transaction, IntPtr.Zero)
                : RegCreateKeyTransactedW(User, path, 0, IntPtr.Zero, 0, Query | Set, IntPtr.Zero,
                      out key, IntPtr.Zero, transaction, IntPtr.Zero);
            using (key)
            {
                if (text == null && (result == NotFound || result == PathNotFound)) return;
                Check(result, path);
                if (text == null)
                {
                    result = RegDeleteValueW(key, name);
                    if (result != NotFound) Check(result, path + "\\" + name);
                }
                else
                {
                    byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
                    Check(RegSetValueExW(key, name, 0, 1, bytes, bytes.Length), path + "\\" + name);
                }
            }
            Value check = Read(User, relative, name);
            if (text == null ? check != Value.Missing : check.Text != text)
                throw new IOException("回读校验失败，已取消更改。" + path + "\\" + name);
#if TESTS
            if (AfterWrite != null) AfterWrite(name);
#endif
        }

        internal Value Revision { get { return Read(User, StateKey, StateValue); } }
        internal void SetRevision(string value) { Write(StateKey, StateValue, value); }
        internal Value Get(Field field) { return Read(User, field.UserPath, field.KeyName); }
        internal void Put(Field field, string reference) { Write(field.UserPath, field.KeyName, reference); }
        internal string MachineName(Field field) { return Read(Machine, field.UserPath, field.KeyName).Text; }
        internal string EffectiveName(Field field)
        {
#if TESTS
            var value = Read(Classes, TestId + "\\" + field.UserPath, field.KeyName);
            return value == Value.Missing ? MachineName(field) : value.Text;
#else
            return Read(Classes, field.ClassPath, field.KeyName).Text;
#endif
        }
    }
}
