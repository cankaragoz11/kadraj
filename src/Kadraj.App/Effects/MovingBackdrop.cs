namespace Kadraj.Effects;

/// <summary>
/// Backgrounds that move slowly: northern lights, out-of-focus city lights, falling snow. Drawn
/// in code at a small size every frame and stretched by the blend, so they need no video file
/// and cost a millisecond or two. Everything is a function of the time: no state to go wrong.
/// </summary>
public sealed class MovingBackdrop
{
    public static bool Has(string mode) => mode is "aurora" or "lights" or "snow";

    byte[] _pixels = [];
    float[] _light = [];

    /// <summary>A BGRA picture with the frame's shape, at most 480 wide.</summary>
    public (byte[] Pixels, int Width, int Height) Draw(string mode, double seconds, int frameWidth, int frameHeight)
    {
        int longSide = mode == "aurora" ? 240 : 480;
        double scale = Math.Min(1, (double)longSide / Math.Max(frameWidth, frameHeight));
        int w = Math.Max(16, (int)Math.Round(frameWidth * scale)), h = Math.Max(16, (int)Math.Round(frameHeight * scale));
        if (_pixels.Length != w * h * 4)
        {
            _pixels = new byte[w * h * 4];
            _light = new float[w * h * 3];
        }
        switch (mode)
        {
            case "aurora": Aurora(w, h, seconds); break;
            case "lights": Lights(w, h, seconds); break;
            default: Snow(w, h, seconds); break;
        }
        Finish(w, h);
        return (_pixels, w, h);
    }

    void Finish(int w, int h)
    {
        for (int y = 0, at = 0, o = 0; y < h; y++)
            for (int x = 0; x < w; x++, at += 3, o += 4)
            {
                // A fixed half-step pattern hides the steps in dark gradients.
                float dither = ((x ^ y) & 1) * 0.5f;
                _pixels[o] = Byte(_light[at + 2] + dither);
                _pixels[o + 1] = Byte(_light[at + 1] + dither);
                _pixels[o + 2] = Byte(_light[at] + dither);
                _pixels[o + 3] = 255;
            }

        static byte Byte(float v) => (byte)Math.Clamp(v, 0, 255);
    }

    void Gradient(int w, int h, (float R, float G, float B) top, (float R, float G, float B) bottom)
    {
        for (int y = 0, at = 0; y < h; y++)
        {
            float k = (float)y / (h - 1);
            for (int x = 0; x < w; x++, at += 3)
            {
                _light[at] = top.R + (bottom.R - top.R) * k;
                _light[at + 1] = top.G + (bottom.G - top.G) * k;
                _light[at + 2] = top.B + (bottom.B - top.B) * k;
            }
        }
    }

    // ------------------------------------------------------------------ northern lights

    void Aurora(int w, int h, double t)
    {
        Gradient(w, h, (7, 10, 30), (16, 38, 58));
        Curtain(w, h, t, seed: 0, height: 0.50, reach: 0.34, (30, 210, 130));
        Curtain(w, h, t, seed: 7, height: 0.40, reach: 0.30, (20, 150, 160));
        Curtain(w, h, t, seed: 13, height: 0.30, reach: 0.26, (110, 60, 190));
    }

    /// <summary>One curtain of light: a wavy lower edge, rays reaching up and fading out.</summary>
    void Curtain(int w, int h, double t, double seed, double height, double reach, (float R, float G, float B) c)
    {
        for (int x = 0; x < w; x++)
        {
            double u = (double)x / w * 2 + seed;
            double edge = height + 0.07 * Math.Sin(u * 2.1 + t * 0.11) + 0.04 * Math.Sin(u * 4.7 - t * 0.17);
            double rays = 0.62 + 0.2 * Math.Sin(u * 9.0 + t * 0.35 + 2 * Math.Sin(u * 1.3 - t * 0.09)) + 0.1 * Math.Sin(u * 21.0 - t * 0.5);
            double breath = 0.75 + 0.25 * Math.Sin(u * 1.1 + t * 0.13);
            double strength = Math.Max(0, rays * breath);
            for (int y = 0; y < h; y++)
            {
                double below = (double)y / h - edge;
                double light = below > 0
                    ? Math.Exp(-below * below / 0.0022)        // a sharp lower edge
                    : Math.Exp(below / (reach * 0.45));       // a long fade upwards
                float k = (float)(light * strength);
                int at = (y * w + x) * 3;
                _light[at] += c.R * k;
                _light[at + 1] += c.G * k;
                _light[at + 2] += c.B * k;
            }
        }
    }

