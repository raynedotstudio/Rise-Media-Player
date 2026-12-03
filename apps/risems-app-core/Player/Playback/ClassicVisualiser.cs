using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Rise.App.Player;

internal sealed class ClassicVisualiser
{
    internal static bool TransparentBackground { get; set; }
    internal static bool UseAlbumArtColors { get; set; }
    internal const int PaletteSize = 8;
    internal static (byte R, byte G, byte B)[]? AlbumArtPalette { get; set; }

    // Builds the colour palette for a non-album-art source. Returns null for built-in colours.
    internal static (byte R, byte G, byte B)[]? BuildPalette(string source, List<string> customColours)
    {
        switch (source)
        {
            case "SystemAccent":
                try
                {
                    var accent = new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent);
                    return AccentShades(accent.R, accent.G, accent.B);
                }
                catch { return null; }
            case "Custom":
                var parsed = customColours
                    .Select(TryParseHex)
                    .Where(c => c.HasValue)
                    .Select(c => c!.Value)
                    .Take(PaletteSize)
                    .ToArray();
                return parsed.Length > 0 ? parsed : null;
            default:
                return null;
        }
    }

    // Shades of one hue: lighter, darker and more saturated variants of the accent.
    private static (byte R, byte G, byte B)[] AccentShades(byte r, byte g, byte b)
    {
        RgbToHsv(r, g, b, out var h, out var s, out var v);
        var shades = new List<(byte, byte, byte)>();
        double[] values = { 1.0, 0.85, 0.7, 0.55, 1.0, 0.8, 0.6, 0.4 };
        double[] sats = { 1.0, 0.9, 1.0, 0.85, 0.6, 0.7, 0.5, 0.8 };
        for (var i = 0; i < PaletteSize; i++)
        {
            var (sr, sg, sb) = HsvToRgb(h, Math.Max(0.2, s * sats[i]), Math.Clamp(v * values[i] + (i >= 4 ? 0.15 : 0), 0.25, 1.0));
            shades.Add((sr, sg, sb));
        }
        return shades.ToArray();
    }

    private static (byte R, byte G, byte B)? TryParseHex(string hex)
    {
        var text = hex.TrimStart('#');
        if (text.Length == 8) text = text[2..];
        if (text.Length != 6) return null;
        try
        {
            return ((byte)Convert.ToInt32(text[..2], 16),
                    (byte)Convert.ToInt32(text[2..4], 16),
                    (byte)Convert.ToInt32(text[4..6], 16));
        }
        catch { return null; }
    }

    private static void RgbToHsv(byte r, byte g, byte b, out double h, out double s, out double v)
    {
        double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
        double max = Math.Max(rf, Math.Max(gf, bf)), min = Math.Min(rf, Math.Min(gf, bf));
        double d = max - min;
        v = max;
        s = max <= 0 ? 0 : d / max;
        if (d <= 0) { h = 0; return; }
        if (max == rf) h = ((gf - bf) / d) % 6;
        else if (max == gf) h = (bf - rf) / d + 2;
        else h = (rf - gf) / d + 4;
        h *= 60;
        if (h < 0) h += 360;
    }

    private static (byte R, byte G, byte B) HsvToRgb(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c;
        (double r1, double g1, double b1) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return ((byte)Math.Clamp((r1 + m) * 255, 0, 255), (byte)Math.Clamp((g1 + m) * 255, 0, 255), (byte)Math.Clamp((b1 + m) * 255, 0, 255));
    }
    internal const int Width = 640;
    internal const int Height = 360;
    private const int BandCount = 24;
    private const int RingSegments = 180;
    private const int MaxParticles = 220;

    private struct Particle { public float X, Y, Vx, Vy, Life; public uint Color; }

    private static readonly double[] RingCos = BuildTrig(RingSegments, Math.Cos);
    private static readonly double[] RingSin = BuildTrig(RingSegments, Math.Sin);

    private readonly uint[] pixels = new uint[Width * Height];
    private readonly uint[] feedback = new uint[Width * Height];
    private readonly uint[] outputPixels = new uint[Width * Height];
    private readonly float[] levels = new float[BandCount];
    private readonly float[] peaks = new float[BandCount];
    private readonly Particle[] particles = new Particle[MaxParticles];
    private readonly CustomVisualiserRenderer customRenderer = new();
    private AudioVisualisation previous;
    private double phase;
    private int particleCursor;

    private static double[] BuildTrig(int count, Func<double, double> fn)
    {
        var table = new double[count + 1];
        for (var i = 0; i <= count; i++) table[i] = fn(i * Math.Tau / count);
        return table;
    }

    internal static bool UsesFrequencyData(AudioVisualisation effect) =>
        effect != AudioVisualisation.AlbumArt;

    internal ReadOnlySpan<byte> Draw(AudioVisualisation effect, ReadOnlySpan<byte> frequencyImage, int width, int height, int stride)
    {
        if (effect != previous)
        {
            Array.Clear(levels);
            Array.Clear(peaks);
            Array.Clear(particles);
            Array.Fill(pixels, 0xff000000u);
            Array.Fill(feedback, 0xff000000u);
            phase = 0;
            previous = effect;
        }

        for (var band = 0; band < BandCount; band++)
        {
            float value = 0;
            var startX = band * width / BandCount;
            var endX = Math.Max(startX + 1, (band + 1) * width / BandCount);
            for (var x = startX; x < endX; x++)
            {
                for (var y = 0; y < height; y++)
                {
                    if (frequencyImage[y * stride + x * 4 + 1] < 64) continue;
                    value = Math.Max(value, (height - y) / (float)height);
                    break;
                }
            }
            levels[band] = Math.Max(value, levels[band] - 0.042f);
            peaks[band] = Math.Max(levels[band], peaks[band] - 0.011f);
        }

        var bass = (levels[0] + levels[1] + levels[2] + levels[3]) / 4f;
        switch (effect)
        {
            case AudioVisualisation.Alchemy:
                ZoomAndFade(1.030f + bass * 0.045f, 0.88f);
                DrawAlchemy(bass);
                break;
            case AudioVisualisation.Bars:
                Array.Fill(pixels, 0xff000000u);
                DrawWmpBars();
                break;
            case AudioVisualisation.Scope:
                FadeBuffer(0.68f);
                DrawWmpScope(bass);
                break;
            case AudioVisualisation.OceanMist:
                ZoomAndFade(1.012f, 0.80f);
                DrawOceanMist(bass);
                break;
            case AudioVisualisation.FireStorm:
                FadeBuffer(0.76f);
                DrawFireStorm(bass);
                break;
            case AudioVisualisation.Battery:
                ZoomAndFade(1.036f + bass * 0.05f, 0.86f);
                DrawBattery(bass);
                break;
            case AudioVisualisation.Ambience:
                ZoomAndFade(1.014f + bass * 0.02f, 0.88f);
                DrawAmbience(bass);
                break;
            case AudioVisualisation.Particle:
                FadeBuffer(0.84f);
                DrawParticle(bass);
                break;
            case AudioVisualisation.Plenoptic:
                ZoomAndFade(1.028f + bass * 0.04f, 0.86f);
                DrawPlenoptic(bass);
                break;
            case AudioVisualisation.Custom:
                var mid = (levels[6] + levels[7] + levels[8] + levels[9] + levels[10] + levels[11]) / 6f;
                var treb = (levels[16] + levels[17] + levels[18] + levels[19] + levels[20]) / 5f;
                customRenderer.Draw(CustomVisualiserStore.ActivePresetPath, pixels, feedback, levels, phase, bass, mid, treb,
                    ZoomRotateAndFade, (x, y, c) => BlendPixel(x, y, c), DrawSegment);
                break;
        }

        phase += 0.032;
        if (!TransparentBackground)
        {
            // Black is the effects' internal background marker. Tint a copy for output so the
            // feedback buffers still see black and their fades are unchanged.
            var background = AlbumBackgroundColor();
            if (background == 0xff000000u) return MemoryMarshal.AsBytes(pixels.AsSpan());
            pixels.AsSpan().CopyTo(outputPixels);
            outputPixels.AsSpan().Replace(0xff000000u, background);
            return MemoryMarshal.AsBytes(outputPixels.AsSpan());
        }

        for (var i = 0; i < pixels.Length; i++)
        {
            var c = pixels[i];
            var r = (c >> 16) & 0xff;
            var g = (c >> 8) & 0xff;
            var b = c & 0xff;
            var max = r > g ? (r > b ? r : b) : (g > b ? g : b);
            if (max <= 2)
            {
                feedback[i] = 0x00000000u;
            }
            else
            {
                var a = Math.Min(255u, max * 2);
                feedback[i] = (a << 24) | (r << 16) | (g << 8) | b;
            }
        }
        return MemoryMarshal.AsBytes(feedback.AsSpan());
    }

    private void FadeBuffer(float decay)
    {
        var factor = (uint)(decay * 256f);
        for (var i = 0; i < pixels.Length; i++)
        {
            var c = pixels[i];
            if (c == 0xff000000u) continue;
            var r = (((c >> 16) & 0xff) * factor) >> 8;
            var g = (((c >> 8) & 0xff) * factor) >> 8;
            var b = ((c & 0xff) * factor) >> 8;
            pixels[i] = 0xff000000u | (r << 16) | (g << 8) | b;
        }
    }

    private void ZoomAndFade(float zoom, float decay)
    {
        Array.Copy(pixels, feedback, pixels.Length);
        var invZoom = 1f / zoom;
        var decayFixed = (uint)(decay * 256f);
        const float cx = Width * 0.5f;
        const float cy = Height * 0.5f;

        for (var y = 0; y < Height; y++)
        {
            var sy = (int)((y - cy) * invZoom + cy);
            if ((uint)sy >= Height)
            {
                pixels.AsSpan(y * Width, Width).Fill(0xff000000u);
                continue;
            }
            var srcRow = sy * Width;
            var dstRow = y * Width;
            for (var x = 0; x < Width; x++)
            {
                var sx = (int)((x - cx) * invZoom + cx);
                if ((uint)sx >= Width)
                {
                    pixels[dstRow + x] = 0xff000000u;
                    continue;
                }
                var c = feedback[srcRow + sx];
                if (c == 0xff000000u)
                {
                    pixels[dstRow + x] = 0xff000000u;
                    continue;
                }
                var r = (((c >> 16) & 0xff) * decayFixed) >> 8;
                var g = (((c >> 8) & 0xff) * decayFixed) >> 8;
                var b = ((c & 0xff) * decayFixed) >> 8;
                pixels[dstRow + x] = 0xff000000u | (r << 16) | (g << 8) | b;
            }
        }
    }

    private void ZoomRotateAndFade(float zoom, float decay, float rot)
    {
        if (Math.Abs(rot) < 0.0005f) { ZoomAndFade(zoom, decay); return; }
        Array.Copy(pixels, feedback, pixels.Length);
        var invZoom = 1f / zoom;
        var cos = MathF.Cos(rot) * invZoom;
        var sin = MathF.Sin(rot) * invZoom;
        var decayFixed = (uint)(decay * 256f);
        const float cx = Width * 0.5f;
        const float cy = Height * 0.5f;

        for (var y = 0; y < Height; y++)
        {
            var dy = y - cy;
            var dstRow = y * Width;
            for (var x = 0; x < Width; x++)
            {
                var dx = x - cx;
                var sx = (int)(dx * cos - dy * sin + cx);
                var sy = (int)(dx * sin + dy * cos + cy);
                if ((uint)sx >= Width || (uint)sy >= Height)
                {
                    pixels[dstRow + x] = 0xff000000u;
                    continue;
                }
                var c = feedback[sy * Width + sx];
                if (c == 0xff000000u)
                {
                    pixels[dstRow + x] = 0xff000000u;
                    continue;
                }
                var r = (((c >> 16) & 0xff) * decayFixed) >> 8;
                var g = (((c >> 8) & 0xff) * decayFixed) >> 8;
                var b = ((c & 0xff) * decayFixed) >> 8;
                pixels[dstRow + x] = 0xff000000u | (r << 16) | (g << 8) | b;
            }
        }
    }

    private void DrawSegment(int x0, int y0, int x1, int y1, uint color)
    {
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        if (steps == 0) { BlendPixel(x0, y0, color); return; }
        for (var i = 0; i <= steps; i++)
        {
            var x = x0 + (x1 - x0) * i / steps;
            var y = y0 + (y1 - y0) * i / steps;
            BlendPixel(x, y, color);
        }
    }

    private void BlendPixel(int x, int y, uint color, float alpha = 1f)
    {
        if ((uint)x >= Width || (uint)y >= Height) return;
        var idx = y * Width + x;
        var dst = pixels[idx];
        var a = Math.Clamp(alpha, 0f, 1f);
        var sr = (int)(((color >> 16) & 0xff) * a);
        var sg = (int)(((color >> 8) & 0xff) * a);
        var sb = (int)((color & 0xff) * a);
        var r = Math.Min(255, (int)((dst >> 16) & 0xff) + sr);
        var g = Math.Min(255, (int)((dst >> 8) & 0xff) + sg);
        var b = Math.Min(255, (int)(dst & 0xff) + sb);
        pixels[idx] = 0xff000000u | ((uint)r << 16) | ((uint)g << 8) | (uint)b;
    }

    private static uint HsvColor(double h, double s = 0.9, double v = 1.0)
    {
        h = (h % 360 + 360) % 360;
        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        var m = v - c;
        var (r1, g1, b1) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x)
        };
        var r = (uint)Math.Clamp((r1 + m) * 255, 0, 255);
        var g = (uint)Math.Clamp((g1 + m) * 255, 0, 255);
        var b = (uint)Math.Clamp((b1 + m) * 255, 0, 255);
        return 0xff000000u | (r << 16) | (g << 8) | b;
    }

    // Darkest album colour, lifted so the background is tinted rather than pure black.
    private uint AlbumBackgroundColor()
    {
        var palette = AlbumArtPalette;
        if (!UseAlbumArtColors || palette is not { Length: > 0 }) return 0xff000000u;
        var darkest = palette[0];
        var darkestLevel = int.MaxValue;
        foreach (var (r, g, b) in palette)
        {
            var level = r + g + b;
            if (level < darkestLevel) { darkestLevel = level; darkest = (r, g, b); }
        }
        var (dr, dg, db) = darkest;
        return 0xff000000u | ((uint)(dr / 3 + 12) << 16) | ((uint)(dg / 3 + 12) << 8) | (uint)(db / 3 + 12);
    }

    // Returns the album-art palette colour for an element, or null when album-art colours are off.
    private uint? PaletteColor(int index)
    {
        var palette = AlbumArtPalette;
        if (!UseAlbumArtColors || palette is not { Length: > 0 }) return null;
        var (r, g, b) = palette[index % palette.Length];
        return 0xff000000u | ((uint)r << 16) | ((uint)g << 8) | b;
    }

    // WMP 10: Alchemy - swirling kaleidoscopic plasma ribbons & blooming energy orbs
    private void DrawAlchemy(float bass)
    {
        const double cx = Width / 2d;
        const double cy = Height / 2d;
        const int folds = 6;

        for (var fold = 0; fold < folds; fold++)
        {
            var baseAngle = fold * Math.Tau / folds + phase * 0.55;
            double prevX = cx, prevY = cy;
            for (var step = 1; step <= 26; step++)
            {
                var t = step / 26d;
                var band = (fold * 3 + step) % BandCount;
                var r = t * (145 + levels[band] * 75 + bass * 35);
                var angle = baseAngle + Math.Sin(t * Math.PI * 2 + phase * 2.1) * 0.55;
                var x = cx + Math.Cos(angle) * r;
                var y = cy + Math.Sin(angle) * r * 0.80;
                var color = PaletteColor(fold) ?? HsvColor(fold * 55 + step * 9 + phase * 55, 0.92, 1.0);
                Line(prevX, prevY, x, y, color, 0.85f);
                var mx = cx + Math.Cos(baseAngle - (angle - baseAngle)) * r;
                var my = cy + Math.Sin(baseAngle - (angle - baseAngle)) * r * 0.80;
                Line(prevX, prevY, mx, my, color, 0.40f);
                prevX = x;
                prevY = y;
            }
        }
        FillCircle(cx, cy, 12 + bass * 32, PaletteColor(0) ?? HsvColor(phase * 85, 0.85, 1.0), 0.78f);
    }

    // WMP 10: Bars and Waves -> Bars (classic green/yellow/red segmented LED bars + white peak caps)
    private void DrawWmpBars()
    {
        const int bottom = Height - 16;
        const int maxBarH = Height - 36;
        for (var band = 0; band < BandCount; band++)
        {
            var left = band * Width / BandCount + 4;
            var right = (band + 1) * Width / BandCount - 4;
            var top = bottom - (int)(levels[band] * maxBarH);
            for (var y = top; y < bottom; y++)
            {
                if ((bottom - y) % 6 >= 4) continue;
                var ratio = (bottom - y) / (float)maxBarH;
                var color = PaletteColor(band) ?? (ratio > 0.75f ? 0xffff3020u : ratio > 0.45f ? 0xffffe020u : 0xff20e840u);
                pixels.AsSpan(y * Width + left, right - left).Fill(color);
            }
            var peakY = bottom - (int)(peaks[band] * maxBarH);
            pixels.AsSpan(peakY * Width + left, right - left).Fill(0xffffffffu);
        }
    }

    // WMP 10: Bars and Waves -> Scope (classic green oscilloscope waveform)
    private void DrawWmpScope(float bass)
    {
        const double cy = Height / 2d;
        double prevX = 0, prevY = cy;
        for (var x = 0; x < Width; x += 3)
        {
            var bf = x * (BandCount - 1f) / Width;
            var b0 = (int)bf;
            var b1 = Math.Min(BandCount - 1, b0 + 1);
            var amp = levels[b0] + (levels[b1] - levels[b0]) * (bf - b0);
            var y = cy + Math.Sin(x * 0.032 + phase * 5.0) * (14 + amp * 115 + bass * 28)
                       + Math.Cos(x * 0.075 - phase * 3.4) * (amp * 35);
            if (x > 0)
            {
                Line(prevX, prevY, x, y, PaletteColor(0) ?? 0xff28ff50u, 0.95f);
                Line(prevX, prevY + 1, x, y + 1, PaletteColor(0) ?? 0xff109028u, 0.55f);
            }
            prevX = x;
            prevY = y;
        }
    }

    // WMP 10: Bars and Waves -> Ocean Mist (cool cyan/blue misty bars & water wave)
    private void DrawOceanMist(float bass)
    {
        const int bottom = Height - 24;
        const int maxBarH = Height - 60;
        for (var band = 0; band < BandCount; band++)
        {
            var left = band * Width / BandCount + 3;
            var right = (band + 1) * Width / BandCount - 3;
            var barH = (int)(levels[band] * maxBarH);
            var color = PaletteColor(band) ?? HsvColor(185 + band * 2.5 + Math.Sin(phase) * 12, 0.85, 1.0);
            for (var y = bottom - barH; y < bottom; y++)
            {
                var alpha = 0.25f + 0.55f * ((bottom - y) / (float)Math.Max(1, barH));
                for (var x = left; x < right; x++) BlendPixel(x, y, color, alpha);
            }
        }
        double prevX = 0, prevY = Height * 0.55;
        for (var x = 0; x < Width; x += 5)
        {
            var y = Height * 0.55 + Math.Sin(x * 0.018 + phase * 2.6) * (18 + bass * 65);
            if (x > 0) Line(prevX, prevY, x, y, PaletteColor(1) ?? 0xff80f0ffu, 0.85f);
            prevX = x;
            prevY = y;
        }
    }

    // WMP 10: Bars and Waves -> Fire Storm (fiery red/orange/yellow frequency flames + embers)
    private void DrawFireStorm(float bass)
    {
        const int bottom = Height - 10;
        const int maxBarH = Height - 40;
        for (var band = 0; band < BandCount; band++)
        {
            var left = band * Width / BandCount + 2;
            var right = (band + 1) * Width / BandCount - 2;
            var barH = (int)(levels[band] * maxBarH);
            for (var y = bottom - barH; y < bottom; y++)
            {
                var ratio = (bottom - y) / (float)Math.Max(1, barH);
                var color = PaletteColor(band) ?? (ratio > 0.72f ? 0xffff3010u : ratio > 0.35f ? 0xffff8810u : 0xffffe840u);
                for (var x = left; x < right; x++) BlendPixel(x, y, color, 0.72f);
            }
            if (levels[band] > 0.45f)
            {
                ref var p = ref particles[particleCursor];
                particleCursor = (particleCursor + 1) % MaxParticles;
                p.X = (band + 0.5f) * Width / BandCount;
                p.Y = bottom - barH;
                p.Vx = (Random.Shared.NextSingle() - 0.5f) * 2.5f;
                p.Vy = -(2.0f + levels[band] * 5.0f);
                p.Life = 1.0f;
                p.Color = PaletteColor(band) ?? 0xffffc030u;
            }
        }
        for (var i = 0; i < MaxParticles; i++)
        {
            ref var p = ref particles[i];
            if (p.Life <= 0) continue;
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Life -= 0.035f;
            if (p.Life > 0) FillCircle(p.X, p.Y, 2.0, p.Color, p.Life);
        }
    }

    // WMP 10: Battery (electric neon rings, radial arcs & rotating core)
    private void DrawBattery(float bass)
    {
        const double cx = Width / 2d;
        const double cy = Height / 2d;
        for (var ring = 0; ring < 4; ring++)
        {
            var r = ((phase * 48 + ring * 45) % 180) + bass * 24;
            var color = PaletteColor(ring) ?? HsvColor(195 + ring * 38 + phase * 35, 0.9, 1.0);
            var alpha = (float)(1.0 - r / 200.0) * 0.75f;
            for (var seg = 0; seg < RingSegments; seg += 2)
                Line(cx + RingCos[seg] * r, cy + RingSin[seg] * r * 0.78,
                    cx + RingCos[seg + 1] * r, cy + RingSin[seg + 1] * r * 0.78, color, alpha);
        }
        for (var arm = 0; arm < 6; arm++)
        {
            var baseAngle = arm * Math.Tau / 6 + phase * 1.5;
            double prevX = cx, prevY = cy;
            for (var step = 1; step <= 24; step++)
            {
                var t = step / 24d;
                var band = (arm * 4 + step) % BandCount;
                var r = t * (155 + levels[band] * 55 + bass * 25);
                var twist = baseAngle + t * 3.4;
                var x = cx + Math.Cos(twist) * r;
                var y = cy + Math.Sin(twist) * r * 0.78;
                Line(prevX, prevY, x, y, PaletteColor(arm) ?? HsvColor(arm * 60 + step * 8 + phase * 55, 0.92, 1.0), 0.88f);
                prevX = x;
                prevY = y;
            }
        }
        FillCircle(cx, cy, 12 + bass * 24, PaletteColor(0) ?? HsvColor(phase * 80, 0.8, 1.0), 0.78f);
    }

    // WMP 10: Ambience (soft glowing color-shifting ambient waves)
    private void DrawAmbience(float bass)
    {
        for (var layer = 0; layer < 5; layer++)
        {
            var color = PaletteColor(layer) ?? HsvColor(140 + layer * 42 + phase * 18, 0.85, 1.0);
            double prevX = 0, prevY = Height * 0.5;
            for (var x = 0; x < Width; x += 6)
            {
                var bf = x * (BandCount - 1f) / Width;
                var b0 = (int)bf;
                var b1 = Math.Min(BandCount - 1, b0 + 1);
                var amp = levels[b0] + (levels[b1] - levels[b0]) * (bf - b0);
                var y = Height * 0.5 + Math.Sin(x * 0.011 + phase * (1.0 + layer * 0.25) + layer * 1.2) * (24 + amp * 110 + bass * 22);
                if (x > 0)
                {
                    Line(prevX, prevY, x, y, color, 0.8f);
                    for (var dy = 4; dy < 32; dy += 4)
                        BlendPixel(x, (int)y - dy, color, 0.14f * (1f - dy / 32f));
                }
                prevX = x;
                prevY = y;
            }
        }
    }

    // WMP 10: Particle (fountain of glowing reactive particles bursting from frequency bands)
    private void DrawParticle(float bass)
    {
        for (var band = 0; band < BandCount; band++)
        {
            if (levels[band] > 0.30f && Random.Shared.NextSingle() < levels[band])
            {
                ref var p = ref particles[particleCursor];
                particleCursor = (particleCursor + 1) % MaxParticles;
                p.X = (band + 0.5f) * Width / BandCount;
                p.Y = Height - 18;
                p.Vx = (Random.Shared.NextSingle() - 0.5f) * 3.5f;
                p.Vy = -(3.5f + levels[band] * 9.5f + bass * 2f);
                p.Life = 1.0f;
                p.Color = PaletteColor(band) ?? HsvColor(band * 15 + phase * 40, 0.9, 1.0);
            }
        }
        for (var i = 0; i < MaxParticles; i++)
        {
            ref var p = ref particles[i];
            if (p.Life <= 0) continue;
            var ox = p.X;
            var oy = p.Y;
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vy += 0.22f;
            p.Life -= 0.022f;
            if (p.Life > 0)
            {
                Line(ox, oy, p.X, p.Y, p.Color, p.Life);
                FillCircle(p.X, p.Y, 2.2, p.Color, p.Life);
            }
        }
    }

    // WMP 10: Plenoptic (geometric kaleidoscope of rotating polygons & star bursts)
    private void DrawPlenoptic(float bass)
    {
        const double cx = Width / 2d;
        const double cy = Height / 2d;
        for (var layer = 0; layer < 4; layer++)
        {
            var sides = 5 + layer;
            var r = 34 + layer * 34 + levels[layer * 5] * 45 + bass * 24;
            var rot = phase * (layer % 2 == 0 ? 1.1 : -0.9) + layer * 0.5;
            var color = PaletteColor(layer) ?? HsvColor(layer * 75 + phase * 45, 0.9, 1.0);
            double firstX = 0, firstY = 0, prevX = 0, prevY = 0;
            for (var s = 0; s <= sides; s++)
            {
                var a = s * Math.Tau / sides + rot;
                var x = cx + Math.Cos(a) * r;
                var y = cy + Math.Sin(a) * r * 0.85;
                if (s == 0) { firstX = x; firstY = y; }
                else Line(prevX, prevY, x, y, color, 0.88f);
                prevX = x;
                prevY = y;
            }
            Line(prevX, prevY, firstX, firstY, color, 0.88f);
        }
    }

    private void FillCircle(double cx, double cy, double r, uint color, float alpha)
    {
        var ir = (int)Math.Ceiling(r);
        var r2 = r * r;
        for (var dy = -ir; dy <= ir; dy++)
        {
            for (var dx = -ir; dx <= ir; dx++)
            {
                var d2 = dx * dx + dy * dy;
                if (d2 <= r2)
                    BlendPixel((int)cx + dx, (int)cy + dy, color, alpha * (float)(1.0 - d2 / r2));
            }
        }
    }

    private void Line(double x0, double y0, double x1, double y1, uint color, float alpha = 1f)
    {
        var x = (int)x0;
        var y = (int)y0;
        var endX = (int)x1;
        var endY = (int)y1;
        var dx = Math.Abs(endX - x);
        var dy = -Math.Abs(endY - y);
        var stepX = x < endX ? 1 : -1;
        var stepY = y < endY ? 1 : -1;
        var error = dx + dy;
        while (true)
        {
            BlendPixel(x, y, color, alpha);
            if (x == endX && y == endY) break;
            var twice = error * 2;
            if (twice >= dy) { error += dy; x += stepX; }
            if (twice <= dx) { error += dx; y += stepY; }
        }
    }
}
