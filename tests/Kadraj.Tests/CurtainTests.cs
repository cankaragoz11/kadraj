using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.Effects;
using Kadraj.Video;
using Xunit;

namespace Kadraj.Tests;

/// <summary>Runs a test body on its own STA thread, the kind WPF drawing needs.</summary>
static class Sta
{
    public static void Run(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException(error.ToString());
    }
}

public class CurtainCardTests
{
    static int BrightPixels(VideoFrame f) => Enumerable.Range(0, f.Width * f.Height).Count(i => f.Pixels[i * 4 + 1] > 128);

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(640, 480)]
    [InlineData(360, 640)]
    public void The_card_fills_the_frame_and_has_readable_text(int width, int height) => Sta.Run(() =>
    {
        var frame = new CurtainCard().Get(new EffectSettings(), width, height);
        Assert.Equal((width, height), (frame.Width, frame.Height));
        for (int i = 3; i < frame.Pixels.Length; i += 4) Assert.Equal(255, frame.Pixels[i]); // no see-through pixel
        Assert.True(BrightPixels(frame) > width * height / 500);
    });

    [Fact]
    public void A_very_long_text_stays_inside_the_edges() => Sta.Run(() =>
    {
        var frame = new CurtainCard().Get(new EffectSettings { CurtainText = new string('W', 60) }, 640, 360);
        for (int y = 0; y < frame.Height; y++)
            foreach (int x in new[] { 0, 20, 619, 639 })
                Assert.True(frame.Pixels[y * frame.Stride + x * 4] < 40, $"{x},{y}");
    });

    [Fact]
    public void The_name_shows_only_when_the_name_tag_is_on() => Sta.Run(() =>
    {
        var card = new CurtainCard();
        var plain = BrightPixels(card.Get(new EffectSettings(), 1280, 720));
        Assert.Equal(plain, BrightPixels(card.Get(new EffectSettings { Name = "Deniz" }, 1280, 720)));
        Assert.True(BrightPixels(card.Get(new EffectSettings { Name = "Deniz", ShowNameTag = true }, 1280, 720)) > plain);
    });

    [Fact]
    public void The_card_is_drawn_once_and_again_only_when_something_changed() => Sta.Run(() =>
    {
        var card = new CurtainCard();
        var first = card.Get(new EffectSettings(), 640, 360);
        Assert.Same(first, card.Get(new EffectSettings { Filter = "noir" }, 640, 360));
        Assert.NotSame(first, card.Get(new EffectSettings { CurtainText = "Lunch" }, 640, 360));
        Assert.NotSame(first, card.Get(new EffectSettings(), 1280, 720));
    });

    [Theory]
    [InlineData(272, "4:32")]
    [InlineData(900, "15:00")]
    [InlineData(9, "0:09")]
    public void The_clock_reads_like_a_clock(int seconds, string text) => Assert.Equal(text, CurtainCard.Clock(seconds));

    [Fact]
    public void The_countdown_is_drawn_once_a_second_and_goes_away_at_zero() => Sta.Run(() =>
    {
        var card = new CurtainCard();
        int plain = BrightPixels(card.Get(new EffectSettings(), 640, 360));
        var five = card.Get(new EffectSettings(), 640, 360, 300);
        Assert.True(BrightPixels(five) > plain);
        Assert.Same(five, card.Get(new EffectSettings(), 640, 360, 300));
        Assert.NotSame(five, card.Get(new EffectSettings(), 640, 360, 299));
        Assert.Equal(plain, BrightPixels(card.Get(new EffectSettings(), 640, 360, 0)));
    });
}

public sealed class CurtainPumpTests : IDisposable
{
    sealed class Output : IFrameOutput
    {
        public readonly ConcurrentQueue<bool> Camera = new(); // true: the frame shows the (red) phone picture
        public (int Width, int Height)? RequestedSize => (64, 36);
        public void Write(VideoFrame frame) => Camera.Enqueue(frame.Pixels[2] > 200 && frame.Pixels[0] < 60);
    }

