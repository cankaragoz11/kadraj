using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Kadraj.Effects;

/// <summary>
/// The small pictures on the choices. They come from the same code as the real picture, so a
/// thumbnail can't promise something else than what the others will see. UI thread only.
/// </summary>
public static class Thumbnails
{
    public const int Width = 256, Height = 144;

    static readonly Rect Full = new(0, 0, Width, Height);
    static readonly Lazy<BitmapSource> Room = new(() => Draw(dc => DrawRoom(dc)));
    static readonly Lazy<BitmapSource> Portrait = new(() => Draw(dc => { DrawRoom(dc); DrawPerson(dc); }));

    /// <summary>A drawn person in a drawn room, for as long as no phone is connected.</summary>
    public static BitmapSource Sample => Portrait.Value;

    /// <summary>The person in front of this background. Null when the user's own picture can't be read.</summary>
    public static BitmapSource? Background(EffectSettings s)
    {
        BitmapSource? behind;
        if (s.Background is "none" or "blur") behind = Room.Value;
        else if (MovingBackdrop.Has(s.Background))
        {
            var scene = new MovingBackdrop().Draw(s.Background, 12, Width, Height);
            behind = BitmapSource.Create(scene.Width, scene.Height, 96, 96, PixelFormats.Bgr32, null, scene.Pixels, scene.Width * 4);
        }
        else behind = BackgroundReplacer.RenderBackdrop(s, Width, Height) is { } pixels
            ? BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Pbgra32, null, pixels, Width * 4)
            : null;
        if (behind is null) return null;

        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen()) dc.DrawImage(behind, s.Background == "blur" ? Rect.Inflate(Full, 16, 9) : Full);
        if (s.Background == "blur") picture.Effect = new BlurEffect { Radius = 18 };
        var person = new DrawingVisual();
        using (var dc = person.RenderOpen()) DrawPerson(dc);
        return Render(picture, person);
    }

    /// <summary>The picture with this colour look, without the user's own adjustments.</summary>
    public static BitmapSource Filter(string id, BitmapSource picture)
    {
        var look = ColorFilter.Create(new EffectSettings { Filter = id });
        var bgra = picture.Format == PixelFormats.Bgra32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var frame = new Video.VideoFrame();
        frame.Resize(bgra.PixelWidth, bgra.PixelHeight);
        bgra.CopyPixels(frame.Pixels, frame.Stride, 0);
        Compositor.Process(frame, look, false, null);
        return Frozen(BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null, frame.Pixels, frame.Stride));
    }

    /// <summary>The frame around the picture, without the name tag.</summary>
    public static BitmapSource Frame(EffectSettings s, BitmapSource picture)
    {
        // Lines have a minimum width in pixels: on half the size they stay visible on a small tile.
        const int w = Width / 2, h = Height / 2;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(picture, Full);
            if (OverlayRenderer.Render(s with { ShowNameTag = false, Name = "" }, w, h) is { } overlay)
                dc.DrawImage(BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, overlay.Pixels, w * 4), Full);
        }
        return Render(visual);
    }

    /// <summary>A small 16:9 cut from the middle of a phone picture. Null when it can't be read.</summary>
    public static BitmapSource? FromJpeg(byte[] jpeg)
    {
        try
        {
            if (Video.FramePump.Decode(jpeg) is not { } source) return null;
            double scale = Math.Max((double)Width / source.PixelWidth, (double)Height / source.PixelHeight);
            double w = source.PixelWidth * scale, h = source.PixelHeight * scale;
            return Draw(dc => dc.DrawImage(source, new Rect((Width - w) / 2, (Height - h) / 2, w, h)));
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or ArgumentException)
        {
            return null;
        }
    }

    static BitmapSource Draw(Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen()) draw(dc);
        return Render(visual);
    }

    static BitmapSource Render(params Visual[] visuals)
    {
        var target = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        foreach (var visual in visuals) target.Render(visual);
        return Frozen(target);
    }

    static BitmapSource Frozen(BitmapSource picture)
    {
        picture.Freeze();
        return picture;
    }

    static SolidColorBrush Paint(uint rgb) => new(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    static void DrawRoom(DrawingContext dc)
    {
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xE4, 0xD8, 0xC6), Color.FromRgb(0xB9, 0xA7, 0x90), 0), null, Full);
        // Window with sky and hills
        dc.DrawRectangle(Paint(0xF7F3EC), null, new Rect(16, 14, 74, 78));
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x7F, 0xBB, 0xE8), Color.FromRgb(0xD9, 0xEC, 0xF5), 90), null, new Rect(21, 19, 64, 68));
        dc.PushClip(new RectangleGeometry(new Rect(21, 19, 64, 68)));
        dc.DrawEllipse(Paint(0x6FA36B), null, new Point(36, 98), 38, 28);
        dc.DrawEllipse(Paint(0x4E8757), null, new Point(80, 102), 34, 26);
        dc.Pop();
        dc.DrawRectangle(Paint(0xF7F3EC), null, new Rect(51, 19, 4, 68));
        // Shelf with books
        dc.DrawRectangle(Paint(0x7A5A3E), null, new Rect(176, 58, 70, 5));
        uint[] books = [0xC8503C, 0x2F6F8F, 0xE3B04B, 0x56795B, 0x8C4A6B, 0x34495E];
        for (int i = 0; i < books.Length; i++)
            dc.DrawRectangle(Paint(books[i]), null, new Rect(181 + i * 10, 26 + i * 5 % 9, 8, 32 - i * 5 % 9));
        // Desk
        dc.DrawRectangle(Paint(0x8F6B4A), null, new Rect(0, 122, Width, 22));
    }

    static void DrawPerson(DrawingContext dc)
    {
        dc.DrawGeometry(Paint(0x3A2A22), null, Geometry.Parse("M 99,72 C 97,36 111,24 128,24 C 146,24 159,36 157,72 C 157,84 151,90 146,92 L 110,92 C 104,90 99,84 99,72 Z"));
        dc.DrawRoundedRectangle(Paint(0xCF9A7B), null, new Rect(118, 84, 20, 26), 8, 8);
        dc.DrawGeometry(Paint(0x2F5D8C), null, Geometry.Parse("M 68,144 C 70,116 90,106 116,102 C 122,110 134,110 140,102 C 166,106 186,116 188,144 Z"));
        dc.DrawGeometry(Paint(0xE4B093), null, Geometry.Parse("M 107,58 C 107,42 116,36 128,36 C 140,36 149,42 149,58 C 149,80 140,95 128,95 C 116,95 107,80 107,58 Z"));
        dc.DrawGeometry(Paint(0x3A2A22), null, Geometry.Parse("M 104,62 C 102,38 114,28 130,29 C 146,30 154,40 152,62 C 148,52 142,47 134,45 C 126,52 114,54 108,54 C 106,57 105,59 104,62 Z"));
        dc.DrawEllipse(Paint(0x2A2422), null, new Point(119, 65), 2, 2.4);
        dc.DrawEllipse(Paint(0x2A2422), null, new Point(137, 65), 2, 2.4);
        dc.DrawGeometry(null, new Pen(Paint(0xA85B4A), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Geometry.Parse("M 121,80 Q 128,85 135,80"));
    }
}
