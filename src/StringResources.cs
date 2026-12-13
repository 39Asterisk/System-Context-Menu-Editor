using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace NewMenuNames
{
    internal sealed class StringResources
    {
        private readonly string directory;
        private readonly string prefix;

        internal StringResources(string directory)
        {
            this.directory = Path.GetFullPath(directory);
            prefix = "@" + Path.Combine(this.directory, "Names-");
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr BeginUpdateResourceW(string path, bool deleteExistingResources);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool UpdateResourceW(IntPtr handle, IntPtr type, IntPtr block, ushort language, byte[] data, int size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool EndUpdateResourceW(IntPtr handle, bool discard);
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHLoadIndirectString(string source, StringBuilder target, int size, IntPtr reserved);

        private static string ReadString(string reference)
        {
            var target = new StringBuilder(1024);
            int hr = SHLoadIndirectString(reference, target, target.Capacity, IntPtr.Zero);
            return hr == 0 && target.Length != 0 ? target.ToString() : null;
        }

        internal static string DefaultName(Field field)
        {
            string reference = "@" + Path.Combine(Environment.SystemDirectory, "shell32.dll") +
                ",-" + field.SystemId.ToString(CultureInfo.InvariantCulture);
            string text = ReadString(reference);
            if (text == null)
                throw new InvalidOperationException("无法读取 Windows 默认名称 " + field.Standard + "，请检查系统语言资源。");
            return field.DisplayDefault(text);
        }

        // Never resolve a DLL supplied by an arbitrary existing registry value.
        internal bool Owns(string reference, Field field)
        {
            if (reference == null || !reference.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            string suffix = ".dll" + field.Suffix;
            if (reference.Length != prefix.Length + 32 + suffix.Length ||
                !reference.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return false;
            Guid id;
            return Guid.TryParseExact(reference.Substring(prefix.Length, 32), "N", out id);
        }

        internal string ReadCustom(string reference, Field field)
        {
            if (!Owns(reference, field)) return null;
            string file = FileName(reference, field);
            // An inaccessible or concurrently removed file must not block Restore.
            try
            {
                if (!File.Exists(file) || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
                    (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            string text = ReadString(reference);
            if (text == null) return null;
            string decoded = field.Decode(text);
            return field.Problem(decoded) == null && field.Encode(decoded) == text ? decoded : null;
        }

        private static string FileName(string reference, Field field)
        {
            return reference.Substring(1, reference.Length - 1 - field.Suffix.Length);
        }

        // RT_STRING block 2 contains 16 length-prefixed UTF-16 strings (IDs 16..31).
        private static byte[] MakeBlock(string[] names)
        {
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer, Encoding.Unicode))
            {
                for (int i = 0; i < 16; i++)
                {
                    string text = i < Field.All.Length && names[i] != null ? Field.All[i].Encode(names[i]) : "";
                    writer.Write((ushort)text.Length);
                    writer.Write(Encoding.Unicode.GetBytes(text));
                }
                return buffer.ToArray();
            }
        }

        private static void AddTable(string file, byte[] table)
        {
            IntPtr update = BeginUpdateResourceW(file, false);
            if (update == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            bool ok = false;
            try
            {
                ok = UpdateResourceW(update, new IntPtr(6), new IntPtr(2), 0, table, table.Length);
                if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally
            {
                if (!EndUpdateResourceW(update, !ok) && ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        // One immutable file per batch. Only the slots being customized have data.
        internal string Create(string[] names)
        {
            string file = prefix.Substring(1) + Guid.NewGuid().ToString("N") + ".dll";
            if (file.Length > 245 || file.IndexOfAny(new [] {',', '%', ';'}) >= 0 || file.StartsWith(@"\\", StringComparison.Ordinal))
                throw new IOException("本地应用数据路径过长、含特殊符号或位于网络位置，无法安全引用字符串资源。");
            Directory.CreateDirectory(directory);
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("名称资源目录不能是重解析点。");
            bool created = false;
            try
            {
                using (var template = Assembly.GetExecutingAssembly().GetManifestResourceStream("Strings.dll"))
                using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    if (template == null) throw new InvalidDataException("缺少内嵌的字符串模板，请重新构建。");
                    template.CopyTo(output);
                }
                AddTable(file, MakeBlock(names));
                using (var output = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.Read))
                    output.Flush(true);
                foreach (Field field in Field.All)
                {
                    string name = names[field.Index];
                    if (name != null && ReadCustom("@" + file + field.Suffix, field) != name)
                        throw new InvalidDataException(field.Label + "无法被 Windows 正确读取。");
                }
                return file;
            }
            catch
            {
                if (created) TryDelete(file);
                throw;
            }
        }

        // Only consider exact application-owned names that lost their last reference.
        internal void Retire(string[] oldReferences, string[] currentReferences)
        {
            foreach (Field field in Field.All)
            {
                string reference = oldReferences[field.Index];
                if (!Owns(reference, field)) continue;
                string file = FileName(reference, field);
                if (!Array.Exists(currentReferences, s => s != null &&
                    s.StartsWith("@" + file + ",", StringComparison.OrdinalIgnoreCase))) TryDelete(file);
            }
        }

        private void TryDelete(string file)
        {
            // A stale resource held by Explorer must not turn a successful commit into an error.
            try
            {
                if (File.Exists(file) && (File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0)
                    File.Delete(file);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
