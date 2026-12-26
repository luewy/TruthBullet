using System.Diagnostics;
using Microsoft.Win32;
using TruthBullet.Models;

namespace TruthBullet.Services;

public interface ISteamLauncherService
{
    bool IsGameRunning();
    OperationResult LaunchServer(string address, string? launchArgs, string? gmodPath = null, bool useDirectSteamConnect = false);
    OperationResult LaunchWithoutParameters();
    OperationResult OpenWorkshopCollectionInSteam(string collectionId);
    OperationResult OpenUrlInBrowser(string url);
}

public class SteamLauncherService : ISteamLauncherService
{
    public const int GModAppId = 4000;

    public bool IsGameRunning() => IsGModRunning();

    public OperationResult LaunchServer(string address, string? launchArgs, string? gmodPath = null, bool useDirectSteamConnect = false)
    {
        var trimmedAddress = (address ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedAddress))
        {
            return new OperationResult(false, "Адрес сервера не указан.", StatusSeverity.Warning);
        }

        if (trimmedAddress.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return new OperationResult(false, $"Некорректный адрес сервера: «{trimmedAddress}».", StatusSeverity.Error);
        }

        // If GMod is already running or user enabled Direct Connect, use steam://connect/ to avoid Steam hang/dialog.
        if (useDirectSteamConnect || IsGModRunning())
        {
            var connectUri = $"steam://connect/{trimmedAddress}";
            var directResult = LaunchExternalUri(connectUri);
            if (!directResult.Success)
                return directResult;

            return new OperationResult(
                true,
                $"Подключение через Steam к {trimmedAddress}...",
                StatusSeverity.Success);
        }

        var orderedTokens = BuildOrderedLaunchTokens(launchArgs, trimmedAddress);

        if (OperatingSystem.IsWindows())
        {
            var steamExe = FindWindowsSteamExecutable(gmodPath);
            if (!string.IsNullOrEmpty(steamExe))
            {
                try
                {
                    var psi = new ProcessStartInfo(steamExe)
                    {
                        UseShellExecute = false
                    };
                    psi.ArgumentList.Add("-applaunch");
                    psi.ArgumentList.Add(GModAppId.ToString());
                    foreach (var token in orderedTokens)
                    {
                        psi.ArgumentList.Add(token);
                    }

                    Process.Start(psi);
                    return new OperationResult(
                        true,
                        $"Запуск Garry's Mod ({trimmedAddress})... Если Steam откроет окно подтверждения — нажмите «Продолжить».",
                        StatusSeverity.Success);
                }
                catch
                {
                    // Fall back to Steam URI below.
                }
            }

            var joinedWindows = JoinTokensForSteamUri(orderedTokens);
            var winUri = $"steam://rungameid/{GModAppId}//{Uri.EscapeDataString(joinedWindows)}/";
            var winFallbackResult = LaunchExternalUri(winUri);
            if (!winFallbackResult.Success)
                return winFallbackResult;

            return new OperationResult(
                true,
                $"Запуск Garry's Mod ({trimmedAddress})... Если Steam откроет окно подтверждения — нажмите «Продолжить».",
                StatusSeverity.Success);
        }

        var joinedUnix = JoinTokensForSteamUri(orderedTokens);
        var uri = $"steam://rungameid/{GModAppId}//{Uri.EscapeDataString(joinedUnix)}/";
        var result = LaunchExternalUri(uri);
        if (!result.Success)
            return result;

