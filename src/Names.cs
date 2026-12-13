using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace NewMenuNames
{
    // The field order also fixes the string table IDs in files written by this app.
    internal sealed class Field
    {
        internal static readonly Field[] All =
        {
            new Field(0, "文件夹的菜单文字",   30317),
            new Field(1, "文件夹的初始名称", 30396),
            new Field(2, "快捷方式的菜单文字", 30318),
            new Field(3, "快捷方式的初始名称", 30397)
        };

        internal readonly int Index, SystemId;
        internal readonly string Label;
        internal bool IsMenu { get { return Index % 2 == 0; } }
        internal string ClassPath { get { return Index < 2 ? @"Folder\ShellNew" : @".lnk\ShellNew"; } }
        internal string UserPath { get { return @"Software\Classes\" + ClassPath; } }
        internal string KeyName { get { return IsMenu ? "MenuText" : "ItemName"; } }
        internal string Standard { get { return "@shell32.dll,-" + SystemId.ToString(CultureInfo.InvariantCulture); } }
        internal string Suffix { get { return ",-" + (16 + Index).ToString(CultureInfo.InvariantCulture); } }

        private Field(int index, string label, int id)
        {
            Index = index;
            Label = label;
            SystemId = id;
        }

        internal string Encode(string text) { return IsMenu ? text.Replace("&", "&&") : text; }
        internal string Decode(string text) { return IsMenu ? text.Replace("&&", "&") : text; }

        internal string DisplayDefault(string value)
        {
            if (!IsMenu) return value;
            // East Asian resources often end in "(&F)". Other locales use "&Folder".
            string label = Regex.Replace(value, @"\s*[\(（]&[A-Za-z][\)）]\s*$", "");
            return Regex.Replace(label, @"&&|&", m => m.Length == 2 ? "&" : "");
        }

        private static readonly Regex Reserved = new Regex(
            @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        internal string Problem(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return Label + "不能为空。";
            if (text != text.Trim()) return Label + "的开头和结尾不能有空格。";
            int limit = IsMenu ? 60 : 120;
            if (text.Length > limit) return Label + "过长，最多 " + limit + " 个 UTF-16 单元。";
            bool visible = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (Char.IsControl(c) || c == '\u2028' || c == '\u2029' ||
                    (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069'))
                    return Label + "含有换行或控制字符。";
                if (Char.IsSurrogate(c) && !Char.IsSurrogatePair(text, i))
                    return Label + "含有不完整的 Unicode 字符。";
                if (!Char.IsWhiteSpace(c) && CharUnicodeInfo.GetUnicodeCategory(text, i) != UnicodeCategory.Format)
                    visible = true;
                if (Char.IsHighSurrogate(c)) i++;
            }
            if (!visible) return Label + "需要可见字符。";
            if (IsMenu) return null;
            if (text.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return Label + "不能包含 " + "\\ / : * ? \" < > |" + "。";
            if (text.EndsWith(".", StringComparison.Ordinal)) return Label + "不能以句点结尾。";
            if (Reserved.IsMatch(text.Split('.')[0].TrimEnd())) return Label + "不能使用 Windows 保留设备名。";
            if (Index == 3 && text.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                return "快捷方式的初始名称无需加 .lnk，Windows 会添加扩展名。";
            return null;
        }
    }
}
