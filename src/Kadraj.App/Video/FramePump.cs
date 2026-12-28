using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kadraj.Camera;
using Kadraj.Effects;

namespace Kadraj.Video;

/// <summary>A BGRA frame (top-down, stride = width * 4).</summary>
public sealed class VideoFrame
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int Stride => Width * 4;
    public byte[] Pixels { get; private set; } = [];

    public void Resize(int width, int height)
    {
        if (width == Width && height == Height) return;
        Width = width;
        Height = height;
        Pixels = new byte[width * height * 4];
    }
}

/// <summary>Where finished frames go: the virtual camera, or a stand-in under test.</summary>
public interface IFrameOutput
{
    (int Width, int Height)? RequestedSize { get; }
    void Write(VideoFrame frame);
}

/// <summary>
/// Decodes incoming JPEGs on a dedicated thread, composes effects at the output size, and sends
/// the result to the virtual camera and (when the UI is free) the preview. Always works on the
/// newest frame: anything that arrives while busy replaces the waiting one, so a slow step drops
/// frames instead of adding delay.
/// </summary>
public sealed class FramePump : IDisposable
{
    /// <summary>Output size while no app is using the camera (the preview still needs one).</summary>
    const int DefaultWidth = 1280, DefaultHeight = 720;
    const int MaxInputSide = 4096; // phones send 1080p at most
    const int CurtainIntervalMs = 66;

    readonly Dispatcher _ui;
    readonly Compositor _compositor;
    readonly IFrameOutput _output;
    readonly Action<VideoFrame> _show;
    readonly AutoResetEvent _frameArrived = new(false);
    readonly ManualResetEventSlim _uiIdle = new(true);
    byte[]? _pending;
    readonly CurtainCard _card = new();
    volatile bool _curtain;
    long _countdownEnd; // Environment.TickCount64; 0: no countdown
    volatile bool _disposed;
    int _received;
    int _sent;

    /// <param name="show">Runs on the UI thread with the composed frame; copy it before returning.</param>
    public FramePump(Dispatcher ui, Compositor compositor, IFrameOutput output, Action<VideoFrame> show)
    {
        _ui = ui;
        _compositor = compositor;
        _output = output;
        _show = show;
        // STA: WIC decoding and WPF overlay rendering happen on this thread.
        var thread = new Thread(Run) { IsBackground = true, Name = "Kadraj frame pipeline" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>
    /// While true, a card goes out instead of the camera. It doesn't depend on the phone: the card
    /// appears at once and stays even if the phone goes quiet or disconnects.
    /// </summary>
    public bool Curtain
    {
        get => _curtain;
        set
        {
            _curtain = value;
            _frameArrived.Set();
        }
    }

    /// <summary>
    /// Starts the clock on the card; zero or less takes it away. When it runs out only the text stays:
    /// the camera never comes back by itself.
    /// </summary>
    public void CountDown(TimeSpan time) =>
        Interlocked.Exchange(ref _countdownEnd, time > TimeSpan.Zero ? Environment.TickCount64 + (long)time.TotalMilliseconds : 0);

    /// <summary>Seconds left on the clock, or null when there is none or it ran out.</summary>
    public int? SecondsLeft =>
        Interlocked.Read(ref _countdownEnd) is > 0 and var end && end - Environment.TickCount64 is > 0 and var left ? (int)((left + 999) / 1000) : null;

    public void Submit(byte[] jpeg)
    {
        Interlocked.Increment(ref _received);
        Volatile.Write(ref _pending, jpeg);
        _frameArrived.Set();
    }

    /// <summary>Frames received and sent on since the last call. The preview may show fewer: the UI skips some when it is busy.</summary>
    public (int Received, int Sent) TakeCounts() =>
        (Interlocked.Exchange(ref _received, 0), Interlocked.Exchange(ref _sent, 0));

    void Run()
    {
        while (true)
        {
            _frameArrived.WaitOne(_curtain ? CurtainIntervalMs : Timeout.Infinite);
            if (_disposed) return;

            var jpeg = Interlocked.Exchange(ref _pending, null);
            var (width, height) = _output.RequestedSize ?? (DefaultWidth, DefaultHeight);
            bool curtain = _curtain;
            VideoFrame frame;
            if (curtain)
            {
                frame = _card.Get(_compositor.Settings, width, height, SecondsLeft);
            }
            else
            {
                if (jpeg is null || Decode(jpeg) is not { } source) continue;
                frame = _compositor.Compose(source, width, height);
                if (_curtain) continue; // closed while this one was being composed: it must not go out
            }
            _output.Write(frame);
            Interlocked.Increment(ref _sent);

            if (!_uiIdle.IsSet) continue;     // the UI is still drawing the previous preview frame
            if (!curtain) _compositor.Flip(); // the UI keeps this buffer; compose the next one elsewhere
            _uiIdle.Reset();
            _ui.BeginInvoke(() =>
            {
                try
                {
                    _show(frame);
                }
                finally
                {
                    _uiIdle.Set();
                }
            });
        }
    }

    internal static BitmapSource? Decode(byte[] jpeg)
    {
        try
        {
            // JPEG only (no format sniffing), and the size is checked from the header before any
            // pixels are decoded: a tiny file claiming a huge image can't exhaust memory.
            using var stream = new MemoryStream(jpeg, writable: false);
            var decoder = new JpegBitmapDecoder(stream,
                BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None);

            BitmapSource source = decoder.Frames[0];
            if (source.PixelWidth > MaxInputSide || source.PixelHeight > MaxInputSide) return null;
            if (source.Format != PixelFormats.Bgra32)
                source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            // Decode now, while the stream is still open.
            return new CachedBitmap(source, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or IOException)
        {
            return null; // truncated or corrupt frame; the next one will do
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _uiIdle.Set();
        _frameArrived.Set();
    }
}