    // ------------------------------------------------------------------ city lights

    static readonly (float R, float G, float B)[] Lamps =
        [(255, 176, 92), (255, 138, 66), (255, 214, 150), (120, 170, 255), (255, 96, 84)];

    void Lights(int w, int h, double t)
    {
        Gradient(w, h, (10, 12, 26), (34, 22, 30));
        int side = Math.Min(w, h);
        for (int i = 0; i < 34; i++)
        {
            double size = 0.035 + 0.075 * Hash(i, 1);
            double x = Hash(i, 2) * 1.1 - 0.05 + 0.02 * Math.Sin(t * 0.05 + i);
            double y = 0.12 + 0.8 * Hash(i, 3) + 0.015 * Math.Sin(t * 0.07 + i * 1.7);
            double glow = 0.16 + 0.3 * Hash(i, 4) + 0.09 * Math.Sin(t * (0.25 + 0.4 * Hash(i, 5)) + i * 2.3);
            Disc(w, h, x * w, y * h, size * side, Math.Max(0, glow), Lamps[i % Lamps.Length], softness: 0.16, rim: 0.35);
        }
    }

    // ------------------------------------------------------------------ snow

    void Snow(int w, int h, double t)
    {
        Gradient(w, h, (18, 30, 62), (120, 140, 176));
        int side = Math.Min(w, h);
        const int flakes = 150;
        for (int i = 0; i < flakes; i++)
        {
            double near = Hash(i, 1);                    // 0 far away, 1 close to the camera
            double speed = 0.035 + 0.075 * near;         // heights per second
            double y = (Hash(i, 2) * 1.1 + t * speed) % 1.1 - 0.05;
            double x = (Hash(i, 3) + 0.018 * Math.Sin(t * (0.4 + 0.5 * Hash(i, 4)) + i)) % 1;
            Disc(w, h, x * w, y * h, (0.004 + 0.012 * near * near) * side + 0.6, 0.35 + 0.45 * near, (255, 255, 255), softness: 0.8, rim: 0);
        }
    }

    /// <summary>Adds a soft disc of light; <paramref name="rim"/> brightens the edge like a real lens does.</summary>
    void Disc(int w, int h, double cx, double cy, double radius, double strength, (float R, float G, float B) c, double softness, double rim)
    {
        int x0 = Math.Max(0, (int)(cx - radius)), x1 = Math.Min(w - 1, (int)(cx + radius) + 1);
        int y0 = Math.Max(0, (int)(cy - radius)), y1 = Math.Min(h - 1, (int)(cy + radius) + 1);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / radius;
                if (d >= 1) continue;
                double edge = Math.Min(1, (1 - d) / softness);
                float k = (float)(strength * edge * (1 + rim * d * d));
                int at = (y * w + x) * 3;
                _light[at] += c.R * k;
                _light[at + 1] += c.G * k;
                _light[at + 2] += c.B * k;
            }
    }

    /// <summary>A fixed "random" number from 0 to 1 for item i.</summary>
    static double Hash(int i, int salt)
    {
        uint v = (uint)(i * 374761393 + salt * 668265263);
        v = (v ^ (v >> 13)) * 1274126177;
        return (v ^ (v >> 16)) / (double)uint.MaxValue;
    }
}
