using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Effects;
using Kadraj.Video;
using Xunit;

namespace Kadraj.Tests;

public class AutoFrameTests
{
    const int Sw = 1920, Sh = 1080, W = 1280, H = 720;
    const double Frame = 1 / 30.0;

    /// <summary>
    /// What the detector would see through <paramref name="view"/>: a head with shoulders under it,
    /// placed in the phone picture. Everything is drawn from the view, as in the app.
    /// </summary>
    static PersonMask Look(View view, double personX, double headTop, double size = 1, double arm = 0)
    {
        const int w = 512, h = 288;
        var alpha = new byte[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double px = view.X + (x + 0.5) * view.Width / w - personX, py = view.Y + (y + 0.5) * view.Height / h - headTop;
                bool head = Math.Abs(px) < 90 * size && py >= 0 && py < 250 * size;
                bool body = Math.Abs(px) < 230 * size && py >= 250 * size && py < 1000 * size;
                bool reach = px >= 0 && px < arm && py >= 300 * size && py < 360 * size;
                if (head || body || reach) alpha[y * w + x] = 255;
            }
        return new PersonMask(alpha, w, h);
    }

    static readonly PersonMask Nobody = new(new byte[512 * 288], 512, 288);

    static View Watch(AutoFrame framing, double seconds, Func<View, PersonMask> look, int sw = Sw, int sh = Sh, Action<View>? each = null)
    {
        View view = default;
        for (int i = 0; i < seconds * 30; i++)
        {
            view = framing.Next(sw, sh, W, H, Frame);
            each?.Invoke(view);
            if (i % 3 == 0) framing.See(look(view), view);
        }
        return view;
    }

    static double Centre(View v) => v.X + v.Width / 2;

    [Fact]
    public void The_first_picture_is_the_whole_one()
    {
        var view = new AutoFrame().Next(Sw, Sh, W, H, 0);
        Assert.Equal(new View(0, 0, Sw, Sh), view);
        var portrait = new AutoFrame().Next(1080, 1920, W, H, 0);
        Assert.Equal((0, 1080, 607.5), (portrait.X, portrait.Width, portrait.Height));
    }

    [Theory]
    [InlineData(600)]
    [InlineData(960)]
    [InlineData(1350)]
    public void Someone_off_centre_ends_up_in_the_middle(double person)
    {
        var view = Watch(new AutoFrame(), 5, v => Look(v, person, 200));
        Assert.InRange(Centre(view), person - 90, person + 90);
        Assert.True(view.Width < Sw * 0.7);
        Assert.InRange((200 - view.Y) / view.Height, 0.03, 0.25); // some room above the head
    }

    [Fact]
    public void Walking_away_is_followed_and_the_person_never_leaves_the_view()
    {
        var framing = new AutoFrame();
        Watch(framing, 4, v => Look(v, 600, 200));
        double person = 600;
        var view = Watch(framing, 6, v => Look(v, person, 200), each: v =>
        {
            person = Math.Min(1300, person + 6); // 180 source pixels a second
            Assert.InRange(person, v.X, v.Right);
        });
        Assert.InRange(Centre(view), 1210, 1390);
    }

    [Fact]
    public void Fidgeting_does_not_move_the_picture()
    {
        var framing = new AutoFrame();
        var still = Watch(framing, 5, v => Look(v, 700, 200));
        int i = 0;
        Watch(framing, 5, v => Look(v, 700 + 25 * Math.Sin(i++ * 0.7), 200 + 10 * Math.Cos(i)), each: v =>
        {
            Assert.Equal(still.X, v.X, 3);
            Assert.Equal(still.Y, v.Y, 3);
            Assert.Equal(still.Width, v.Width, 3);
        });
    }

    [Fact]
    public void Moves_are_smooth()
    {
        var framing = new AutoFrame();
        View? last = null;
        double speed = 0;
        Watch(framing, 6, v => Look(v, last is { } l && l.Width < 1500 ? 1300 : 650, 220), each: v =>
        {
            if (last is { } before)
            {
                double now = Centre(v) - Centre(before);
                Assert.True(Math.Abs(now) < 40, $"jumped {now}");
                Assert.True(Math.Abs(now - speed) < 12, $"jerked {speed} -> {now}");
                speed = now;
            }
            last = v;
        });
    }

    [Fact]
    public void When_nobody_is_there_the_view_opens_up_again()
    {
        var framing = new AutoFrame();
        Watch(framing, 5, v => Look(v, 600, 200));
        var soon = Watch(framing, 1, _ => Nobody);
        Assert.True(soon.Width < Sw * 0.7); // a moment out of sight changes nothing
        var later = Watch(framing, 6, _ => Nobody);
        Assert.InRange(later.Width, Sw * 0.97, Sw);
    }

    [Fact]
    public void A_head_above_a_tall_phones_view_is_found()
    {
        // Phone held upright: the widest view is a band across the middle, and the head is above it.
        var view = Watch(new AutoFrame(), 6, v => Look(v, 540, 300, 0.9), 1080, 1920);
        Assert.InRange((300 - view.Y) / view.Height, 0.02, 0.3);
    }