    readonly Output _output = new();
    readonly FramePump _pump;
    readonly byte[] _red = RedJpeg();

    public CurtainPumpTests() =>
        _pump = new FramePump(Dispatcher.CurrentDispatcher, new Compositor(new EffectSettings(), new Segmenter()), _output, _ => { });

    public void Dispose() => _pump.Dispose();

    static byte[] RedJpeg()
    {
        var pixels = Enumerable.Repeat(0xFFFF0000u, 64 * 36).ToArray();
        var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(64, 36, 96, 96, PixelFormats.Bgr32, null, pixels, 64 * 4)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    static void Until(Func<bool> condition, Action? meanwhile = null)
    {
        var limit = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, "timed out");
            meanwhile?.Invoke();
            Thread.Sleep(5);
        }
    }

    [Fact]
    public void Closing_the_curtain_keeps_every_camera_frame_in_and_opening_it_brings_the_camera_back()
    {
        Until(() => _output.Camera.Contains(true), () => _pump.Submit(_red));

        _pump.Curtain = true;
        Thread.Sleep(50); // a frame that was already on its way out
        _output.Camera.Clear();
        Until(() => _output.Camera.Count >= 20, () => _pump.Submit(_red));
        Assert.DoesNotContain(true, _output.Camera);

        _pump.Curtain = false;
        Until(() => _output.Camera.Contains(true), () => _pump.Submit(_red));
    }

    [Fact]
    public void The_camera_stays_hidden_when_the_countdown_runs_out()
    {
        _pump.CountDown(TimeSpan.FromMilliseconds(300));
        Assert.Equal(1, _pump.SecondsLeft);
        _pump.Curtain = true;
        Until(() => _pump.SecondsLeft is null, () => _pump.Submit(_red));
        _output.Camera.Clear();
        Until(() => _output.Camera.Count >= 10, () => _pump.Submit(_red));
        Assert.DoesNotContain(true, _output.Camera);
    }

    [Fact]
    public void The_card_keeps_coming_without_a_phone()
    {
        _pump.Curtain = true;
        Until(() => _output.Camera.Count >= 5);
        Assert.DoesNotContain(true, _output.Camera);
    }
}

public class ShortcutTests
{
    [Fact]
    public void Settings_saved_by_an_older_version_get_the_shortcuts() =>
        Assert.True(JsonSerializer.Deserialize<EffectSettings>("""{"Filter":"noir"}""")!.Hotkeys);

    [Fact]
    public void A_shortcut_runs_its_action_until_it_is_cleared() => Sta.Run(() =>
    {
        using var window = new HwndSource(new HwndSourceParameters("test") { ParentWindow = new IntPtr(-3) });
        using var hotkeys = new Hotkeys(window);
        int runs = 0;
        Assert.True(hotkeys.Add(24, () => runs++)); // Ctrl+Shift+F24: no keyboard sends it by accident
        SendMessageW(window.Handle, 0x0312, 0x4B00 + 24, 0);
        Assert.Equal(1, runs);
        SendMessageW(window.Handle, 0x0312, 0x4B00 + 9, 0);
        hotkeys.Clear();
        SendMessageW(window.Handle, 0x0312, 0x4B00 + 24, 0);
        Assert.Equal(1, runs);
    });

    [Fact]
    public void A_shortcut_another_program_has_is_reported() => Sta.Run(() =>
    {
        using var window = new HwndSource(new HwndSourceParameters("a") { ParentWindow = new IntPtr(-3) });
        using var other = new HwndSource(new HwndSourceParameters("b") { ParentWindow = new IntPtr(-3) });
        using var first = new Hotkeys(window);
        using var second = new Hotkeys(other);
        Assert.True(first.Add(23, () => { }));
        Assert.False(second.Add(23, () => { }));
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessageW(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
}
