using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace Rise.Visualiser;

internal sealed class CustomVisualiserRenderer
{
    private const int Width = ClassicVisualiser.Width;
    private const int Height = ClassicVisualiser.Height;

    private string? loadedPath;
    private bool isAvs;
    private int frameCounter;
    private double prevBass;
    private readonly Random rng = new();
    private readonly Dictionary<string, double> vars = new(StringComparer.OrdinalIgnoreCase);

    // .milk state
    private double decay = 0.96;
    private double baseZoom = 1.01;
    private double baseRot;
    private double baseDx;
    private double baseDy;
    private double baseSx = 1.0;
    private double baseSy = 1.0;
    private double baseCx = 0.5;
    private double baseCy = 0.5;
    private double waveR = 0.5;
    private double waveG = 0.8;
    private double waveB = 1.0;
    private double waveA = 0.9;
    private double waveX = 0.5;
    private double waveY = 0.5;
    private int waveMode;
    private double waveScale = 1.0;
    private bool waveDots;
    private bool waveThick;
    private bool waveAdditive;
    private double obR, obG, obB, obA, obSize;
    private double ibR, ibG, ibB, ibA, ibSize;
    private readonly List<string> perFrameInit = new();
    private readonly List<string> perFrameStatements = new();
    private readonly MilkCustomShape[] customShapes = { new(), new(), new(), new() };
    private readonly MilkCustomWave[] customWaves = { new(), new(), new(), new() };

    // .avs state
    private readonly List<AvsSuperscope> avsScopes = new();
    private bool avsHasBlur;
    private bool avsHasBassSpin;
    private uint avsBassSpinColor = 0xffffffffu;
    private bool avsHasParticle;
    private uint avsParticleColor = 0xffffffffu;
    private bool avsHasSimple;
    private uint avsSimpleColor = 0xff38bdf8u;
    private double avsZoom = 1.0;
    private double avsRot;
    private double avsFade = 0.92;
    private bool avsAdditive;
    private float particleX = 0.5f, particleY = 0.5f, particleVx = 0.015f, particleVy = 0.011f;

    private sealed class MilkCustomShape
    {
        public bool Enabled;
        public int Sides = 4;
        public bool Additive;
        public bool ThickOutline;
        public double X = 0.5, Y = 0.5, Rad = 0.1, Ang;
        public double R = 1, G = 1, B = 1, A = 1;
        public double R2, G2, B2, A2;
        public double BorderR = 1, BorderG = 1, BorderB = 1, BorderA;
        public readonly List<string> PerFrame = new();
    }

    private sealed class MilkCustomWave
    {
        public bool Enabled;
        public int Samples = 128;
        public bool Additive;
        public bool DrawDots;
        public bool Thick;
        public bool Spectrum;
        public double Scaling = 1.0;
        public double R = 1, G = 1, B = 1, A = 1;
        public readonly List<string> PerFrame = new();
        public readonly List<string> PerPoint = new();
    }

    private sealed class AvsSuperscope
    {
        public readonly List<string> Init = new();
        public readonly List<string> Frame = new();
        public readonly List<string> Beat = new();
        public readonly List<string> Point = new();
        public readonly List<uint> Colors = new();
        public bool InitRan;
        public readonly Dictionary<string, double> ScopeVars = new(StringComparer.OrdinalIgnoreCase);
    }

    internal void Draw(
        string? presetPath,
        uint[] pixels,
        uint[] feedback,
        float[] levels,
        double phase,
        float bass,
        float mid,
        float treb,
        Action<float, float, float> zoomAndFade,
        Action<int, int, uint> blendPixel,
        Action<int, int, int, int, uint> drawLine)
    {
        if (!string.Equals(loadedPath, presetPath, StringComparison.OrdinalIgnoreCase))
        {
            LoadPreset(presetPath, pixels, feedback);
        }

        frameCounter++;
        if (isAvs)
        {
            DrawAvs(pixels, feedback, levels, phase, bass, mid, treb);
        }
        else
        {
            DrawMilk(pixels, feedback, levels, phase, bass, mid, treb);
        }
        prevBass = bass;
    }

    private void LoadPreset(string? path, uint[] pixels, uint[] feedback)
    {
        loadedPath = path;
        isAvs = false;
        frameCounter = 0;
        prevBass = 0;
        vars.Clear();
        Array.Fill(pixels, 0xff000000u);
        Array.Fill(feedback, 0xff000000u);

        decay = 0.96;
        baseZoom = 1.01;
        baseRot = 0;
        baseDx = 0;
        baseDy = 0;
        baseSx = 1.0;
        baseSy = 1.0;
        baseCx = 0.5;
        baseCy = 0.5;
        waveR = 0.5;
        waveG = 0.8;
        waveB = 1.0;
        waveA = 0.9;
        waveX = 0.5;
        waveY = 0.5;
        waveMode = 0;
        waveScale = 1.0;
        waveDots = false;
        waveThick = false;
        waveAdditive = false;
        obR = obG = obB = obA = obSize = 0;
        ibR = ibG = ibB = ibA = ibSize = 0;
        perFrameInit.Clear();
        perFrameStatements.Clear();
        for (var i = 0; i < 4; i++)
        {
            customShapes[i] = new MilkCustomShape();
            customWaves[i] = new MilkCustomWave();
        }

        avsScopes.Clear();
        avsHasBlur = false;
        avsHasBassSpin = false;
        avsHasParticle = false;
        avsHasSimple = false;
        avsZoom = 1.0;
        avsRot = 0.0;
        avsFade = 0.92;
        avsAdditive = false;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        if (Path.GetExtension(path).Equals(".avs", StringComparison.OrdinalIgnoreCase))
            LoadAvs(path);
        else
            LoadMilk(path);
    }

