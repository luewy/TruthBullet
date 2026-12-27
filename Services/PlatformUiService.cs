using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace TruthBullet.Services;

public interface IPlatformUiService
{
    Task<bool> CopyToClipboardAsync(string text);
    Task<string?> PickFolderAsync(string title, string? suggestedStartPath = null);
    Task<string?> PickImageFileAsync(string title, string? suggestedStartPath = null);
}

public class AvaloniaPlatformUiService : IPlatformUiService
{
    private readonly Func<TopLevel?> _topLevelProvider;

    public AvaloniaPlatformUiService(Func<TopLevel?> topLevelProvider)
    {
        _topLevelProvider = topLevelProvider;
    }

    public async Task<bool> CopyToClipboardAsync(string text)
    {
        try
        {
            var topLevel = _topLevelProvider();
            if (topLevel?.Clipboard is null)
                return false;

            await topLevel.Clipboard.SetTextAsync(text);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<string?> PickFolderAsync(string title, string? suggestedStartPath = null)
    {
        try
        {
            var topLevel = _topLevelProvider();
            if (topLevel?.StorageProvider is null)
                return null;

            IStorageFolder? startFolder = null;
            if (!string.IsNullOrWhiteSpace(suggestedStartPath) && Directory.Exists(suggestedStartPath))
            {
                startFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(suggestedStartPath);
            }

            var result = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                SuggestedStartLocation = startFolder
            });

            var first = result.FirstOrDefault();
            return first?.TryGetLocalPath();
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> PickImageFileAsync(string title, string? suggestedStartPath = null)
    {
        try
        {
            var topLevel = _topLevelProvider();
            if (topLevel?.StorageProvider is null)
                return null;

            IStorageFolder? startFolder = null;
            if (!string.IsNullOrWhiteSpace(suggestedStartPath) && Directory.Exists(suggestedStartPath))
            {
                startFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(suggestedStartPath);
            }

            var result = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                SuggestedStartLocation = startFolder,
                FileTypeFilter =
                [
                    new FilePickerFileType("Изображения и GIF")
                    {
                        Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif"]
                    },
                    FilePickerFileTypes.ImageAll
                ]
            });

            var first = result.FirstOrDefault();
            return first?.TryGetLocalPath();
        }
        catch
        {
            return null;
        }
    }
}
