using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TruthBullet.Models;
using TruthBullet.Services;

namespace TruthBullet.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly IGModFileService _fileService;
    private readonly ISteamLauncherService _steamLauncherService;
    private readonly IConfigService _configService;
    private readonly IThemeService _themeService;
    private readonly IUiSoundService _soundService;
    private readonly IDiscordPresenceService _discordPresenceService;

    private LauncherConfig _config;
    private string? _loadedBackgroundPath;
    private AnimatedBackground? _animatedBackground;
    private DispatcherTimer? _gifTimer;
    private int _gifFrameIndex;
    private bool _isInitializing = true;
    private bool _hasPendingConfigSave;
    private readonly object _autoSaveLock = new();
    private CancellationTokenSource? _autoSaveCts;

    [ObservableProperty]
    private ViewModelBase _currentPage;

    [ObservableProperty]
    private bool _isServersTab = true;

    [ObservableProperty]
    private bool _isToolsTab;

    [ObservableProperty]
    private bool _isSettingsTab;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyOverlayOpen))]
    private bool _isSettingsOverlayOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyOverlayOpen))]
    private bool _isHubOverlayOpen;

    [ObservableProperty]
    private bool _isGModReady;

    [ObservableProperty]
    private string _gModStatusLabel = "GMod не найден";

    [ObservableProperty]
    private string _onlineCounterText = "0";

    [ObservableProperty]
    private string _onlineCounterLabel = "серв.";

    [ObservableProperty]
    private string _statusMessage = "Готов к запуску.";

    [ObservableProperty]
    private bool _hasStatusToast;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusError))]
    [NotifyPropertyChangedFor(nameof(IsStatusWarning))]
    [NotifyPropertyChangedFor(nameof(IsStatusSuccess))]
    private StatusSeverity _statusSeverity = StatusSeverity.Info;

    [ObservableProperty]
    private Bitmap? _backgroundBitmap;

    [ObservableProperty]
    private bool _hasCustomBackground;

    [ObservableProperty]
    private double _backgroundOverlayOpacity = LauncherConfig.DefaultBackgroundOverlayOpacity;

    [ObservableProperty]
    private double _windowBackgroundOpacity = LauncherConfig.DefaultWindowBackgroundOpacity;

    [ObservableProperty]
    private string _accentHexDisplay = LauncherConfig.DefaultAccentColorHex;

    public MainWindowViewModel(
        IGModFileService fileService,
        ISteamLauncherService steamLauncherService,
        IConfigService configService,
        IServerListService serverListService,
        IPlatformUiService platformUiService,
        IThemeService themeService,
        IGModMenuService menuService,
        IWorkshopService workshopService,
        IDiscordPresenceService discordPresenceService,
        IUiSoundService soundService)
    {
        _fileService = fileService;
        _steamLauncherService = steamLauncherService;
        _configService = configService;
        _themeService = themeService;
        _soundService = soundService;
        _discordPresenceService = discordPresenceService;

        ServersPage = new ServersViewModel(
            steamLauncherService,
            fileService,
            menuService,
            serverListService,
            platformUiService,
            SetStatus,
            UpdateOnlineCounter);
        ToolsPage = new ToolsViewModel(
            fileService,
            menuService,
            workshopService,
            steamLauncherService,
            SetStatus,
            OnEscMenuStateChanged,
            OnWorkshopConfigChanged);
        SettingsPage = new SettingsViewModel(
            fileService,
            configService,
            platformUiService,
            themeService,
            soundService,
            steamLauncherService,
            discordPresenceService,
            ApplyConfig,
            ApplyAppearancePreview,
            SetStatus,
            OnSoundSettingsChanged,
            OnGameSettingsChanged,
            OnDiscordSettingsChanged,
            OnDirectConnectChanged,
            OnSystemPathsChanged,
            CloseOverlays);

        _config = configService.LoadOrCreate(out var warningMessage);
        _currentPage = ServersPage;
        ApplyConfig(_config);

        // Refresh installed in-game Esc menu so fixes/accent sync immediately without manual reinstall.
        if ((_config.SyncInGameEscMenu || menuService.IsInstalled(_config.GModPath)) &&
            fileService.IsValidGModPath(_config.GModPath))
        {
            menuService.InstallOrUpdate(_config.GModPath, _config.AccentColorHex);
        }

        // Refresh Workshop auto-mount Lua module if enabled with cached addon IDs.
        if (_config.AutoMountWorkshop &&
            _config.CachedWorkshopAddonIds.Count > 0 &&
            fileService.IsValidGModPath(_config.GModPath))
        {
            var colId = workshopService.ExtractCollectionId(_config.WorkshopCollectionInput) ?? string.Empty;
            workshopService.SyncAutoMountLua(_config.GModPath, colId, _config.CachedWorkshopAddonIds, enabled: true);
        }

        _isInitializing = false;

        if (!string.IsNullOrWhiteSpace(warningMessage))
        {
            SetStatus(warningMessage, StatusSeverity.Warning);
        }
        else if (!IsGModReady)
        {
            SetStatus("Garry's Mod не найден. Укажите путь в настройках (шестерёнка).", StatusSeverity.Warning);
        }
        else
        {
            HasStatusToast = false;
        }

        // Auto-query Shinri Trial lobbies via UDP A2S_INFO on startup.
        _ = ServersPage.RefreshServersCommand.ExecuteAsync(null);

        // Silently load configured Steam Workshop collection in the background.
        if (!string.IsNullOrWhiteSpace(_config.WorkshopCollectionInput))
        {
            _ = ToolsPage.RefreshWorkshopSilentlyAsync();
        }
    }

    public ServersViewModel ServersPage { get; }
    public ToolsViewModel ToolsPage { get; }
    public SettingsViewModel SettingsPage { get; }

    public bool IsAnyOverlayOpen => IsSettingsOverlayOpen || IsHubOverlayOpen;
    public bool IsStatusError => StatusSeverity == StatusSeverity.Error;
    public bool IsStatusWarning => StatusSeverity == StatusSeverity.Warning;
    public bool IsStatusSuccess => StatusSeverity == StatusSeverity.Success;

    public void FlushPendingConfigSave()
    {
        bool shouldSave;
        lock (_autoSaveLock)
        {
            _autoSaveCts?.Cancel();
            _autoSaveCts?.Dispose();
            _autoSaveCts = null;

            shouldSave = _hasPendingConfigSave;
            _hasPendingConfigSave = false;
        }

        if (shouldSave)
        {
            _configService.Save(_config);
        }
    }

    [RelayCommand]
    private void SelectServersTab()
    {
        IsServersTab = true;
        IsToolsTab = false;
        IsSettingsTab = false;
        CurrentPage = ServersPage;
        IsSettingsOverlayOpen = false;
        IsHubOverlayOpen = true;
    }

    [RelayCommand]
    private void SelectToolsTab()
    {
        IsServersTab = false;
        IsToolsTab = true;
        IsSettingsTab = false;
        CurrentPage = ToolsPage;
        IsSettingsOverlayOpen = false;
        IsHubOverlayOpen = true;
        _ = ToolsPage.RefreshCacheSizeCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void SelectSettingsTab()
    {
        IsServersTab = false;
        IsToolsTab = false;
        IsSettingsTab = true;
        CurrentPage = SettingsPage;
        IsHubOverlayOpen = false;
        IsSettingsOverlayOpen = true;
    }

    [RelayCommand]
    private void ToggleSettingsOverlay()
    {
        if (IsSettingsOverlayOpen)
        {
            IsSettingsOverlayOpen = false;
        }
        else
        {
            SelectSettingsTab();
        }
    }

    [RelayCommand]
    private void OpenServersOverlay() => SelectServersTab();

    [RelayCommand]
    private void OpenToolsOverlay() => SelectToolsTab();

    [RelayCommand]
    private void CloseOverlays()
    {
        IsSettingsOverlayOpen = false;
        IsHubOverlayOpen = false;
    }

    [RelayCommand]
    private void DismissStatus()
    {
        HasStatusToast = false;
    }

    [RelayCommand]
    private void LaunchWithoutParams()
    {
        var result = _steamLauncherService.LaunchWithoutParameters();
        SetStatus(result.Message, result.Severity);
    }

    [RelayCommand]
    private void OpenGModFolder()
    {
        var result = _fileService.OpenGModFolder(_config.GModPath);
        SetStatus(result.Message, result.Severity);
    }

    [RelayCommand]
    private void OpenGitHub()
    {
        var result = _steamLauncherService.OpenUrlInBrowser("https://github.com/luewy/TruthBullet");
        SetStatus(result.Message, result.Severity);
    }

    [RelayCommand]
    private void OpenShinriSite()
    {
        var result = _steamLauncherService.OpenUrlInBrowser("https://shinri-trial.ru/");
        SetStatus(result.Message, result.Severity);
    }

    [RelayCommand]
    private void RefreshConsoleLogQuick()
    {
        ServersPage.RefreshConsoleLogCommand.Execute(null);
    }

    private void ApplyConfig(LauncherConfig config)
    {
        _config = config;
        _hasPendingConfigSave = false;
        IsGModReady = _fileService.IsValidGModPath(config.GModPath);
        GModStatusLabel = IsGModReady ? "GMod обнаружен" : "GMod не найден";

        ApplyAppearanceCore(
            new AppearanceSettings(
                config.AccentColorHex,
                config.SurfaceContrast,
                config.WindowBackgroundOpacity,
                config.PanelOpacity,
                config.CornerRadius,
                config.IsLightTheme),
            config.BackgroundImagePath,
            config.BackgroundOverlayOpacity);

        _soundService.Configure(config.UiSoundsEnabled, config.UiSoundVolume);
        _discordPresenceService.Configure(
            config.DiscordRpcEnabled,
            config.DiscordAppId,
            config.DiscordLargeImageKey,
            config.GModPath,
            config.Servers);

        ServersPage.ReloadFromConfig(config);
        ToolsPage.ReloadFromConfig(config);
        SettingsPage.LoadFromConfig(config);

        UpdateOnlineCounter();
    }

    private void OnSoundSettingsChanged(bool enabled, double volume)
    {
        _config.UiSoundsEnabled = enabled;
        _config.UiSoundVolume = Math.Clamp(volume, 0.0, 1.0);
        ScheduleAutoSave();
    }

    private void OnGameSettingsChanged(GModGameSettings gameSettings)
    {
        _config.GameSettings = gameSettings;
        ServersPage.UpdateGameSettings(gameSettings);

        if (!gameSettings.ApplyGameConfig && _fileService.IsValidGModPath(_config.GModPath))
        {
            var gmodPath = _config.GModPath;
            _ = Task.Run(() => _fileService.SyncAutoExecConfig(gmodPath, enabled: false));
        }

        ScheduleAutoSave();
    }

    private void OnSystemPathsChanged(string gmodPath, string launchArgs)
    {
        _config.GModPath = (gmodPath ?? string.Empty).Trim();
        _config.LaunchArguments = (launchArgs ?? string.Empty).Trim();

        IsGModReady = _fileService.IsValidGModPath(_config.GModPath);
        GModStatusLabel = IsGModReady ? "GMod обнаружен" : "GMod не найден";

        ServersPage.UpdateSystemPaths(_config.GModPath, _config.LaunchArguments);
        ToolsPage.UpdateGModPath(_config.GModPath);

        _discordPresenceService.Configure(
            _config.DiscordRpcEnabled,
            _config.DiscordAppId,
            _config.DiscordLargeImageKey,
            _config.GModPath,
            ServersPage.Servers.Count > 0 ? ServersPage.Servers.ToList() : _config.Servers);

        UpdateOnlineCounter();
        ScheduleAutoSave();
    }

    private void OnEscMenuStateChanged(bool installed)
    {
        _config.SyncInGameEscMenu = installed;
        ServersPage.UpdateEscMenuSync(installed, _config.AccentColorHex);
        ScheduleAutoSave();
    }

    private void OnDirectConnectChanged(bool enabled)
    {
        _config.UseDirectSteamConnect = enabled;
        ServersPage.UpdateDirectSteamConnect(enabled);
        ScheduleAutoSave();
    }

    private void OnWorkshopConfigChanged(string collectionInput, bool autoMount, List<string> cachedAddonIds)
    {
        _config.WorkshopCollectionInput = (collectionInput ?? string.Empty).Trim();
        _config.AutoMountWorkshop = autoMount;
        _config.CachedWorkshopAddonIds = cachedAddonIds ?? [];
        ScheduleAutoSave();
    }

    private void OnDiscordSettingsChanged(bool enabled, string appId, string largeImageKey)
    {
        _config.DiscordRpcEnabled = enabled;
        _config.DiscordAppId = appId;
        _config.DiscordLargeImageKey = string.IsNullOrWhiteSpace(largeImageKey)
            ? LauncherConfig.DefaultDiscordLargeImageKey
            : largeImageKey;

        _discordPresenceService.Configure(
            _config.DiscordRpcEnabled,
            _config.DiscordAppId,
            _config.DiscordLargeImageKey,
            _config.GModPath,
            ServersPage.Servers.Count > 0 ? ServersPage.Servers.ToList() : _config.Servers);

        ScheduleAutoSave();
    }

    private void UpdateOnlineCounter()
    {
        if (ServersPage.Servers.Count > 0)
        {
            _discordPresenceService.UpdateKnownServers(ServersPage.Servers.ToList());
        }

        if (ServersPage.TotalMaxPlayers > 0 && ServersPage.HasLiveQueryData)
        {
            OnlineCounterText = ServersPage.TotalPlayersOnline.ToString();
            OnlineCounterLabel = "онлайн";
        }
        else
        {
            OnlineCounterText = ServersPage.Servers.Count.ToString();
            OnlineCounterLabel = IsGModReady ? "лобби" : "GMod ?";
        }
    }

    private void ApplyAppearancePreview(AppearanceSettings settings, string backgroundPath, double overlayOpacity)
    {
        ApplyAppearanceCore(settings, backgroundPath, overlayOpacity);

        if (_isInitializing)
            return;

        _config.AccentColorHex = settings.AccentColorHex;
        _config.IsLightTheme = settings.IsLightTheme;
        _config.SurfaceContrast = Math.Clamp(settings.SurfaceContrast, 0.0, 1.0);
        _config.WindowBackgroundOpacity = Math.Clamp(settings.WindowBackgroundOpacity, 0.35, 1.0);
        _config.PanelOpacity = Math.Clamp(settings.PanelOpacity, 0.25, 0.95);
        _config.CornerRadius = Math.Round(Math.Clamp(settings.CornerRadius, 0.0, 16.0));
        _config.BackgroundImagePath = (backgroundPath ?? string.Empty).Trim();
        _config.BackgroundOverlayOpacity = Math.Clamp(overlayOpacity, 0.0, 0.90);

        ToolsPage.UpdateAccentColor(settings.AccentColorHex);
        ServersPage.UpdateEscMenuSync(_config.SyncInGameEscMenu, settings.AccentColorHex);

        ScheduleAutoSave();
    }

    public void DisposeBackgroundAnimation()
    {
        if (_gifTimer is not null)
        {
            _gifTimer.Stop();
            _gifTimer.Tick -= OnGifTimerTick;
            _gifTimer = null;
        }

        _animatedBackground?.Dispose();
        _animatedBackground = null;
    }

    private void OnGifTimerTick(object? sender, EventArgs e)
    {
        if (_animatedBackground is null || _animatedBackground.Frames.Count <= 1 || _gifTimer is null)
            return;

        _gifFrameIndex = (_gifFrameIndex + 1) % _animatedBackground.Frames.Count;
        var frame = _animatedBackground.Frames[_gifFrameIndex];
        BackgroundBitmap = frame.Bitmap;
        _gifTimer.Interval = frame.Delay;
    }

    private void ApplyAppearanceCore(AppearanceSettings settings, string backgroundPath, double overlayOpacity)
    {
        _themeService.ApplyAppearance(settings);
        AccentHexDisplay = settings.AccentColorHex;
        WindowBackgroundOpacity = Math.Clamp(settings.WindowBackgroundOpacity, 0.35, 1.0);
        BackgroundOverlayOpacity = Math.Clamp(overlayOpacity, 0.0, 0.90);

        var trimmedPath = (backgroundPath ?? string.Empty).Trim();
        if (!string.Equals(_loadedBackgroundPath, trimmedPath, StringComparison.OrdinalIgnoreCase))
        {
            _loadedBackgroundPath = trimmedPath;
            var oldBitmap = _animatedBackground is null ? BackgroundBitmap : null;
            DisposeBackgroundAnimation();

            Bitmap? loaded = null;
            if (string.IsNullOrEmpty(trimmedPath))
            {
                loaded = _themeService.LoadDefaultBackgroundBitmap();
            }
            else if (trimmedPath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
            {
                var anim = AnimatedGifDecoder.TryLoad(trimmedPath);
                if (anim is not null)
                {
                    _animatedBackground = anim;
                    _gifFrameIndex = 0;
                    loaded = anim.Frames[0].Bitmap;

                    _gifTimer = new DispatcherTimer
                    {
                        Interval = anim.Frames[0].Delay
                    };
                    _gifTimer.Tick += OnGifTimerTick;
                    _gifTimer.Start();
                }
            }

            if (loaded is null && !string.IsNullOrEmpty(trimmedPath))
            {
                loaded = _themeService.LoadBackgroundBitmap(trimmedPath, out var error);
                if (loaded is null)
                {
                    loaded = _themeService.LoadDefaultBackgroundBitmap();
                    if (!string.IsNullOrWhiteSpace(error))
                    {
                        SetStatus(error, StatusSeverity.Error);
                    }
                }
            }

            BackgroundBitmap = loaded;
            HasCustomBackground = loaded is not null;

            oldBitmap?.Dispose();
        }
    }

    private void ScheduleAutoSave()
    {
        CancellationTokenSource cts;
        lock (_autoSaveLock)
        {
            _hasPendingConfigSave = true;

            _autoSaveCts?.Cancel();
            _autoSaveCts?.Dispose();
            cts = new CancellationTokenSource();
            _autoSaveCts = cts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(300, cts.Token).ConfigureAwait(false);
                bool shouldSave = false;
                lock (_autoSaveLock)
                {
                    if (!cts.IsCancellationRequested && _hasPendingConfigSave)
                    {
                        _hasPendingConfigSave = false;
                        shouldSave = true;
                    }
                }

                if (shouldSave)
                {
                    _configService.Save(_config);
                }
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer change or immediate flush on exit.
            }
        });
    }

    private void SetStatus(string message, StatusSeverity severity)
    {
        StatusMessage = message;
        StatusSeverity = severity;
        HasStatusToast = !string.IsNullOrWhiteSpace(message) && severity == StatusSeverity.Error;
    }
}
