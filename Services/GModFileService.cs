using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TruthBullet.Models;

namespace TruthBullet.Services;

public interface IGModFileService
{
    string? DetectGModPath();
    bool IsValidGModPath(string? gmodPath);
    Task<long> CalculateCacheSizeAsync(string gmodPath, CancellationToken ct = default);
    Task<CacheClearResult> ClearCacheAsync(string gmodPath, CancellationToken ct = default);
    ConsoleLogResult GetLastServerIpFromConsoleLog(string gmodPath);
    OperationResult OpenGModFolder(string gmodPath);
    OperationResult WriteGModSettingsConfig(string gmodPath, GModGameSettings settings);
    string BuildGModConfigContent(GModGameSettings settings);
    string BuildEffectiveLaunchArguments(string? baseArgs, GModGameSettings settings, bool configWritten);
    string FormatBytes(long bytes);
}

public partial class GModFileService : IGModFileService
{
    private const long MaxLogTailBytes = 2 * 1024 * 1024; // 2 MB

    private static readonly string[] WindowsSteamSubPaths =
    [
        "Steam",
        "SteamLibrary",
        Path.Combine("Games", "Steam"),
        Path.Combine("Games", "SteamLibrary"),
        Path.Combine("Program Files (x86)", "Steam"),
        Path.Combine("Program Files", "Steam")
    ];

