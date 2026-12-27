namespace TruthBullet.Models;

public class GModGameSettings
{
    public bool ApplyGameConfig { get; set; } = false;
    public bool MulticoreOptimization { get; set; } = false;
    public bool VSync { get; set; } = true;

    // Mouse & controls
    public double MouseSensitivity { get; set; } = 2.0;
    public bool InvertMouse { get; set; }
    public bool MouseFilter { get; set; }
    public bool RawMouseInput { get; set; } = true;
    public bool MouseAcceleration { get; set; }

    public string BindForward { get; set; } = "w";
    public string BindBack { get; set; } = "s";
    public string BindLeft { get; set; } = "a";
    public string BindRight { get; set; } = "d";
    public string BindJump { get; set; } = "space";
    public string BindDuck { get; set; } = "ctrl";
    public string BindUse { get; set; } = "e";
    public string BindVoice { get; set; } = "x";

    // Display & graphics (FPS-friendly defaults)
    public int WindowModeIndex { get; set; }        // 0=Keep Steam/GMod, 1=Fullscreen, 2=Borderless, 3=Windowed
    public int FpsLimitIndex { get; set; }          // 0=Unlimited, 1=60, 2=120, 3=144, 4=240
    public bool MotionBlur { get; set; }
    public int TextureQualityIndex { get; set; } = 2;   // 0=Low, 1=Medium, 2=High, 3=Very High
    public int FilteringIndex { get; set; } = 2;        // 0=Bilinear, 1=Trilinear, 2=2x, 3=4x, 4=8x, 5=16x
    public int AntialiasingIndex { get; set; }          // 0=Off, 1=2x MSAA, 2=4x MSAA, 3=8x MSAA
    public int ModelQualityIndex { get; set; } = 2;     // 0=Low, 1=Medium, 2=High
    public int ShadowQualityIndex { get; set; } = 1;    // 0=Low, 1=High
    public int ShaderQualityIndex { get; set; } = 1;    // 0=Low, 1=Medium, 2=High
    public int WaterReflectionsIndex { get; set; }      // 0=Simple, 1=Full
}

public class LauncherConfig
{
    public const int CurrentConfigVersion = 2;
    public const string DefaultLaunchArguments = "-novid -condebug +clientport 27006";
    public const string DefaultServerListUrl = "https://shinri-trial.ru/servers";
    public const string DefaultWorkshopCollectionUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=3863638287";
    public const string DefaultDiscordLargeImageKey = "truthbullet";
    public const string DefaultAccentColorHex = "#C82834";
    public const double DefaultSurfaceContrast = 0.45;
    public const double DefaultWindowBackgroundOpacity = 1.0;
    public const double DefaultPanelOpacity = 0.88;
    public const double DefaultCornerRadius = 8.0;
    public const double DefaultBackgroundOverlayOpacity = 0.55;
    public const bool DefaultUiSoundsEnabled = true;
    public const double DefaultUiSoundVolume = 0.70;

    public int ConfigVersion { get; set; } = CurrentConfigVersion;
    public string GModPath { get; set; } = string.Empty;
    public string LaunchArguments { get; set; } = DefaultLaunchArguments;
    public bool UseDirectSteamConnect { get; set; }
    public string ServerListUrl { get; set; } = DefaultServerListUrl;
    public string AccentColorHex { get; set; } = DefaultAccentColorHex;
    public bool IsLightTheme { get; set; }
    public double SurfaceContrast { get; set; } = DefaultSurfaceContrast;
    public double WindowBackgroundOpacity { get; set; } = DefaultWindowBackgroundOpacity;
    public double PanelOpacity { get; set; } = DefaultPanelOpacity;
    public double CornerRadius { get; set; } = DefaultCornerRadius;
    public bool UiSoundsEnabled { get; set; } = DefaultUiSoundsEnabled;
    public double UiSoundVolume { get; set; } = DefaultUiSoundVolume;
    public string BackgroundImagePath { get; set; } = string.Empty;
    public double BackgroundOverlayOpacity { get; set; } = DefaultBackgroundOverlayOpacity;
    public bool SyncInGameEscMenu { get; set; }
    public string WorkshopCollectionInput { get; set; } = DefaultWorkshopCollectionUrl;
    public bool AutoMountWorkshop { get; set; }
    public List<string> CachedWorkshopAddonIds { get; set; } = [];
    public bool DiscordRpcEnabled { get; set; } = true;
    public string DiscordAppId { get; set; } = string.Empty;
    public string DiscordLargeImageKey { get; set; } = DefaultDiscordLargeImageKey;
    public GModGameSettings GameSettings { get; set; } = new();
    public List<ServerEntry> Servers { get; set; } = [];
}
