using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using TruthBullet.Models;

namespace TruthBullet.Services;

public record ServerListFetchResult(
    int RespondingCount,
    IReadOnlyList<ServerEntry> Servers,
    string StatusMessage,
    StatusSeverity Severity);

public interface IServerListService
{
    Task<ServerListFetchResult> QueryServersAsync(
        IReadOnlyList<ServerEntry> configuredServers,
        CancellationToken ct = default);
}

public class ServerListService : IServerListService
{
    private static readonly TimeSpan PerServerTimeout = TimeSpan.FromMilliseconds(1500);

    // Valve Source Engine A2S_INFO request: FF FF FF FF 54 "Source Engine Query\0"
    private static readonly byte[] A2SInfoRequest =
    [
        0xFF, 0xFF, 0xFF, 0xFF,
        0x54, // 'T'
        (byte)'S', (byte)'o', (byte)'u', (byte)'r', (byte)'c', (byte)'e', (byte)' ',
        (byte)'E', (byte)'n', (byte)'g', (byte)'i', (byte)'n', (byte)'e', (byte)' ',
        (byte)'Q', (byte)'u', (byte)'e', (byte)'r', (byte)'y',
        0x00
    ];

    public async Task<ServerListFetchResult> QueryServersAsync(
        IReadOnlyList<ServerEntry> configuredServers,
        CancellationToken ct = default)
    {
        if (configuredServers.Count == 0)
        {
            return new ServerListFetchResult(
                0,
                [],
                "Список серверов в config.json пуст.",
                StatusSeverity.Warning);
        }

        var indexedResults = new (int Order, ServerEntry Entry)[configuredServers.Count];

        var tasks = configuredServers.Select(async (server, index) =>
        {
            var queried = await QuerySingleServerAsync(server, ct).ConfigureAwait(false);
            indexedResults[index] = (index, queried);
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        var sorted = indexedResults
            .OrderByDescending(x => x.Entry.PlayersOnline)
            .ThenByDescending(x => x.Entry.IsResponding)
            .ThenBy(x => x.Entry.PingMs ?? int.MaxValue)
            .ThenBy(x => x.Order)
            .Select(x => x.Entry)
            .ToList();

        var responding = sorted.Count(s => s.IsResponding);
        if (responding > 0)
        {
            return new ServerListFetchResult(
                responding,
                sorted,
                $"Обновлено по UDP: ответили {responding} из {sorted.Count} серверов.",
                StatusSeverity.Success);
        }

        return new ServerListFetchResult(
            0,
            sorted,
            "Серверы не ответили по UDP — показан локальный список.",
            StatusSeverity.Info);
    }

    private static async Task<ServerEntry> QuerySingleServerAsync(ServerEntry source, CancellationToken ct)
    {
        var result = CloneBaseEntry(source);

        if (!TryParseAddress(source.Address, out var host, out var port))
            return result;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(PerServerTimeout);

        try
        {
            var endpoint = await ResolveEndPointAsync(host, port, timeoutCts.Token).ConfigureAwait(false);
            if (endpoint is null)
                return result;

            using var udp = new UdpClient(endpoint.AddressFamily);
            udp.Connect(endpoint);

            var sw = Stopwatch.StartNew();
            await udp.SendAsync(A2SInfoRequest, A2SInfoRequest.Length).ConfigureAwait(false);

            var recv = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
            var payload = recv.Buffer;

            if (payload.Length < 5 || !HasHeader(payload))
                return result;

            // Handle Source Engine anti-spoof challenge (0x41 'A')
            if (payload[4] == 0x41 && payload.Length >= 9)
            {
                var challengePacket = new byte[A2SInfoRequest.Length + 4];
                Buffer.BlockCopy(A2SInfoRequest, 0, challengePacket, 0, A2SInfoRequest.Length);
                Buffer.BlockCopy(payload, 5, challengePacket, A2SInfoRequest.Length, 4);

                sw.Restart();
                await udp.SendAsync(challengePacket, challengePacket.Length).ConfigureAwait(false);
                recv = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                payload = recv.Buffer;
            }

            var pingMs = Math.Max(1, (int)sw.ElapsedMilliseconds);

            if (payload.Length < 6 || !HasHeader(payload) || payload[4] != 0x49) // 'I'
                return result;

            if (TryParseA2SInfoResponse(payload, out var serverName, out var map, out var players, out var maxPlayers))
            {
                result.Map = map;
                result.PlayersOnline = players;
                result.MaxPlayers = maxPlayers;
                result.PingMs = pingMs;
                result.IsResponding = true;

                if (string.IsNullOrWhiteSpace(result.Description) && !string.IsNullOrWhiteSpace(serverName))
                {
                    result.Description = serverName;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Timed out — keep configured entry silently.
        }
        catch (SocketException)
        {
            // Network/ICMP unreachable — keep configured entry silently.
        }
        catch
        {
            // Malformed response — keep configured entry silently.
        }

        return result;
    }

    private static ServerEntry CloneBaseEntry(ServerEntry source)
    {
        return new ServerEntry
        {
            Name = source.Name,
            Address = source.Address,
            Description = source.Description,
            Category = string.IsNullOrWhiteSpace(source.Category) ? "Лобби" : source.Category.Trim(),
            Map = source.Map,
            PlayersOnline = source.PlayersOnline,
            MaxPlayers = source.MaxPlayers,
            PingMs = null,
            IsResponding = false
        };
    }

    private static bool HasHeader(byte[] buffer)
    {
        return buffer.Length >= 5 &&
               buffer[0] == 0xFF &&
               buffer[1] == 0xFF &&
               buffer[2] == 0xFF &&
               buffer[3] == 0xFF;
    }

    private static bool TryParseA2SInfoResponse(
        byte[] buffer,
        out string serverName,
        out string map,
        out int players,
        out int maxPlayers)
    {
        serverName = string.Empty;
        map = string.Empty;
        players = 0;
        maxPlayers = 0;

        try
        {
            // Header (4) + Type 0x49 (1) + Protocol (1)
            int offset = 6;
            if (offset >= buffer.Length)
                return false;

            serverName = ReadNullTerminatedString(buffer, ref offset);
            map = ReadNullTerminatedString(buffer, ref offset);
            _ = ReadNullTerminatedString(buffer, ref offset); // folder
            _ = ReadNullTerminatedString(buffer, ref offset); // game

            // Skip AppID (short, 2 bytes)
            offset += 2;
            if (offset + 2 > buffer.Length)
                return false;

            players = buffer[offset++];
            maxPlayers = buffer[offset++];
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadNullTerminatedString(byte[] buffer, ref int offset)
    {
        int start = offset;
        while (offset < buffer.Length && buffer[offset] != 0x00)
        {
            offset++;
        }

        var text = Encoding.UTF8.GetString(buffer, start, offset - start);
        if (offset < buffer.Length)
        {
            offset++; // consume null terminator
        }

        return text;
    }

    private static bool TryParseAddress(string? address, out string host, out int port)
    {
        host = string.Empty;
        port = 0;

        if (string.IsNullOrWhiteSpace(address))
            return false;

        var trimmed = address.Trim();
        var colonIndex = trimmed.LastIndexOf(':');
        if (colonIndex <= 0 || colonIndex >= trimmed.Length - 1)
            return false;

        host = trimmed[..colonIndex].Trim();
        return int.TryParse(trimmed[(colonIndex + 1)..], out port) && port is >= 1 and <= 65535;
    }

    private static async Task<IPEndPoint?> ResolveEndPointAsync(string host, int port, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var ip))
            return new IPEndPoint(ip, port);

        var addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        var preferred = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault();
        return preferred is not null ? new IPEndPoint(preferred, port) : null;
    }
}