    public string? DetectGModPath()
    {
        var candidateSteamRoots = new List<string>();

        if (OperatingSystem.IsWindows())
        {
            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

            if (!string.IsNullOrWhiteSpace(programFilesX86))
                candidateSteamRoots.Add(Path.Combine(programFilesX86, "Steam"));
            if (!string.IsNullOrWhiteSpace(programFiles))
                candidateSteamRoots.Add(Path.Combine(programFiles, "Steam"));

            var directHit = FindGModInSteamRoots(candidateSteamRoots);
            if (directHit is not null)
                return directHit;

            foreach (var root in candidateSteamRoots.ToArray())
            {
                var fromVdf = FindGModFromLibraryFoldersVdf(root);
                if (fromVdf is not null)
                    return fromVdf;
            }

            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
                        continue;

                    var driveRoots = WindowsSteamSubPaths
                        .Select(sub => Path.Combine(drive.RootDirectory.FullName, sub))
                        .ToList();

                    var foundOnDrive = FindGModInSteamRoots(driveRoots);
                    if (foundOnDrive is not null)
                        return foundOnDrive;

                    foreach (var driveRoot in driveRoots)
                    {
                        var fromDriveVdf = FindGModFromLibraryFoldersVdf(driveRoot);
                        if (fromDriveVdf is not null)
                            return fromDriveVdf;
                    }
                }
            }
            catch
            {
                // Ignore inaccessible drives during auto-detection.
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                var steamRoot = Path.Combine(userProfile, "Library", "Application Support", "Steam");
                candidateSteamRoots.Add(steamRoot);

                var directHit = FindGModInSteamRoots(candidateSteamRoots);
                if (directHit is not null)
                    return directHit;

                var fromVdf = FindGModFromLibraryFoldersVdf(steamRoot);
                if (fromVdf is not null)
                    return fromVdf;
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                candidateSteamRoots.Add(Path.Combine(userProfile, ".local", "share", "Steam"));
                candidateSteamRoots.Add(Path.Combine(userProfile, ".steam", "steam"));

                var directHit = FindGModInSteamRoots(candidateSteamRoots);
                if (directHit is not null)
                    return directHit;

                foreach (var root in candidateSteamRoots)
                {
                    var fromVdf = FindGModFromLibraryFoldersVdf(root);
                    if (fromVdf is not null)
                        return fromVdf;
                }
            }
        }

        return null;
    }

    public bool IsValidGModPath(string? gmodPath)
    {
        if (string.IsNullOrWhiteSpace(gmodPath))
            return false;

        try
        {
            var normalized = gmodPath.Trim();
            return Directory.Exists(normalized) &&
                   Directory.Exists(Path.Combine(normalized, "garrysmod"));
        }
        catch
        {
            return false;
        }
    }

    public Task<long> CalculateCacheSizeAsync(string gmodPath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            if (!IsValidGModPath(gmodPath))
                return 0L;

            long total = 0;
            foreach (var dir in GetCacheDirectories(gmodPath))
            {
                if (!Directory.Exists(dir))
                    continue;

                total += GetDirectorySizeSafe(dir, ct);
            }

            return total;
        }, ct);
    }

    public Task<CacheClearResult> ClearCacheAsync(string gmodPath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            if (!IsValidGModPath(gmodPath))
            {
                return new CacheClearResult(
                    false,
                    0,
                    0,
                    0,
                    "Папка Garry's Mod не найдена или указан неверный путь. Проверьте настройки.");
            }

            long freedBytes = 0;
            int deletedFiles = 0;
            int skippedFiles = 0;

            try
            {
                foreach (var cacheDir in GetCacheDirectories(gmodPath))
                {
                    ct.ThrowIfCancellationRequested();

                    if (!Directory.Exists(cacheDir))
                        continue;

                    CleanDirectoryContents(cacheDir, ref freedBytes, ref deletedFiles, ref skippedFiles, ct);
                }
            }
            catch (OperationCanceledException)
            {
                return new CacheClearResult(false, freedBytes, deletedFiles, skippedFiles, "Очистка кеша отменена.");
            }
            catch (Exception ex)
            {
                return new CacheClearResult(
                    false,
                    freedBytes,
                    deletedFiles,
                    skippedFiles,
                    $"Ошибка при очистке кеша: {ex.Message}");
            }

            var freedText = FormatBytes(freedBytes);
            string message;

            if (deletedFiles == 0 && skippedFiles == 0)
            {
                message = "Кеш уже пуст — удалять нечего.";
            }
            else if (skippedFiles > 0)
            {
                message = $"Освобождено {freedText} (удалено файлов: {deletedFiles}, пропущено занятых: {skippedFiles}). Закройте Garry's Mod для полной очистки.";
            }
            else
            {
                message = $"Кеш успешно очищен! Освобождено {freedText} (удалено файлов: {deletedFiles}). Папка addons не затронута.";
            }

            return new CacheClearResult(true, freedBytes, deletedFiles, skippedFiles, message);
        }, ct);
    }

    public ConsoleLogResult GetLastServerIpFromConsoleLog(string gmodPath)
    {
        if (!IsValidGModPath(gmodPath))
        {
            return new ConsoleLogResult(false, null, "Путь к Garry's Mod не задан или указан неверно.");
        }

        var logPath = Path.Combine(gmodPath.Trim(), "garrysmod", "console.log");
        if (!File.Exists(logPath))
        {
            return new ConsoleLogResult(
                false,
                null,
                "Файл garrysmod/console.log не найден. Запустите игру с параметром -condebug.");
        }

        try
        {
            using var stream = new FileStream(
                logPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            if (stream.Length == 0)
            {
                return new ConsoleLogResult(false, null, "Файл console.log пуст.");
            }

            string? found = null;

            if (stream.Length > MaxLogTailBytes)
            {
                stream.Seek(-MaxLogTailBytes, SeekOrigin.End);
                using var tailReader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 8192, leaveOpen: true);
                found = FindLastServerAddress(tailReader.ReadToEnd());

                if (found is null)
                {
                    stream.Seek(0, SeekOrigin.Begin);
                    using var fullReader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 8192, leaveOpen: true);
                    found = FindLastServerAddress(fullReader.ReadToEnd());
                }
            }
            else
            {
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                found = FindLastServerAddress(reader.ReadToEnd());
            }

            if (found is null)
            {
                return new ConsoleLogResult(
                    false,
                    null,
                    "В console.log пока нет записей подключения к серверам.");
            }

            return new ConsoleLogResult(true, found, $"Найден последний адрес из console.log: {found}");
        }
        catch (IOException ex)
        {
            return new ConsoleLogResult(false, null, $"Не удалось прочитать console.log: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            return new ConsoleLogResult(false, null, $"Нет доступа к console.log: {ex.Message}");
        }
    }

    public OperationResult OpenGModFolder(string gmodPath)
    {
        if (string.IsNullOrWhiteSpace(gmodPath))
        {
            return new OperationResult(false, "Путь к Garry's Mod не указан. Задайте его в разделе «Настройки».", StatusSeverity.Warning);
        }

        var trimmed = gmodPath.Trim();
        if (!Directory.Exists(trimmed))
        {
            return new OperationResult(false, $"Папка не найдена: {trimmed}", StatusSeverity.Error);
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = trimmed,
                    UseShellExecute = true
                });
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open")
                {
                    ArgumentList = { trimmed },
                    UseShellExecute = false
                });
            }
            else if (OperatingSystem.IsLinux())
            {
                Process.Start(new ProcessStartInfo("xdg-open")
                {
                    ArgumentList = { trimmed },
                    UseShellExecute = false
                });
            }
            else
            {
                return new OperationResult(false, "Открытие папок не поддерживается на текущей ОС.", StatusSeverity.Warning);
            }

            return new OperationResult(true, "Папка Garry's Mod открыта.", StatusSeverity.Success);
        }
        catch (Exception ex)
        {
            return new OperationResult(false, $"Не удалось открыть папку Garry's Mod: {ex.Message}", StatusSeverity.Error);
        }
    }

    public string BuildGModConfigContent(GModGameSettings settings)
    {
        var sens = Math.Clamp(settings.MouseSensitivity, 0.2, 10.0).ToString("0.00", CultureInfo.InvariantCulture);
        var mPitch = settings.InvertMouse ? "-0.022" : "0.022";
        var mFilter = settings.MouseFilter ? 1 : 0;
        var rawInput = settings.RawMouseInput ? 1 : 0;
        var accel = settings.MouseAcceleration ? 3 : 0;
        var fpsMax = settings.FpsLimitIndex switch
        {
            1 => 60,
            2 => 120,
            3 => 144,
            4 => 240,
            _ => 0
        };
        var vsync = settings.VSync ? 1 : 0;
        var motionBlur = settings.MotionBlur ? 1 : 0;
        var picmip = settings.TextureQualityIndex switch
        {
            0 => 2,  // Low
            1 => 1,  // Medium
            2 => 0,  // High
            _ => -1  // Very High
        };
        var aniso = settings.FilteringIndex switch
        {
            0 => 0,  // Bilinear
            1 => 1,  // Trilinear
            2 => 2,
            3 => 4,
            4 => 8,
            _ => 16
        };
        var msaa = settings.AntialiasingIndex switch
        {
            0 => 0,
            1 => 2,
            2 => 4,
            _ => 8
        };
        var rootLod = settings.ModelQualityIndex switch
        {
            0 => 2,
            1 => 1,
            _ => 0
        };
        var shadow = settings.ShadowQualityIndex >= 1 ? 1 : 0;
        var specular = settings.ShaderQualityIndex >= 1 ? 1 : 0;
        var bumpmap = settings.ShaderQualityIndex >= 2 ? 1 : 0;
        var water = settings.WaterReflectionsIndex >= 1 ? 1 : 0;

        var sb = new StringBuilder();
        sb.AppendLine("// Generated automatically by TruthBullet Launcher");

        if (settings.MulticoreOptimization)
        {
            sb.AppendLine("gmod_mcore_test \"1\"");
            sb.AppendLine("mat_queue_mode \"-1\"");
            sb.AppendLine("cl_threaded_bone_setup \"1\"");
            sb.AppendLine("r_queued_ropes \"1\"");
            sb.AppendLine("studio_queue_mode \"1\"");
            sb.AppendLine("r_threaded_particles \"1\"");
            sb.AppendLine("r_threaded_renderables \"1\"");
            sb.AppendLine("r_threaded_client_shadow_manager \"1\"");
        }
        else
        {
            sb.AppendLine("gmod_mcore_test \"0\"");
        }

        sb.AppendLine($"sensitivity \"{sens}\"");
        sb.AppendLine($"m_pitch \"{mPitch}\"");
        sb.AppendLine($"m_filter \"{mFilter}\"");
        sb.AppendLine($"m_rawinput \"{rawInput}\"");
        sb.AppendLine($"m_customaccel \"{accel}\"");
        sb.AppendLine($"fps_max \"{fpsMax}\"");
        sb.AppendLine($"mat_vsync \"{vsync}\"");
        sb.AppendLine($"mat_motion_blur_enabled \"{motionBlur}\"");
        sb.AppendLine($"mat_picmip \"{picmip}\"");
        sb.AppendLine($"mat_forceaniso \"{aniso}\"");
        sb.AppendLine($"mat_antialias \"{msaa}\"");
        sb.AppendLine($"r_rootlod \"{rootLod}\"");
        sb.AppendLine($"r_shadowrendertotexture \"{shadow}\"");
        sb.AppendLine($"mat_specular \"{specular}\"");
        sb.AppendLine($"mat_bumpmap \"{bumpmap}\"");
        sb.AppendLine($"r_waterforceexpensive \"{water}\"");

        AppendBind(sb, settings.BindForward, "+forward");
        AppendBind(sb, settings.BindBack, "+back");
        AppendBind(sb, settings.BindLeft, "+moveleft");
        AppendBind(sb, settings.BindRight, "+moveright");
        AppendBind(sb, settings.BindJump, "+jump");
        AppendBind(sb, settings.BindDuck, "+duck");
        AppendBind(sb, settings.BindUse, "+use");
        AppendBind(sb, settings.BindVoice, "+voicerecord");

        return sb.ToString();
    }

    private static void AppendBind(StringBuilder sb, string? key, string command)
    {
        var trimmed = (key ?? string.Empty).Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(trimmed) && !trimmed.Contains('"') && !trimmed.Contains(';'))
        {
            sb.AppendLine($"bind \"{trimmed}\" \"{command}\"");
        }
    }

    public OperationResult WriteGModSettingsConfig(string gmodPath, GModGameSettings settings)
    {
        if (!IsValidGModPath(gmodPath))
        {
            return new OperationResult(
                false,
                "Папка Garry's Mod не найдена — truthbullet.cfg не создан.",
                StatusSeverity.Warning);
        }

        try
        {
            var cfgDir = Path.Combine(gmodPath.Trim(), "garrysmod", "cfg");
            Directory.CreateDirectory(cfgDir);

            var cfgPath = Path.Combine(cfgDir, "truthbullet.cfg");
            File.WriteAllText(cfgPath, BuildGModConfigContent(settings), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            return new OperationResult(
                true,
                "Конфиг garrysmod/cfg/truthbullet.cfg обновлён.",
                StatusSeverity.Success);
        }
        catch (Exception ex)
        {
            return new OperationResult(
                false,
                $"Не удалось записать truthbullet.cfg: {ex.Message}",
                StatusSeverity.Error);
        }
    }

    public string BuildEffectiveLaunchArguments(string? baseArgs, GModGameSettings settings, bool configWritten)
    {
        var parts = new List<string>();
        var trimmed = (baseArgs ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            parts.Add(trimmed);
        }

        if (!settings.ApplyGameConfig)
            return string.Join(' ', parts);

        var lower = trimmed.ToLowerInvariant();
        if (settings.WindowModeIndex is >= 1 and <= 3 &&
            !lower.Contains("-fullscreen") && !lower.Contains("-windowed") && !lower.Contains("-sw"))
        {
            parts.Add(settings.WindowModeIndex switch
            {
                1 => "-fullscreen",
                2 => "-windowed -noborder",
                _ => "-windowed"
            });
        }

        if (configWritten && !lower.Contains("truthbullet.cfg"))
        {
            parts.Add("+exec truthbullet.cfg");
        }

        return string.Join(' ', parts);
    }

    public string FormatBytes(long bytes)
    {
        if (bytes < 0)
            bytes = 0;

        string[] units = ["Б", "КБ", "МБ", "ГБ", "ТБ"];
        double value = bytes;
        int unitIndex = 0;

        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return unitIndex == 0
            ? $"{value:0} {units[unitIndex]}"
            : $"{value:0.##} {units[unitIndex]}";
    }

    private static string[] GetCacheDirectories(string gmodPath)
    {
        var gameData = Path.Combine(gmodPath.Trim(), "garrysmod");
        return
        [
            Path.Combine(gameData, "download"),
            Path.Combine(gameData, "cache")
        ];
    }

    private string? FindGModInSteamRoots(IEnumerable<string> steamRoots)
    {
        foreach (var root in steamRoots)
        {
            var candidate = Path.Combine(root, "steamapps", "common", "GarrysMod");
            if (IsValidGModPath(candidate))
                return candidate;
        }

        return null;
    }

    private string? FindGModFromLibraryFoldersVdf(string steamRoot)
    {
        var vdfPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdfPath))
            return null;

        try
        {
            var content = File.ReadAllText(vdfPath);
            var matches = VdfPathRegex().Matches(content);

            foreach (Match match in matches)
            {
                var rawPath = match.Groups[1].Value.Replace(@"\\", @"\");
                if (string.IsNullOrWhiteSpace(rawPath))
                    continue;

                var candidate = Path.Combine(rawPath, "steamapps", "common", "GarrysMod");
                if (IsValidGModPath(candidate))
                    return candidate;
            }
        }
        catch
        {
            // Ignore malformed or unreadable libraryfolders.vdf.
        }

        return null;
    }

    private static long GetDirectorySizeSafe(string rootDir, CancellationToken ct)
    {
        long total = 0;
        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var current = stack.Pop();

            try
            {
                foreach (var file in Directory.EnumerateFiles(current))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        total += new FileInfo(file).Length;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }

                foreach (var subDir in Directory.EnumerateDirectories(current))
                {
                    stack.Push(subDir);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return total;
    }

    private static void CleanDirectoryContents(
        string rootDir,
        ref long freedBytes,
        ref int deletedFiles,
        ref int skippedFiles,
        CancellationToken ct)
    {
        // Delete files directly and traverse inner subdirectories bottom-up,
        // preserving rootDir itself so garrysmod/download and garrysmod/cache remain intact.
        var allDirs = new List<string>();
        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var current = stack.Pop();
            allDirs.Add(current);

            try
            {
                foreach (var subDir in Directory.EnumerateDirectories(current))
                {
                    stack.Push(subDir);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        foreach (var dir in allDirs)
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir).ToList();
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var info = new FileInfo(file);
                    var size = info.Exists ? info.Length : 0;

                    if (info.Exists && info.IsReadOnly)
                    {
                        info.Attributes &= ~FileAttributes.ReadOnly;
                    }

                    File.Delete(file);
                    freedBytes += size;
                    deletedFiles++;
                }
                catch (IOException)
                {
                    skippedFiles++;
                }
                catch (UnauthorizedAccessException)
                {
                    skippedFiles++;
                }
            }
        }

        // Remove empty inner directories deepest-first, never removing rootDir.
        for (int i = allDirs.Count - 1; i >= 1; i--)
        {
            ct.ThrowIfCancellationRequested();
            var dir = allDirs[i];
            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir, recursive: false);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string? FindLastServerAddress(string logContent)
    {
        var matches = ConnectionIpRegex().Matches(logContent);
        for (int i = matches.Count - 1; i >= 0; i--)
        {
            var match = matches[i];
            var ip = match.Groups["ip"].Value;
            var portRaw = match.Groups["port"].Value;

            if (ip == "0.0.0.0")
                continue;

            if (int.TryParse(portRaw, out var port) && port is >= 1 and <= 65535)
                return $"{ip}:{port}";
        }

        return null;
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex VdfPathRegex();

    [GeneratedRegex(
        @"(?:Connecting to|Retrying connection to|Retrying public\(|Connection failed(?: after \d+ retries)?(?:\s*[-:]?\s*|\s+to\s+)|Connected to|(?<!\w)connect\s+)\s*(?<ip>(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?:\.(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)){3}):(?<port>\d{1,5})\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex ConnectionIpRegex();
}
