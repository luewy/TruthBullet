using TruthBullet.Services;

namespace TruthBullet.Models;

public class WorkshopAddonItem
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public long FileSizeBytes { get; init; }
    public bool IsInstalled { get; init; }
    public string FileSizeDisplay { get; init; } = "—";
    public string StatusText => IsInstalled ? "Установлен" : "Не скачан";
}

public record WorkshopCollectionResult(
    bool Success,
    string CollectionId,
    string CollectionTitle,
    IReadOnlyList<WorkshopAddonItem> Addons,
    int InstalledCount,
    long TotalSizeBytes,
    string StatusMessage,
    StatusSeverity Severity);