    private void LoadMilk(string path)
    {
        isAvs = false;
        try
        {
            var initLines = new SortedDictionary<int, string>();
            var perFrameLines = new SortedDictionary<int, string>();
            var shapeFrames = new SortedDictionary<int, string>[4];
            var waveFrames = new SortedDictionary<int, string>[4];
            var wavePoints = new SortedDictionary<int, string>[4];
            for (var i = 0; i < 4; i++)
            {
                shapeFrames[i] = new SortedDictionary<int, string>();
                waveFrames[i] = new SortedDictionary<int, string>();
                wavePoints[i] = new SortedDictionary<int, string>();
            }

            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('[') || line.StartsWith("//")) continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line[..eq].Trim();
                var val = line[(eq + 1)..].Trim();

                if (TryIndexedKey(key, "per_frame_init_", out var idx)) { initLines[idx] = val; continue; }
                if (TryIndexedKey(key, "per_frame_", out idx)) { perFrameLines[idx] = val; continue; }

                if (key.StartsWith("shape_", StringComparison.OrdinalIgnoreCase) && key.Length > 8 && key[6] is >= '0' and <= '3')
                {
                    var sIdx = key[6] - '0';
                    var rest = key[7..];
                    if (TryIndexedKey(rest, "_per_frame", out var ln)) { shapeFrames[sIdx][ln] = val; continue; }
                }

                if (key.StartsWith("wave_", StringComparison.OrdinalIgnoreCase) && key.Length > 7 && key[5] is >= '0' and <= '3')
                {
                    var wIdx = key[5] - '0';
                    var rest = key[6..];
                    if (TryIndexedKey(rest, "_per_frame", out var ln)) { waveFrames[wIdx][ln] = val; continue; }
                    if (TryIndexedKey(rest, "_per_point", out ln)) { wavePoints[wIdx][ln] = val; continue; }
                }

                if (!double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var num)) continue;

                if (key.StartsWith("shapecode_", StringComparison.OrdinalIgnoreCase) && key.Length > 12 && key[10] is >= '0' and <= '3')
                {
                    var s = customShapes[key[10] - '0'];
                    switch (key[12..].ToLowerInvariant())
                    {
                        case "enabled": s.Enabled = num > 0.5; break;
                        case "sides": s.Sides = Math.Clamp((int)num, 3, 64); break;
                        case "additive": s.Additive = num > 0.5; break;
                        case "thickoutline": s.ThickOutline = num > 0.5; break;
                        case "x": s.X = num; break;
                        case "y": s.Y = num; break;
                        case "rad": s.Rad = num; break;
                        case "ang": s.Ang = num; break;
                        case "r": s.R = num; break;
                        case "g": s.G = num; break;
                        case "b": s.B = num; break;
                        case "a": s.A = num; break;
                        case "r2": s.R2 = num; break;
                        case "g2": s.G2 = num; break;
                        case "b2": s.B2 = num; break;
                        case "a2": s.A2 = num; break;
                        case "border_r": s.BorderR = num; break;
                        case "border_g": s.BorderG = num; break;
                        case "border_b": s.BorderB = num; break;
                        case "border_a": s.BorderA = num; break;
                    }
                    continue;
                }

                if (key.StartsWith("wavecode_", StringComparison.OrdinalIgnoreCase) && key.Length > 11 && key[9] is >= '0' and <= '3')
                {
                    var w = customWaves[key[9] - '0'];
                    switch (key[11..].ToLowerInvariant())
                    {
                        case "enabled": w.Enabled = num > 0.5; break;
                        case "samples": w.Samples = Math.Clamp((int)num, 16, 512); break;
                        case "bdrawdots": w.DrawDots = num > 0.5; break;
                        case "bspectrum": w.Spectrum = num > 0.5; break;
                        case "badditive": w.Additive = num > 0.5; break;
                        case "busedots": w.DrawDots = num > 0.5; break;
                        case "thick": w.Thick = num > 0.5; break;
                        case "scaling": w.Scaling = num; break;
                        case "r": w.R = num; break;
                        case "g": w.G = num; break;
                        case "b": w.B = num; break;
                        case "a": w.A = num; break;
                    }
                    continue;
                }

