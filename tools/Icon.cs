using System;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Produce a multi-resolution .ico from the same vector drawing as the window.
internal static class IconBuilder
{
    [STAThread]
    public static void Main(string[] args)
    {
        FrameworkElement logo;
        using (var input = File.OpenRead(args[0])) logo = (FrameworkElement)XamlReader.Load(input);
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        using (var file = new BinaryWriter(File.Create(args[1])))
        {
            file.Write((ushort)0);
            file.Write((ushort)1);
            file.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            foreach (int size in sizes)
            {
                logo.Measure(new Size(size, size));
                logo.Arrange(new Rect(0, 0, size, size));
                logo.UpdateLayout();
                var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(logo);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using (var data = new MemoryStream())
                {
                    png.Save(data);
                    file.Write((byte)(size % 256));
                    file.Write((byte)(size % 256));
                    file.Write((ushort)0);
                    file.Write((ushort)1);
                    file.Write((ushort)32);
                    file.Write((int)data.Length);
                    file.Write(offset);
                    long position = file.BaseStream.Position;
                    file.BaseStream.Position = offset;
                    file.Write(data.ToArray());
                    offset += (int)data.Length;
                    file.BaseStream.Position = position;
                }
            }
        }
    }
}
