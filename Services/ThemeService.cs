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

        // Accent family (rich dark crimson by default, no cheap neon)
        var accentHover = Blend(accent, Colors.White, 0.14);
        var accentPressed = Blend(accent, Colors.Black, 0.18);
        var accentSoft = Color.FromArgb(46, accent.R, accent.G, accent.B);
        var accentBorder = Color.FromArgb(148, accent.R, accent.G, accent.B);
        var accentForeground = GetReadableForeground(accent);

        res["AccentBrush"] = new SolidColorBrush(accent);
        res["AccentHoverBrush"] = new SolidColorBrush(accentHover);
        res["AccentPressedBrush"] = new SolidColorBrush(accentPressed);
        res["AccentSoftBrush"] = new SolidColorBrush(accentSoft);
        res["AccentBorderBrush"] = new SolidColorBrush(accentBorder);
        res["AccentForegroundBrush"] = new SolidColorBrush(accentForeground);
        res["SecondaryAccentBrush"] = new SolidColorBrush(Blend(accent, Color.FromRgb(200, 188, 190), 0.25));
        res["SecondaryAccentSoftBrush"] = new SolidColorBrush(Color.FromArgb(34, accent.R, accent.G, accent.B));

        // Subtle atmospheric ambient glow behind default dark backdrop
        res["BackdropAmbientGlowBrush"] = new RadialGradientBrush
        {
            Center = new RelativePoint(0.70, 0.30, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.70, 0.30, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.62, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.66, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(62, accent.R, accent.G, accent.B), 0.0),
                new GradientStop(Color.FromArgb(18, accent.R, accent.G, accent.B), 0.52),
                new GradientStop(Color.FromArgb(0, 11, 9, 10), 1.0)
            ]
        };

        // Floating HUD translucent plates (#80121212 at default PanelOpacity=0.50)
        var hudAlpha = (byte)Math.Round(panelOpacity * 255);
        var cardAlpha = (byte)Math.Round(Math.Clamp(panelOpacity + 0.14, 0.32, 0.96) * 255);
        var overlayAlpha = (byte)Math.Round(Math.Clamp(panelOpacity + 0.38, 0.72, 0.97) * 255);
        var inputAlpha = (byte)Math.Round(Math.Clamp(panelOpacity + 0.24, 0.45, 0.96) * 255);

        var hudBase = LerpColor(Color.FromRgb(18, 18, 18), Color.FromRgb(28, 22, 24), contrast);
        var cardBase = LerpColor(Color.FromRgb(18, 18, 18), Color.FromRgb(30, 24, 26), contrast);
        var cardHover = LerpColor(Color.FromRgb(30, 28, 29), Color.FromRgb(46, 36, 38), contrast);
        var cardSelected = Blend(cardHover, accent, 0.16);
        var overlayBase = LerpColor(Color.FromRgb(15, 14, 15), Color.FromRgb(22, 18, 20), contrast);
        var inputBase = LerpColor(Color.FromRgb(10, 10, 11), Color.FromRgb(19, 15, 16), contrast);

        var borderAlphaSubtle = (byte)Math.Round(Lerp(26, 72, contrast));
        var borderAlphaStrong = (byte)Math.Round(Lerp(48, 112, contrast));
        var textSecondary = LerpColor(Color.FromRgb(176, 170, 172), Color.FromRgb(218, 212, 214), contrast);
        var textMuted = LerpColor(Color.FromRgb(126, 120, 122), Color.FromRgb(164, 156, 158), contrast);

        res["SurfaceHudBrush"] = new SolidColorBrush(Color.FromArgb(hudAlpha, hudBase.R, hudBase.G, hudBase.B));
        res["SurfaceCardBrush"] = new SolidColorBrush(Color.FromArgb(cardAlpha, cardBase.R, cardBase.G, cardBase.B));
        res["SurfaceCardHoverBrush"] = new SolidColorBrush(Color.FromArgb((byte)Math.Min(250, cardAlpha + 22), cardHover.R, cardHover.G, cardHover.B));
        res["SurfaceCardSelectedBrush"] = new SolidColorBrush(Color.FromArgb((byte)Math.Min(252, cardAlpha + 26), cardSelected.R, cardSelected.G, cardSelected.B));
        res["SurfaceOverlayBrush"] = new SolidColorBrush(Color.FromArgb(overlayAlpha, overlayBase.R, overlayBase.G, overlayBase.B));
        res["SurfaceInputBrush"] = new SolidColorBrush(Color.FromArgb(inputAlpha, inputBase.R, inputBase.G, inputBase.B));

        res["BorderSubtleBrush"] = new SolidColorBrush(Color.FromArgb(borderAlphaSubtle, 255, 255, 255));
        res["BorderStrongBrush"] = new SolidColorBrush(Color.FromArgb(borderAlphaStrong, 255, 255, 255));
        res["TextSecondaryBrush"] = new SolidColorBrush(textSecondary);
        res["TextMutedBrush"] = new SolidColorBrush(textMuted);

        // Corner radius tokens
        res["PanelCornerRadius"] = new CornerRadius(radius);
        res["ControlCornerRadius"] = new CornerRadius(radius);
        res["HeroCornerRadius"] = new CornerRadius(radius + 2);
        res["BadgeCornerRadius"] = new CornerRadius(Math.Max(0, radius - 4));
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
            return new Bitmap(stream);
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
            return new Bitmap(stream);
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
