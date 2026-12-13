using System;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace NewMenuNames
{
    internal sealed class MainWindow
    {
        internal readonly Window Window;
        private readonly MenuService service;
        private readonly Func<string, string, bool> confirm;
        private readonly TextBox[] boxes;
        private readonly TextBlock[] previews;
        private readonly Button primary, restore, refresh;
        private readonly TextBlock status, state;
        private readonly Border badge;
        private readonly System.Windows.Shapes.Ellipse dot;
        private Snapshot view;
        private bool busy, updating, dirty;

        internal MainWindow(MenuService service, Func<string, string, bool> confirm = null)
        {
            this.service = service;
            this.confirm = confirm ?? Confirm;
            Window = (Window)Load("MainWindow.xaml");
            Window.MaxHeight = Math.Max(Window.MinHeight, SystemParameters.WorkArea.Height);
            Window.Width = Math.Min(Window.Width, Math.Max(Window.MinWidth, SystemParameters.WorkArea.Width));
            Get<ContentControl>("Logo").Content = Load("Logo.xaml");
            boxes = new [] { "FolderMenu", "FolderName", "ShortcutMenu", "ShortcutName" }.Select(Get<TextBox>).ToArray();
            previews = Field.All.Select(f => Get<TextBlock>("Preview" + f.Index)).ToArray();
            primary = Get<Button>("Primary");
            restore = Get<Button>("Restore");
            refresh = Get<Button>("Refresh");
            badge = Get<Border>("Badge");
            dot = Get<System.Windows.Shapes.Ellipse>("Dot");
            state = Get<TextBlock>("State");
            status = Get<TextBlock>("Status");
            foreach (var box in boxes) box.TextChanged += (s, e) => { if (!updating) Update(null); };
            primary.Click += (s, e) => Execute(view.Ready ? Change.Apply : Change.Initialize);
            restore.Click += (s, e) =>
            {
                if (this.confirm("还原 Windows 默认名称？",
                    "文件夹和快捷方式的菜单文字、初始名称都会恢复为 Windows 默认值。\n\n" +
                    "这会覆盖原有自定义名称，放弃未保存的编辑，并重新锁定输入框。确定要继续吗？"))
                    Execute(Change.Restore);
            };
            refresh.Click += (s, e) => { if (CanDiscard()) Reload(null); };
            Window.PreviewKeyDown += OnKey;
            Window.Closing += OnClosing;
            Reload(null);
        }

        private static object Load(string name)
        {
            // Only load application XAML embedded at build time.
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (stream == null) throw new InvalidOperationException("找不到内嵌界面 " + name);
                return XamlReader.Load(stream);
            }
        }

        private T Get<T>(string name) where T : FrameworkElement
        {
            var element = Window.FindName(name) as T;
            if (element == null) throw new InvalidOperationException("界面控件缺失 " + name);
            return element;
        }

        private bool Confirm(string title, string question)
        {
            return MessageBox.Show(Window, question, title, MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        private bool CanDiscard()
        {
            return !dirty || confirm("有未应用的更改", "要放弃当前输入的名称吗？");
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            e.Cancel = busy || !CanDiscard();
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (busy) return;
            if (e.Key == Key.F5)
            {
                e.Handled = true;
                if (CanDiscard()) Reload(null);
            }
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && view != null && view.Ready && primary.IsEnabled)
            {
                e.Handled = true;
                Execute(Change.Apply);
            }
        }

        private static Brush ColorBrush(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }

        private void Message(string text, bool error)
        {
            status.Foreground = error ? ColorBrush("#B72B2A") : (Brush)Window.Resources["Muted"];
            status.Text = text;
            status.ToolTip = text;
        }

        private void Reload(OperationResult result)
        {
            updating = true;
            try
            {
                view = service.Read();
                foreach (var f in Field.All)
                {
                    boxes[f.Index].IsUndoEnabled = false;
                    boxes[f.Index].Text = view.Names[f.Index];
                    boxes[f.Index].IsUndoEnabled = true;
                    boxes[f.Index].ToolTip = "Windows 默认值为“" + view.Defaults[f.Index] + "”";
                    boxes[f.Index].CaretIndex = 0;
                }
                Update(result);
            }
            catch (Exception ex)
            {
                view = null;
                dirty = false;
                primary.IsEnabled = restore.IsEnabled = false;
                refresh.IsEnabled = true;
                foreach (var box in boxes) box.IsEnabled = false;
                state.Text = "读取失败";
                Message("无法读取设置，请重新读取。" + ex.Message, true);
            }
            finally { updating = false; }
        }

        private void Update(OperationResult result)
        {
            bool ready = view.Ready;
            string problem = null;
            dirty = false;
            foreach (Field f in Field.All)
            {
                int i = f.Index;
                TextBox box = boxes[i];
                box.IsEnabled = ready && !busy;
                string text = box.Text;
                dirty |= text != view.Names[i];
                string issue = ready ? f.Problem(text) : null;
                box.Tag = issue == null ? null : "Error";
                if (problem == null) problem = issue;
                previews[i].Text = String.IsNullOrWhiteSpace(text) ? "（未填写）" : text;
            }
            primary.Content = ready ? "应用更改" : "初始化";
            primary.IsEnabled = !busy && (!ready || (dirty && problem == null));
            refresh.IsEnabled = restore.IsEnabled = !busy;
            state.Text = dirty ? "未应用" : ready ? "已初始化" : "未初始化";
            badge.Background = ColorBrush(dirty ? "#DFEAFF" : ready ? "#DCF3ED" : "#E7ECF3");
            state.Foreground = ColorBrush(dirty ? "#154AAA" : ready ? "#12634F" : "#415574");
            dot.Fill = ColorBrush(dirty ? "#246BE5" : ready ? "#119175" : "#74849B");
            if (busy) Message("正在保存，请稍候…", false);
            else if (problem != null) Message(problem, true);
            else if (view.Broken && !dirty) Message("自定义名称资源缺失。请重新输入名称或还原 Windows 默认。", true);
            else if (result != null) Message(result.Message, result.Warning);
            else if (!ready) Message("初始化只解锁编辑，不会更改菜单。", false);
            else if (dirty) Message("将只应用改动的名称。按 Ctrl+S 也可保存。", false);
            else Message("可单独更改菜单文字或初始名称。", false);
        }

        private async void Execute(Change change)
        {
            if (busy || view == null) return;
            string[] names = boxes.Select(box => box.Text).ToArray();
            Snapshot original = view;
            busy = true;
            Update(null);
            try
            {
                var result = await Task.Run(() => service.Execute(change, original, names));
                busy = false;
                Reload(result);
                if (view != null && change == Change.Initialize)
                {
                    boxes[0].Focus();
                    boxes[0].SelectAll();
                }
            }
            catch (Exception ex)
            {
                busy = false;
                Update(null);
                Message("操作未完成。" + ex.Message, true);
            }
        }
    }
}
