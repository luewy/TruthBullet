using System.Diagnostics;
using TruthBullet.Models;

namespace TruthBullet.Services;

public interface ISteamLauncherService
{
    OperationResult LaunchServer(string address, string? launchArgs);
    OperationResult LaunchWithoutParameters();
    OperationResult OpenWorkshopCollectionInSteam(string collectionId);
    OperationResult OpenUrlInBrowser(string url);
}

public class SteamLauncherService : ISteamLauncherService
{
    public const int GModAppId = 4000;

    public OperationResult LaunchServer(string address, string? launchArgs)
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

        var trimmedArgs = (launchArgs ?? string.Empty).Trim();
        var uri = string.IsNullOrEmpty(trimmedArgs)
            ? $"steam://rungameid/{GModAppId}//+connect {trimmedAddress}"
            : $"steam://rungameid/{GModAppId}//+connect {trimmedAddress} {trimmedArgs}";

        var result = LaunchExternalUri(uri, encodeSpacesOnUnix: true);
        if (!result.Success)
            return result;

        return new OperationResult(
            true,
            $"Запуск Garry's Mod через Steam с подключением к {trimmedAddress}...",
            StatusSeverity.Success);
    }

    public OperationResult LaunchWithoutParameters()
    {
        var uri = $"steam://rungameid/{GModAppId}";
        var result = LaunchExternalUri(uri, encodeSpacesOnUnix: true);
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
        var result = LaunchExternalUri(uri, encodeSpacesOnUnix: true);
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

        var result = LaunchExternalUri(parsed.AbsoluteUri, encodeSpacesOnUnix: false);
        if (!result.Success)
            return result;

        return new OperationResult(true, "Ссылка открыта в браузере.", StatusSeverity.Info);
    }

    private static OperationResult LaunchExternalUri(string uri, bool encodeSpacesOnUnix)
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
                // macOS `open` passes the string through NSURL, which requires spaces to be percent-encoded.
                var target = encodeSpacesOnUnix ? uri.Replace(" ", "%20") : uri;
                Process.Start(new ProcessStartInfo("open")
                {
                    ArgumentList = { target },
                    UseShellExecute = false
                });
            }
            else if (OperatingSystem.IsLinux())
            {
                var target = encodeSpacesOnUnix ? uri.Replace(" ", "%20") : uri;
                Process.Start(new ProcessStartInfo("xdg-open")
                {
                    ArgumentList = { target },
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
