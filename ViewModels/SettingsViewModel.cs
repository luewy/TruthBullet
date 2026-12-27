using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TruthBullet.Models;
using TruthBullet.Services;

namespace TruthBullet.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private static readonly string[] WindowModeLabels = ["Не менять", "Полный экран", "Без рамки", "В окне"];
    private static readonly string[] FpsLimitLabels = ["Без лимита", "60 FPS", "120 FPS", "144 FPS", "240 FPS"];
    private static readonly string[] TextureQualityLabels = ["Низкое", "Среднее", "Высокое", "Очень высокое"];
    private static readonly string[] FilteringLabels = ["Билинейная", "Трилинейная", "Анизотропная 2×", "Анизотропная 4×", "Анизотропная 8×", "Анизотропная 16×"];
    private static readonly string[] AntialiasingLabels = ["Выключено", "2× MSAA", "4× MSAA", "8× MSAA"];
    private static readonly string[] ModelQualityLabels = ["Низкое", "Среднее", "Высокое"];
    private static readonly string[] ShadowQualityLabels = ["Низкое", "Высокое"];
    private static readonly string[] ShaderQualityLabels = ["Низкое", "Среднее", "Высокое"];
    private static readonly string[] WaterLabels = ["Простые", "Полные"];

    private readonly IGModFileService _fileService;
    private readonly IConfigService _configService;
    private readonly IPlatformUiService _platformUiService;
    private readonly IThemeService _themeService;
    private readonly IUiSoundService _soundService;
    private readonly ISteamLauncherService _steamLauncherService;
    private readonly IDiscordPresenceService _discordPresenceService;
    private readonly Action<LauncherConfig> _onConfigSaved;
    private readonly Action<AppearanceSettings, string, double> _onAppearanceChanged;
    private readonly Action<string, StatusSeverity> _setStatus;
    private readonly Action<bool, double>? _onSoundChanged;
    private readonly Action<GModGameSettings>? _onGameSettingsChanged;
    private readonly Action<bool, string, string>? _onDiscordChanged;
    private readonly Action<bool>? _onDirectConnectChanged;
    private readonly Action<string, string>? _onSystemPathsChanged;
    private readonly Action? _closeOverlay;

    private LauncherConfig _currentConfig = new();
    private bool _suppressCallbacks;

    // Navigation (0=Оформление, 1=Звук, 2=Графика, 3=Управление, 4=Система)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAppearanceSection))]
    [NotifyPropertyChangedFor(nameof(IsSoundSection))]
    [NotifyPropertyChangedFor(nameof(IsGraphicsSection))]
    [NotifyPropertyChangedFor(nameof(IsControlsSection))]
    [NotifyPropertyChangedFor(nameof(IsSystemSection))]
    [NotifyPropertyChangedFor(nameof(ActiveSectionName))]
    private int _activeSectionIndex;

    [ObservableProperty]
    private string _activeDescriptionTitle = "Акцентный цвет";

    [ObservableProperty]
    private string _activeDescriptionBody = "Определяет цвет главной кнопки «Играть», индикаторов и подсветки элементов интерфейса.";

    // System & Paths
    [ObservableProperty] private string _gModPath = string.Empty;
    [ObservableProperty] private string _launchArguments = LauncherConfig.DefaultLaunchArguments;
    [ObservableProperty] private string _configFilePath = string.Empty;
    [ObservableProperty] private bool _isPathValid;
    [ObservableProperty] private string _pathValidationText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseDirectSteamConnectText))]
    private bool _useDirectSteamConnect;

    // Discord Rich Presence
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DiscordRpcEnabledText))]
    private bool _discordRpcEnabled = true;

    [ObservableProperty] private string _discordAppId = string.Empty;
    [ObservableProperty] private string _discordLargeImageKey = LauncherConfig.DefaultDiscordLargeImageKey;
    [ObservableProperty] private string _discordStatusText = "Отключено";

    // Appearance
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLightThemeText))]
    private bool _isLightTheme;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccentColorHex))]
    private Color _accentColor = Color.Parse(LauncherConfig.DefaultAccentColorHex);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SurfaceContrastPercentText))]
    private double _surfaceContrast = LauncherConfig.DefaultSurfaceContrast;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowOpacityPercentText))]
    private double _windowBackgroundOpacity = LauncherConfig.DefaultWindowBackgroundOpacity;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PanelOpacityPercentText))]
    private double _panelOpacity = LauncherConfig.DefaultPanelOpacity;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CornerRadiusDisplayText))]
    private double _cornerRadiusValue = LauncherConfig.DefaultCornerRadius;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackgroundFileDisplay))]
    [NotifyPropertyChangedFor(nameof(HasBackgroundPath))]
    private string _backgroundImagePath = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverlayPercentText))]
    private double _backgroundOverlayOpacity = LauncherConfig.DefaultBackgroundOverlayOpacity;

    // Sound
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UiSoundsEnabledText))]
    private bool _uiSoundsEnabled = LauncherConfig.DefaultUiSoundsEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UiSoundVolumePercentText))]
    private double _uiSoundVolume = LauncherConfig.DefaultUiSoundVolume;

    // GMod Graphics & Optimization
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApplyGameConfigText))]
    private bool _applyGameConfig = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MulticoreOptimizationText))]
    private bool _multicoreOptimization = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VSyncText))]
    private bool _vSync = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowModeText))]
    [NotifyPropertyChangedFor(nameof(IsWindowMode0))]
    [NotifyPropertyChangedFor(nameof(IsWindowMode1))]
    [NotifyPropertyChangedFor(nameof(IsWindowMode2))]
    [NotifyPropertyChangedFor(nameof(IsWindowMode3))]
    private int _windowModeIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FpsLimitText))]
    [NotifyPropertyChangedFor(nameof(IsFps0))]
    [NotifyPropertyChangedFor(nameof(IsFps1))]
    [NotifyPropertyChangedFor(nameof(IsFps2))]
    [NotifyPropertyChangedFor(nameof(IsFps3))]
    [NotifyPropertyChangedFor(nameof(IsFps4))]
    private int _fpsLimitIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MotionBlurText))]
    private bool _motionBlur;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextureQualityText))]
    [NotifyPropertyChangedFor(nameof(IsTex0))]
    [NotifyPropertyChangedFor(nameof(IsTex1))]
    [NotifyPropertyChangedFor(nameof(IsTex2))]
    [NotifyPropertyChangedFor(nameof(IsTex3))]
    private int _textureQualityIndex = 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilteringText))]
    [NotifyPropertyChangedFor(nameof(IsFilt0))]
    [NotifyPropertyChangedFor(nameof(IsFilt1))]
    [NotifyPropertyChangedFor(nameof(IsFilt2))]
    [NotifyPropertyChangedFor(nameof(IsFilt3))]
    [NotifyPropertyChangedFor(nameof(IsFilt4))]
    [NotifyPropertyChangedFor(nameof(IsFilt5))]
    private int _filteringIndex = 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AntialiasingText))]
    [NotifyPropertyChangedFor(nameof(IsMsaa0))]
    [NotifyPropertyChangedFor(nameof(IsMsaa1))]
    [NotifyPropertyChangedFor(nameof(IsMsaa2))]
    [NotifyPropertyChangedFor(nameof(IsMsaa3))]
    private int _antialiasingIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModelQualityText))]
    [NotifyPropertyChangedFor(nameof(IsModel0))]
    [NotifyPropertyChangedFor(nameof(IsModel1))]
    [NotifyPropertyChangedFor(nameof(IsModel2))]
    private int _modelQualityIndex = 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShadowQualityText))]
    [NotifyPropertyChangedFor(nameof(IsShadow0))]
    [NotifyPropertyChangedFor(nameof(IsShadow1))]
    private int _shadowQualityIndex = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShaderQualityText))]
    [NotifyPropertyChangedFor(nameof(IsShader0))]
    [NotifyPropertyChangedFor(nameof(IsShader1))]
    [NotifyPropertyChangedFor(nameof(IsShader2))]
    private int _shaderQualityIndex = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WaterReflectionsText))]
    [NotifyPropertyChangedFor(nameof(IsWater0))]
    [NotifyPropertyChangedFor(nameof(IsWater1))]
    private int _waterReflectionsIndex;

    // Controls: Mouse & Keybinds
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MouseSensitivityText))]
    private double _mouseSensitivity = 2.0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InvertMouseText))]
    private bool _invertMouse;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MouseFilterText))]
    private bool _mouseFilter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RawMouseInputText))]
    private bool _rawMouseInput = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MouseAccelerationText))]
    private bool _mouseAcceleration;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCapturingBind))]
    [NotifyPropertyChangedFor(nameof(BindForwardDisplay))]
    [NotifyPropertyChangedFor(nameof(BindBackDisplay))]
    [NotifyPropertyChangedFor(nameof(BindLeftDisplay))]
    [NotifyPropertyChangedFor(nameof(BindRightDisplay))]
    [NotifyPropertyChangedFor(nameof(BindJumpDisplay))]
    [NotifyPropertyChangedFor(nameof(BindDuckDisplay))]
    [NotifyPropertyChangedFor(nameof(BindUseDisplay))]
    [NotifyPropertyChangedFor(nameof(BindVoiceDisplay))]
    private string? _capturingBindId;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(BindForwardDisplay))] private string _bindForward = "w";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(BindBackDisplay))] private string _bindBack = "s";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(BindLeftDisplay))] private string _bindLeft = "a";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(BindRightDisplay))] private string _bindRight = "d";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(BindJumpDisplay))] private string _bindJump = "space";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(BindDuckDisplay))] private string _bindDuck = "ctrl";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(BindUseDisplay))] private string _bindUse = "e";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(BindVoiceDisplay))] private string _bindVoice = "x";

    [ObservableProperty] private string _configPreviewText = string.Empty;

    public SettingsViewModel(
        IGModFileService fileService,
        IConfigService configService,
        IPlatformUiService platformUiService,
        IThemeService themeService,
        IUiSoundService soundService,
        ISteamLauncherService steamLauncherService,
        IDiscordPresenceService discordPresenceService,
        Action<LauncherConfig> onConfigSaved,
        Action<AppearanceSettings, string, double> onAppearanceChanged,
        Action<string, StatusSeverity> setStatus,
        Action<bool, double>? onSoundChanged = null,
        Action<GModGameSettings>? onGameSettingsChanged = null,
        Action<bool, string, string>? onDiscordChanged = null,
        Action<bool>? onDirectConnectChanged = null,
        Action<string, string>? onSystemPathsChanged = null,
        Action? closeOverlay = null)
    {
        _fileService = fileService;
        _configService = configService;
        _platformUiService = platformUiService;
        _themeService = themeService;
        _soundService = soundService;
        _steamLauncherService = steamLauncherService;
        _discordPresenceService = discordPresenceService;
        _onConfigSaved = onConfigSaved;
        _onAppearanceChanged = onAppearanceChanged;
        _setStatus = setStatus;
        _onSoundChanged = onSoundChanged;
        _onGameSettingsChanged = onGameSettingsChanged;
        _onDiscordChanged = onDiscordChanged;
        _onDirectConnectChanged = onDirectConnectChanged;
        _onSystemPathsChanged = onSystemPathsChanged;
        _closeOverlay = closeOverlay;

        DiscordStatusText = _discordPresenceService.CurrentStatusText;
        _discordPresenceService.StatusChanged += status =>
            Avalonia.Threading.Dispatcher.UIThread.Post(() => DiscordStatusText = status);

        ConfigFilePath = configService.ConfigFilePath;
        UpdateConfigPreview();
    }

    public bool IsAppearanceSection => ActiveSectionIndex == 0;
    public bool IsSoundSection => ActiveSectionIndex == 1;
    public bool IsGraphicsSection => ActiveSectionIndex == 2;
    public bool IsControlsSection => ActiveSectionIndex == 3;
    public bool IsSystemSection => ActiveSectionIndex == 4;
    public bool IsCapturingBind => !string.IsNullOrEmpty(CapturingBindId);

    public string ActiveSectionName => ActiveSectionIndex switch
    {
        0 => "Оформление",
        1 => "Звук",
        2 => "Графика",
        3 => "Управление",
        _ => "Система"
    };

    // Formatted displays
    public string AccentColorHex => _themeService.ToHex(AccentColor);
    public string IsLightThemeText => IsLightTheme ? "Светлая" : "Тёмная";
    public string SurfaceContrastPercentText => $"{Math.Round(SurfaceContrast * 100):0}%";
    public string WindowOpacityPercentText => $"{Math.Round(WindowBackgroundOpacity * 100):0}%";
    public string PanelOpacityPercentText => $"{Math.Round(PanelOpacity * 100):0}%";
    public string CornerRadiusDisplayText => $"{Math.Round(CornerRadiusValue):0} px";
    public string UiSoundVolumePercentText => $"{Math.Round(UiSoundVolume * 100):0}%";
    public string UiSoundsEnabledText => UiSoundsEnabled ? "Вкл." : "Выкл.";
    public string DiscordRpcEnabledText => DiscordRpcEnabled ? "Вкл." : "Выкл.";
    public string UseDirectSteamConnectText => UseDirectSteamConnect ? "Вкл." : "Выкл.";
    public bool HasBackgroundPath => !string.IsNullOrWhiteSpace(BackgroundImagePath);
    public string BackgroundFileDisplay => string.IsNullOrWhiteSpace(BackgroundImagePath)
        ? "Стандартный фон TruthBullet"
        : Path.GetFileName(BackgroundImagePath);
    public string OverlayPercentText => $"{Math.Round(BackgroundOverlayOpacity * 100):0}%";

    // GMod labels
    public string ApplyGameConfigText => ApplyGameConfig ? "Вкл." : "Выкл.";
    public string MulticoreOptimizationText => MulticoreOptimization ? "Вкл." : "Выкл.";
    public string VSyncText => VSync ? "Вкл." : "Выкл.";
    public string MouseSensitivityText => MouseSensitivity.ToString("0.00");
    public string InvertMouseText => InvertMouse ? "Вкл." : "Выкл.";
    public string MouseFilterText => MouseFilter ? "Вкл." : "Выкл.";
    public string RawMouseInputText => RawMouseInput ? "Вкл." : "Выкл.";
    public string MouseAccelerationText => MouseAcceleration ? "Вкл." : "Выкл.";
    public string MotionBlurText => MotionBlur ? "Вкл." : "Выкл.";
    public string WindowModeText => WindowModeLabels[Math.Clamp(WindowModeIndex, 0, WindowModeLabels.Length - 1)];
    public string FpsLimitText => FpsLimitLabels[Math.Clamp(FpsLimitIndex, 0, FpsLimitLabels.Length - 1)];
    public string TextureQualityText => TextureQualityLabels[Math.Clamp(TextureQualityIndex, 0, TextureQualityLabels.Length - 1)];
    public string FilteringText => FilteringLabels[Math.Clamp(FilteringIndex, 0, FilteringLabels.Length - 1)];
    public string AntialiasingText => AntialiasingLabels[Math.Clamp(AntialiasingIndex, 0, AntialiasingLabels.Length - 1)];
    public string ModelQualityText => ModelQualityLabels[Math.Clamp(ModelQualityIndex, 0, ModelQualityLabels.Length - 1)];
    public string ShadowQualityText => ShadowQualityLabels[Math.Clamp(ShadowQualityIndex, 0, ShadowQualityLabels.Length - 1)];
    public string ShaderQualityText => ShaderQualityLabels[Math.Clamp(ShaderQualityIndex, 0, ShaderQualityLabels.Length - 1)];
    public string WaterReflectionsText => WaterLabels[Math.Clamp(WaterReflectionsIndex, 0, WaterLabels.Length - 1)];

    // Bind displays
    public string BindForwardDisplay => FormatBindDisplay("forward", BindForward);
    public string BindBackDisplay => FormatBindDisplay("back", BindBack);
    public string BindLeftDisplay => FormatBindDisplay("left", BindLeft);
    public string BindRightDisplay => FormatBindDisplay("right", BindRight);
    public string BindJumpDisplay => FormatBindDisplay("jump", BindJump);
    public string BindDuckDisplay => FormatBindDisplay("duck", BindDuck);
    public string BindUseDisplay => FormatBindDisplay("use", BindUse);
    public string BindVoiceDisplay => FormatBindDisplay("voice", BindVoice);

    // Step indicator flags
    public bool IsWindowMode0 => WindowModeIndex == 0;
    public bool IsWindowMode1 => WindowModeIndex == 1;
    public bool IsWindowMode2 => WindowModeIndex == 2;
    public bool IsWindowMode3 => WindowModeIndex == 3;
    public bool IsFps0 => FpsLimitIndex == 0;
    public bool IsFps1 => FpsLimitIndex == 1;
    public bool IsFps2 => FpsLimitIndex == 2;
    public bool IsFps3 => FpsLimitIndex == 3;
    public bool IsFps4 => FpsLimitIndex == 4;
    public bool IsTex0 => TextureQualityIndex == 0;
    public bool IsTex1 => TextureQualityIndex == 1;
    public bool IsTex2 => TextureQualityIndex == 2;
    public bool IsTex3 => TextureQualityIndex == 3;
    public bool IsFilt0 => FilteringIndex == 0;
    public bool IsFilt1 => FilteringIndex == 1;
    public bool IsFilt2 => FilteringIndex == 2;
    public bool IsFilt3 => FilteringIndex == 3;
    public bool IsFilt4 => FilteringIndex == 4;
    public bool IsFilt5 => FilteringIndex == 5;
    public bool IsMsaa0 => AntialiasingIndex == 0;
    public bool IsMsaa1 => AntialiasingIndex == 1;
    public bool IsMsaa2 => AntialiasingIndex == 2;
    public bool IsMsaa3 => AntialiasingIndex == 3;
    public bool IsModel0 => ModelQualityIndex == 0;
    public bool IsModel1 => ModelQualityIndex == 1;
    public bool IsModel2 => ModelQualityIndex == 2;
    public bool IsShadow0 => ShadowQualityIndex == 0;
    public bool IsShadow1 => ShadowQualityIndex == 1;
    public bool IsShader0 => ShaderQualityIndex == 0;
    public bool IsShader1 => ShaderQualityIndex == 1;
    public bool IsShader2 => ShaderQualityIndex == 2;
    public bool IsWater0 => WaterReflectionsIndex == 0;
    public bool IsWater1 => WaterReflectionsIndex == 1;

    public void LoadFromConfig(LauncherConfig config)
    {
        _currentConfig = config;
        _suppressCallbacks = true;

        try
        {
            GModPath = config.GModPath ?? string.Empty;
            LaunchArguments = config.LaunchArguments ?? LauncherConfig.DefaultLaunchArguments;
            UseDirectSteamConnect = config.UseDirectSteamConnect;
            AccentColor = _themeService.ParseAccentColor(config.AccentColorHex);
            IsLightTheme = config.IsLightTheme;
            SurfaceContrast = Math.Clamp(config.SurfaceContrast, 0.0, 1.0);
            WindowBackgroundOpacity = Math.Clamp(config.WindowBackgroundOpacity, 0.35, 1.0);
            PanelOpacity = Math.Clamp(config.PanelOpacity, 0.25, 0.95);
            CornerRadiusValue = Math.Clamp(config.CornerRadius, 0.0, 16.0);
            UiSoundsEnabled = config.UiSoundsEnabled;
            UiSoundVolume = Math.Clamp(config.UiSoundVolume, 0.0, 1.0);
            BackgroundImagePath = config.BackgroundImagePath ?? string.Empty;
            BackgroundOverlayOpacity = Math.Clamp(config.BackgroundOverlayOpacity, 0.0, 0.90);
            DiscordRpcEnabled = config.DiscordRpcEnabled;
            DiscordAppId = config.DiscordAppId ?? string.Empty;
            DiscordLargeImageKey = string.IsNullOrWhiteSpace(config.DiscordLargeImageKey)
                ? LauncherConfig.DefaultDiscordLargeImageKey
                : config.DiscordLargeImageKey;

            var gs = config.GameSettings ?? new GModGameSettings();
            ApplyGameConfig = gs.ApplyGameConfig;
            MulticoreOptimization = gs.MulticoreOptimization;
            VSync = gs.VSync;
            MouseSensitivity = Math.Clamp(gs.MouseSensitivity, 0.2, 10.0);
            InvertMouse = gs.InvertMouse;
            MouseFilter = gs.MouseFilter;
            RawMouseInput = gs.RawMouseInput;
            MouseAcceleration = gs.MouseAcceleration;
            BindForward = gs.BindForward;
            BindBack = gs.BindBack;
            BindLeft = gs.BindLeft;
            BindRight = gs.BindRight;
            BindJump = gs.BindJump;
            BindDuck = gs.BindDuck;
            BindUse = gs.BindUse;
            BindVoice = gs.BindVoice;
            WindowModeIndex = Math.Clamp(gs.WindowModeIndex, 0, WindowModeLabels.Length - 1);
            FpsLimitIndex = Math.Clamp(gs.FpsLimitIndex, 0, FpsLimitLabels.Length - 1);
            MotionBlur = gs.MotionBlur;
            TextureQualityIndex = Math.Clamp(gs.TextureQualityIndex, 0, TextureQualityLabels.Length - 1);
            FilteringIndex = Math.Clamp(gs.FilteringIndex, 0, FilteringLabels.Length - 1);
            AntialiasingIndex = Math.Clamp(gs.AntialiasingIndex, 0, AntialiasingLabels.Length - 1);
            ModelQualityIndex = Math.Clamp(gs.ModelQualityIndex, 0, ModelQualityLabels.Length - 1);
            ShadowQualityIndex = Math.Clamp(gs.ShadowQualityIndex, 0, ShadowQualityLabels.Length - 1);
            ShaderQualityIndex = Math.Clamp(gs.ShaderQualityIndex, 0, ShaderQualityLabels.Length - 1);
            WaterReflectionsIndex = Math.Clamp(gs.WaterReflectionsIndex, 0, WaterLabels.Length - 1);
        }
        finally
        {
            _suppressCallbacks = false;
        }

        UpdatePathValidation(GModPath);
        UpdateConfigPreview();
    }

    public void ShowDescription(string title, string body)
    {
        if (!string.IsNullOrWhiteSpace(title))
            ActiveDescriptionTitle = title;
        if (!string.IsNullOrWhiteSpace(body))
            ActiveDescriptionBody = body;
    }

    public void ApplyCapturedKey(string keyName)
    {
        var id = CapturingBindId;
        CapturingBindId = null;
        if (string.IsNullOrEmpty(id))
            return;

        SetBindById(id, keyName.Trim().ToLowerInvariant());
        _setStatus($"Клавиша назначена: {keyName.ToUpperInvariant()}", StatusSeverity.Info);
    }

    public void ClearActiveBind()
    {
        var id = CapturingBindId;
        CapturingBindId = null;
        if (string.IsNullOrEmpty(id))
            return;

        SetBindById(id, string.Empty);
        _setStatus("Привязка клавиши очищена.", StatusSeverity.Info);
    }

    public void CancelBindCapture() => CapturingBindId = null;

    partial void OnActiveSectionIndexChanged(int value)
    {
        CapturingBindId = null;
        switch (value)
        {
            case 0:
                ShowDescription("Акцентный цвет", "Определяет цвет главной кнопки «Играть», индикаторов и подсветки элементов интерфейса.");
                break;
            case 1:
                ShowDescription("Звук нажатия кнопок", "Короткий звуковой отклик из встроенных ресурсов при нажатии кнопок лаунчера.");
                break;
            case 2:
                ShowDescription("Графика, VSync и конфиг", "По умолчанию truthbullet.cfg выключен, чтобы сохранять родную плавность Garry's Mod. При включении можно задать VSync (от разрывов экрана), многопоточность и качество графики.");
                break;
            case 3:
                ShowDescription("Мышь и управление", "Настройки мыши и клавиши передвижения автоматически записываются в truthbullet.cfg и применяются при запуске игры.");
                break;
            default:
                ShowDescription("Путь к Garry's Mod", "Корневая папка игры, содержащая директорию garrysmod. Используется для console.log, очистки кеша, Esc-меню и truthbullet.cfg.");
                break;
        }
    }

    partial void OnGModPathChanged(string value)
    {
        UpdatePathValidation(value);
        if (!_suppressCallbacks)
        {
            _onSystemPathsChanged?.Invoke((value ?? string.Empty).Trim(), (LaunchArguments ?? string.Empty).Trim());
        }
    }

    partial void OnLaunchArgumentsChanged(string value)
    {
        if (!_suppressCallbacks)
        {
            _onSystemPathsChanged?.Invoke((GModPath ?? string.Empty).Trim(), (value ?? string.Empty).Trim());
        }
    }
    partial void OnAccentColorChanged(Color value) => PushAppearancePreview();
    partial void OnIsLightThemeChanged(bool value) => PushAppearancePreview();
    partial void OnSurfaceContrastChanged(double value) => PushAppearancePreview();
    partial void OnWindowBackgroundOpacityChanged(double value) => PushAppearancePreview();
    partial void OnPanelOpacityChanged(double value) => PushAppearancePreview();
    partial void OnCornerRadiusValueChanged(double value) => PushAppearancePreview();
    partial void OnBackgroundOverlayOpacityChanged(double value) => PushAppearancePreview();

    partial void OnUiSoundsEnabledChanged(bool value)
    {
        if (!_suppressCallbacks)
        {
            _soundService.Configure(value, UiSoundVolume);
            _onSoundChanged?.Invoke(value, UiSoundVolume);
        }
    }

    partial void OnUiSoundVolumeChanged(double value)
    {
        if (!_suppressCallbacks)
        {
            _soundService.Configure(UiSoundsEnabled, value);
            _onSoundChanged?.Invoke(UiSoundsEnabled, value);
        }
    }

    partial void OnDiscordRpcEnabledChanged(bool value) => PushDiscordSettings();
    partial void OnDiscordAppIdChanged(string value) => PushDiscordSettings();
    partial void OnDiscordLargeImageKeyChanged(string value) => PushDiscordSettings();
    partial void OnUseDirectSteamConnectChanged(bool value)
    {
        if (!_suppressCallbacks)
        {
            _onDirectConnectChanged?.Invoke(value);
        }
    }

    private void PushDiscordSettings()
    {
        if (!_suppressCallbacks)
        {
            _onDiscordChanged?.Invoke(
                DiscordRpcEnabled,
                (DiscordAppId ?? string.Empty).Trim(),
                (DiscordLargeImageKey ?? string.Empty).Trim());
        }
    }

    partial void OnApplyGameConfigChanged(bool value) => PushGameSettings();
    partial void OnMulticoreOptimizationChanged(bool value) => PushGameSettings(autoEnable: true);
    partial void OnVSyncChanged(bool value) => PushGameSettings(autoEnable: true);
    partial void OnMouseSensitivityChanged(double value) => PushGameSettings(autoEnable: true);
    partial void OnInvertMouseChanged(bool value) => PushGameSettings(autoEnable: true);
    partial void OnMouseFilterChanged(bool value) => PushGameSettings(autoEnable: true);
    partial void OnRawMouseInputChanged(bool value) => PushGameSettings(autoEnable: true);
    partial void OnMouseAccelerationChanged(bool value) => PushGameSettings(autoEnable: true);
    partial void OnBindForwardChanged(string value) => PushGameSettings(autoEnable: true);
    partial void OnBindBackChanged(string value) => PushGameSettings(autoEnable: true);
    partial void OnBindLeftChanged(string value) => PushGameSettings(autoEnable: true);
    partial void OnBindRightChanged(string value) => PushGameSettings(autoEnable: true);
    partial void OnBindJumpChanged(string value) => PushGameSettings(autoEnable: true);
    partial void OnBindDuckChanged(string value) => PushGameSettings(autoEnable: true);
    partial void OnBindUseChanged(string value) => PushGameSettings(autoEnable: true);
    partial void OnBindVoiceChanged(string value) => PushGameSettings(autoEnable: true);
    partial void OnWindowModeIndexChanged(int value) => PushGameSettings(autoEnable: true);
    partial void OnFpsLimitIndexChanged(int value) => PushGameSettings(autoEnable: true);
    partial void OnMotionBlurChanged(bool value) => PushGameSettings(autoEnable: true);
    partial void OnTextureQualityIndexChanged(int value) => PushGameSettings(autoEnable: true);
    partial void OnFilteringIndexChanged(int value) => PushGameSettings(autoEnable: true);
    partial void OnAntialiasingIndexChanged(int value) => PushGameSettings(autoEnable: true);
    partial void OnModelQualityIndexChanged(int value) => PushGameSettings(autoEnable: true);
    partial void OnShadowQualityIndexChanged(int value) => PushGameSettings(autoEnable: true);
    partial void OnShaderQualityIndexChanged(int value) => PushGameSettings(autoEnable: true);
    partial void OnWaterReflectionsIndexChanged(int value) => PushGameSettings(autoEnable: true);

    [RelayCommand] private void CloseSettings() => _closeOverlay?.Invoke();

    [RelayCommand]
    private void SelectSection(string? indexText)
    {
        if (int.TryParse(indexText, out var idx))
            ActiveSectionIndex = Math.Clamp(idx, 0, 4);
    }

    [RelayCommand] private void PreviousSection() => ActiveSectionIndex = (ActiveSectionIndex + 4) % 5;
    [RelayCommand] private void NextSection() => ActiveSectionIndex = (ActiveSectionIndex + 1) % 5;

    [RelayCommand]
    private void StartBindCapture(string? bindId)
    {
        if (string.IsNullOrWhiteSpace(bindId))
            return;

        CapturingBindId = bindId;
        ShowDescription("Назначение клавиши", "Нажмите нужную клавишу на клавиатуре. Esc — отмена, R — удалить текущую привязку.");
    }

    [RelayCommand]
    private void ResetCurrentSection()
    {
        switch (ActiveSectionIndex)
        {
            case 0: ResetAppearance(); break;
            case 1:
                UiSoundsEnabled = LauncherConfig.DefaultUiSoundsEnabled;
                UiSoundVolume = LauncherConfig.DefaultUiSoundVolume;
                _setStatus("Настройки звука сброшены.", StatusSeverity.Info);
                break;
            case 2: ResetGraphics(); break;
            case 3: ResetControls(); break;
            default: ResetLaunchArguments(); break;
        }
    }

    [RelayCommand] private void ToggleIsLightTheme() => IsLightTheme = !IsLightTheme;
    [RelayCommand] private void ToggleUiSounds() => UiSoundsEnabled = !UiSoundsEnabled;
    [RelayCommand] private void ToggleDiscordRpc() => DiscordRpcEnabled = !DiscordRpcEnabled;
    [RelayCommand] private void ToggleUseDirectSteamConnect() => UseDirectSteamConnect = !UseDirectSteamConnect;

    [RelayCommand]
    private void OpenDiscordDevPortal()
    {
        var result = _steamLauncherService.OpenUrlInBrowser("https://discord.com/developers/applications");
        _setStatus(result.Message, result.Severity);
    }
    [RelayCommand] private void ToggleApplyGameConfig() => ApplyGameConfig = !ApplyGameConfig;
    [RelayCommand] private void ToggleMulticoreOptimization() => MulticoreOptimization = !MulticoreOptimization;
    [RelayCommand] private void ToggleVSync() => VSync = !VSync;
    [RelayCommand] private void ToggleInvertMouse() => InvertMouse = !InvertMouse;
    [RelayCommand] private void ToggleMouseFilter() => MouseFilter = !MouseFilter;
    [RelayCommand] private void ToggleRawMouseInput() => RawMouseInput = !RawMouseInput;
    [RelayCommand] private void ToggleMouseAcceleration() => MouseAcceleration = !MouseAcceleration;
    [RelayCommand] private void ToggleMotionBlur() => MotionBlur = !MotionBlur;

    [RelayCommand] private void CycleWindowMode(string? delta) => WindowModeIndex = WrapIndex(WindowModeIndex, delta, WindowModeLabels.Length);
    [RelayCommand] private void CycleFpsLimit(string? delta) => FpsLimitIndex = WrapIndex(FpsLimitIndex, delta, FpsLimitLabels.Length);
    [RelayCommand] private void CycleTextureQuality(string? delta) => TextureQualityIndex = WrapIndex(TextureQualityIndex, delta, TextureQualityLabels.Length);
    [RelayCommand] private void CycleFiltering(string? delta) => FilteringIndex = WrapIndex(FilteringIndex, delta, FilteringLabels.Length);
    [RelayCommand] private void CycleAntialiasing(string? delta) => AntialiasingIndex = WrapIndex(AntialiasingIndex, delta, AntialiasingLabels.Length);
    [RelayCommand] private void CycleModelQuality(string? delta) => ModelQualityIndex = WrapIndex(ModelQualityIndex, delta, ModelQualityLabels.Length);
    [RelayCommand] private void CycleShadowQuality(string? delta) => ShadowQualityIndex = WrapIndex(ShadowQualityIndex, delta, ShadowQualityLabels.Length);
    [RelayCommand] private void CycleShaderQuality(string? delta) => ShaderQualityIndex = WrapIndex(ShaderQualityIndex, delta, ShaderQualityLabels.Length);
    [RelayCommand] private void CycleWaterReflections(string? delta) => WaterReflectionsIndex = WrapIndex(WaterReflectionsIndex, delta, WaterLabels.Length);

    [RelayCommand]
    private void TestClickSound()
    {
        _soundService.Configure(UiSoundsEnabled, UiSoundVolume);
        _soundService.PlayClick();
    }

    [RelayCommand]
    private void SelectAccentPreset(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
            AccentColor = _themeService.ParseAccentColor(hex);
    }

    [RelayCommand]
    private void ResetAppearance()
    {
        _suppressCallbacks = true;
        try
        {
            AccentColor = _themeService.ParseAccentColor(LauncherConfig.DefaultAccentColorHex);
            IsLightTheme = false;
            SurfaceContrast = LauncherConfig.DefaultSurfaceContrast;
            WindowBackgroundOpacity = LauncherConfig.DefaultWindowBackgroundOpacity;
            PanelOpacity = LauncherConfig.DefaultPanelOpacity;
            CornerRadiusValue = LauncherConfig.DefaultCornerRadius;
            BackgroundImagePath = string.Empty;
            BackgroundOverlayOpacity = LauncherConfig.DefaultBackgroundOverlayOpacity;
        }
        finally { _suppressCallbacks = false; }

        PushAppearancePreview();
        _setStatus("Оформление сброшено к стандартному тёмно-красному стилю.", StatusSeverity.Info);
    }

    [RelayCommand]
    private void ResetGraphics()
    {
        _suppressCallbacks = true;
        try
        {
            var d = new GModGameSettings();
            ApplyGameConfig = d.ApplyGameConfig;
            MulticoreOptimization = d.MulticoreOptimization;
            VSync = d.VSync;
            WindowModeIndex = d.WindowModeIndex;
            FpsLimitIndex = d.FpsLimitIndex;
            MotionBlur = d.MotionBlur;
            TextureQualityIndex = d.TextureQualityIndex;
            FilteringIndex = d.FilteringIndex;
            AntialiasingIndex = d.AntialiasingIndex;
            ModelQualityIndex = d.ModelQualityIndex;
            ShadowQualityIndex = d.ShadowQualityIndex;
            ShaderQualityIndex = d.ShaderQualityIndex;
            WaterReflectionsIndex = d.WaterReflectionsIndex;
        }
        finally { _suppressCallbacks = false; }

        PushGameSettings();
        _setStatus("Параметры графики сброшены.", StatusSeverity.Info);
    }

    [RelayCommand]
    private void ResetControls()
    {
        _suppressCallbacks = true;
        try
        {
            var d = new GModGameSettings();
            MouseSensitivity = d.MouseSensitivity;
            InvertMouse = d.InvertMouse;
            MouseFilter = d.MouseFilter;
            RawMouseInput = d.RawMouseInput;
            MouseAcceleration = d.MouseAcceleration;
            BindForward = d.BindForward;
            BindBack = d.BindBack;
            BindLeft = d.BindLeft;
            BindRight = d.BindRight;
            BindJump = d.BindJump;
            BindDuck = d.BindDuck;
            BindUse = d.BindUse;
            BindVoice = d.BindVoice;
        }
        finally { _suppressCallbacks = false; }

        PushGameSettings();
        _setStatus("Управление и бинды сброшены.", StatusSeverity.Info);
    }

    [RelayCommand]
    private async Task BrowseBackgroundImageAsync()
    {
        var startDir = !string.IsNullOrWhiteSpace(BackgroundImagePath)
            ? Path.GetDirectoryName(BackgroundImagePath)
            : null;

        var selected = await _platformUiService.PickImageFileAsync("Выберите фоновый арт", startDir);
        if (string.IsNullOrWhiteSpace(selected))
            return;

        BackgroundImagePath = selected;
        PushAppearancePreview();
        _setStatus($"Фон обновлён: {Path.GetFileName(selected)}", StatusSeverity.Success);
    }

    [RelayCommand]
    private void ClearBackgroundImage()
    {
        BackgroundImagePath = string.Empty;
        PushAppearancePreview();
        _setStatus("Восстановлен стандартный фон TruthBullet.", StatusSeverity.Info);
    }

    [RelayCommand]
    private async Task BrowseGModPathAsync()
    {
        var selected = await _platformUiService.PickFolderAsync(
            "Выберите папку установки Garry's Mod",
            Directory.Exists(GModPath) ? GModPath : null);

        if (string.IsNullOrWhiteSpace(selected))
            return;

        GModPath = selected;
        _setStatus(
            _fileService.IsValidGModPath(selected)
                ? "Папка Garry's Mod подтверждена."
                : "В выбранной папке не обнаружена подпапка garrysmod.",
            _fileService.IsValidGModPath(selected) ? StatusSeverity.Success : StatusSeverity.Warning);
    }

    [RelayCommand]
    private void AutoDetectGModPath()
    {
        var detected = _fileService.DetectGModPath();
        if (detected is not null)
        {
            GModPath = detected;
            _setStatus($"Папка Garry's Mod найдена: {detected}", StatusSeverity.Success);
        }
        else
        {
            _setStatus("Не удалось автоматически найти Garry's Mod. Укажите путь вручную.", StatusSeverity.Warning);
        }
    }

    [RelayCommand]
    private void ResetLaunchArguments()
    {
        LaunchArguments = LauncherConfig.DefaultLaunchArguments;
        _setStatus("Восстановлены параметры запуска по умолчанию.", StatusSeverity.Info);
    }

    [RelayCommand]
    private void SaveSettings()
    {
        var trimmedPath = (GModPath ?? string.Empty).Trim();
        var trimmedArgs = (LaunchArguments ?? string.Empty).Trim();
        var trimmedBg = (BackgroundImagePath ?? string.Empty).Trim();
        var gameSettings = BuildGameSettings();

        var updated = new LauncherConfig
        {
            ConfigVersion = LauncherConfig.CurrentConfigVersion,
            GModPath = trimmedPath,
            LaunchArguments = trimmedArgs,
            UseDirectSteamConnect = UseDirectSteamConnect,
            ServerListUrl = _currentConfig.ServerListUrl,
            AccentColorHex = _themeService.ToHex(AccentColor),
            IsLightTheme = IsLightTheme,
            SurfaceContrast = Math.Clamp(SurfaceContrast, 0.0, 1.0),
            WindowBackgroundOpacity = Math.Clamp(WindowBackgroundOpacity, 0.35, 1.0),
            PanelOpacity = Math.Clamp(PanelOpacity, 0.25, 0.95),
            CornerRadius = Math.Round(Math.Clamp(CornerRadiusValue, 0.0, 16.0)),
            UiSoundsEnabled = UiSoundsEnabled,
            UiSoundVolume = Math.Clamp(UiSoundVolume, 0.0, 1.0),
            BackgroundImagePath = trimmedBg,
            BackgroundOverlayOpacity = Math.Clamp(BackgroundOverlayOpacity, 0.0, 0.90),
            SyncInGameEscMenu = _currentConfig.SyncInGameEscMenu,
            WorkshopCollectionInput = _currentConfig.WorkshopCollectionInput,
            AutoMountWorkshop = _currentConfig.AutoMountWorkshop,
            CachedWorkshopAddonIds = _currentConfig.CachedWorkshopAddonIds,
            DiscordRpcEnabled = DiscordRpcEnabled,
            DiscordAppId = (DiscordAppId ?? string.Empty).Trim(),
            DiscordLargeImageKey = string.IsNullOrWhiteSpace(DiscordLargeImageKey)
                ? LauncherConfig.DefaultDiscordLargeImageKey
                : DiscordLargeImageKey.Trim(),
            GameSettings = gameSettings,
            Servers = _currentConfig.Servers
        };

        var result = _configService.Save(updated);
        if (result.Success)
        {
            _currentConfig = updated;
            _onConfigSaved(updated);

            if (gameSettings.ApplyGameConfig && _fileService.IsValidGModPath(trimmedPath))
            {
                var cfgRes = _fileService.WriteGModSettingsConfig(trimmedPath, gameSettings);
                if (!cfgRes.Success)
                {
                    _setStatus(cfgRes.Message, cfgRes.Severity);
                    return;
                }
            }

            if (!string.IsNullOrEmpty(trimmedPath) && !_fileService.IsValidGModPath(trimmedPath))
            {
                _setStatus("Настройки сохранены, но в указанном пути не найдена папка garrysmod.", StatusSeverity.Warning);
                return;
            }
        }

        _setStatus(result.Message, result.Severity);
    }

    private string FormatBindDisplay(string id, string value)
    {
        if (CapturingBindId == id)
            return "[ Нажмите клавишу... ]";

        return string.IsNullOrWhiteSpace(value)
            ? "\" — \""
            : $"\" {value.ToUpperInvariant()} \"";
    }

    private void SetBindById(string id, string key)
    {
        switch (id)
        {
            case "forward": BindForward = key; break;
            case "back": BindBack = key; break;
            case "left": BindLeft = key; break;
            case "right": BindRight = key; break;
            case "jump": BindJump = key; break;
            case "duck": BindDuck = key; break;
            case "use": BindUse = key; break;
            case "voice": BindVoice = key; break;
        }
    }

    private GModGameSettings BuildGameSettings() => new()
    {
        ApplyGameConfig = ApplyGameConfig,
        MulticoreOptimization = MulticoreOptimization,
        VSync = VSync,
        MouseSensitivity = Math.Clamp(MouseSensitivity, 0.2, 10.0),
        InvertMouse = InvertMouse,
        MouseFilter = MouseFilter,
        RawMouseInput = RawMouseInput,
        MouseAcceleration = MouseAcceleration,
        BindForward = BindForward,
        BindBack = BindBack,
        BindLeft = BindLeft,
        BindRight = BindRight,
        BindJump = BindJump,
        BindDuck = BindDuck,
        BindUse = BindUse,
        BindVoice = BindVoice,
        WindowModeIndex = Math.Clamp(WindowModeIndex, 0, WindowModeLabels.Length - 1),
        FpsLimitIndex = Math.Clamp(FpsLimitIndex, 0, FpsLimitLabels.Length - 1),
        MotionBlur = MotionBlur,
        TextureQualityIndex = Math.Clamp(TextureQualityIndex, 0, TextureQualityLabels.Length - 1),
        FilteringIndex = Math.Clamp(FilteringIndex, 0, FilteringLabels.Length - 1),
        AntialiasingIndex = Math.Clamp(AntialiasingIndex, 0, AntialiasingLabels.Length - 1),
        ModelQualityIndex = Math.Clamp(ModelQualityIndex, 0, ModelQualityLabels.Length - 1),
        ShadowQualityIndex = Math.Clamp(ShadowQualityIndex, 0, ShadowQualityLabels.Length - 1),
        ShaderQualityIndex = Math.Clamp(ShaderQualityIndex, 0, ShaderQualityLabels.Length - 1),
        WaterReflectionsIndex = Math.Clamp(WaterReflectionsIndex, 0, WaterLabels.Length - 1)
    };

    private void PushGameSettings(bool autoEnable = false)
    {
        if (_suppressCallbacks)
            return;

        if (autoEnable && !ApplyGameConfig)
        {
            _suppressCallbacks = true;
            ApplyGameConfig = true;
            _suppressCallbacks = false;
        }

        UpdateConfigPreview();
        _onGameSettingsChanged?.Invoke(BuildGameSettings());
    }

    private void UpdateConfigPreview()
    {
        ConfigPreviewText = _fileService.BuildGModConfigContent(BuildGameSettings()).TrimEnd();
    }

    private static int WrapIndex(int current, string? deltaText, int count)
    {
        var delta = int.TryParse(deltaText, out var parsed) ? parsed : 1;
        return ((current + delta) % count + count) % count;
    }

    private void PushAppearancePreview()
    {
        if (_suppressCallbacks)
            return;

        _onAppearanceChanged(
            new AppearanceSettings(
                _themeService.ToHex(AccentColor),
                SurfaceContrast,
                WindowBackgroundOpacity,
                PanelOpacity,
                CornerRadiusValue,
                IsLightTheme),
            BackgroundImagePath,
            BackgroundOverlayOpacity);
    }

    private void UpdatePathValidation(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            IsPathValid = false;
            PathValidationText = "Путь не указан. Нажмите «Автопоиск» или «Обзор...».";
            return;
        }

        if (_fileService.IsValidGModPath(path))
        {
            IsPathValid = true;
            PathValidationText = "Папка Garry's Mod подтверждена (найдена директория garrysmod).";
        }
        else
        {
            IsPathValid = false;
            PathValidationText = "В указанной директории не найдена подпапка garrysmod.";
        }
    }
}
