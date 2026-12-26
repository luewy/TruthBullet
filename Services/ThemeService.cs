using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using TruthBullet.Models;

namespace TruthBullet.Services;

public record AppearanceSettings(
    string AccentColorHex,
    double SurfaceContrast,
    double WindowBackgroundOpacity,
    double PanelOpacity,
    double CornerRadius);

public interface IThemeService
{
    void ApplyAppearance(AppearanceSettings settings);
    Color ParseAccentColor(string? hex);
    string ToHex(Color color);
    Bitmap? LoadDefaultBackgroundBitmap();
    Bitmap? LoadBackgroundBitmap(string? imagePath, out string? errorMessage);
}

public class ThemeService : IThemeService
{
    private const string DefaultBackgroundAssetUri = "avares://TruthBullet/Assets/Images/default_bg.jpg";
    public void ApplyAppearance(AppearanceSettings settings)
    {
        if (Application.Current is null)
            return;

        var res = Application.Current.Resources;
        var accent = ParseAccentColor(settings.AccentColorHex);
        var contrast = Math.Clamp(settings.SurfaceContrast, 0.0, 1.0);
        var panelOpacity = Math.Clamp(settings.PanelOpacity, 0.25, 0.95);
        var radius = Math.Round(Math.Clamp(settings.CornerRadius, 0.0, 16.0));

        // Accent family (single Truth Bullet crimson accent, no neon glow)
        var accentHover = Blend(accent, Colors.White, 0.12);
        var accentPressed = Blend(accent, Colors.Black, 0.18);
        var accentSoft = Color.FromArgb(34, accent.R, accent.G, accent.B);
        var accentBorder = Color.FromArgb(120, accent.R, accent.G, accent.B);
        var accentBorderSoft = Color.FromArgb(105, accent.R, accent.G, accent.B);
        var accentForeground = GetReadableForeground(accent);

        res["AccentBrush"] = new SolidColorBrush(accent);
        res["AccentHoverBrush"] = new SolidColorBrush(accentHover);
        res["AccentPressedBrush"] = new SolidColorBrush(accentPressed);
        res["AccentSoftBrush"] = new SolidColorBrush(accentSoft);
        res["AccentBorderBrush"] = new SolidColorBrush(accentBorder);
        res["AccentBorderSoftBrush"] = new SolidColorBrush(accentBorderSoft);
        res["AccentForegroundBrush"] = new SolidColorBrush(accentForeground);
        res["SecondaryAccentBrush"] = new SolidColorBrush(Color.FromRgb(161, 167, 179));
        res["SecondaryAccentSoftBrush"] = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));

        // Dark Crimson / Danganronpa atmospheric backdrop
        var backdropTop = Blend(Color.FromRgb(12, 9, 11), accent, 0.08);
        var backdropMid = Blend(Color.FromRgb(10, 8, 10), accent, 0.025);
        res["BackdropGradientBrush"] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(backdropTop, 0.0),
                new GradientStop(backdropMid, 0.52),
                new GradientStop(Color.FromRgb(7, 6, 8), 1.0)
            ]
        };

        // Soft crimson radial silhouette glow behind center-right character
        res["BackdropAmbientGlowBrush"] = new RadialGradientBrush
        {
            Center = new RelativePoint(0.60, 0.46, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.60, 0.46, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.46, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.54, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(42, accent.R, accent.G, accent.B), 0.0),
                new GradientStop(Color.FromArgb(16, accent.R, accent.G, accent.B), 0.55),
                new GradientStop(Color.FromArgb(0, 8, 6, 8), 1.0)
            ]
        };

        // Calm crimson atmospheric wash on the left side
        res["BackdropLeftGlowBrush"] = new RadialGradientBrush
        {
            Center = new RelativePoint(0.12, 0.64, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.12, 0.64, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.48, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.52, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(28, accent.R, accent.G, accent.B), 0.0),
                new GradientStop(Color.FromArgb(0, 8, 6, 8), 1.0)
            ]
        };

        res["BackdropThreadBrush"] = new SolidColorBrush(Color.FromArgb(48, accent.R, accent.G, accent.B));
        res["BackdropThreadSoftBrush"] = new SolidColorBrush(Color.FromArgb(24, accent.R, accent.G, accent.B));

        // Warm obsidian surfaces cohesive with dark crimson backdrop
        var hudAlpha = (byte)Math.Round(panelOpacity * 255);
        var lobbyAlpha = (byte)Math.Round(Math.Clamp(panelOpacity + 0.16, 0.48, 0.94) * 255);
        var cardAlpha = (byte)Math.Round(Math.Clamp(panelOpacity + 0.06, 0.35, 0.96) * 255);
        var overlayAlpha = (byte)Math.Round(Math.Clamp(panelOpacity + 0.12, 0.82, 0.98) * 255);
        var inputAlpha = (byte)Math.Round(Math.Clamp(panelOpacity + 0.08, 0.45, 0.97) * 255);

        var hudBase = LerpColor(Color.FromRgb(18, 14, 17), Color.FromRgb(23, 19, 22), contrast);
        var lobbyBase = Blend(LerpColor(Color.FromRgb(24, 19, 23), Color.FromRgb(30, 24, 29), contrast), accent, 0.07);
        var cardBase = LerpColor(Color.FromRgb(19, 17, 21), Color.FromRgb(25, 22, 27), contrast);
        var cardHover = LerpColor(Color.FromRgb(28, 22, 27), Color.FromRgb(36, 29, 35), contrast);
        var cardSelected = Blend(cardBase, accent, 0.12);
        var overlayBase = LerpColor(Color.FromRgb(16, 13, 16), Color.FromRgb(21, 18, 22), contrast);
        var inputBase = LerpColor(Color.FromRgb(14, 11, 14), Color.FromRgb(18, 15, 19), contrast);

        var borderAlphaSubtle = (byte)Math.Round(Lerp(18, 52, contrast));
        var borderAlphaStrong = (byte)Math.Round(Lerp(34, 88, contrast));
        var textSecondary = LerpColor(Color.FromRgb(162, 160, 168), Color.FromRgb(204, 202, 210), contrast);
        var textMuted = LerpColor(Color.FromRgb(116, 110, 118), Color.FromRgb(152, 146, 156), contrast);

        res["SurfaceHudBrush"] = new SolidColorBrush(Color.FromArgb(hudAlpha, hudBase.R, hudBase.G, hudBase.B));
        res["SurfaceLobbyCardBrush"] = new SolidColorBrush(Color.FromArgb(lobbyAlpha, lobbyBase.R, lobbyBase.G, lobbyBase.B));
        res["SurfaceCardBrush"] = new SolidColorBrush(Color.FromArgb(cardAlpha, cardBase.R, cardBase.G, cardBase.B));
        res["SurfaceCardHoverBrush"] = new SolidColorBrush(Color.FromArgb((byte)Math.Min(252, cardAlpha + 12), cardHover.R, cardHover.G, cardHover.B));
        res["SurfaceCardSelectedBrush"] = new SolidColorBrush(Color.FromArgb((byte)Math.Min(252, cardAlpha + 14), cardSelected.R, cardSelected.G, cardSelected.B));
        res["SurfaceOverlayBrush"] = new SolidColorBrush(Color.FromArgb(overlayAlpha, overlayBase.R, overlayBase.G, overlayBase.B));
        res["SurfaceInputBrush"] = new SolidColorBrush(Color.FromArgb(inputAlpha, inputBase.R, inputBase.G, inputBase.B));

        res["BorderSubtleBrush"] = new SolidColorBrush(Color.FromArgb(borderAlphaSubtle, 255, 255, 255));
        res["BorderStrongBrush"] = new SolidColorBrush(Color.FromArgb(borderAlphaStrong, 255, 255, 255));
        res["TextSecondaryBrush"] = new SolidColorBrush(textSecondary);
        res["TextMutedBrush"] = new SolidColorBrush(textMuted);

        // Corner radius tokens
        res["PanelCornerRadius"] = new CornerRadius(radius);
        res["ControlCornerRadius"] = new CornerRadius(Math.Max(0, radius - 1));
        res["HeroCornerRadius"] = new CornerRadius(radius + 2);
        res["BadgeCornerRadius"] = new CornerRadius(Math.Max(0, radius - 3));
        res["TabCornerRadius"] = new CornerRadius(Math.Max(2, radius - 2));
    }

    public Color ParseAccentColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex.Trim(), out var parsed))
        {
            return Color.FromRgb(parsed.R, parsed.G, parsed.B);
        }

        return Color.Parse(LauncherConfig.DefaultAccentColorHex);
    }

    public string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    public Bitmap? LoadDefaultBackgroundBitmap()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(DefaultBackgroundAssetUri));
            return Bitmap.DecodeToWidth(stream, 1920, BitmapInterpolationMode.HighQuality);
        }
        catch
        {
            return null;
        }
    }

    public Bitmap? LoadBackgroundBitmap(string? imagePath, out string? errorMessage)
    {
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(imagePath))
            return null;

        var trimmed = imagePath.Trim();
        if (!File.Exists(trimmed))
        {
            errorMessage = $"Файл фона не найден: {trimmed}";
            return null;
        }

        try
        {
            using var stream = File.OpenRead(trimmed);
            return Bitmap.DecodeToWidth(stream, 1920, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception ex)
        {
            errorMessage = $"Не удалось загрузить изображение фона: {ex.Message}";
            return null;
        }
    }

    private static Color Blend(Color a, Color b, double amount)
    {
        var t = Math.Clamp(amount, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    private static Color LerpColor(Color a, Color b, double t) => Blend(a, b, t);

    private static double Lerp(double a, double b, double t) => a + (b - a) * Math.Clamp(t, 0.0, 1.0);

    private static Color GetReadableForeground(Color background)
    {
        static double Channel(byte c)
        {
            var s = c / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        var luminance = 0.2126 * Channel(background.R) +
                        0.7152 * Channel(background.G) +
                        0.0722 * Channel(background.B);

        return luminance > 0.42
            ? Color.FromRgb(17, 13, 14)
            : Color.FromRgb(250, 246, 246);
    }
}
