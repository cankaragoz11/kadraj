using System.IO;
using System.Windows.Media.Imaging;
using Kadraj.Effects;
using Xunit;

namespace Kadraj.Tests;

public class LevelBarTests
{
    [Theory]
    [InlineData(0, 58, 58)]     // untouched: nothing filled
    [InlineData(1, 58, 108)]    // to the right of the middle
    [InlineData(-0.5, 33, 58)]  // to the left of it
    [InlineData(9, 58, 108)]    // never past the end
    public void An_adjustment_is_filled_from_the_middle(double value, double from, double to) =>
        Assert.Equal((from, to), LevelBar.Filled(value, -1, 1, 116));

    [Fact]
    public void A_strength_is_filled_from_the_start() => Assert.Equal((0, 58), LevelBar.Filled(0.5, 0, 1, 116));

    [Fact]
    public void A_bar_without_room_or_range_has_nothing_to_fill()
    {
        var (from, to) = LevelBar.Filled(0.5, 1, 1, 116);
        Assert.Equal(from, to);
        (from, to) = LevelBar.Filled(0, -1, 1, 0);
        Assert.Equal(from, to);
    }
}

public class ThumbnailTests
{
    static string Fingerprint(BitmapSource? picture)
    {
        Assert.NotNull(picture);
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels));
    }

    [Fact]
    public void Every_choice_has_a_picture_of_its_own() => Sta.Run(() =>
    {
        var s = new EffectSettings();
        var backgrounds = BackgroundReplacer.Modes.Select(m => Fingerprint(Thumbnails.Background(s with { Background = m.Id }))).ToList();
        var filters = ColorFilter.Presets.Select(p => Fingerprint(Thumbnails.Filter(p.Id, Thumbnails.Sample))).ToList();
        var frames = OverlayRenderer.Frames.Select(f => Fingerprint(Thumbnails.Frame(s with { Frame = f.Id }, Thumbnails.Sample))).ToList();
        foreach (var group in new[] { backgrounds, filters, frames }) Assert.Equal(group.Count, group.Distinct().Count());
    });

    [Fact]
    public void Missing_or_broken_pictures_give_no_thumbnail() => Sta.Run(() =>
    {
        Assert.Null(Thumbnails.Background(new EffectSettings { Background = "image", BackgroundImagePath = Path.Combine(Path.GetTempPath(), "no-such-picture.png") }));
        Assert.Null(Thumbnails.FromJpeg([1, 2, 3]));
    });
}