                switch (key.ToLowerInvariant())
                {
                    case "fdecay": decay = Math.Clamp(num, 0.50, 0.996); break;
                    case "zoom": baseZoom = Math.Clamp(num, 0.85, 1.18); break;
                    case "rot": baseRot = Math.Clamp(num, -0.5, 0.5); break;
                    case "dx": baseDx = num; break;
                    case "dy": baseDy = num; break;
                    case "sx": baseSx = num; break;
                    case "sy": baseSy = num; break;
                    case "cx": baseCx = num; break;
                    case "cy": baseCy = num; break;
                    case "wave_r": waveR = Math.Clamp(num, 0, 1); break;
                    case "wave_g": waveG = Math.Clamp(num, 0, 1); break;
                    case "wave_b": waveB = Math.Clamp(num, 0, 1); break;
                    case "wave_a": waveA = Math.Clamp(num, 0, 1); break;
                    case "wave_x": waveX = num; break;
                    case "wave_y": waveY = num; break;
                    case "nwavemode":
                    case "wave_mode": waveMode = (int)num; break;
                    case "fwavescale": waveScale = Math.Clamp(num, 0.1, 4.0); break;
                    case "bwavedots": waveDots = num > 0.5; break;
                    case "bwavethick": waveThick = num > 0.5; break;
                    case "badditivewaves": waveAdditive = num > 0.5; break;
                    case "ob_r": obR = num; break;
                    case "ob_g": obG = num; break;
                    case "ob_b": obB = num; break;
                    case "ob_a": obA = num; break;
                    case "ob_size": obSize = num; break;
                    case "ib_r": ibR = num; break;
                    case "ib_g": ibG = num; break;
                    case "ib_b": ibB = num; break;
                    case "ib_a": ibA = num; break;
                    case "ib_size": ibSize = num; break;
                }
            }

            SplitStatements(initLines.Values, perFrameInit);
            SplitStatements(perFrameLines.Values, perFrameStatements);
            for (var i = 0; i < 4; i++)
            {
                SplitStatements(shapeFrames[i].Values, customShapes[i].PerFrame);
                SplitStatements(waveFrames[i].Values, customWaves[i].PerFrame);
                SplitStatements(wavePoints[i].Values, customWaves[i].PerPoint);
            }
        }
        catch (Exception ex) { Debug.WriteLine($"Visualiser preset frame parse failed: {ex}"); }
    }

    private static bool TryIndexedKey(string key, string prefix, out int index)
    {
        index = 0;
        if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var suffix = key[prefix.Length..];
        if (suffix.Length == 0) return true;
        return int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out index);
    }

    private static void SplitStatements(IEnumerable<string> lines, List<string> dest)
    {
        foreach (var line in lines)
        {
            var clean = line;
            var comment = clean.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0) clean = clean[..comment];
            foreach (var part in clean.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                dest.Add(part);
        }
    }

    private void LoadAvs(string path)
    {
        isAvs = true;
        try
        {
            var bytes = File.ReadAllBytes(path);
            var offset = 0;
            // Header: "Nullsoft AVS Preset 0.2\x1a" (24 bytes) or 0.1
            if (bytes.Length >= 24 && Encoding.ASCII.GetString(bytes, 0, 19) == "Nullsoft AVS Preset")
            {
                offset = 24;
                if (offset < bytes.Length && bytes[offset] == 0x01) offset++; // optional clear-every-frame byte in some presets
            }

            ParseAvsList(bytes, offset, bytes.Length);
        }
        catch (Exception ex) { Debug.WriteLine($"Visualiser preset list parse failed: {ex}"); }

        if (avsScopes.Count == 0 && !avsHasSimple && !avsHasBassSpin && !avsHasParticle)
            avsHasSimple = true;
    }

    private void ParseAvsList(byte[] bytes, int start, int end)
    {
        var pos = start;
        while (pos + 8 <= end)
        {
            var id = BitConverter.ToInt32(bytes, pos);
            pos += 4;
            if (id < 0 || id > 0x10000) break;

            if (id >= 0x4000)
            {
                if (pos + 36 > end) break;
                pos += 32; // APE name
            }

            var size = BitConverter.ToInt32(bytes, pos);
            pos += 4;
            if (size < 0 || pos + size > end) break;

            ParseAvsEffect(id, bytes, pos, size);
            pos += size;
        }
    }

    private void ParseAvsEffect(int id, byte[] bytes, int start, int size)
    {
        switch (id)
        {
            case 0: // Simple (Spectrum / Oscilloscope)
                avsHasSimple = true;
                if (size >= 16)
                {
                    var numColors = BitConverter.ToInt32(bytes, start + 8);
                    if (numColors > 0 && size >= 16)
                        avsSimpleColor = ReadAvsColor(bytes, start + 12);
                }
                break;
            case 6: // Blur
                avsHasBlur = true;
                break;
            case 7: // Bass Spin
                avsHasBassSpin = true;
                if (size >= 8) avsBassSpinColor = ReadAvsColor(bytes, start + 4);
                break;
            case 8: // Moving Particle
                avsHasParticle = true;
                if (size >= 8) avsParticleColor = ReadAvsColor(bytes, start + 4);
                break;
            case 9: // Rotoblitter
                avsZoom = 1.035;
                avsRot = 0.025;
                break;
            case 15: // Trans / Movement
                avsZoom = 1.025;
                break;
            case 16: // Fadeout
                if (size >= 4)
                {
                    var speed = BitConverter.ToInt32(bytes, start);
                    avsFade = Math.Clamp(1.0 - speed / 255.0, 0.75, 0.96);
                }
                break;
            case 25: // Colorfade
                avsAdditive = true;
                break;
            case 36: // Superscope
                ParseSuperscope(bytes, start, size);
                break;
            case 43: // Dynamic Movement
                avsZoom = 1.02;
                avsRot = 0.015;
                break;
        }
    }

    private void ParseSuperscope(byte[] bytes, int start, int size)
    {
        try
        {
            var pos = start;
            var end = start + size;
            string ReadAvsString()
            {
                if (pos + 4 > end) return "";
                var len = BitConverter.ToInt32(bytes, pos);
                pos += 4;
                if (len <= 0 || pos + len > end) return "";
                var s = Encoding.ASCII.GetString(bytes, pos, len).TrimEnd('\0');
                pos += len;
                return s;
            }

            // AVS Superscope format: version check (first int may be 1 if new string format)
            string point, frame, beat, init;
            if (pos + 4 <= end && BitConverter.ToInt32(bytes, pos) == 1)
            {
                pos += 4;
                point = ReadAvsString();
                frame = ReadAvsString();
                beat = ReadAvsString();
                init = ReadAvsString();
            }
            else
            {
                point = ReadAvsString();
                frame = ReadAvsString();
                beat = ReadAvsString();
                init = ReadAvsString();
            }

            var scope = new AvsSuperscope();
            SplitStatements(new[] { init }, scope.Init);
            SplitStatements(new[] { frame }, scope.Frame);
            SplitStatements(new[] { beat }, scope.Beat);
            SplitStatements(new[] { point }, scope.Point);

            if (pos + 8 <= end)
            {
                pos += 4; // which_ch
                var numColors = Math.Clamp(BitConverter.ToInt32(bytes, pos), 0, 16);
                pos += 4;
                for (var c = 0; c < numColors && pos + 4 <= end; c++)
                {
                    scope.Colors.Add(ReadAvsColor(bytes, pos));
                    pos += 4;
                }
            }
            if (scope.Colors.Count == 0) scope.Colors.Add(0xff38bdf8u);
            if (scope.Point.Count > 0) avsScopes.Add(scope);
        }
        catch (Exception ex) { Debug.WriteLine($"Visualiser scope parse failed: {ex}"); }
    }

    private static uint ReadAvsColor(byte[] bytes, int pos)
    {
        if (pos + 4 > bytes.Length) return 0xffffffffu;
        var b = bytes[pos];
        var g = bytes[pos + 1];
        var r = bytes[pos + 2];
        return 0xff000000u | ((uint)r << 16) | ((uint)g << 8) | b;
    }

    private void DrawMilk(uint[] pixels, uint[] feedback, float[] levels, double phase, float bass, float mid, float treb)
    {
        vars["bass"] = bass * 2.4;
        vars["mid"] = mid * 2.4;
        vars["treb"] = treb * 2.4;
        vars["bass_att"] = bass * 2.1;
        vars["mid_att"] = mid * 2.1;
        vars["treb_att"] = treb * 2.1;
        vars["time"] = phase * 2.0;
        vars["frame"] = frameCounter;
        vars["fps"] = 30.0;
        vars["progress"] = (frameCounter % 900) / 900.0;
        vars["pi"] = Math.PI;
        vars["e"] = Math.E;

        if (frameCounter == 1)
        {
            vars["zoom"] = baseZoom;
            vars["rot"] = baseRot;
            vars["dx"] = baseDx;
            vars["dy"] = baseDy;
            vars["sx"] = baseSx;
            vars["sy"] = baseSy;
            vars["cx"] = baseCx;
            vars["cy"] = baseCy;
            vars["wave_r"] = waveR;
            vars["wave_g"] = waveG;
            vars["wave_b"] = waveB;
            vars["wave_a"] = waveA;
            vars["wave_x"] = waveX;
            vars["wave_y"] = waveY;
            vars["decay"] = decay;
            foreach (var s in perFrameInit) EvalStatement(vars, s);
        }
        else
        {
            vars["zoom"] = baseZoom;
            vars["rot"] = baseRot;
            vars["dx"] = baseDx;
            vars["dy"] = baseDy;
            vars["sx"] = baseSx;
            vars["sy"] = baseSy;
            vars["cx"] = baseCx;
            vars["cy"] = baseCy;
            vars["wave_r"] = waveR;
            vars["wave_g"] = waveG;
            vars["wave_b"] = waveB;
            vars["wave_a"] = waveA;
            vars["wave_x"] = waveX;
            vars["wave_y"] = waveY;
            vars["decay"] = decay;
        }

        foreach (var stmt in perFrameStatements)
            EvalStatement(vars, stmt);

        var zoom = (float)Math.Clamp(vars.GetValueOrDefault("zoom", baseZoom), 0.85, 1.18);
        var rot = (float)Math.Clamp(vars.GetValueOrDefault("rot", baseRot), -0.35, 0.35);
        var dx = (float)Math.Clamp(vars.GetValueOrDefault("dx", baseDx), -0.1, 0.1);
        var dy = (float)Math.Clamp(vars.GetValueOrDefault("dy", baseDy), -0.1, 0.1);
        var sx = (float)Math.Clamp(vars.GetValueOrDefault("sx", baseSx), 0.85, 1.15);
        var sy = (float)Math.Clamp(vars.GetValueOrDefault("sy", baseSy), 0.85, 1.15);
        var cx = (float)Math.Clamp(vars.GetValueOrDefault("cx", baseCx), 0.0, 1.0);
        var cy = (float)Math.Clamp(vars.GetValueOrDefault("cy", baseCy), 0.0, 1.0);
        var fade = (float)Math.Clamp(vars.GetValueOrDefault("decay", decay), 0.55, 0.992);

        WarpFeedback(pixels, feedback, zoom, rot, dx, dy, sx, sy, cx, cy, fade);

        // Outer & inner borders
        if (obA > 0.02 && obSize > 0.001)
            DrawBorder(pixels, obSize, ToArgb(obR, obG, obB, obA));
        if (ibA > 0.02 && ibSize > 0.001)
            DrawBorder(pixels, ibSize, ToArgb(ibR, ibG, ibB, ibA));

        // Main MilkDrop waveform
        var wa = vars.GetValueOrDefault("wave_a", waveA);
        if (wa > 0.02)
        {
            var color = ToArgb(vars.GetValueOrDefault("wave_r", waveR), vars.GetValueOrDefault("wave_g", waveG), vars.GetValueOrDefault("wave_b", waveB), wa);
            var wcx = vars.GetValueOrDefault("wave_x", waveX) * Width;
            var wcy = (1.0 - vars.GetValueOrDefault("wave_y", waveY)) * Height;
            DrawMilkWave(pixels, levels, phase, bass, wcx, wcy, color);
        }

        // Custom shapes
        foreach (var shape in customShapes)
        {
            if (!shape.Enabled) continue;
            vars["x"] = shape.X; vars["y"] = shape.Y; vars["rad"] = shape.Rad; vars["ang"] = shape.Ang;
            vars["r"] = shape.R; vars["g"] = shape.G; vars["b"] = shape.B; vars["a"] = shape.A;
            vars["r2"] = shape.R2; vars["g2"] = shape.G2; vars["b2"] = shape.B2; vars["a2"] = shape.A2;
            foreach (var stmt in shape.PerFrame) EvalStatement(vars, stmt);
            var sxPos = vars.GetValueOrDefault("x", shape.X) * Width;
            var syPos = (1.0 - vars.GetValueOrDefault("y", shape.Y)) * Height;
            var sRad = Math.Clamp(vars.GetValueOrDefault("rad", shape.Rad), 0.01, 0.9) * Height * 0.5;
            var sAng = vars.GetValueOrDefault("ang", shape.Ang);
            var sc = ToArgb(vars.GetValueOrDefault("r", shape.R), vars.GetValueOrDefault("g", shape.G), vars.GetValueOrDefault("b", shape.B), Math.Max(0.25, vars.GetValueOrDefault("a", shape.A)));
            DrawPolygon(pixels, sxPos, syPos, sRad, shape.Sides, sAng, sc, shape.Additive);
        }

        // Custom waves
        foreach (var cw in customWaves)
        {
            if (!cw.Enabled) continue;
            vars["r"] = cw.R; vars["g"] = cw.G; vars["b"] = cw.B; vars["a"] = cw.A;
            foreach (var stmt in cw.PerFrame) EvalStatement(vars, stmt);
            var prevPx = 0; var prevPy = 0;
            for (var i = 0; i < cw.Samples; i++)
            {
                var t = (double)i / Math.Max(1, cw.Samples - 1);
                var amp = SampleBand(levels, t);
                vars["sample"] = t;
                vars["value1"] = amp * cw.Scaling * Math.Sin(t * Math.Tau * 2 + phase * 2);
                vars["value2"] = amp * cw.Scaling * Math.Cos(t * Math.Tau * 2 + phase * 2);
                vars["x"] = t;
                vars["y"] = 0.5 + vars["value1"] * 0.25;
                foreach (var stmt in cw.PerPoint) EvalStatement(vars, stmt);
                var px = (int)(vars.GetValueOrDefault("x", t) * Width);
                var py = (int)((1.0 - vars.GetValueOrDefault("y", 0.5)) * Height);
                var cc = ToArgb(vars.GetValueOrDefault("r", cw.R), vars.GetValueOrDefault("g", cw.G), vars.GetValueOrDefault("b", cw.B), Math.Max(0.25, vars.GetValueOrDefault("a", cw.A)));
                if (cw.DrawDots) Plot(pixels, px, py, cc, cw.Additive);
                else if (i > 0) DrawLine(pixels, prevPx, prevPy, px, py, cc, cw.Additive, cw.Thick);
                prevPx = px; prevPy = py;
            }
        }
    }

    private void DrawMilkWave(uint[] pixels, float[] levels, double phase, float bass, double cx, double cy, uint color)
    {
        const int count = 160;
        int prevX = 0, prevY = 0;
        for (var i = 0; i <= count; i++)
        {
            var t = (double)i / count;
            var amp = SampleBand(levels, t);
            int x, y;
            switch (waveMode % 8)
            {
                case 0: // Circular ring
                {
                    var ang = t * Math.Tau;
                    var r = (55 + amp * 110 * waveScale + bass * 25) * (1.0 + 0.08 * Math.Sin(ang * 4 + phase));
                    x = (int)(cx + Math.Cos(ang) * r);
                    y = (int)(cy + Math.Sin(ang) * r);
                    break;
                }
                case 1: // Spiral / XY Lissajous
                {
                    var ang = t * Math.Tau * 2 + phase * 1.4;
                    var r = 20 + t * 130 * waveScale + amp * 60;
                    x = (int)(cx + Math.Cos(ang) * r);
                    y = (int)(cy + Math.Sin(ang) * r);
                    break;
                }
                case 2: // Centered horizontal spectrum
                    x = (int)(t * (Width - 40) + 20);
                    y = (int)(cy + Math.Sin(t * Math.Tau * 6 + phase * 3.0) * (10 + amp * 135 * waveScale));
                    break;
                default: // Multi-lobe polar
                {
                    var ang = t * Math.Tau + phase * 0.4;
                    var r = 45 + amp * 120 * waveScale + Math.Cos(ang * 3 - phase) * 28;
                    x = (int)(cx + Math.Cos(ang) * r);
                    y = (int)(cy + Math.Sin(ang) * r);
                    break;
                }
            }

            if (waveDots) Plot(pixels, x, y, color, waveAdditive);
            else if (i > 0) DrawLine(pixels, prevX, prevY, x, y, color, waveAdditive, waveThick);
            prevX = x; prevY = y;
        }
    }

    private void DrawAvs(uint[] pixels, uint[] feedback, float[] levels, double phase, float bass, float mid, float treb)
    {
        var isBeat = bass > prevBass + 0.12 && bass > 0.28;
        WarpFeedback(pixels, feedback, (float)(avsZoom + bass * 0.025), (float)avsRot, 0, 0, 1, 1, 0.5f, 0.5f, (float)avsFade);
        if (avsHasBlur) BlurBuffer(pixels, feedback);

        foreach (var scope in avsScopes)
        {
            var sv = scope.ScopeVars;
            sv["w"] = Width; sv["h"] = Height;
            sv["b"] = isBeat ? 1.0 : 0.0;
            sv["pi"] = Math.PI;
            sv["n"] = 180.0;
            if (!scope.InitRan)
            {
                sv["red"] = 1; sv["green"] = 1; sv["blue"] = 1;
                foreach (var s in scope.Init) EvalStatement(sv, s);
                scope.InitRan = true;
            }
            foreach (var s in scope.Frame) EvalStatement(sv, s);
            if (isBeat) foreach (var s in scope.Beat) EvalStatement(sv, s);

            var colorIdx = (frameCounter / 20) % scope.Colors.Count;
            var baseCol = scope.Colors[colorIdx];
            var n = (int)Math.Clamp(sv.GetValueOrDefault("n", 180), 32, 360);
            int prevX = 0, prevY = 0;
            for (var i = 0; i < n; i++)
            {
                var t = (double)i / Math.Max(1, n - 1);
                var amp = SampleBand(levels, t);
                sv["i"] = t;
                sv["v"] = (amp - 0.15) * 1.4 * Math.Sin(t * Math.Tau * 3 + phase * 2);
                sv["x"] = t * 2 - 1;
                sv["y"] = sv["v"];
                foreach (var s in scope.Point) EvalStatement(sv, s);
                var px = (int)((sv.GetValueOrDefault("x", 0) * 0.5 + 0.5) * Width);
                var py = (int)((sv.GetValueOrDefault("y", 0) * 0.5 + 0.5) * Height);
                var col = baseCol;
                if (sv.ContainsKey("red") || sv.ContainsKey("green") || sv.ContainsKey("blue"))
                    col = ToArgb(sv.GetValueOrDefault("red", 1), sv.GetValueOrDefault("green", 1), sv.GetValueOrDefault("blue", 1), 1.0);
                if (i > 0) DrawLine(pixels, prevX, prevY, px, py, col, avsAdditive, false);
                else Plot(pixels, px, py, col, avsAdditive);
                prevX = px; prevY = py;
            }
        }

        if (avsHasBassSpin)
        {
            var spin = phase * 2.5 + bass * 2.0;
            var r = 45 + bass * 90;
            var x0 = (int)(Width / 2.0 + Math.Cos(spin) * r);
            var y0 = (int)(Height / 2.0 + Math.Sin(spin) * r);
            var x1 = (int)(Width / 2.0 - Math.Cos(spin) * r);
            var y1 = (int)(Height / 2.0 - Math.Sin(spin) * r);
            DrawLine(pixels, x0, y0, x1, y1, avsBassSpinColor, true, true);
        }

        if (avsHasParticle)
        {
            particleX += particleVx * (1 + bass * 3);
            particleY += particleVy * (1 + mid * 3);
            if (particleX is < 0.05f or > 0.95f) particleVx = -particleVx;
            if (particleY is < 0.05f or > 0.95f) particleVy = -particleVy;
            DrawPolygon(pixels, particleX * Width, particleY * Height, 6 + treb * 16, 8, phase, avsParticleColor, true);
        }

        if (avsHasSimple && avsScopes.Count == 0)
        {
            var prevX = 0; var prevY = Height / 2;
            for (var i = 0; i <= 128; i++)
            {
                var t = (double)i / 128;
                var amp = SampleBand(levels, t);
                var x = (int)(t * (Width - 20) + 10);
                var y = (int)(Height * 0.5 + Math.Sin(t * Math.Tau * 4 + phase * 3) * (15 + amp * 130));
                if (i > 0) DrawLine(pixels, prevX, prevY, x, y, avsSimpleColor, avsAdditive, true);
                prevX = x; prevY = y;
            }
        }
    }

    private static float SampleBand(float[] levels, double t)
    {
        var f = Math.Clamp(t, 0, 1) * (levels.Length - 1);
        var b0 = (int)f;
        var b1 = Math.Min(levels.Length - 1, b0 + 1);
        return levels[b0] + (levels[b1] - levels[b0]) * (float)(f - b0);
    }

    private static void WarpFeedback(uint[] pixels, uint[] feedback, float zoom, float rot, float dx, float dy, float sx, float sy, float cxNorm, float cyNorm, float decay)
    {
        Array.Copy(pixels, feedback, pixels.Length);
        var cx = cxNorm * Width;
        var cy = cyNorm * Height;
        var invZoomX = 1f / (zoom * sx);
        var invZoomY = 1f / (zoom * sy);
        var cos = MathF.Cos(rot);
        var sin = MathF.Sin(rot);
        var offX = dx * Width;
        var offY = dy * Height;
        var decayFixed = (uint)(decay * 256f);

        for (var y = 0; y < Height; y++)
        {
            var py = (y - cy - offY) * invZoomY;
            var row = y * Width;
            for (var x = 0; x < Width; x++)
            {
                var px = (x - cx - offX) * invZoomX;
                var sxCoord = (int)(px * cos - py * sin + cx);
                var syCoord = (int)(px * sin + py * cos + cy);
                if ((uint)sxCoord >= Width || (uint)syCoord >= Height)
                {
                    pixels[row + x] = 0xff000000u;
                    continue;
                }
                var c = feedback[syCoord * Width + sxCoord];
                if (c == 0xff000000u) { pixels[row + x] = 0xff000000u; continue; }
                var r = (((c >> 16) & 0xff) * decayFixed) >> 8;
                var g = (((c >> 8) & 0xff) * decayFixed) >> 8;
                var b = ((c & 0xff) * decayFixed) >> 8;
                pixels[row + x] = 0xff000000u | (r << 16) | (g << 8) | b;
            }
        }
    }

    private static void BlurBuffer(uint[] pixels, uint[] feedback)
    {
        Array.Copy(pixels, feedback, pixels.Length);
        for (var y = 1; y < Height - 1; y++)
        {
            var row = y * Width;
            for (var x = 1; x < Width - 1; x++)
            {
                var c0 = feedback[row + x];
                var c1 = feedback[row + x - 1];
                var c2 = feedback[row + x + 1];
                var c3 = feedback[row - Width + x];
                var c4 = feedback[row + Width + x];
                var r = (((c0 >> 16) & 0xff) * 2 + ((c1 >> 16) & 0xff) + ((c2 >> 16) & 0xff) + ((c3 >> 16) & 0xff) + ((c4 >> 16) & 0xff)) / 6;
                var g = (((c0 >> 8) & 0xff) * 2 + ((c1 >> 8) & 0xff) + ((c2 >> 8) & 0xff) + ((c3 >> 8) & 0xff) + ((c4 >> 8) & 0xff)) / 6;
                var b = ((c0 & 0xff) * 2 + (c1 & 0xff) + (c2 & 0xff) + (c3 & 0xff) + (c4 & 0xff)) / 6;
                pixels[row + x] = 0xff000000u | (r << 16) | (g << 8) | b;
            }
        }
    }

    private static void DrawBorder(uint[] pixels, double sizeNorm, uint color)
    {
        var thickness = Math.Clamp((int)(sizeNorm * 40), 1, 16);
        for (var t = 0; t < thickness; t++)
        {
            DrawLine(pixels, t, t, Width - 1 - t, t, color, false, false);
            DrawLine(pixels, t, Height - 1 - t, Width - 1 - t, Height - 1 - t, color, false, false);
            DrawLine(pixels, t, t, t, Height - 1 - t, color, false, false);
            DrawLine(pixels, Width - 1 - t, t, Width - 1 - t, Height - 1 - t, color, false, false);
        }
    }

    private static void DrawPolygon(uint[] pixels, double cx, double cy, double rad, int sides, double angOffset, uint color, bool additive)
    {
        int prevX = 0, prevY = 0;
        for (var i = 0; i <= sides; i++)
        {
            var ang = angOffset + i * Math.Tau / sides;
            var x = (int)(cx + Math.Cos(ang) * rad);
            var y = (int)(cy + Math.Sin(ang) * rad);
            if (i > 0) DrawLine(pixels, prevX, prevY, x, y, color, additive, false);
            prevX = x; prevY = y;
        }
    }

    private static void DrawLine(uint[] pixels, int x0, int y0, int x1, int y1, uint color, bool additive, bool thick)
    {
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        if (steps == 0) { Plot(pixels, x0, y0, color, additive); return; }
        for (var i = 0; i <= steps; i++)
        {
            var x = x0 + (x1 - x0) * i / steps;
            var y = y0 + (y1 - y0) * i / steps;
            Plot(pixels, x, y, color, additive);
            if (thick)
            {
                Plot(pixels, x + 1, y, color, additive);
                Plot(pixels, x, y + 1, color, additive);
            }
        }
    }

    private static void Plot(uint[] pixels, int x, int y, uint color, bool additive)
    {
        if ((uint)x >= Width || (uint)y >= Height) return;
        var idx = y * Width + x;
        var dst = pixels[idx];
        var a = ((color >> 24) & 0xff) / 255f;
        var sr = (int)(((color >> 16) & 0xff) * a);
        var sg = (int)(((color >> 8) & 0xff) * a);
        var sb = (int)((color & 0xff) * a);
        var dr = (int)((dst >> 16) & 0xff);
        var dg = (int)((dst >> 8) & 0xff);
        var db = (int)(dst & 0xff);
        int r, g, b;
        if (additive)
        {
            r = Math.Min(255, dr + sr);
            g = Math.Min(255, dg + sg);
            b = Math.Min(255, db + sb);
        }
        else
        {
            var inv = 1f - a;
            r = Math.Min(255, (int)(dr * inv) + sr);
            g = Math.Min(255, (int)(dg * inv) + sg);
            b = Math.Min(255, (int)(db * inv) + sb);
        }
        pixels[idx] = 0xff000000u | ((uint)r << 16) | ((uint)g << 8) | (uint)b;
    }

    private static uint ToArgb(double r, double g, double b, double a)
    {
        var aa = (uint)Math.Clamp((int)(a * 255), 0, 255);
        var rr = (uint)Math.Clamp((int)(r * 255), 0, 255);
        var gg = (uint)Math.Clamp((int)(g * 255), 0, 255);
        var bb = (uint)Math.Clamp((int)(b * 255), 0, 255);
        return (aa << 24) | (rr << 16) | (gg << 8) | bb;
    }

    private void EvalStatement(Dictionary<string, double> scope, string stmt)
    {
        var eq = stmt.IndexOf('=');
        if (eq <= 0) return;
        var name = stmt[..eq].Trim();
        var expr = stmt[(eq + 1)..].Trim();
        var pos = 0;
        var value = ParseExpr(scope, expr, ref pos);
        if (double.IsFinite(value)) scope[name] = value;
    }

    private double ParseExpr(Dictionary<string, double> scope, string s, ref int p)
    {
        var left = ParseTerm(scope, s, ref p);
        while (p < s.Length)
        {
            SkipWs(s, ref p);
            if (p >= s.Length) break;
            var op = s[p];
            if (op is '+' or '-') { p++; var r = ParseTerm(scope, s, ref p); left = op == '+' ? left + r : left - r; }
            else break;
        }
        return left;
    }

    private double ParseTerm(Dictionary<string, double> scope, string s, ref int p)
    {
        var left = ParsePower(scope, s, ref p);
        while (p < s.Length)
        {
            SkipWs(s, ref p);
            if (p >= s.Length) break;
            var op = s[p];
            if (op is '*' or '/' or '%')
            {
                p++;
                var r = ParsePower(scope, s, ref p);
                left = op switch
                {
                    '*' => left * r,
                    '/' => Math.Abs(r) > 1e-9 ? left / r : 0,
                    _ => Math.Abs(r) > 1e-9 ? left % r : 0
                };
            }
            else break;
        }
        return left;
    }

    private double ParsePower(Dictionary<string, double> scope, string s, ref int p)
    {
        var left = ParseUnary(scope, s, ref p);
        SkipWs(s, ref p);
        if (p < s.Length && s[p] == '^') { p++; return Math.Pow(left, ParsePower(scope, s, ref p)); }
        return left;
    }

    private double ParseUnary(Dictionary<string, double> scope, string s, ref int p)
    {
        SkipWs(s, ref p);
        if (p < s.Length && s[p] == '-') { p++; return -ParseUnary(scope, s, ref p); }
        if (p < s.Length && s[p] == '+') { p++; return ParseUnary(scope, s, ref p); }
        return ParsePrimary(scope, s, ref p);
    }

    private double ParsePrimary(Dictionary<string, double> scope, string s, ref int p)
    {
        SkipWs(s, ref p);
        if (p >= s.Length) return 0;

        if (s[p] == '(')
        {
            p++;
            var v = ParseExpr(scope, s, ref p);
            SkipWs(s, ref p);
            if (p < s.Length && s[p] == ')') p++;
            return v;
        }

        if (char.IsDigit(s[p]) || s[p] == '.')
        {
            var start = p;
            while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '.')) p++;
            return double.TryParse(s[start..p], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
        }

        if (char.IsLetter(s[p]) || s[p] == '_')
        {
            var start = p;
            while (p < s.Length && (char.IsLetterOrDigit(s[p]) || s[p] == '_')) p++;
            var ident = s[start..p];
            SkipWs(s, ref p);
            if (p < s.Length && s[p] == '(')
            {
                p++;
                var args = new List<double>();
                while (p < s.Length)
                {
                    args.Add(ParseExpr(scope, s, ref p));
                    SkipWs(s, ref p);
                    if (p < s.Length && s[p] == ',') { p++; continue; }
                    if (p < s.Length && s[p] == ')') { p++; break; }
                    break;
                }
                return EvalFunc(ident, args);
            }
            return scope.GetValueOrDefault(ident, 0.0);
        }

        p++;
        return 0;
    }

    private double EvalFunc(string fn, List<double> args)
    {
        double a0 = args.Count > 0 ? args[0] : 0;
        double a1 = args.Count > 1 ? args[1] : 0;
        double a2 = args.Count > 2 ? args[2] : 0;
        return fn.ToLowerInvariant() switch
        {
            "sin" => Math.Sin(a0),
            "cos" => Math.Cos(a0),
            "tan" => Math.Tan(a0),
            "asin" => Math.Asin(Math.Clamp(a0, -1, 1)),
            "acos" => Math.Acos(Math.Clamp(a0, -1, 1)),
            "atan" => Math.Atan(a0),
            "atan2" => Math.Atan2(a0, a1),
            "abs" => Math.Abs(a0),
            "sqrt" => Math.Sqrt(Math.Max(0, a0)),
            "sqr" => a0 * a0,
            "int" => Math.Floor(a0),
            "log" => Math.Log(Math.Max(1e-9, a0)),
            "exp" => Math.Exp(Math.Clamp(a0, -20, 20)),
            "pow" => Math.Pow(a0, a1),
            "min" => Math.Min(a0, a1),
            "max" => Math.Max(a0, a1),
            "below" => a0 < a1 ? 1.0 : 0.0,
            "above" => a0 > a1 ? 1.0 : 0.0,
            "equal" => Math.Abs(a0 - a1) < 1e-6 ? 1.0 : 0.0,
            "bnot" => Math.Abs(a0) < 1e-9 ? 1.0 : 0.0,
            "band" => Math.Abs(a0) > 1e-9 && Math.Abs(a1) > 1e-9 ? 1.0 : 0.0,
            "bor" => Math.Abs(a0) > 1e-9 || Math.Abs(a1) > 1e-9 ? 1.0 : 0.0,
            "if" => Math.Abs(a0) > 1e-9 ? a1 : a2,
            "sigmoid" => 1.0 / (1.0 + Math.Exp(-a0 * Math.Max(0.01, a1))),
            "rand" => rng.NextDouble() * Math.Max(1.0, a0),
            _ => a0
        };
    }

    private static void SkipWs(string s, ref int p)
    {
        while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
    }
}
