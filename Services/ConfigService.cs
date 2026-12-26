using System.Text.Encodings.Web;
using System.Text.Json;
using TruthBullet.Models;

namespace TruthBullet.Services;

public interface IConfigService
{
    string ConfigFilePath { get; }
    LauncherConfig LoadOrCreate(out string? warningMessage);
    OperationResult Save(LauncherConfig config);
}

public class ConfigService : IConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IGModFileService _fileService;
    private readonly object _saveLock = new();

    public ConfigService(IGModFileService fileService)
    {
        _fileService = fileService;

        var appDataRoot = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appDataRoot))
        {
            appDataRoot = AppContext.BaseDirectory;
        }

        ConfigFilePath = Path.Combine(appDataRoot, "TruthBullet", "config.json");
    }

    public string ConfigFilePath { get; }

    public LauncherConfig LoadOrCreate(out string? warningMessage)
    {
        warningMessage = null;

        if (!File.Exists(ConfigFilePath))
        {
            var defaultConfig = CreateDefaultConfig();
            var saveResult = Save(defaultConfig);
            if (!saveResult.Success)
            {
                warningMessage = $"Не удалось сохранить конфигурацию по умолчанию: {saveResult.Message}";
            }

            return defaultConfig;
        }

        try
        {
            var json = File.ReadAllText(ConfigFilePath);
            var config = JsonSerializer.Deserialize<LauncherConfig>(json, JsonOptions);

            if (config is null)
            {
                throw new JsonException("Файл конфигурации пуст.");
            }

            config.Servers ??= [];
            bool needsSave = false;

            // Automatically replace empty or legacy 127.0.0.1 placeholder lists with real Shinri Trial lobbies.
            if (config.Servers.Count == 0 ||
                config.Servers.All(s => s.Address.TrimStart().StartsWith("127.0.0.1", StringComparison.OrdinalIgnoreCase)))
            {
                config.Servers = CreateDefaultServers();
                needsSave = true;
            }

            if (string.IsNullOrWhiteSpace(config.GModPath))
            {
                config.GModPath = _fileService.DetectGModPath() ?? string.Empty;
            }

            config.LaunchArguments ??= LauncherConfig.DefaultLaunchArguments;
            if (string.Equals(config.LaunchArguments.Trim(), "+clientport 27006 -novid -condebug", StringComparison.OrdinalIgnoreCase))
            {
                config.LaunchArguments = LauncherConfig.DefaultLaunchArguments;
                needsSave = true;
            }
            config.ServerListUrl = string.IsNullOrWhiteSpace(config.ServerListUrl)
                ? LauncherConfig.DefaultServerListUrl
                : config.ServerListUrl.Trim();
            config.AccentColorHex = NormalizeHexColor(config.AccentColorHex, LauncherConfig.DefaultAccentColorHex);
            config.SurfaceContrast = Math.Clamp(config.SurfaceContrast, 0.0, 1.0);
            config.WindowBackgroundOpacity = Math.Clamp(config.WindowBackgroundOpacity, 0.35, 1.0);
            config.PanelOpacity = Math.Clamp(config.PanelOpacity, 0.25, 0.95);
            config.CornerRadius = Math.Clamp(config.CornerRadius, 0.0, 16.0);
            config.UiSoundVolume = Math.Clamp(config.UiSoundVolume, 0.0, 1.0);
            config.BackgroundImagePath ??= string.Empty;
            config.BackgroundOverlayOpacity = Math.Clamp(config.BackgroundOverlayOpacity, 0.0, 0.90);
            if (string.IsNullOrWhiteSpace(config.WorkshopCollectionInput))
            {
                config.WorkshopCollectionInput = LauncherConfig.DefaultWorkshopCollectionUrl;
                needsSave = true;
            }
            else
            {
                config.WorkshopCollectionInput = config.WorkshopCollectionInput.Trim();
            }
            config.CachedWorkshopAddonIds ??= [];
            config.DiscordAppId = (config.DiscordAppId ?? string.Empty).Trim();
            config.DiscordLargeImageKey = string.IsNullOrWhiteSpace(config.DiscordLargeImageKey)
                ? LauncherConfig.DefaultDiscordLargeImageKey
                : config.DiscordLargeImageKey.Trim();

            config.GameSettings ??= new GModGameSettings();

            if (config.ConfigVersion < LauncherConfig.CurrentConfigVersion)
            {
                config.GameSettings.ApplyGameConfig = false;
                config.GameSettings.MulticoreOptimization = false;
                config.GameSettings.VSync = true;
                config.ConfigVersion = LauncherConfig.CurrentConfigVersion;
                needsSave = true;
            }
            config.GameSettings.MouseSensitivity = Math.Clamp(config.GameSettings.MouseSensitivity, 0.2, 10.0);
            config.GameSettings.WindowModeIndex = Math.Clamp(config.GameSettings.WindowModeIndex, 0, 3);
            config.GameSettings.FpsLimitIndex = Math.Clamp(config.GameSettings.FpsLimitIndex, 0, 4);
            config.GameSettings.TextureQualityIndex = Math.Clamp(config.GameSettings.TextureQualityIndex, 0, 3);
            config.GameSettings.FilteringIndex = Math.Clamp(config.GameSettings.FilteringIndex, 0, 5);
            config.GameSettings.AntialiasingIndex = Math.Clamp(config.GameSettings.AntialiasingIndex, 0, 3);
            config.GameSettings.ModelQualityIndex = Math.Clamp(config.GameSettings.ModelQualityIndex, 0, 2);
            config.GameSettings.ShadowQualityIndex = Math.Clamp(config.GameSettings.ShadowQualityIndex, 0, 1);
            config.GameSettings.ShaderQualityIndex = Math.Clamp(config.GameSettings.ShaderQualityIndex, 0, 2);
            config.GameSettings.WaterReflectionsIndex = Math.Clamp(config.GameSettings.WaterReflectionsIndex, 0, 1);
            config.GameSettings.BindForward = (config.GameSettings.BindForward ?? string.Empty).Trim();
            config.GameSettings.BindBack = (config.GameSettings.BindBack ?? string.Empty).Trim();
            config.GameSettings.BindLeft = (config.GameSettings.BindLeft ?? string.Empty).Trim();
            config.GameSettings.BindRight = (config.GameSettings.BindRight ?? string.Empty).Trim();
            config.GameSettings.BindJump = (config.GameSettings.BindJump ?? string.Empty).Trim();
            config.GameSettings.BindDuck = (config.GameSettings.BindDuck ?? string.Empty).Trim();
            config.GameSettings.BindUse = (config.GameSettings.BindUse ?? string.Empty).Trim();
            config.GameSettings.BindVoice = (config.GameSettings.BindVoice ?? string.Empty).Trim();

            if (needsSave)
            {
                Save(config);
            }

            return config;
        }
        catch (Exception ex)
        {
            TryBackupCorruptConfig();
            warningMessage = $"Не удалось прочитать config.json ({ex.Message}). Загружены настройки по умолчанию.";

            var fallback = CreateDefaultConfig();
            Save(fallback);
            return fallback;
        }
    }

    public OperationResult Save(LauncherConfig config)
    {
        lock (_saveLock)
        {
            try
            {
                var directory = Path.GetDirectoryName(ConfigFilePath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var json = JsonSerializer.Serialize(config, JsonOptions);
                var tempPath = ConfigFilePath + ".tmp";
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, ConfigFilePath, overwrite: true);

                return new OperationResult(true, "Настройки сохранены в config.json.", StatusSeverity.Success);
            }
            catch (Exception ex)
            {
                return new OperationResult(false, $"Ошибка сохранения config.json: {ex.Message}", StatusSeverity.Error);
            }
        }
    }

    public static List<ServerEntry> CreateDefaultServers()
    {
        return
        [
            new ServerEntry { Name = "Лобби #1", Address = "186.246.32.32:28015", Category = "Лобби" },
            new ServerEntry { Name = "Лобби #2", Address = "186.246.32.31:28015", Category = "Лобби" },
            new ServerEntry { Name = "Лобби #3", Address = "186.246.32.32:28016", Category = "Лобби" },
            new ServerEntry { Name = "Лобби #4", Address = "186.246.32.31:28016", Category = "Лобби" },
            new ServerEntry { Name = "Лобби #5", Address = "186.246.32.32:28017", Category = "Лобби" },
            new ServerEntry { Name = "Лобби #6", Address = "186.246.32.31:28017", Category = "Лобби" },
            new ServerEntry { Name = "Лобби #7", Address = "186.246.32.32:28018", Category = "Лобби" },
            new ServerEntry { Name = "Лобби #8", Address = "186.246.32.31:28018", Category = "Лобби" },
            new ServerEntry { Name = "Лобби #9", Address = "186.246.32.32:28019", Category = "Лобби" },
            new ServerEntry { Name = "Лобби #10", Address = "186.246.32.31:28019", Category = "Лобби" }
        ];
    }

    private LauncherConfig CreateDefaultConfig()
    {
        return new LauncherConfig
        {
            ConfigVersion = LauncherConfig.CurrentConfigVersion,
            GModPath = _fileService.DetectGModPath() ?? string.Empty,
            LaunchArguments = LauncherConfig.DefaultLaunchArguments,
            ServerListUrl = LauncherConfig.DefaultServerListUrl,
            WorkshopCollectionInput = LauncherConfig.DefaultWorkshopCollectionUrl,
            Servers = CreateDefaultServers()
        };
    }

    private static string NormalizeHexColor(string? raw, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(raw) && Avalonia.Media.Color.TryParse(raw.Trim(), out var parsed))
        {
            return $"#{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}";
        }

        return fallback;
    }

    private void TryBackupCorruptConfig()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                var backupPath = ConfigFilePath + ".bak";
                File.Copy(ConfigFilePath, backupPath, overwrite: true);
            }
        }
        catch
        {
            // Best-effort backup only.
        }
    }
}