        return new OperationResult(
            true,
            $"Запуск Garry's Mod ({trimmedAddress})... Если Steam откроет окно подтверждения — нажмите «Продолжить».",
            StatusSeverity.Success);
    }

    public OperationResult LaunchWithoutParameters()
    {
        var uri = $"steam://rungameid/{GModAppId}";
        var result = LaunchExternalUri(uri);
        if (!result.Success)
            return result;

        return new OperationResult(
            true,
            "Запуск Garry's Mod через Steam без дополнительных параметров...",
            StatusSeverity.Success);
    }

    public OperationResult OpenWorkshopCollectionInSteam(string collectionId)
    {
        var trimmed = (collectionId ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || !trimmed.All(char.IsDigit))
        {
            return new OperationResult(false, "Некорректный ID коллекции Steam Workshop.", StatusSeverity.Warning);
        }

        var uri = $"steam://url/CommunityFilePage/{trimmed}";
        var result = LaunchExternalUri(uri);
        if (!result.Success)
            return result;

        return new OperationResult(
            true,
            $"Открываю коллекцию {trimmed} в клиенте Steam...",
            StatusSeverity.Success);
    }

    public OperationResult OpenUrlInBrowser(string url)
    {
        var trimmed = (url ?? string.Empty).Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp))
        {
            return new OperationResult(false, "Некорректная ссылка.", StatusSeverity.Warning);
        }

        var result = LaunchExternalUri(parsed.AbsoluteUri);
        if (!result.Success)
            return result;

        return new OperationResult(true, "Ссылка открыта в браузере.", StatusSeverity.Info);
    }

    private static List<string> BuildOrderedLaunchTokens(string? launchArgs, string address)
    {
        var rawTokens = TokenizeArguments(launchArgs);
        var engineFlags = new List<string>();
        var consoleCommands = new List<string>();

        int i = 0;
        while (i < rawTokens.Count)
        {
            var token = rawTokens[i];
            if (token.StartsWith('-'))
            {
                engineFlags.Add(token);
                i++;
                while (i < rawTokens.Count && !rawTokens[i].StartsWith('-') && !rawTokens[i].StartsWith('+'))
                {
                    engineFlags.Add(rawTokens[i]);
                    i++;
                }
            }
            else if (token.StartsWith('+'))
            {
                var isConnect = string.Equals(token, "+connect", StringComparison.OrdinalIgnoreCase);
                if (!isConnect)
                {
                    consoleCommands.Add(token);
                }

                i++;
                while (i < rawTokens.Count && !rawTokens[i].StartsWith('-') && !rawTokens[i].StartsWith('+'))
                {
                    if (!isConnect)
                    {
                        consoleCommands.Add(rawTokens[i]);
                    }
                    i++;
                }
            }
            else
            {
                engineFlags.Add(token);
                i++;
            }
        }

        var ordered = new List<string>(engineFlags.Count + consoleCommands.Count + 2);
        ordered.AddRange(engineFlags);
        ordered.AddRange(consoleCommands);
        ordered.Add("+connect");
        ordered.Add(address);
        return ordered;
    }

    private static List<string> TokenizeArguments(string? input)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(input))
            return tokens;

        var current = new System.Text.StringBuilder();
        bool inQuotes = false;

        foreach (var c in input)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    private static string JoinTokensForSteamUri(IReadOnlyList<string> tokens)
    {
        return string.Join(' ', tokens.Select(t =>
            t.Any(char.IsWhiteSpace) && !(t.StartsWith('"') && t.EndsWith('"'))
                ? $"\"{t}\""
                : t));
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

    private static string? FindWindowsSteamExecutable(string? gmodPath)
    {
        // 1. Windows Registry (works even when Steam is on D:\ and GMod is in E:\SteamLibrary)
        if (OperatingSystem.IsWindows())
        {
            string?[] regCandidates =
            [
                ReadRegistryString(Registry.CurrentUser, @"Software\Valve\Steam", "SteamExe"),
                CombineSteamExe(ReadRegistryString(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath")),
                CombineSteamExe(ReadRegistryString(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath")),
                CombineSteamExe(ReadRegistryString(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"))
            ];

            foreach (var regPath in regCandidates)
            {
                if (!string.IsNullOrWhiteSpace(regPath) && File.Exists(regPath))
                    return regPath;
            }
        }

        // 2. Running steam.exe process (may fail across elevation boundaries)
        Process[]? steamProcs = null;
        try
        {
            steamProcs = Process.GetProcessesByName("steam");
            foreach (var proc in steamProcs)
            {
                try
                {
                    var exePath = proc.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                        return exePath;
                }
                catch { }
            }
        }
        catch { }
        finally
        {
            if (steamProcs is not null)
            {
                foreach (var p in steamProcs)
                {
                    try { p.Dispose(); } catch { }
                }
            }
        }

        // 3. Relative to Garry's Mod folder (../../../steam.exe)
        if (!string.IsNullOrWhiteSpace(gmodPath))
        {
            try
            {
                var candidate = Path.GetFullPath(Path.Combine(gmodPath.Trim(), "..", "..", "..", "steam.exe"));
                if (File.Exists(candidate))
                    return candidate;
            }
            catch { }
        }

        // 4. Standard Steam install locations
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] standardCandidates =
        [
            Path.Combine(pf86, "Steam", "steam.exe"),
            Path.Combine(pf, "Steam", "steam.exe")
        ];

        foreach (var path in standardCandidates)
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                return path;
        }

        // 5. Fixed drives fallback
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                    continue;

                var candidate = Path.Combine(drive.RootDirectory.FullName, "Steam", "steam.exe");
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        catch { }

        return null;
    }

    private static string? ReadRegistryString(RegistryKey root, string subKey, string valueName)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            using var key = root.OpenSubKey(subKey);
            var raw = key?.GetValue(valueName) as string;
            return string.IsNullOrWhiteSpace(raw) ? null : Path.GetFullPath(raw.Trim().Trim('"').Replace('/', '\\'));
        }
        catch
        {
            return null;
        }
    }

    private static string? CombineSteamExe(string? steamDir)
    {
        if (string.IsNullOrWhiteSpace(steamDir))
            return null;

        try
        {
            return Path.Combine(steamDir, "steam.exe");
        }
        catch
        {
            return null;
        }
    }

    private static OperationResult LaunchExternalUri(string uri)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(uri)
                {
                    UseShellExecute = true
                });
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open")
                {
                    ArgumentList = { uri },
                    UseShellExecute = false
                });
            }
            else if (OperatingSystem.IsLinux())
            {
                Process.Start(new ProcessStartInfo("xdg-open")
                {
                    ArgumentList = { uri },
                    UseShellExecute = false
                });
            }
            else
            {
                return new OperationResult(false, "Открытие ссылок и Steam URI не поддерживается на текущей ОС.", StatusSeverity.Error);
            }

            return new OperationResult(true, "Команда отправлена системе.", StatusSeverity.Success);
        }
        catch (Exception ex)
        {
            return new OperationResult(
                false,
                $"Не удалось открыть ссылку или Steam. ({ex.Message})",
                StatusSeverity.Error);
        }
    }
}
