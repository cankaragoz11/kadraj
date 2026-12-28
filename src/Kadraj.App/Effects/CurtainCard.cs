using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Video;

namespace Kadraj.Effects;

/// <summary>
/// The card people see instead of the camera while the privacy curtain is closed. It is drawn from
/// the settings alone, so no part of the phone's picture can end up in it.
/// </summary>
public sealed class CurtainCard
{
    (string Text, string Name, string Accent, int? SecondsLeft, int Width, int Height)? _key;
    VideoFrame? _frame;

    /// <summary>
    /// Must run on an STA thread. The frame stays the same object until the text, the time or the size changes,
    /// and is never drawn into again, so the preview may keep reading it.
    /// </summary>
    /// <param name="secondsLeft">Shown as 4:32 under the text; null or 0 shows no time.</param>
    public VideoFrame Get(EffectSettings s, int width, int height, int? secondsLeft = null)
    {
        var text = s.CurtainText.Trim();
        if (text.Length == 0) text = L.T("Be right back", "Birazdan döneceğim");
        var name = s.ShowNameTag ? s.Name.Trim() : ""; // only a name the others already see
        if (secondsLeft <= 0) secondsLeft = null;
        var key = (text, name, s.Accent, secondsLeft, width, height);
        if (_frame is null || _key != key)
        {
            _frame = Render(text, name, secondsLeft, OverlayRenderer.ParseColor(s.Accent), width, height);
            _key = key;
        }
        return _frame;
    }

    /// <summary>272 seconds as 4:32.</summary>
    public static string Clock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

    static VideoFrame Render(string text, string name, int? secondsLeft, Color accent, int w, int h)
    {
        double u = Math.Min(w / 1.6, h) / 100.0; // also fits narrow, portrait-like sizes
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x13, 0x14, 0x17)), null, new Rect(0, 0, w, h));

            var title = Line(text, 7.5 * u, FontWeights.SemiBold, Colors.White, w * 0.84, 2);
            var who = name.Length == 0 ? null : Line(name, 4 * u, FontWeights.Normal, Color.FromRgb(0x9A, 0x9E, 0xA7), w * 0.84, 1);

            var time = secondsLeft is { } left ? Line(Clock(left), 13 * u, FontWeights.SemiBold, Colors.White, w * 0.84, 1) : null;

            double bar = 0.9 * u, gap = 5 * u, whoGap = 2 * u, timeGap = 1 * u;
            double y = (h - (bar + gap + title.Height + (time is null ? 0 : timeGap + time.Height) + (who is null ? 0 : whoGap + who.Height))) / 2;
            dc.DrawRoundedRectangle(new SolidColorBrush(accent), null, new Rect((w - 14 * u) / 2, y, 14 * u, bar), bar / 2, bar / 2);
            y += bar + gap;
            dc.DrawText(title, new Point(w * 0.08, y));
            y += title.Height;
            if (time is not null)
            {
                dc.DrawText(time, new Point(w * 0.08, y + timeGap));
                y += timeGap + time.Height;
            }
            if (who is not null) dc.DrawText(who, new Point(w * 0.08, y + whoGap));
        }

        var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var frame = new VideoFrame();
        frame.Resize(w, h);
        target.CopyPixels(frame.Pixels, frame.Stride, 0);
        for (int i = 3; i < frame.Pixels.Length; i += 4) frame.Pixels[i] = 255; // text edges round to 254
        return frame;
    }

    static FormattedText Line(string text, double size, FontWeight weight, Color color, double maxWidth, int lines) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
            Math.Max(1, size), new SolidColorBrush(color), 1.0)
        {
            MaxTextWidth = Math.Max(1, maxWidth),
            MaxLineCount = lines,
            TextAlignment = TextAlignment.Center,
            Trimming = TextTrimming.CharacterEllipsis,
        };
}