    [Fact]
    public void The_view_stays_inside_the_picture_and_keeps_its_shape()
    {
        foreach (var (person, top, size) in new[] { (0.0, 0.0, 1.0), (1920, 0, 1), (960, 900, 0.3), (50, 500, 2), (1900, 60, 0.2) })
            Watch(new AutoFrame(), 4, v => Look(v, person, top, size), each: v =>
            {
                Assert.InRange(v.X, -0.001, Sw);
                Assert.InRange(v.Y, -0.001, Sh);
                Assert.True(v.Right <= Sw + 0.001 && v.Bottom <= Sh + 0.001);
                Assert.InRange(v.Width, Sw / 1.7 - 0.001, Sw + 0.001);
                Assert.Equal(16 / 9.0, v.Width / v.Height, 6);
            });
    }

    [Fact]
    public void Shoulders_out_of_sight_do_not_cause_a_closer_and_closer_view()
    {
        // A big head whose shoulders sit at the very bottom: any zoom hides them.
        static PersonMask Close(View v) => Look(v, 700, 330, 2);
        var framing = new AutoFrame();
        var early = Watch(framing, 3, Close);
        var late = Watch(framing, 10, Close);
        Assert.Equal(early.Width, late.Width, 0);
        Assert.True(late.Width > 1500);
    }

    [Fact]
    public void Turning_the_phone_starts_over()
    {
        var framing = new AutoFrame();
        Watch(framing, 4, v => Look(v, 600, 200));
        Assert.Equal(1080, framing.Next(1080, 1920, W, H, Frame).Width);
    }

    [Fact]
    public void An_empty_or_nearly_empty_mask_has_no_person()
    {
        Assert.Null(AutoFrame.Find(Nobody));
        var specks = new byte[512 * 288];
        for (int i = 0; i < specks.Length; i += 997) specks[i] = 255;
        Assert.Null(AutoFrame.Find(new PersonMask(specks, 512, 288)));
    }

    [Fact]
    public void A_pointing_arm_does_not_drag_the_view_off_the_face()
    {
        var full = new View(0, 0, Sw, Sh);
        var person = AutoFrame.Find(Look(full, 700, 200, arm: 700))!.Value;
        Assert.InRange(person.Centre * Sw, 650, 850); // the middle of body and arm together would be about 935
    }
}

public class ViewSamplerTests
{
    static BitmapSource Ramp(int width, int height)
    {
        var pixels = new uint[width * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            uint x = (uint)(i % width * 255 / (width - 1)), y = (uint)(i / width * 255 / (height - 1));
            pixels[i] = 0xFF000000 | x << 16 | y << 8 | 255 - x;
        }
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    }

    static VideoFrame Draw(BitmapSource source, View view, int w, int h)
    {
        var frame = new VideoFrame();
        frame.Resize(w, h);
        new ViewSampler().Draw(source, frame, view);
        return frame;
    }

    [Fact]
    public void The_whole_picture_at_the_same_size_is_an_exact_copy()
    {
        var source = Ramp(64, 36);
        var expected = new byte[64 * 36 * 4];
        source.CopyPixels(expected, 64 * 4, 0);
        Assert.Equal(expected, Draw(source, new View(0, 0, 64, 36), 64, 36).Pixels);
    }

    [Theory]
    [InlineData(256, 144)] // zoomed in
    [InlineData(64, 36)]   // zoomed out
    [InlineData(16, 9)]    // far smaller than the source
    public void A_part_of_the_picture_shows_the_right_colours(int w, int h)
    {
        var view = new View(64, 36, 128, 72);
        var frame = Draw(Ramp(256, 144), view, w, h);
        foreach (var (x, y) in new[] { (0, 0), (w - 1, 0), (w / 2, h / 2), (0, h - 1), (w - 1, h - 1) })
        {
            int at = y * frame.Stride + x * 4;
            double red = (view.X + (x + 0.5) * view.Width / w - 0.5) * 255 / 255, green = (view.Y + (y + 0.5) * view.Height / h - 0.5) * 255 / 143;
            Assert.InRange(frame.Pixels[at + 2], red - 3, red + 3);
            Assert.InRange(frame.Pixels[at + 1], green - 3, green + 3);
            Assert.InRange(frame.Pixels[at], 255 - red - 3, 255 - red + 3);
            Assert.Equal(255, frame.Pixels[at + 3]);
        }
    }

    [Fact]
    public void Moving_by_a_fraction_of_a_pixel_changes_the_picture_a_little()
    {
        var source = Ramp(64, 36);
        var a = Draw(source, new View(10, 5, 32, 18), 64, 36);
        var b = Draw(source, new View(10.5, 5, 32, 18), 64, 36);
        int at = 18 * a.Stride + 32 * 4 + 2;
        Assert.InRange(b.Pixels[at] - a.Pixels[at], 1, 3); // a whole pixel would be 4
    }

    [Fact]
    public void Following_without_a_model_shows_the_normal_picture()
    {
        var compositor = new Compositor(new EffectSettings { AutoFrame = true }, new Segmenter());
        var plain = new Compositor(new EffectSettings(), new Segmenter());
        var source = Ramp(64, 36);
        Assert.Equal(plain.Compose(source, 64, 36).Pixels, compositor.Compose(source, 64, 36).Pixels);
        Assert.Equal(64 * 36 * 4, compositor.Compose(Ramp(36, 64), 64, 36).Pixels.Length);
    }
}
