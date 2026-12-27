using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Effects;
using Xunit;

namespace Kadraj.Tests;

public class MovingBackdropTests
{
    public static TheoryData<string> Modes => ["aurora", "lights", "snow"];

    static byte[] At(string mode, double seconds, int w = 1280, int h = 720) => (byte[])new MovingBackdrop().Draw(mode, seconds, w, h).Pixels.Clone();

    [Theory, MemberData(nameof(Modes))]
    public void It_moves_slowly_and_never_jumps(string mode)
    {
        var now = At(mode, 100);
        Assert.Equal(now, At(mode, 100)); // the same moment is the same picture
        Assert.True(Change(now, At(mode, 105)) > 0.3, "it stands still");
        Assert.InRange(Change(now, At(mode, 100.033)), 0, 2.5); // one frame later
    }

    static double Change(byte[] a, byte[] b)
    {
        long sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return (double)sum / a.Length;
    }

    [Theory, MemberData(nameof(Modes))]
    public void It_is_a_calm_opaque_picture_in_the_frames_shape(string mode)
    {
        var (pixels, w, h) = new MovingBackdrop().Draw(mode, 12, 1920, 1080);
        Assert.InRange(w, 200, 480);
        Assert.InRange((double)w / h, 1.75, 1.8);
        double sum = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            Assert.Equal(255, pixels[i + 3]);
            sum += pixels[i] + pixels[i + 1] + pixels[i + 2];
        }
        Assert.InRange(sum / (pixels.Length / 4 * 3), 15, 150); // darker than a face, but not black
        var upright = new MovingBackdrop().Draw(mode, 12, 720, 1280);
        Assert.True(upright.Height > upright.Width);
    }

    [Theory, MemberData(nameof(Modes))]
    public void It_is_cheap_enough_for_every_frame(string mode)
    {
        var b = new MovingBackdrop();
        b.Draw(mode, 0, 1920, 1080);
        var watch = Stopwatch.StartNew();
        for (int i = 1; i <= 10; i++) b.Draw(mode, i, 1920, 1080);
        // Generous: a debug build on a busy build server. Normally it is 1 to 3 ms.
        Assert.True(watch.ElapsedMilliseconds / 10.0 < 60, $"{mode}: {watch.ElapsedMilliseconds / 10.0} ms");
    }

    /// <summary>Set KADRAJ_SAMPLES to a folder to look at the pictures.</summary>
    [Fact]
    public void Samples()
    {
        if (Environment.GetEnvironmentVariable("KADRAJ_SAMPLES") is not { Length: > 0 } folder) return;
        foreach (string mode in Modes)
            foreach (int second in new[] { 20, 26 })
            {
                var watch = Stopwatch.StartNew();
                var (pixels, w, h) = new MovingBackdrop().Draw(mode, second, 1280, 720);
                var small = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(small));
                using var file = File.Create(Path.Combine(folder, $"{mode}-{second}-{watch.ElapsedMilliseconds}ms.png"));
                png.Save(file);
            }
    }
}
