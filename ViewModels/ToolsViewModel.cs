using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TruthBullet.Models;
using TruthBullet.Services;

namespace TruthBullet.ViewModels;

public partial class ToolsViewModel : ViewModelBase
{
    private readonly IGModFileService _fileService;
    private readonly IGModMenuService _menuService;
    private readonly IWorkshopService _workshopService;
    private readonly ISteamLauncherService _steamLauncherService;
    private readonly Action<string, StatusSeverity> _setStatus;
    private readonly Action<bool>? _onEscMenuStateChanged;
    private readonly Action<string, bool, List<string>>? _onWorkshopConfigChanged;

    private string _gmodPath = string.Empty;
    private string _accentColorHex = LauncherConfig.DefaultAccentColorHex;
    private string _resolvedCollectionId = string.Empty;
    private List<string> _cachedAddonIds = [];
    private bool _suppressWorkshopCallbacks;
    private CancellationTokenSource? _workshopCts;
    private CancellationTokenSource? _cacheCts;
    private CancellationTokenSource? _localScanCts;

    [ObservableProperty]
    private string _gModPathDisplay = "Не указан";

    [ObservableProperty]
    private bool _isGModPathValid;

    [ObservableProperty]
    private string _cacheSizeText = "—";

    [ObservableProperty]
    private string _lastCleanSummary = "Будет очищено содержимое папок garrysmod/download и garrysmod/cache. Сами папки и addons останутся нетронутыми.";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearCacheCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCacheSizeCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearCacheCommand))]
    private bool _isClearingCache;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EscMenuStatusText))]
    [NotifyCanExecuteChangedFor(nameof(UninstallEscMenuCommand))]
    private bool _isEscMenuInstalled;

    // Steam Workshop Collection
    [ObservableProperty]
    private string _workshopCollectionInput = string.Empty;

    [ObservableProperty]
    private string _workshopCollectionTitle = "Коллекция не выбрана";

    [ObservableProperty]
    private string _workshopSummaryText = "Вставьте ссылку или ID коллекции Steam Workshop для проверки и подгрузки аддонов.";

    [ObservableProperty]
    private string _workshopInstalledText = "0 / 0";

    [ObservableProperty]
    private double _workshopInstallPercent;

    [ObservableProperty]
    private bool _hasWorkshopCollection;

    [ObservableProperty]
    private bool _hasWorkshopAddons;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadWorkshopCollectionCommand))]
    private bool _isWorkshopLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutoMountStatusText))]
    private bool _autoMountWorkshop;

    public ToolsViewModel(
        IGModFileService fileService,
        IGModMenuService menuService,
        IWorkshopService workshopService,
        ISteamLauncherService steamLauncherService,
        Action<string, StatusSeverity> setStatus,
        Action<bool>? onEscMenuStateChanged = null,
        Action<string, bool, List<string>>? onWorkshopConfigChanged = null)
    {
        _fileService = fileService;
        _menuService = menuService;
        _workshopService = workshopService;
        _steamLauncherService = steamLauncherService;
        _setStatus = setStatus;
        _onEscMenuStateChanged = onEscMenuStateChanged;
        _onWorkshopConfigChanged = onWorkshopConfigChanged;
    }

    public ObservableCollection<WorkshopAddonItem> WorkshopAddons { get; } = [];

    public string EscMenuStatusText => IsEscMenuInstalled ? "Установлено" : "Не установлено";
    public string AutoMountStatusText => AutoMountWorkshop ? "Вкл." : "Выкл.";

    public void UpdateGModPath(string gmodPath)
    {
        _gmodPath = (gmodPath ?? string.Empty).Trim();
        IsGModPathValid = _fileService.IsValidGModPath(_gmodPath);
        GModPathDisplay = string.IsNullOrWhiteSpace(_gmodPath)
            ? "Путь не задан — укажите его в «Настройках»"
            : _gmodPath;
        IsEscMenuInstalled = _menuService.IsInstalled(_gmodPath);

        _ = UpdateLocalWorkshopSummaryFromCacheAsync();
        _ = RefreshCacheSizeAsync();
    }

    public void ReloadFromConfig(LauncherConfig config)
    {
        _gmodPath = (config.GModPath ?? string.Empty).Trim();
        _accentColorHex = string.IsNullOrWhiteSpace(config.AccentColorHex)
            ? LauncherConfig.DefaultAccentColorHex
            : config.AccentColorHex;

        IsGModPathValid = _fileService.IsValidGModPath(_gmodPath);
        GModPathDisplay = string.IsNullOrWhiteSpace(_gmodPath)
            ? "Путь не задан — укажите его в «Настройках»"
            : _gmodPath;

        IsEscMenuInstalled = _menuService.IsInstalled(_gmodPath);

        _suppressWorkshopCallbacks = true;
        try
        {
            WorkshopCollectionInput = (config.WorkshopCollectionInput ?? string.Empty).Trim();
            AutoMountWorkshop = config.AutoMountWorkshop;
            _cachedAddonIds = (config.CachedWorkshopAddonIds ?? [])
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            _resolvedCollectionId = _workshopService.ExtractCollectionId(WorkshopCollectionInput) ?? string.Empty;
        }
        finally
        {
            _suppressWorkshopCallbacks = false;
        }

        _ = UpdateLocalWorkshopSummaryFromCacheAsync();
        _ = RefreshCacheSizeAsync();
    }

    public void UpdateAccentColor(string accentColorHex)
    {
        _accentColorHex = accentColorHex;
    }

    partial void OnWorkshopCollectionInputChanged(string value)
    {
        if (!_suppressWorkshopCallbacks)
        {
            _resolvedCollectionId = _workshopService.ExtractCollectionId(value) ?? string.Empty;
            _onWorkshopConfigChanged?.Invoke(value.Trim(), AutoMountWorkshop, _cachedAddonIds.ToList());
        }
    }

    public Task RefreshWorkshopSilentlyAsync() => LoadWorkshopCollectionInternalAsync(announceStatus: false, cancelInFlight: false);

    [RelayCommand]
    private Task LoadWorkshopCollectionAsync() => LoadWorkshopCollectionInternalAsync(announceStatus: true, cancelInFlight: true);

    private async Task LoadWorkshopCollectionInternalAsync(bool announceStatus, bool cancelInFlight)
    {
        var input = (WorkshopCollectionInput ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(input))
        {
            if (announceStatus)
            {
                const string msg = "Вставьте ссылку или ID коллекции Steam Workshop.";
                WorkshopSummaryText = msg;
                _setStatus(msg, StatusSeverity.Warning);
            }
            return;
        }

        if (IsWorkshopLoading && !cancelInFlight)
            return;

        _workshopCts?.Cancel();
        _workshopCts?.Dispose();
        var cts = new CancellationTokenSource();
        _workshopCts = cts;

        IsWorkshopLoading = true;
        WorkshopSummaryText = "Загрузка списка аддонов из Steam Workshop...";

        try
        {
            var gmodPath = _gmodPath;
            var result = await _workshopService.FetchCollectionAsync(input, gmodPath, cts.Token);
            if (cts.IsCancellationRequested)
                return;

            if (!result.Success)
            {
                WorkshopSummaryText = result.StatusMessage;
                if (announceStatus)
                {
                    _setStatus(result.StatusMessage, result.Severity);
                }
                return;
            }

            _resolvedCollectionId = result.CollectionId;
            _cachedAddonIds = result.Addons.Select(a => a.Id).ToList();

            WorkshopAddons.Clear();
            foreach (var addon in result.Addons)
            {
                WorkshopAddons.Add(addon);
            }

            WorkshopCollectionTitle = result.CollectionTitle;
            WorkshopSummaryText = result.StatusMessage;
            UpdateWorkshopCounters(result.InstalledCount, result.Addons.Count);
            HasWorkshopCollection = true;
            HasWorkshopAddons = WorkshopAddons.Count > 0;

            if (AutoMountWorkshop && _fileService.IsValidGModPath(gmodPath))
            {
                _workshopService.SyncAutoMountLua(gmodPath, _resolvedCollectionId, _cachedAddonIds, enabled: true);
            }

            _onWorkshopConfigChanged?.Invoke(input, AutoMountWorkshop, _cachedAddonIds.ToList());
            if (announceStatus)
            {
                _setStatus(result.StatusMessage, result.Severity);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer explicit request.
        }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested)
                return;

            var msg = $"Ошибка загрузки коллекции: {ex.Message}";
            WorkshopSummaryText = msg;
            if (announceStatus)
            {
                _setStatus(msg, StatusSeverity.Error);
            }
        }
        finally
        {
            if (ReferenceEquals(_workshopCts, cts))
            {
                IsWorkshopLoading = false;
            }
        }
    }

    [RelayCommand]
    private void OpenWorkshopInSteam()
    {
        var id = _workshopService.ExtractCollectionId(WorkshopCollectionInput);
        if (string.IsNullOrEmpty(id))
        {
            _setStatus("Укажите корректную ссылку или ID коллекции Steam Workshop.", StatusSeverity.Warning);
            return;
        }

        var result = _steamLauncherService.OpenWorkshopCollectionInSteam(id);
        _setStatus(result.Message, result.Severity);
    }

    [RelayCommand]
    private void OpenWorkshopInBrowser()
    {
        var id = _workshopService.ExtractCollectionId(WorkshopCollectionInput);
        if (string.IsNullOrEmpty(id))
        {
            _setStatus("Укажите корректную ссылку или ID коллекции Steam Workshop.", StatusSeverity.Warning);
            return;
        }

        var url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}";
        var result = _steamLauncherService.OpenUrlInBrowser(url);
        _setStatus(result.Message, result.Severity);
    }

    [RelayCommand]
    private async Task RescanWorkshopLocalAsync()
    {
        _localScanCts?.Cancel();
        _localScanCts?.Dispose();
        var cts = new CancellationTokenSource();
        _localScanCts = cts;

        try
        {
            if (WorkshopAddons.Count > 0)
            {
                var gmodPath = _gmodPath;
                var currentItems = WorkshopAddons.ToList();
                var installedIds = await _workshopService.ScanInstalledWorkshopIdsAsync(gmodPath, cts.Token);
                if (cts.IsCancellationRequested)
                    return;

                var refreshed = currentItems
                    .Select(a => new WorkshopAddonItem
                    {
                        Id = a.Id,
                        Title = a.Title,
                        FileSizeBytes = a.FileSizeBytes,
                        FileSizeDisplay = a.FileSizeDisplay,
                        IsInstalled = installedIds.Contains(a.Id)
                    })
                    .OrderBy(a => a.IsInstalled ? 1 : 0)
                    .ToList();

                WorkshopAddons.Clear();
                foreach (var item in refreshed)
                {
                    WorkshopAddons.Add(item);
                }

                var installedCount = refreshed.Count(a => a.IsInstalled);
                UpdateWorkshopCounters(installedCount, refreshed.Count);
                var missing = refreshed.Count - installedCount;
                WorkshopSummaryText = missing == 0
                    ? $"Проверка завершена: все {refreshed.Count} аддонов установлены."
                    : $"Проверка завершена: установлено {installedCount} из {refreshed.Count} (не хватает: {missing}).";
                _setStatus(WorkshopSummaryText, missing == 0 ? StatusSeverity.Success : StatusSeverity.Info);
                return;
            }

            await UpdateLocalWorkshopSummaryFromCacheAsync();
            if (!cts.IsCancellationRequested)
            {
                _setStatus(WorkshopSummaryText, StatusSeverity.Info);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer scan.
        }
    }

    [RelayCommand]
    private void ToggleAutoMountWorkshop()
    {
        var targetEnabled = !AutoMountWorkshop;

        if (targetEnabled)
        {
            if (!_fileService.IsValidGModPath(_gmodPath))
            {
                _setStatus("Папка Garry's Mod не найдена. Укажите путь в «Настройках».", StatusSeverity.Warning);
                return;
            }

            if (_cachedAddonIds.Count == 0)
            {
                _setStatus("Сначала нажмите «Загрузить коллекцию», чтобы получить список ID аддонов.", StatusSeverity.Warning);
                return;
            }

            var enableResult = _workshopService.SyncAutoMountLua(_gmodPath, _resolvedCollectionId, _cachedAddonIds, enabled: true);
            if (!enableResult.Success)
            {
                _setStatus(enableResult.Message, enableResult.Severity);
                return;
            }

            AutoMountWorkshop = true;
            _onWorkshopConfigChanged?.Invoke((WorkshopCollectionInput ?? string.Empty).Trim(), true, _cachedAddonIds.ToList());
            _setStatus(enableResult.Message, enableResult.Severity);
            return;
        }

        if (_fileService.IsValidGModPath(_gmodPath))
        {
            var disableResult = _workshopService.SyncAutoMountLua(_gmodPath, _resolvedCollectionId, _cachedAddonIds, enabled: false);
            _setStatus(disableResult.Message, disableResult.Severity);
        }
        else
        {
            _setStatus("Автоподгрузка коллекции Мастерской отключена.", StatusSeverity.Info);
        }

        AutoMountWorkshop = false;
        _onWorkshopConfigChanged?.Invoke((WorkshopCollectionInput ?? string.Empty).Trim(), false, _cachedAddonIds.ToList());
    }

    [RelayCommand]
    private void InstallEscMenu()
    {
        var result = _menuService.InstallOrUpdate(_gmodPath, _accentColorHex);
        IsEscMenuInstalled = _menuService.IsInstalled(_gmodPath);
        if (result.Success)
        {
            _onEscMenuStateChanged?.Invoke(true);
        }

        _setStatus(result.Message, result.Severity);
    }

    [RelayCommand(CanExecute = nameof(IsEscMenuInstalled))]
    private void UninstallEscMenu()
    {
        var result = _menuService.Uninstall(_gmodPath);
        IsEscMenuInstalled = _menuService.IsInstalled(_gmodPath);
        if (result.Success)
        {
            _onEscMenuStateChanged?.Invoke(false);
        }

        _setStatus(result.Message, result.Severity);
    }

    [RelayCommand(CanExecute = nameof(CanClearCache))]
    private async Task ClearCacheAsync()
    {
        if (!_fileService.IsValidGModPath(_gmodPath))
        {
            const string msg = "Папка Garry's Mod не найдена. Проверьте путь в разделе «Настройки».";
            LastCleanSummary = msg;
            _setStatus(msg, StatusSeverity.Error);
            return;
        }

        // Cancel any in-flight background size calculation so user click acts immediately.
        _cacheCts?.Cancel();
        _cacheCts?.Dispose();
        var cts = new CancellationTokenSource();
        _cacheCts = cts;

        IsClearingCache = true;
        IsBusy = true;
        _setStatus("Очистка кеша Garry's Mod...", StatusSeverity.Info);

        try
        {
            var gmodPath = _gmodPath;
            var result = await _fileService.ClearCacheAsync(gmodPath, cts.Token);
            if (cts.IsCancellationRequested)
                return;

            LastCleanSummary = result.Message;

            var severity = !result.Success
                ? StatusSeverity.Error
                : result.SkippedFiles > 0
                    ? StatusSeverity.Warning
                    : StatusSeverity.Success;

            _setStatus(result.Message, severity);

            var remainingBytes = await _fileService.CalculateCacheSizeAsync(gmodPath, cts.Token);
            if (!cts.IsCancellationRequested)
            {
                CacheSizeText = _fileService.FormatBytes(remainingBytes);
            }

            // Refresh Workshop local installed state since garrysmod/cache/workshop was cleared.
            if (WorkshopAddons.Count > 0 || _cachedAddonIds.Count > 0)
            {
                _ = RescanWorkshopLocalAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled.
        }
        catch (Exception ex)
        {
            var errorMessage = $"Не удалось очистить кеш: {ex.Message}";
            LastCleanSummary = errorMessage;
            _setStatus(errorMessage, StatusSeverity.Error);
        }
        finally
        {
            if (ReferenceEquals(_cacheCts, cts))
            {
                IsClearingCache = false;
                IsBusy = false;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanRefreshCacheSize))]
    private async Task RefreshCacheSizeAsync()
    {
        if (!_fileService.IsValidGModPath(_gmodPath))
        {
            CacheSizeText = "Недоступно";
            return;
        }

        if (IsClearingCache)
            return;

        _cacheCts?.Cancel();
        _cacheCts?.Dispose();
        var cts = new CancellationTokenSource();
        _cacheCts = cts;

        IsBusy = true;
        CacheSizeText = "Подсчёт...";

        try
        {
            var gmodPath = _gmodPath;
            var bytes = await _fileService.CalculateCacheSizeAsync(gmodPath, cts.Token);
            if (!cts.IsCancellationRequested)
            {
                CacheSizeText = _fileService.FormatBytes(bytes);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by ClearCacheAsync or a newer refresh.
        }
        catch
        {
            if (!cts.IsCancellationRequested)
            {
                CacheSizeText = "Ошибка";
            }
        }
        finally
        {
            if (ReferenceEquals(_cacheCts, cts))
            {
                IsBusy = false;
            }
        }
    }

    [RelayCommand]
    private void OpenGModFolder()
    {
        var result = _fileService.OpenGModFolder(_gmodPath);
        _setStatus(result.Message, result.Severity);
    }

    private async Task UpdateLocalWorkshopSummaryFromCacheAsync()
    {
        if (_cachedAddonIds.Count == 0)
        {
            HasWorkshopCollection = false;
            HasWorkshopAddons = false;
            WorkshopCollectionTitle = string.IsNullOrEmpty(_resolvedCollectionId)
                ? "Коллекция не выбрана"
                : $"Коллекция #{_resolvedCollectionId}";
            WorkshopSummaryText = string.IsNullOrEmpty(_resolvedCollectionId)
                ? "Вставьте ссылку или ID коллекции Steam Workshop для проверки и подгрузки аддонов."
                : "Нажмите «Загрузить коллекцию», чтобы проверить состав и наличие аддонов.";
            UpdateWorkshopCounters(0, 0);
            return;
        }

        _localScanCts?.Cancel();
        _localScanCts?.Dispose();
        var cts = new CancellationTokenSource();
        _localScanCts = cts;

        try
        {
            var gmodPath = _gmodPath;
            var cachedIds = _cachedAddonIds.ToList();
            var installedIds = await _workshopService.ScanInstalledWorkshopIdsAsync(gmodPath, cts.Token);
            if (cts.IsCancellationRequested)
                return;

            var installedCount = cachedIds.Count(id => installedIds.Contains(id));
            HasWorkshopCollection = true;
            WorkshopCollectionTitle = string.IsNullOrEmpty(_resolvedCollectionId)
                ? "Сохранённая коллекция"
                : $"Коллекция #{_resolvedCollectionId}";
            UpdateWorkshopCounters(installedCount, cachedIds.Count);
            WorkshopSummaryText = installedCount == cachedIds.Count
                ? $"По локальной проверке установлены все {cachedIds.Count} аддонов."
                : $"Локально найдено {installedCount} из {cachedIds.Count} аддонов. Нажмите «Загрузить коллекцию» для списка.";
        }
        catch (OperationCanceledException)
        {
            // Superseded.
        }
    }

    private void UpdateWorkshopCounters(int installed, int total)
    {
        WorkshopInstalledText = $"{installed} / {total}";
        WorkshopInstallPercent = total > 0 ? Math.Round(installed * 100.0 / total, 1) : 0.0;
    }

    private bool CanClearCache() => !IsClearingCache;
    private bool CanRefreshCacheSize() => !IsClearingCache && !IsBusy;
}
