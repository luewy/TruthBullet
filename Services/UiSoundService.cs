using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia.Platform;
using TruthBullet.Models;

namespace TruthBullet.Services;

public interface IUiSoundService : IDisposable
{
    bool IsEnabled { get; }
    double Volume { get; }
    void Configure(bool isEnabled, double volume);
    void PlayClick();
}

public sealed class UiSoundService : IUiSoundService
{
    private const string ClickAssetUri = "avares://TruthBullet/Assets/Audio/button_click.wav";

    // Win32 PlaySound flags
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;

    private readonly object _sync = new();
    private readonly byte[]? _rawWavBytes;
    private readonly int _dataOffset;
    private readonly int _dataLength;
    private readonly bool _isPcm16;

    // Windows pinned unmanaged buffer containing volume-scaled WAV bytes for zero-latency RAM playback.
    private IntPtr _winBuffer = IntPtr.Zero;
    private double _winBufferVolume = -1.0;

    // Cached temp file path for macOS afplay / Linux fallback.
    private string? _cachedTempPath;
    private double _cachedTempVolume = -1.0;

    private bool _isEnabled = LauncherConfig.DefaultUiSoundsEnabled;
    private double _volume = LauncherConfig.DefaultUiSoundVolume;
    private bool _disposed;

    public UiSoundService()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(ClickAssetUri));
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            _rawWavBytes = ms.ToArray();

            if (TryParseWavPcm16(_rawWavBytes, out _dataOffset, out _dataLength))
            {
                _isPcm16 = true;
            }
        }
        catch
        {
            _rawWavBytes = null;
            _isPcm16 = false;
        }
    }

    public bool IsEnabled
    {
        get { lock (_sync) return _isEnabled; }
    }

    public double Volume
    {
        get { lock (_sync) return _volume; }
    }

    public void Configure(bool isEnabled, double volume)
    {
        var clamped = Math.Clamp(volume, 0.0, 1.0);
        lock (_sync)
        {
            if (_disposed)
                return;

            _isEnabled = isEnabled;
            _volume = clamped;

            if (OperatingSystem.IsWindows() && _rawWavBytes is not null && isEnabled && clamped > 0.001)
            {
                EnsureWindowsBufferLocked(clamped);
            }
        }
    }

    public void PlayClick()
    {
        if (_rawWavBytes is null)
            return;

        if (OperatingSystem.IsWindows())
        {
            PlayWindows();
        }
        else if (OperatingSystem.IsMacOS())
        {
            PlayMacOS();
        }
        else if (OperatingSystem.IsLinux())
        {
            PlayLinux();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;

            if (OperatingSystem.IsWindows())
            {
                FreeWindowsBufferLocked();
            }
        }
    }

    private void PlayWindows()
    {
        try
        {
            lock (_sync)
            {
                if (_disposed || !_isEnabled || _volume <= 0.001)
                    return;

                EnsureWindowsBufferLocked(_volume);
                if (_winBuffer == IntPtr.Zero)
                    return;

                _ = PlaySoundW(_winBuffer, IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
            }
        }
        catch
        {
            // Never crash UI if audio device is unavailable.
        }
    }

    private void EnsureWindowsBufferLocked(double volume)
    {
        if (_rawWavBytes is null)
            return;

        if (_winBuffer != IntPtr.Zero && Math.Abs(_winBufferVolume - volume) < 0.005)
            return;

        var scaled = BuildScaledWavBytes(volume);
        var nextBuffer = Marshal.AllocHGlobal(scaled.Length);
        Marshal.Copy(scaled, 0, nextBuffer, scaled.Length);

        // Stop any in-flight playback before freeing the previous buffer so winmm never reads freed memory.
        if (_winBuffer != IntPtr.Zero)
        {
            _ = PlaySoundW(IntPtr.Zero, IntPtr.Zero, 0);
            Marshal.FreeHGlobal(_winBuffer);
        }

        _winBuffer = nextBuffer;
        _winBufferVolume = volume;
    }

    private void FreeWindowsBufferLocked()
    {
        if (_winBuffer == IntPtr.Zero)
            return;

        try
        {
            _ = PlaySoundW(IntPtr.Zero, IntPtr.Zero, 0);
        }
        catch
        {
            // Ignore shutdown errors.
        }

        Marshal.FreeHGlobal(_winBuffer);
        _winBuffer = IntPtr.Zero;
        _winBufferVolume = -1.0;
    }

    private void PlayMacOS()
    {
        double volume;
        string? filePath;

        lock (_sync)
        {
            if (_disposed || !_isEnabled || _volume <= 0.001)
                return;

            volume = _volume;
            filePath = EnsureMacRawTempFileLocked();
        }

        if (string.IsNullOrEmpty(filePath))
            return;

        var gain = ToPerceptualGain(volume);
        var gainArg = gain.ToString("0.###", CultureInfo.InvariantCulture);

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                var psi = new ProcessStartInfo("/usr/bin/afplay")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = false,
                    RedirectStandardError = false
                };
                psi.ArgumentList.Add("-v");
                psi.ArgumentList.Add(gainArg);
                psi.ArgumentList.Add(filePath);
                using var process = Process.Start(psi);
            }
            catch
            {
                // Silently ignore playback failures on headless/muted systems.
            }
        });
    }

    private void PlayLinux()
    {
        string? filePath;

        lock (_sync)
        {
            if (_disposed || !_isEnabled || _volume <= 0.001)
                return;

            filePath = EnsureScaledTempFileLocked(_volume);
        }

        if (string.IsNullOrEmpty(filePath))
            return;

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                var psi = new ProcessStartInfo("paplay")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add(filePath);
                using var process = Process.Start(psi);
            }
            catch
            {
                try
                {
                    var fallback = new ProcessStartInfo("aplay")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    fallback.ArgumentList.Add("-q");
                    fallback.ArgumentList.Add(filePath);
                    using var process = Process.Start(fallback);
                }
                catch
                {
                    // Silently ignore when no audio daemon is available.
                }
            }
        });
    }

    private string? EnsureMacRawTempFileLocked()
    {
        if (_rawWavBytes is null)
            return null;

        if (_cachedTempPath is not null && File.Exists(_cachedTempPath))
            return _cachedTempPath;

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "TruthBullet");
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, "button_click.wav");
            File.WriteAllBytes(target, _rawWavBytes);
            _cachedTempPath = target;
            return target;
        }
        catch
        {
            return null;
        }
    }

    private string? EnsureScaledTempFileLocked(double volume)
    {
        if (_rawWavBytes is null)
            return null;

        if (_cachedTempPath is not null && File.Exists(_cachedTempPath) && Math.Abs(_cachedTempVolume - volume) < 0.01)
            return _cachedTempPath;

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "TruthBullet");
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, "button_click_scaled.wav");
            var scaled = BuildScaledWavBytes(volume);
            File.WriteAllBytes(target, scaled);
            _cachedTempPath = target;
            _cachedTempVolume = volume;
            return target;
        }
        catch
        {
            return null;
        }
    }

    private byte[] BuildScaledWavBytes(double volume)
    {
        var raw = _rawWavBytes!;
        var copy = new byte[raw.Length];
        Buffer.BlockCopy(raw, 0, copy, 0, raw.Length);

        if (!_isPcm16 || _dataLength <= 0)
            return copy;

        var gain = ToPerceptualGain(volume);
        if (Math.Abs(gain - 1.0) < 0.001)
            return copy;

        var end = Math.Min(copy.Length, _dataOffset + _dataLength);
        for (int i = _dataOffset; i + 1 < end; i += 2)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(copy.AsSpan(i, 2));
            var scaled = (int)Math.Round(sample * gain);
            if (scaled > short.MaxValue) scaled = short.MaxValue;
            else if (scaled < short.MinValue) scaled = short.MinValue;
            BinaryPrimitives.WriteInt16LittleEndian(copy.AsSpan(i, 2), (short)scaled);
        }

        return copy;
    }

    private static double ToPerceptualGain(double volume)
    {
        var clamped = Math.Clamp(volume, 0.0, 1.0);
        return Math.Pow(clamped, 1.5);
    }

    private static bool TryParseWavPcm16(byte[] wav, out int dataOffset, out int dataLength)
    {
        dataOffset = 0;
        dataLength = 0;

        if (wav.Length < 44)
            return false;

        // "RIFF" ... "WAVE"
        if (wav[0] != 'R' || wav[1] != 'I' || wav[2] != 'F' || wav[3] != 'F' ||
            wav[8] != 'W' || wav[9] != 'A' || wav[10] != 'V' || wav[11] != 'E')
            return false;

        bool foundFmtPcm16 = false;
        bool foundData = false;
        int offset = 12;

        while (offset + 8 <= wav.Length)
        {
            var chunkId0 = wav[offset];
            var chunkId1 = wav[offset + 1];
            var chunkId2 = wav[offset + 2];
            var chunkId3 = wav[offset + 3];
            var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(offset + 4, 4));
            var payloadOffset = offset + 8;

            if (payloadOffset + chunkSize > wav.Length)
                break;

            // "fmt "
            if (chunkId0 == 'f' && chunkId1 == 'm' && chunkId2 == 't' && chunkId3 == ' ' && chunkSize >= 16)
            {
                var audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(payloadOffset, 2));
                var bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(payloadOffset + 14, 2));
                foundFmtPcm16 = audioFormat == 1 && bitsPerSample == 16;
            }
            // "data"
            else if (chunkId0 == 'd' && chunkId1 == 'a' && chunkId2 == 't' && chunkId3 == 'a')
            {
                dataOffset = payloadOffset;
                dataLength = (int)chunkSize;
                foundData = true;
            }

            offset = payloadOffset + (int)chunkSize + (int)(chunkSize & 1);
        }

        return foundFmtPcm16 && foundData;
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool PlaySoundW(IntPtr pszSound, IntPtr hmod, uint fdwSound);
}
