using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TruthBullet.Models;

namespace TruthBullet.Services;

public interface IDiscordPresenceService : IDisposable
{
    event Action<string>? StatusChanged;
    string CurrentStatusText { get; }
    void Configure(bool enabled, string? appId, string? largeImageKey, string? gmodPath, IReadOnlyList<ServerEntry>? servers);
    void UpdateKnownServers(IReadOnlyList<ServerEntry> servers);
    void Start();
}

public partial class DiscordPresenceService : IDiscordPresenceService
{
    private const int OpHandshake = 0;
    private const int OpFrame = 1;
    private const int OpClose = 2;
    private const int OpPing = 3;
    private const int OpPong = 4;
    private const int MaxLogTailBytes = 65536;
    private const int PollIntervalMs = 5000;

    private readonly IGModFileService _fileService;
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);

    private CancellationTokenSource? _cts;
    private Task? _workerTask;
    private Stream? _pipeStream;
    private string _connectedAppId = string.Empty;
    private bool _disposed;

    private bool _enabled = true;
    private string _appId = string.Empty;
    private string _largeImageKey = LauncherConfig.DefaultDiscordLargeImageKey;
    private string _gmodPath = string.Empty;
    private Dictionary<string, string> _knownServerNames = new(StringComparer.OrdinalIgnoreCase);

    private string _lastPhaseKey = string.Empty;
    private long _phaseStartUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private string _lastSentSignature = string.Empty;
    private string _currentStatusText = "Отключено";

    public DiscordPresenceService(IGModFileService fileService)
    {
        _fileService = fileService;
    }

    public event Action<string>? StatusChanged;

    public string CurrentStatusText
    {
        get
        {
            lock (_stateLock)
            {
                return _currentStatusText;
            }
        }
    }

    public void Configure(
        bool enabled,
        string? appId,
        string? largeImageKey,
        string? gmodPath,
        IReadOnlyList<ServerEntry>? servers)
    {
        lock (_stateLock)
        {
            _enabled = enabled;
            _appId = (appId ?? string.Empty).Trim();
            _largeImageKey = (largeImageKey ?? string.Empty).Trim();
            _gmodPath = (gmodPath ?? string.Empty).Trim();

            if (servers is not null)
            {
                UpdateKnownServersUnlocked(servers);
            }
        }

        SignalWake();
    }

    public void UpdateKnownServers(IReadOnlyList<ServerEntry> servers)
    {
        lock (_stateLock)
        {
            UpdateKnownServersUnlocked(servers);
        }

        SignalWake();
    }

    public void Start()
    {
        if (_disposed || _workerTask is not null)
            return;

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _workerTask = Task.Run(() => WorkerLoopAsync(ct), ct);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        try
        {
            _cts?.Cancel();
            SignalWake();
        }
        catch { }

        try
        {
            if (_workerTask is not null)
            {
                _workerTask.Wait(TimeSpan.FromMilliseconds(1500));
            }
        }
        catch { }

        try
        {
            if (_pipeStream is not null)
            {
                using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
                SendClearActivityAsync(_pipeStream, closeCts.Token).GetAwaiter().GetResult();
                SendFrameAsync(_pipeStream, OpClose, "{}", closeCts.Token).GetAwaiter().GetResult();
            }
        }
        catch { }

        ClosePipe();
        _cts?.Dispose();
        _wakeSignal.Dispose();
    }

    private void UpdateKnownServersUnlocked(IReadOnlyList<ServerEntry> servers)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in servers)
        {
            if (!string.IsNullOrWhiteSpace(s.Address) && !string.IsNullOrWhiteSpace(s.Name))
            {
                map[s.Address.Trim()] = s.Name.Trim();
            }
        }
        _knownServerNames = map;
    }

    private void SignalWake()
    {
        try
        {
            if (!_disposed && _wakeSignal.CurrentCount == 0)
            {
                _wakeSignal.Release();
            }
        }
        catch { }
    }

    private void SetStatus(string status)
    {
        bool changed = false;
        lock (_stateLock)
        {
            if (!string.Equals(_currentStatusText, status, StringComparison.Ordinal))
            {
                _currentStatusText = status;
                changed = true;
            }
        }

        if (changed)
        {
            StatusChanged?.Invoke(status);
        }
    }

    private async Task WorkerLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await TickAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                ClosePipe();
                SetStatus("Discord не запущен (ожидание...)");
            }

            try
            {
                await _wakeSignal.WaitAsync(PollIntervalMs, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        bool enabled;
        string appId;
        string largeImageKey;
        string gmodPath;
        Dictionary<string, string> serversSnapshot;

        lock (_stateLock)
        {
            enabled = _enabled;
            appId = _appId;
            largeImageKey = _largeImageKey;
            gmodPath = _gmodPath;
            serversSnapshot = _knownServerNames;
        }

        if (!enabled)
        {
            if (_pipeStream is not null)
            {
                await TryGracefulClearAndCloseAsync();
            }
            SetStatus("Отключено");
            return;
        }

        if (string.IsNullOrEmpty(appId) || !appId.All(char.IsAsciiDigit))
        {
            if (_pipeStream is not null)
            {
                await TryGracefulClearAndCloseAsync();
            }
            SetStatus("Укажите Application ID");
            return;
        }

        // Reconnect if appId changed
        if (_pipeStream is not null && !string.Equals(_connectedAppId, appId, StringComparison.Ordinal))
        {
            await TryGracefulClearAndCloseAsync();
        }

        // Ensure connected
        if (_pipeStream is null)
        {
            var stream = await TryConnectAndHandshakeAsync(appId, ct);
            if (stream is null)
            {
                SetStatus("Discord не запущен (ожидание...)");
                return;
            }

            _pipeStream = stream;
            _connectedAppId = appId;
            _lastSentSignature = string.Empty;
        }

        // Drain any pending incoming frames (e.g. PING) without blocking
        await DrainIncomingIfAvailableAsync(_pipeStream, ct);

        // Detect game state
        var activity = BuildCurrentActivity(gmodPath, serversSnapshot);
        if (!string.Equals(_lastPhaseKey, activity.PhaseKey, StringComparison.Ordinal))
        {
            _lastPhaseKey = activity.PhaseKey;
            _phaseStartUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _lastSentSignature = string.Empty;
        }

        var signature = $"{activity.Details}|{activity.State}|{largeImageKey}|{_phaseStartUnixSeconds}";
        if (!string.Equals(_lastSentSignature, signature, StringComparison.Ordinal))
        {
            using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            writeCts.CancelAfter(TimeSpan.FromSeconds(2));

            await SendSetActivityAsync(_pipeStream, activity.Details, activity.State, largeImageKey, _phaseStartUnixSeconds, writeCts.Token);
            _lastSentSignature = signature;
        }

        SetStatus($"Подключено · {activity.ShortLabel}");
    }

    private ActivitySnapshot BuildCurrentActivity(string gmodPath, Dictionary<string, string> knownServers)
    {
        if (!IsGModRunning())
        {
            return new ActivitySnapshot("launcher", "В лаунчере TruthBullet", "Shinri Trial · Выбор лобби", "В лаунчере");
        }

        var logState = ReadConsoleLogState(gmodPath);
        if (logState is null || string.IsNullOrEmpty(logState.LastAddress) || logState.DisconnectedAfterConnect)
        {
            return new ActivitySnapshot("menu", "Garry's Mod", "В главном меню", "В меню GMod");
        }

        knownServers.TryGetValue(logState.LastAddress, out var serverName);
        var mapName = logState.LastMap;
        var characterName = logState.LastCharacter;

        bool isLobby =
            (!string.IsNullOrEmpty(serverName) &&
             (serverName.Contains("лобби", StringComparison.OrdinalIgnoreCase) ||
              serverName.Contains("lobby", StringComparison.OrdinalIgnoreCase))) ||
            (!string.IsNullOrEmpty(mapName) &&
             (mapName.Contains("lobby", StringComparison.OrdinalIgnoreCase) ||
              mapName.Contains("hub", StringComparison.OrdinalIgnoreCase)));

        if (isLobby)
        {
            var displayServer = !string.IsNullOrEmpty(serverName) ? serverName : logState.LastAddress;
            var state = !string.IsNullOrEmpty(mapName) ? $"{displayServer} · {mapName}" : displayServer;
            return new ActivitySnapshot("lobby", "Shinri Trial · В лобби", TrimForDiscord(state), "В лобби");
        }

        string matchState;
        if (!string.IsNullOrEmpty(characterName) && !string.IsNullOrEmpty(mapName))
        {
            matchState = $"{characterName} · {mapName}";
        }
        else if (!string.IsNullOrEmpty(characterName))
        {
            matchState = characterName;
        }
        else if (!string.IsNullOrEmpty(mapName))
        {
            matchState = !string.IsNullOrEmpty(serverName) ? $"{serverName} · {mapName}" : mapName;
        }
        else
        {
            matchState = !string.IsNullOrEmpty(serverName) ? serverName : logState.LastAddress;
        }

        return new ActivitySnapshot("match", "Shinri Trial · В катке", TrimForDiscord(matchState), "В катке");
    }

    private ConsoleLogState? ReadConsoleLogState(string gmodPath)
    {
        if (!_fileService.IsValidGModPath(gmodPath))
            return null;

        var logPath = Path.Combine(gmodPath.Trim(), "garrysmod", "console.log");
        if (!File.Exists(logPath))
            return null;

        try
        {
            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length == 0)
                return null;

            if (stream.Length > MaxLogTailBytes)
            {
                stream.Seek(-MaxLogTailBytes, SeekOrigin.End);
            }

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();

            string? lastAddress = null;
            int lastConnectPos = -1;
            var connectMatches = ConnectAddressRegex().Matches(text);
            for (int i = connectMatches.Count - 1; i >= 0; i--)
            {
                var m = connectMatches[i];
                var ip = m.Groups["ip"].Value;
                var portRaw = m.Groups["port"].Value;
                if (ip != "0.0.0.0" && int.TryParse(portRaw, out var port) && port is >= 1 and <= 65535)
                {
                    lastAddress = $"{ip}:{port}";
                    lastConnectPos = m.Index;
                    break;
                }
            }

            int lastDisconnectPos = -1;
            var discMatches = DisconnectRegex().Matches(text);
            if (discMatches.Count > 0)
            {
                lastDisconnectPos = discMatches[^1].Index;
            }

            string? lastMap = null;
            var mapMatches = MapLineRegex().Matches(text);
            if (mapMatches.Count > 0)
            {
                var raw = mapMatches[^1].Groups["map"].Value.Trim();
                if (!string.IsNullOrEmpty(raw))
                {
                    lastMap = raw;
                }
            }

            string? lastCharacter = null;
            var charMatches = CharacterLineRegex().Matches(text);
            if (charMatches.Count > 0)
            {
                var raw = charMatches[^1].Groups["name"].Value.Trim();
                if (raw.Length >= 2)
                {
                    lastCharacter = raw;
                }
            }

            bool disconnected = lastConnectPos >= 0 && lastDisconnectPos > lastConnectPos;
            return new ConsoleLogState(lastAddress, lastMap, lastCharacter, disconnected);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsGModRunning()
    {
        string[] names = ["hl2", "gmod", "hl2_osx", "hl2_linux"];
        foreach (var name in names)
        {
            Process[]? procs = null;
            try
            {
                procs = Process.GetProcessesByName(name);
                if (procs.Length > 0)
                    return true;
            }
            catch { }
            finally
            {
                if (procs is not null)
                {
                    foreach (var p in procs)
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
            }
        }

        return false;
    }

    private static async Task<Stream?> TryConnectAndHandshakeAsync(string appId, CancellationToken ct)
    {
        Stream? stream = null;
        try
        {
            stream = await TryOpenIpcStreamAsync(ct);
            if (stream is null)
                return null;

            using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            handshakeCts.CancelAfter(TimeSpan.FromSeconds(2));

            var payload = JsonSerializer.Serialize(new { v = 1, client_id = appId });
            await SendFrameAsync(stream, OpHandshake, payload, handshakeCts.Token);

            var response = await ReadFrameAsync(stream, handshakeCts.Token);
            if (response is null || response.Value.Opcode == OpClose)
            {
                stream.Dispose();
                return null;
            }

            return stream;
        }
        catch
        {
            try { stream?.Dispose(); } catch { }
            return null;
        }
    }

    private static async Task<Stream?> TryOpenIpcStreamAsync(CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            for (int i = 0; i < 10; i++)
            {
                ct.ThrowIfCancellationRequested();
                NamedPipeClientStream? pipe = null;
                try
                {
                    pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
                    await pipe.ConnectAsync(500, ct);
                    return pipe;
                }
                catch
                {
                    try { pipe?.Dispose(); } catch { }
                }
            }

            return null;
        }

        if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
        {
            string?[] dirs =
            [
                Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"),
                Environment.GetEnvironmentVariable("TMPDIR"),
                Environment.GetEnvironmentVariable("TMP"),
                Environment.GetEnvironmentVariable("TEMP"),
                "/tmp"
            ];

            foreach (var dir in dirs)
            {
                if (string.IsNullOrWhiteSpace(dir))
                    continue;

                for (int i = 0; i < 10; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var socketPath = Path.Combine(dir, $"discord-ipc-{i}");
                    if (!File.Exists(socketPath))
                        continue;

                    Socket? socket = null;
                    try
                    {
                        socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                        await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch
                    {
                        try { socket?.Dispose(); } catch { }
                    }
                }
            }
        }

        return null;
    }

    private static async Task DrainIncomingIfAvailableAsync(Stream stream, CancellationToken ct)
    {
        if (stream is NetworkStream netStream && !netStream.DataAvailable)
            return;

        if (stream is NamedPipeClientStream)
            return;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMilliseconds(150));

        try
        {
            while (stream is NetworkStream ns && ns.DataAvailable)
            {
                var frame = await ReadFrameAsync(stream, cts.Token);
                if (frame is null)
                    break;

                if (frame.Value.Opcode == OpPing)
                {
                    await SendFrameAsync(stream, OpPong, frame.Value.Json, cts.Token);
                }
                else if (frame.Value.Opcode == OpClose)
                {
                    throw new IOException("Discord IPC closed.");
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private static Task SendSetActivityAsync(
        Stream stream,
        string details,
        string state,
        string largeImageKey,
        long startUnixSeconds,
        CancellationToken ct)
    {
        var assets = string.IsNullOrWhiteSpace(largeImageKey)
            ? null
            : new Dictionary<string, string>
            {
                ["large_image"] = largeImageKey,
                ["large_text"] = "TruthBullet · Shinri Trial"
            };

        var activity = new Dictionary<string, object>
        {
            ["details"] = details,
            ["state"] = state,
            ["timestamps"] = new Dictionary<string, long>
            {
                ["start"] = startUnixSeconds
            }
        };

        if (assets is not null)
        {
            activity["assets"] = assets;
        }

        var packet = new Dictionary<string, object>
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = new Dictionary<string, object>
            {
                ["pid"] = Environment.ProcessId,
                ["activity"] = activity
            },
            ["nonce"] = Guid.NewGuid().ToString("N")
        };

        var json = JsonSerializer.Serialize(packet);
        return SendFrameAsync(stream, OpFrame, json, ct);
    }

    private static Task SendClearActivityAsync(Stream stream, CancellationToken ct)
    {
        var packet = new Dictionary<string, object?>
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = new Dictionary<string, object?>
            {
                ["pid"] = Environment.ProcessId,
                ["activity"] = null
            },
            ["nonce"] = Guid.NewGuid().ToString("N")
        };

        var json = JsonSerializer.Serialize(packet);
        return SendFrameAsync(stream, OpFrame, json, ct);
    }

    private async Task TryGracefulClearAndCloseAsync()
    {
        if (_pipeStream is null)
            return;

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
            await SendClearActivityAsync(_pipeStream, cts.Token);
            await SendFrameAsync(_pipeStream, OpClose, "{}", cts.Token);
        }
        catch { }
        finally
        {
            ClosePipe();
        }
    }

    private void ClosePipe()
    {
        try { _pipeStream?.Dispose(); } catch { }
        _pipeStream = null;
        _connectedAppId = string.Empty;
        _lastSentSignature = string.Empty;
    }

    private static async Task SendFrameAsync(Stream stream, int opcode, string json, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var header = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4, 4), body.Length);

        await stream.WriteAsync(header, ct);
        await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }

    private static async Task<(int Opcode, string Json)?> ReadFrameAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[8];
        if (!await ReadExactAsync(stream, header, ct))
            return null;

        var opcode = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
        if (length < 0 || length > 1024 * 1024)
            return null;

        var body = new byte[length];
        if (length > 0 && !await ReadExactAsync(stream, body, ct))
            return null;

        return (opcode, Encoding.UTF8.GetString(body));
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct);
            if (read <= 0)
                return false;
            offset += read;
        }
        return true;
    }

    private static string TrimForDiscord(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= 120 ? trimmed : trimmed[..117] + "...";
    }

    private sealed record ActivitySnapshot(string PhaseKey, string Details, string State, string ShortLabel);
    private sealed record ConsoleLogState(string? LastAddress, string? LastMap, string? LastCharacter, bool DisconnectedAfterConnect);

    [GeneratedRegex(
        @"(?:Connecting to|Retrying connection to|Retrying public\(|Connected to|(?<!\w)connect\s+)\s*(?<ip>(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?:\.(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)){3}):(?<port>\d{1,5})\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex ConnectAddressRegex();

    [GeneratedRegex(@"(?:Disconnect(?:ed)?|Dropped .+ from server|Server shutting down)", RegexOptions.IgnoreCase)]
    private static partial Regex DisconnectRegex();

    [GeneratedRegex(@"(?:Map:|Loading map)\s+(?<map>[a-zA-Z0-9_\-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex MapLineRegex();

    [GeneratedRegex(@"(?:Selected character|Character|Персонаж)\s*[:=]\s*(?<name>[^\r\n]{2,36})", RegexOptions.IgnoreCase)]
    private static partial Regex CharacterLineRegex();
}
