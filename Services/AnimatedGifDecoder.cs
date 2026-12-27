using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace TruthBullet.Services;

public sealed class AnimatedGifFrame
{
    public AnimatedGifFrame(Bitmap bitmap, TimeSpan delay)
    {
        Bitmap = bitmap;
        Delay = delay;
    }

    public Bitmap Bitmap { get; }
    public TimeSpan Delay { get; }
}

public sealed class AnimatedBackground : IDisposable
{
    public AnimatedBackground(IReadOnlyList<AnimatedGifFrame> frames)
    {
        Frames = frames;
    }

    public IReadOnlyList<AnimatedGifFrame> Frames { get; }

    public void Dispose()
    {
        foreach (var frame in Frames)
        {
            frame.Bitmap.Dispose();
        }
    }
}

public static class AnimatedGifDecoder
{
    private const int MaxWidth = 1280;
    private const int MaxFrames = 180;

    public static AnimatedBackground? TryLoad(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        try
        {
            using var stream = File.OpenRead(filePath);
            using var codec = SKCodec.Create(stream);
            if (codec is null)
                return null;

            var frameCount = codec.FrameCount;
            if (frameCount <= 1)
                return null;

            var limit = Math.Min(frameCount, MaxFrames);
            var srcInfo = codec.Info;
            if (srcInfo.Width <= 0 || srcInfo.Height <= 0)
                return null;

            var targetWidth = Math.Min(srcInfo.Width, MaxWidth);
            var targetHeight = Math.Max(1, (int)Math.Round(srcInfo.Height * (targetWidth / (double)srcInfo.Width)));
            var decodeInfo = new SKImageInfo(srcInfo.Width, srcInfo.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            var canvasInfo = new SKImageInfo(targetWidth, targetHeight, SKColorType.Bgra8888, SKAlphaType.Premul);

            var frameInfos = codec.FrameInfo;
            var decodedFrames = new List<AnimatedGifFrame>(limit);

            using var composite = new SKBitmap(decodeInfo);
            using var compositeCanvas = new SKCanvas(composite);
            compositeCanvas.Clear(SKColors.Transparent);

            using var scaled = new SKBitmap(canvasInfo);
            using var scaledCanvas = new SKCanvas(scaled);

            var rawBufferSize = canvasInfo.RowBytes * canvasInfo.Height;
            var pixelBuffer = new byte[rawBufferSize];

            for (int i = 0; i < limit; i++)
            {
                using var frameBitmap = new SKBitmap(decodeInfo);
                var options = new SKCodecOptions(i);
                var result = codec.GetPixels(decodeInfo, frameBitmap.GetPixels(), options);
                if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
                    continue;

                if (i == 0 || (frameInfos.Length > i && frameInfos[i].RequiredFrame == -1))
                {
                    compositeCanvas.Clear(SKColors.Transparent);
                }

                compositeCanvas.DrawBitmap(frameBitmap, 0, 0);

                scaledCanvas.Clear(SKColors.Transparent);
                scaledCanvas.DrawBitmap(
                    composite,
                    new SKRect(0, 0, srcInfo.Width, srcInfo.Height),
                    new SKRect(0, 0, targetWidth, targetHeight),
                    new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = true });

                Marshal.Copy(scaled.GetPixels(), pixelBuffer, 0, rawBufferSize);

                var wb = new WriteableBitmap(
                    new PixelSize(targetWidth, targetHeight),
                    new Vector(96, 96),
                    PixelFormat.Bgra8888,
                    AlphaFormat.Premul);

                using (var locked = wb.Lock())
                {
                    Marshal.Copy(pixelBuffer, 0, locked.Address, rawBufferSize);
                }

                var durationMs = frameInfos.Length > i ? frameInfos[i].Duration : 100;
                if (durationMs <= 10)
                    durationMs = 100;

                decodedFrames.Add(new AnimatedGifFrame(wb, TimeSpan.FromMilliseconds(durationMs)));
            }

            if (decodedFrames.Count <= 1)
            {
                foreach (var f in decodedFrames)
                {
                    f.Bitmap.Dispose();
                }
                return null;
            }

            return new AnimatedBackground(decodedFrames);
        }
        catch
        {
            return null;
        }
    }
}
