using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Video;

namespace Kadraj.Effects;

/// <summary>
/// Draws a <see cref="View"/> of the phone picture at the output size. Positions are not rounded to
/// whole pixels: a slowly moving view would visibly tremble otherwise.
/// </summary>
public sealed unsafe class ViewSampler
{
    byte[] _source = [];
    (int From, int Part)[] _columns = [];

    public void Draw(BitmapSource source, VideoFrame frame, View view)
    {
        // Mixing 2 x 2 pixels is only clean down to half size: shrink a much larger picture first.
        double shrink = Math.Min(1, 2.0 * frame.Width / view.Width);
        if (shrink < 0.99)
        {
            int before = source.PixelWidth, beforeHeight = source.PixelHeight;
            source = new TransformedBitmap(source, new ScaleTransform(shrink, shrink));
            double sx = (double)source.PixelWidth / before, sy = (double)source.PixelHeight / beforeHeight;
            view = new View(view.X * sx, view.Y * sy, view.Width * sx, view.Height * sy);
        }

        int sw = source.PixelWidth, sh = source.PixelHeight, stride = sw * 4;
        if (_source.Length != stride * sh) _source = new byte[stride * sh];
        source.CopyPixels(new Int32Rect(0, 0, sw, sh), _source, stride, 0);

        int w = frame.Width, h = frame.Height;
        if (_columns.Length != w) _columns = new (int, int)[w];
        for (int x = 0; x < w; x++) _columns[x] = Sample(view.X, view.Width, x, w, sw);

        var columns = _columns;
        fixed (byte* from = _source)
        fixed (byte* to = frame.Pixels)
        {
            nint src = (nint)from, dst = (nint)to;
            int right = sw > 1 ? 4 : 0;
            Parallel.For(0, h, y =>
            {
                var (row, fy) = Sample(view.Y, view.Height, y, h, sh);
                byte* top = (byte*)src + (long)row * stride, bottom = sh > 1 ? top + stride : top;
                uint* o = (uint*)((byte*)dst + (long)y * frame.Stride);
                uint wy = (uint)fy;
                for (int x = 0; x < w; x++)
                {
                    var (column, part) = columns[x];
                    byte* a = top + column * 4, b = bottom + column * 4;
                    uint fx = (uint)part;
                    // Two channels at a time: blue + red, then green + alpha.
                    uint upper = Mix(*(uint*)a, *(uint*)(a + right), fx), lower = Mix(*(uint*)b, *(uint*)(b + right), fx);
                    o[x] = Mix(upper, lower, wy) | 0xFF000000;
                }
            });
        }
    }

    static uint Mix(uint a, uint b, uint part)
    {
        const uint low = 0x00FF00FF;
        uint keep = 256 - part;
        uint br = ((a & low) * keep + (b & low) * part + 0x00800080) >> 8 & low;
        uint ga = ((a >> 8 & low) * keep + (b >> 8 & low) * part + 0x00800080) & ~low;
        return br | ga;
    }

    /// <summary>Left or upper neighbour of an output pixel in the source, and the share (0..256) of the next one.</summary>
    static (int, int) Sample(double start, double length, int i, int count, int size)
    {
        double at = Math.Clamp(start + (i + 0.5) * length / count - 0.5, 0, size - 1);
        int from = Math.Min((int)at, Math.Max(0, size - 2));
        return (from, (int)((at - from) * 256 + 0.5));
    }
}
