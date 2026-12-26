using System.Text;
using Avalonia.Platform;
using TruthBullet.Models;

namespace TruthBullet.Services;

public interface IGModMenuService
{
    bool IsInstalled(string? gmodPath);
    OperationResult InstallOrUpdate(string gmodPath, string accentColorHex);
    OperationResult Uninstall(string gmodPath);
}

public class GModMenuService : IGModMenuService
{
    private const string MenuAssetUri = "avares://TruthBullet/Assets/GModMenu/truthbullet_menu.lua";
    private const string StartMarker = "-- [TruthBullet-Start]";
    private const string EndMarker = "-- [TruthBullet-End]";
    private const string MenuFileName = "truthbullet_menu.lua";
    private const string BackupFileName = "menu.lua.truthbullet.bak";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IGModFileService _fileService;
    private readonly IThemeService _themeService;

    public GModMenuService(IGModFileService fileService, IThemeService themeService)
    {
        _fileService = fileService;
        _themeService = themeService;
    }

    public bool IsInstalled(string? gmodPath)
    {
        if (!_fileService.IsValidGModPath(gmodPath))
            return false;

        try
        {
            var menuDir = GetMenuDirectory(gmodPath!);
            var modulePath = Path.Combine(menuDir, MenuFileName);
            var entryPath = Path.Combine(menuDir, "menu.lua");

            if (!File.Exists(modulePath) || !File.Exists(entryPath))
                return false;

            var content = File.ReadAllText(entryPath, Utf8NoBom);
            return content.Contains(StartMarker, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public OperationResult InstallOrUpdate(string gmodPath, string accentColorHex)
    {
        if (!_fileService.IsValidGModPath(gmodPath))
        {
            return new OperationResult(
                false,
                "Папка Garry's Mod не найдена. Сначала укажите путь в настройках.",
                StatusSeverity.Warning);
        }

        try
        {
            var menuDir = GetMenuDirectory(gmodPath);
            var entryPath = Path.Combine(menuDir, "menu.lua");
            var backupPath = Path.Combine(menuDir, BackupFileName);
            var modulePath = Path.Combine(menuDir, MenuFileName);

            if (!File.Exists(entryPath))
            {
                return new OperationResult(
                    false,
                    "Файл garrysmod/lua/menu/menu.lua не найден.",
                    StatusSeverity.Error);
            }

            // Create original backup once before modifying menu.lua.
            if (!File.Exists(backupPath))
            {
                File.Copy(entryPath, backupPath, overwrite: false);
            }

            var accent = _themeService.ParseAccentColor(accentColorHex);
            var luaTemplate = LoadEmbeddedMenuScript();
            var luaContent = luaTemplate
                .Replace("{{ACCENT_R}}", accent.R.ToString())
                .Replace("{{ACCENT_G}}", accent.G.ToString())
                .Replace("{{ACCENT_B}}", accent.B.ToString());

            File.WriteAllText(modulePath, luaContent, Utf8NoBom);

            var entryContent = File.ReadAllText(entryPath, Utf8NoBom);
            if (!entryContent.Contains(StartMarker, StringComparison.Ordinal))
            {
                var block = $"\n{StartMarker}\ninclude( \"{MenuFileName}\" )\n{EndMarker}\n";
                File.WriteAllText(entryPath, entryContent.TrimEnd() + "\n" + block, Utf8NoBom);
            }

            return new OperationResult(
                true,
                "Встроенное Esc-меню TruthBullet установлено в garrysmod/lua/menu/ (бэкап создан).",
                StatusSeverity.Success);
        }
        catch (Exception ex)
        {
            return new OperationResult(
                false,
                $"Не удалось установить Esc-меню: {ex.Message}",
                StatusSeverity.Error);
        }
    }

    public OperationResult Uninstall(string gmodPath)
    {
        if (!_fileService.IsValidGModPath(gmodPath))
        {
            return new OperationResult(
                false,
                "Папка Garry's Mod не найдена.",
                StatusSeverity.Warning);
        }

        try
        {
            var menuDir = GetMenuDirectory(gmodPath);
            var entryPath = Path.Combine(menuDir, "menu.lua");
            var backupPath = Path.Combine(menuDir, BackupFileName);
            var modulePath = Path.Combine(menuDir, MenuFileName);

            if (File.Exists(modulePath))
            {
                File.Delete(modulePath);
            }

            var keepBackup = false;
            if (File.Exists(entryPath))
            {
                var content = File.ReadAllText(entryPath, Utf8NoBom);
                var cleaned = RemoveMarkedBlock(content);
                if (cleaned is not null)
                {
                    File.WriteAllText(entryPath, cleaned, Utf8NoBom);
                    keepBackup = cleaned.Contains("-- [TruthBullet-Workshop-Start]", StringComparison.Ordinal);
                }
                else if (File.Exists(backupPath))
                {
                    File.Copy(backupPath, entryPath, overwrite: true);
                }
            }

            if (!keepBackup && File.Exists(backupPath))
            {
                File.Delete(backupPath);
            }

            return new OperationResult(
                true,
                "Стандартное меню Garry's Mod восстановлено.",
                StatusSeverity.Success);
        }
        catch (Exception ex)
        {
            return new OperationResult(
                false,
                $"Не удалось вернуть стандартное меню: {ex.Message}",
                StatusSeverity.Error);
        }
    }

    private static string GetMenuDirectory(string gmodPath) =>
        Path.Combine(gmodPath.Trim(), "garrysmod", "lua", "menu");

    private static string LoadEmbeddedMenuScript()
    {
        using var stream = AssetLoader.Open(new Uri(MenuAssetUri));
        using var reader = new StreamReader(stream, Utf8NoBom);
        return reader.ReadToEnd();
    }

    private static string? RemoveMarkedBlock(string content)
    {
        var startIdx = content.IndexOf(StartMarker, StringComparison.Ordinal);
        if (startIdx < 0)
            return null;

        var endIdx = content.IndexOf(EndMarker, startIdx, StringComparison.Ordinal);
        if (endIdx < 0)
            return null;

        endIdx += EndMarker.Length;
        var before = content[..startIdx].TrimEnd('\r', '\n');
        var after = content[endIdx..].TrimStart('\r', '\n');

        return string.IsNullOrEmpty(after)
            ? before + "\n"
            : before + "\n" + after;
    }
}
