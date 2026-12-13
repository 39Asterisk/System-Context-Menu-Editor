using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NewMenuNames;

internal static class WindowTests
{
    private static void Render(Window window, string file, int width, int height, double scale)
    {
        var panel = (FrameworkElement)window.Content;
        panel.Measure(new Size(width, height));
        panel.Arrange(new Rect(0, 0, width, height));
        panel.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(panel);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, file + ".png")))
            encoder.Save(stream);
    }

    private static void Click(Button button, Button refresh)
    {
        if (!button.IsEnabled) throw new Exception("Disabled button " + button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (refresh.IsEnabled) return;
        var frame = new DispatcherFrame();
        var deadline = DateTime.UtcNow.AddSeconds(15);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (s, e) => { if (refresh.IsEnabled || DateTime.UtcNow > deadline) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        if (!refresh.IsEnabled) throw new Exception("Timed out waiting for " + button.Name);
    }

    internal static void Run(MenuService service)
    {
        bool confirm = false;
        var window = new MainWindow(service, (title, prompt) => confirm).Window;
        var primary = (Button)window.FindName("Primary");
        var refresh = (Button)window.FindName("Refresh");
        var restore = (Button)window.FindName("Restore");
        var folder = (TextBox)window.FindName("FolderMenu");
        var name = (TextBox)window.FindName("FolderName");
        var shortcut = (TextBox)window.FindName("ShortcutMenu");
        var preview = (TextBlock)window.FindName("Preview0");
        var status = (TextBlock)window.FindName("Status");
        Render(window, "locked", 866, 539, 1);
        Tests.Check(!folder.IsEnabled && primary.IsEnabled && (string)primary.Content == "初始化", "UI starts locked");
        Click(primary,refresh);
        Tests.Check(folder.IsEnabled && !primary.IsEnabled && service.Read().Ready, "initialize button unlocks without submitting names");
        folder.Text = "项目归档";
        name.Text = "待归档";
        shortcut.Text = "常用入口";
        Tests.Check(primary.IsEnabled && preview.Text == folder.Text, "live UI preview and dirty state");
        Render(window, "editing", 866, 539, 1);
        name.Text = "CON.txt";
        Tests.Check(!primary.IsEnabled && status.Text.Contains("保留"), "field error disables submit");
        Render(window, "invalid", 738, 486, 1.5);
        name.Text = "待归档";
        Click(refresh,refresh);
        Tests.Check(name.Text == "待归档", "refresh cancellation keeps edits");
        Click(primary,refresh);
        Tests.Check(!primary.IsEnabled && service.Read().Names[1] == "待归档", "apply button commits");
        Render(window, "applied", 866, 539, 1.25);
        Click(restore,refresh);
        Tests.Check(service.Read().Ready, "declined restore preserves names");
        confirm = true;
        Click(restore,refresh);
        Tests.Check(!service.Read().Ready && !folder.IsEnabled && name.Text == service.Read().Defaults[1], "confirmed restore resets and locks");
        window.Close();
    }
}
