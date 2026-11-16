using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace pxdHardwareMonitor;

/// <summary>
/// pxd Hardware Monitor's icon: a white processor chip with a red-hot thermometer on it, on a lime-to-forest-green tile.
/// Drawn from vector shapes so it stays crisp at every size; used for the window and the exe's .ico.
/// </summary>
public static class BrandIcon
{
    public static Control Build(double size)
    {
        var a = new Canvas { Width = 100, Height = 100 };
        IBrush B(string c) => new SolidColorBrush(Color.Parse(c));
        void Stroke(string data, string color, double width) =>
            a.Children.Add(new ShapePath { Data = Geometry.Parse(data), Stroke = B(color), StrokeThickness = width, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round });
        void Fill(string data, string color) => a.Children.Add(new ShapePath { Data = Geometry.Parse(data), Fill = B(color) });

        // Pins on all four sides.
        foreach (var p in new[] { 36, 50, 64 })
        {
            Stroke($"M{p},8 V20", "#FFFFFF", 6);
            Stroke($"M{p},80 V92", "#FFFFFF", 6);
            Stroke($"M8,{p} H20", "#FFFFFF", 6);
            Stroke($"M80,{p} H92", "#FFFFFF", 6);
        }

        // The chip.
        Fill("M30,20 H70 Q80,20 80,30 V70 Q80,80 70,80 H30 Q20,80 20,70 V30 Q20,20 30,20 Z", "#FFFFFF");
        // Thermometer: dark glass, red mercury, scale ticks.
        Fill("M44,32 Q44,26 50,26 Q56,26 56,32 V55 A11,11 0 1 1 44,55 Z", "#4A1E08");
        Fill("M47.5,44 H52.5 V58 A7,7 0 1 1 47.5,58 Z", "#FF4D3D");
        Fill("M47.5,44 Q47.5,41.5 50,41.5 Q52.5,41.5 52.5,44 Z", "#FF4D3D");
        Stroke("M60,34 H65", "#4A1E08", 3);
        Stroke("M60,41 H63", "#4A1E08", 3);
        Stroke("M60,48 H65", "#4A1E08", 3);
        return Tile(size, "#F0A060", "#7A3410", a, 0.1);
    }

    public static RenderTargetBitmap Render(int size)
    {
        var c = Build(size);
        c.Measure(new Size(size, size));
        c.Arrange(new Rect(0, 0, size, size));
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        bitmap.Render(c);
        return bitmap;
    }

    public static WindowIcon Window(int size = 64) => new(Render(size));

    /// <summary>Writes a multi-size .ico (PNG entries) for the exe, or a 256 px PNG when the path ends in .png.</summary>
    public static void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            using var png = File.Create(path);
            Render(256).Save(png, PngBitmapEncoderOptions.Default);
            return;
        }

        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        var images = sizes.Select(s =>
        {
            using var ms = new MemoryStream();
            Render(s).Save(ms, PngBitmapEncoderOptions.Default);
            return ms.ToArray();
        }).ToList();
        using var w = new BinaryWriter(File.Create(path));
        w.Write((short)0);
        w.Write((short)1);
        w.Write((short)sizes.Length);
        var offset = 6 + 16 * sizes.Length;
        for (var i = 0; i < sizes.Length; i++)
        {
            var b = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
            w.Write(b);
            w.Write(b);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((short)1);
            w.Write((short)32);
            w.Write(images[i].Length);
            w.Write(offset);
            offset += images[i].Length;
        }

        foreach (var img in images) w.Write(img);
    }

    private static Grid Tile(double size, string from, string to, Canvas art, double margin)
    {
        var g = new Grid { Width = size, Height = size };
        g.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(size * 0.22),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse(from), 0), new GradientStop(Color.Parse(to), 1) },
            },
        });
        g.Children.Add(new Viewbox { Margin = new Thickness(size * margin), Child = art });
        return g;
    }
}
