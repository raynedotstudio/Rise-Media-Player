using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Rise.App.Player.Extensions;
using Rise.Visualiser;

namespace Rise.App.Player;

// UI-neutral libmpv software-render pump. Each UI framework supplies a sink that presents BGRA frames
// and a timer that drives Tick on the UI thread.
public interface IVideoFrameSink
{
    void Present(ReadOnlySpan<byte> bgra, int width, int height, int stride);
    void Clear();
}

public interface IVideoFrameTimer
{
    bool IsRunning { get; }
    void Start();
    void Stop();
}

internal sealed class VideoFramePump : IDisposable
{
    private readonly int[] renderSize = new int[2];
    private readonly UIntPtr[] renderStride = new UIntPtr[1];
    private readonly GCHandle renderSizeHandle;
    private readonly GCHandle renderStrideHandle;
    private readonly IntPtr renderFormat;
    private readonly IntPtr noTimingWait;
    private readonly MpvNative.RenderParam[] renderParameters;
    private readonly IVideoFrameSink sink;
    private MpvPlaybackService? playback;
    private byte[] nativeFrame = Array.Empty<byte>();
    private byte[] bitmapFrame = Array.Empty<byte>();
    private GCHandle frameHandle;
    private int width;
    private int height;
    private int stride;
    private bool disposed;

    internal long PresentedFrames { get; private set; }
    internal double RenderMilliseconds { get; private set; }
    internal bool Faulted { get; private set; }

    internal VideoFramePump(IVideoFrameSink sink)
    {
        this.sink = sink;
        renderSizeHandle = GCHandle.Alloc(renderSize, GCHandleType.Pinned);
        renderStrideHandle = GCHandle.Alloc(renderStride, GCHandleType.Pinned);
        renderFormat = Marshal.StringToCoTaskMemUTF8("bgr0");
        noTimingWait = Marshal.AllocHGlobal(sizeof(int));
        Marshal.WriteInt32(noTimingWait, 0);
        renderParameters = new[]
        {
            new MpvNative.RenderParam(17, renderSizeHandle.AddrOfPinnedObject()),
            new MpvNative.RenderParam(18, renderFormat),
            new MpvNative.RenderParam(19, renderStrideHandle.AddrOfPinnedObject()),
            new MpvNative.RenderParam(20, IntPtr.Zero),
            new MpvNative.RenderParam(12, noTimingWait),
            new MpvNative.RenderParam(0, IntPtr.Zero)
        };
    }

    internal void Attach(MpvPlaybackService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        ObjectDisposedException.ThrowIf(disposed, this);
        service.InitializeRenderer();
        playback = service;
    }

    internal void Detach() => playback = null;

    internal bool CanRender => !disposed && playback != null && !playback.IsDisposed;

    // Renders one frame. Returns false if libmpv has no new frame yet.
    internal bool RenderFrame()
    {
        var service = playback;
        if (disposed || service == null || service.IsDisposed) return false;

        var started = Stopwatch.GetTimestamp();
        try
        {
            service.GetRenderSize(out var renderWidth, out var renderHeight);
            if (renderWidth <= 0 || renderHeight <= 0) return false;
            if (renderWidth != width || renderHeight != height) ConfigureFrame(renderWidth, renderHeight);

            renderParameters[3] = new MpvNative.RenderParam(20, frameHandle.AddrOfPinnedObject());
            if (!service.Render(renderParameters)) return false;

            var effect = service.RenderVisualisation;
            var renderer = VisualiserExtensionHost.Renderer;
            var effectId = effect.ToString();
            var classic = renderer != null && renderer.UsesFrequencyData(effectId);
            ReadOnlySpan<byte> frame;
            int outputWidth;
            int outputHeight;
            if (classic)
            {
                frame = renderer!.Draw(effectId, nativeFrame, width, height, stride);
                outputWidth = renderer.OutputWidth;
                outputHeight = renderer.OutputHeight;
            }
            else
            {
                CopyOpaque();
                frame = bitmapFrame;
                outputWidth = width;
                outputHeight = height;
            }

            sink.Present(frame, outputWidth, outputHeight, outputWidth * 4);
            PresentedFrames++;
            return true;
        }
        catch (Exception ex)
        {
            Faulted = true;
            service.ReportVideoRendererFailure(ex);
            return false;
        }
        finally
        {
            RenderMilliseconds += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
    }

    private void CopyOpaque()
    {
        for (var row = 0; row < height; row++)
            Buffer.BlockCopy(nativeFrame, row * stride, bitmapFrame, row * width * 4, width * 4);
        var pixels = MemoryMarshal.Cast<byte, uint>(bitmapFrame.AsSpan());
        var opaque = new Vector<uint>(0xff000000u);
        var index = 0;
        for (; index <= pixels.Length - Vector<uint>.Count; index += Vector<uint>.Count)
            (new Vector<uint>(pixels.Slice(index)) | opaque).CopyTo(pixels.Slice(index));
        for (; index < pixels.Length; index++) pixels[index] |= 0xff000000u;
    }

    private void ConfigureFrame(int newWidth, int newHeight)
    {
        if (frameHandle.IsAllocated) frameHandle.Free();
        width = newWidth;
        height = newHeight;
        stride = checked((width * 4 + 63) & ~63);
        nativeFrame = new byte[checked(stride * height)];
        bitmapFrame = new byte[checked(width * height * 4)];
        frameHandle = GCHandle.Alloc(nativeFrame, GCHandleType.Pinned);
        renderSize[0] = width;
        renderSize[1] = height;
        renderStride[0] = (UIntPtr)(uint)stride;
    }

    internal void Clear()
    {
        sink.Clear();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        playback = null;
        if (frameHandle.IsAllocated) frameHandle.Free();
        renderSizeHandle.Free();
        renderStrideHandle.Free();
        Marshal.FreeCoTaskMem(renderFormat);
        Marshal.FreeHGlobal(noTimingWait);
        nativeFrame = Array.Empty<byte>();
        bitmapFrame = Array.Empty<byte>();
    }
}
