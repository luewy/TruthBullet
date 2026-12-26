using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TruthBullet.Models;
using TruthBullet.Services;

namespace TruthBullet.ViewModels;

public partial class CategoryFilterItem : ObservableObject
{
    public CategoryFilterItem(string name, bool isSelected)
    {
        Name = name;
        _isSelected = isSelected;
    }

    public string Name { get; }

    [ObservableProperty]
    private bool _isSelected;
}

public partial class ServersViewModel : ViewModelBase
{
    private const string AllCategory = "Все";

    private readonly ISteamLauncherService _steamLauncherService;
    private readonly IGModFileService _fileService;
    private readonly IGModMenuService _menuService;
    private readonly IServerListService _serverListService;
    private readonly IPlatformUiService _platformUiService;
    private readonly Action<string, StatusSeverity> _setStatus;
    private readonly Action? _onServersUpdated;

    private string _gmodPath = string.Empty;
    private string _launchArguments = LauncherConfig.DefaultLaunchArguments;
    private string _accentColorHex = LauncherConfig.DefaultAccentColorHex;
    private bool _syncInGameEscMenu;
    private bool _useDirectSteamConnect;
    private GModGameSettings _gameSettings = new();
    private List<ServerEntry> _localConfiguredServers = [];
    private List<ServerEntry> _allServers = [];
    private bool _hasManualSelection;
    private CancellationTokenSource? _refreshCts;
    private CancellationTokenSource? _consoleLogCts;
    private CancellationTokenSource? _launchCooldownCts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateBadgeText))]
    [NotifyPropertyChangedFor(nameof(PlayButtonText))]
    [NotifyPropertyChangedFor(nameof(IsLaunchBusy))]
    [NotifyCanExecuteChangedFor(nameof(PlaySelectedServerCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReconnectLastIpCommand))]
    private LauncherState _launcherState = LauncherState.Ready;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedServerName))]
    [NotifyPropertyChangedFor(nameof(SelectedServerAddress))]
    [NotifyPropertyChangedFor(nameof(SelectedServerMap))]
    [NotifyPropertyChangedFor(nameof(SelectedServerOnline))]
    [NotifyPropertyChangedFor(nameof(SelectedServerPing))]
    [NotifyPropertyChangedFor(nameof(HasSelectedServerMap))]
    [NotifyPropertyChangedFor(nameof(HasSelectedServerOnline))]
    [NotifyPropertyChangedFor(nameof(HasSelectedServerPing))]
    [NotifyPropertyChangedFor(nameof(SelectedServerFillPercent))]
    [NotifyPropertyChangedFor(nameof(SelectedServerFillPercentDisplay))]
    [NotifyPropertyChangedFor(nameof(IsSelectedServerLowLoad))]
    [NotifyPropertyChangedFor(nameof(IsSelectedServerMediumLoad))]
    [NotifyPropertyChangedFor(nameof(IsSelectedServerHighLoad))]
    [NotifyCanExecuteChangedFor(nameof(PlaySelectedServerCommand))]
    private ServerEntry? _selectedServer;

    [ObservableProperty]
    private string _lastFoundIp = string.Empty;

    [ObservableProperty]
    private string _lastIpStatusText = "Поиск последнего адреса в console.log...";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReconnectLastIpCommand))]
    private bool _hasLastIp;

    [ObservableProperty]
    private string _launchArgsSummary = LauncherConfig.DefaultLaunchArguments;

    [ObservableProperty]
    private string _selectedCategory = AllCategory;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshServersCommand))]
    [NotifyPropertyChangedFor(nameof(StateBadgeText))]
    private bool _isLoadingServers;

    [ObservableProperty]
    private string _serverSourceLabel = "Локально";

    [ObservableProperty]
    private bool _hasLiveQueryData;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalOnlineSummary))]
    private int _totalPlayersOnline;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalOnlineSummary))]
    private int _totalMaxPlayers;

    public ServersViewModel(
        ISteamLauncherService steamLauncherService,
        IGModFileService fileService,
        IGModMenuService menuService,
        IServerListService serverListService,
        IPlatformUiService platformUiService,
        Action<string, StatusSeverity> setStatus,
        Action? onServersUpdated = null)
    {
        _steamLauncherService = steamLauncherService;
        _fileService = fileService;
        _menuService = menuService;
        _serverListService = serverListService;
        _platformUiService = platformUiService;
        _setStatus = setStatus;
        _onServersUpdated = onServersUpdated;

        RebuildCategories();
    }

    public ObservableCollection<ServerEntry> Servers { get; } = [];
    public ObservableCollection<CategoryFilterItem> Categories { get; } = [];

    public bool HasServers => Servers.Count > 0;
    public bool IsLaunchBusy => LauncherState is LauncherState.PreparingConfig or LauncherState.Launching;

    public string StateBadgeText => LauncherState switch
    {
        LauncherState.MissingGamePath => "УКАЖИТЕ ПУТЬ",
        LauncherState.QueryingServers => "ОПРОС UDP",
        LauncherState.PreparingConfig => "ПОДГОТОВКА",
        LauncherState.Launching => "ЗАПУСК...",
        LauncherState.GameRunning => "В ИГРЕ",
        _ => IsLoadingServers ? "ОПРОС UDP" : "ГОТОВ"
    };

    public string PlayButtonText => LauncherState switch
    {
        LauncherState.PreparingConfig or LauncherState.Launching => "Запуск...",
        LauncherState.GameRunning => "Подключиться",
        _ => "Играть"
    };

    public string SelectedServerName => SelectedServer?.Name ?? "Сервер не выбран";
    public string SelectedServerAddress => SelectedServer?.Address ?? string.Empty;
    public string SelectedServerMap => SelectedServer?.Map ?? string.Empty;
    public string SelectedServerOnline => SelectedServer?.OnlineDisplay ?? "—";
    public string SelectedServerPing => SelectedServer?.PingDisplay ?? "—";
    public bool HasSelectedServerMap => SelectedServer?.HasMap == true;
    public bool HasSelectedServerOnline => SelectedServer?.HasOnlineInfo == true;
    public bool HasSelectedServerPing => SelectedServer?.HasPing == true;
    public double SelectedServerFillPercent => SelectedServer?.FillPercent ?? 0.0;
    public string SelectedServerFillPercentDisplay => SelectedServer?.FillPercentDisplay ?? "—";
    public bool IsSelectedServerLowLoad => SelectedServer?.IsLowLoad == true;
    public bool IsSelectedServerMediumLoad => SelectedServer?.IsMediumLoad == true;
    public bool IsSelectedServerHighLoad => SelectedServer?.IsHighLoad == true;

    public string TotalOnlineSummary => TotalMaxPlayers > 0
        ? $"{TotalPlayersOnline} / {TotalMaxPlayers}"
        : $"{_allServers.Count} серв.";

    partial void OnSelectedServerChanged(ServerEntry? oldValue, ServerEntry? newValue)
    {
        if (oldValue is not null)
            oldValue.IsSelected = false;

        if (newValue is not null)
            newValue.IsSelected = true;
    }

    public void UpdateSystemPaths(string gmodPath, string launchArguments)
    {
        _gmodPath = (gmodPath ?? string.Empty).Trim();
        _launchArguments = (launchArguments ?? string.Empty).Trim();
        LaunchArgsSummary = string.IsNullOrWhiteSpace(_launchArguments)
            ? "Без дополнительных параметров"
            : _launchArguments;

        if (!IsLaunchBusy)
        {
            LauncherState = ComputeIdleState();
        }

        _ = RefreshConsoleLogInternalAsync(announceStatus: false);
    }

    public void ReloadFromConfig(LauncherConfig config)
    {
        _gmodPath = (config.GModPath ?? string.Empty).Trim();
        _launchArguments = (config.LaunchArguments ?? string.Empty).Trim();
        _accentColorHex = string.IsNullOrWhiteSpace(config.AccentColorHex)
            ? LauncherConfig.DefaultAccentColorHex
            : config.AccentColorHex;
        _syncInGameEscMenu = config.SyncInGameEscMenu;
        _useDirectSteamConnect = config.UseDirectSteamConnect;
        _gameSettings = config.GameSettings ?? new GModGameSettings();
        LaunchArgsSummary = string.IsNullOrWhiteSpace(_launchArguments)
            ? "Без дополнительных параметров"
            : _launchArguments;

        _localConfiguredServers = config.Servers.ToList();

        if (!HasLiveQueryData)
        {
            _allServers = _localConfiguredServers.ToList();
            RebuildCategories();
            ApplyFilterAndSort();
        }

        if (!IsLaunchBusy)
        {
            LauncherState = ComputeIdleState();
        }

        _ = RefreshConsoleLogInternalAsync(announceStatus: false);
    }

    [RelayCommand(CanExecute = nameof(CanRefreshServers))]
    private async Task RefreshServersAsync()
    {
        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        var cts = new CancellationTokenSource();
        _refreshCts = cts;

        IsLoadingServers = true;
        if (!IsLaunchBusy)
        {
            LauncherState = LauncherState.QueryingServers;
        }
        ServerSourceLabel = "Опрос UDP...";

        try
        {
            var snapshot = _localConfiguredServers.ToList();
            var result = await _serverListService.QueryServersAsync(snapshot, cts.Token);
            if (cts.IsCancellationRequested)
                return;

            _allServers = result.Servers.ToList();
            HasLiveQueryData = result.RespondingCount > 0;
            ServerSourceLabel = result.RespondingCount > 0
                ? $"UDP A2S ({result.RespondingCount}/{result.Servers.Count})"
                : "Локально";

            RebuildCategories();
            ApplyFilterAndSort();
            _setStatus(result.StatusMessage, result.Severity);
            _onServersUpdated?.Invoke();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer refresh call.
        }
        finally
        {
            if (ReferenceEquals(_refreshCts, cts))
            {
                IsLoadingServers = false;
                if (!IsLaunchBusy)
                {
                    LauncherState = ComputeIdleState();
                }
            }
        }
    }

    [RelayCommand]
    private void SelectCategory(CategoryFilterItem? categoryItem)
    {
        if (categoryItem is null)
            return;

        SelectedCategory = categoryItem.Name;
        foreach (var item in Categories)
        {
            item.IsSelected = item.Name.Equals(SelectedCategory, StringComparison.OrdinalIgnoreCase);
        }

        ApplyFilterAndSort();
    }

    [RelayCommand]
    private void SelectServer(ServerEntry? server)
    {
        if (server is null)
            return;

        _hasManualSelection = true;
        SelectedServer = server;
        _setStatus($"Выбран сервер: {server.Name} ({server.Address})", StatusSeverity.Info);
    }

    [RelayCommand(CanExecute = nameof(CanPlaySelectedServer))]
    private async Task PlaySelectedServerAsync()
    {
        var target = SelectedServer;

        if (target is { MaxPlayers: > 0 } && target.PlayersOnline >= target.MaxPlayers)
        {
            var available = PickBestAvailableServer(_allServers);
            if (available is not null && (available.MaxPlayers <= 0 || available.PlayersOnline < available.MaxPlayers))
            {
                target = available;
                _hasManualSelection = false;
            }
        }

        await PlayServerAsync(target);
    }

    public void UpdateGameSettings(GModGameSettings settings)
    {
        _gameSettings = settings;
    }

    public void UpdateEscMenuSync(bool sync, string accentColorHex)
    {
        _syncInGameEscMenu = sync;
        _accentColorHex = accentColorHex;
    }

    public void UpdateDirectSteamConnect(bool enabled)
    {
        _useDirectSteamConnect = enabled;
    }

    [RelayCommand]
    private async Task PlayServerAsync(ServerEntry? server)
    {
        if (server is null)
            return;

        SelectedServer = server;
        await PrepareAndLaunchAsync(server.Address);
    }

    private async Task PrepareAndLaunchAsync(string address)
    {
        if (IsLaunchBusy)
            return;

        LauncherState = LauncherState.PreparingConfig;

        var gmodPath = _gmodPath;
        var launchArgs = _launchArguments;
        var accentHex = _accentColorHex;
        var syncMenu = _syncInGameEscMenu;
        var useDirect = _useDirectSteamConnect;
        var gameSettings = _gameSettings;

        OperationResult launchResult;
        string? configWarning = null;

        try
        {
            (launchResult, configWarning) = await Task.Run(() =>
            {
                var effectiveArgs = launchArgs;
                string? warning = null;

                if (syncMenu)
                {
                    if (_fileService.IsValidGModPath(gmodPath))
                    {
                        var menuRes = _menuService.InstallOrUpdate(gmodPath, accentHex);
                        if (!menuRes.Success)
                        {
                            warning = menuRes.Message;
                        }
                    }
                    else
                    {
                        warning = "Esc-меню не обновлено: путь к Garry's Mod не указан или неверен.";
                    }
                }

                if (gameSettings.ApplyGameConfig)
                {
                    var cfgResult = _fileService.WriteGModSettingsConfig(gmodPath, gameSettings);
                    if (!cfgResult.Success)
                    {
                        warning = warning is null
                            ? cfgResult.Message
                            : $"{warning} {cfgResult.Message}";
                    }

                    effectiveArgs = _fileService.BuildEffectiveLaunchArguments(launchArgs, gameSettings, cfgResult.Success);
                }
                else if (_fileService.IsValidGModPath(gmodPath))
                {
                    // Ensure stale truthbullet.cfg include is removed from autoexec.cfg when disabled.
                    _ = _fileService.SyncAutoExecConfig(gmodPath, enabled: false);
                }

                var res = _steamLauncherService.LaunchServer(address, effectiveArgs, gmodPath, useDirect);
                return (res, warning);
            });
        }
        catch (Exception ex)
        {
            LauncherState = ComputeIdleState();
            _setStatus($"Ошибка при запуске Garry's Mod: {ex.Message}", StatusSeverity.Error);
            return;
        }

        if (!launchResult.Success)
        {
            LauncherState = ComputeIdleState();
            _setStatus(launchResult.Message, launchResult.Severity);
            return;
        }

        if (!string.IsNullOrWhiteSpace(configWarning))
        {
            _setStatus($"{launchResult.Message} ({configWarning})", StatusSeverity.Warning);
        }
        else
        {
            _setStatus(launchResult.Message, launchResult.Severity);
        }

        LauncherState = LauncherState.Launching;

        _launchCooldownCts?.Cancel();
        _launchCooldownCts?.Dispose();
        var cooldownCts = new CancellationTokenSource();
        _launchCooldownCts = cooldownCts;

        try
        {
            await Task.Delay(2800, cooldownCts.Token);
            if (!cooldownCts.IsCancellationRequested)
            {
                LauncherState = ComputeIdleState();
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded.
        }
    }

    [RelayCommand]
    private async Task CopyIpAsync(ServerEntry? server)
    {
        if (server is null || string.IsNullOrWhiteSpace(server.Address))
        {
            _setStatus("Адрес сервера пуст.", StatusSeverity.Warning);
            return;
        }

        var copied = await _platformUiService.CopyToClipboardAsync(server.Address);
        if (copied)
        {
            _setStatus($"IP скопирован в буфер обмена: {server.Address}", StatusSeverity.Success);
        }
        else
        {
            _setStatus("Не удалось скопировать адрес в буфер обмена.", StatusSeverity.Error);
        }
    }

    [RelayCommand(CanExecute = nameof(CanReconnectLastIp))]
    private async Task ReconnectLastIpAsync()
    {
        if (string.IsNullOrWhiteSpace(LastFoundIp))
            return;

        await PrepareAndLaunchAsync(LastFoundIp);
    }

    [RelayCommand]
    private Task RefreshConsoleLogAsync() => RefreshConsoleLogInternalAsync(announceStatus: true);

    [RelayCommand]
    private void LaunchWithoutParams()
    {
        var result = _steamLauncherService.LaunchWithoutParameters();
        _setStatus(result.Message, result.Severity);
    }

    private bool CanRefreshServers() => !IsLoadingServers;
    private bool CanPlaySelectedServer() => SelectedServer is not null && !IsLaunchBusy;
    private bool CanReconnectLastIp() => HasLastIp && !IsLaunchBusy;

    private LauncherState ComputeIdleState()
    {
        if (_steamLauncherService.IsGameRunning())
            return LauncherState.GameRunning;

        if (!_fileService.IsValidGModPath(_gmodPath))
            return LauncherState.MissingGamePath;

        return IsLoadingServers ? LauncherState.QueryingServers : LauncherState.Ready;
    }

    private void RebuildCategories()
    {
        var discovered = new List<string> { AllCategory, "Лобби" };
        foreach (var server in _allServers)
        {
            var cat = string.IsNullOrWhiteSpace(server.Category) ? "Лобби" : server.Category.Trim();
            if (!discovered.Any(c => c.Equals(cat, StringComparison.OrdinalIgnoreCase)))
            {
                discovered.Add(cat);
            }
        }

        if (!discovered.Any(c => c.Equals(SelectedCategory, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedCategory = AllCategory;
        }

        Categories.Clear();
        foreach (var cat in discovered)
        {
            Categories.Add(new CategoryFilterItem(cat, cat.Equals(SelectedCategory, StringComparison.OrdinalIgnoreCase)));
        }
    }

    private void ApplyFilterAndSort()
    {
        var previousAddress = SelectedServer?.Address;

        IEnumerable<ServerEntry> query = _allServers;
        if (!SelectedCategory.Equals(AllCategory, StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(s =>
                string.Equals(
                    string.IsNullOrWhiteSpace(s.Category) ? "Лобби" : s.Category.Trim(),
                    SelectedCategory,
                    StringComparison.OrdinalIgnoreCase));
        }

        var filteredSorted = query
            .OrderByDescending(s => s.PlayersOnline)
            .ThenByDescending(s => s.IsResponding)
            .ThenBy(s => s.PingMs ?? int.MaxValue)
            .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        Servers.Clear();
        foreach (var server in filteredSorted)
        {
            Servers.Add(server);
        }

        TotalPlayersOnline = _allServers.Sum(s => s.PlayersOnline);
        TotalMaxPlayers = _allServers.Sum(s => s.MaxPlayers);

        var manualMatch = _hasManualSelection && !string.IsNullOrWhiteSpace(previousAddress)
            ? Servers.FirstOrDefault(s =>
                string.Equals(s.Address, previousAddress, StringComparison.OrdinalIgnoreCase) &&
                (s.MaxPlayers <= 0 || s.PlayersOnline < s.MaxPlayers))
            : null;

        if (manualMatch is not null)
        {
            SelectedServer = manualMatch;
        }
        else
        {
            _hasManualSelection = false;
            SelectedServer = PickBestAvailableServer(Servers);
        }

        OnPropertyChanged(nameof(HasServers));
        OnPropertyChanged(nameof(TotalOnlineSummary));
        _onServersUpdated?.Invoke();
    }

    private static ServerEntry? PickBestAvailableServer(IEnumerable<ServerEntry> candidates)
    {
        var list = candidates.ToList();
        if (list.Count == 0)
            return null;

        // 1. Prefer responding servers with free slots, fullest first, then lowest ping.
        var bestLive = list
            .Where(s => s.IsResponding && s.MaxPlayers > 0 && s.PlayersOnline < s.MaxPlayers)
            .OrderByDescending(s => s.PlayersOnline)
            .ThenBy(s => s.PingMs ?? int.MaxValue)
            .FirstOrDefault();

        if (bestLive is not null)
            return bestLive;

        // 2. Fallback to any server that is not known to be full.
        var bestOpen = list
            .Where(s => s.MaxPlayers <= 0 || s.PlayersOnline < s.MaxPlayers)
            .OrderByDescending(s => s.PlayersOnline)
            .ThenBy(s => s.PingMs ?? int.MaxValue)
            .FirstOrDefault();

        return bestOpen ?? list[0];
    }

    private async Task RefreshConsoleLogInternalAsync(bool announceStatus)
    {
        _consoleLogCts?.Cancel();
        _consoleLogCts?.Dispose();
        var cts = new CancellationTokenSource();
        _consoleLogCts = cts;

        try
        {
            var gmodPath = _gmodPath;
            var result = await _fileService.GetLastServerIpFromConsoleLogAsync(gmodPath, cts.Token);
            if (cts.IsCancellationRequested)
                return;

            HasLastIp = result.Found && !string.IsNullOrWhiteSpace(result.LastAddress);
            LastFoundIp = result.LastAddress ?? string.Empty;
            LastIpStatusText = result.Found
                ? "Последний адрес из garrysmod/console.log"
                : result.Message;

            if (announceStatus)
            {
                _setStatus(result.Message, result.Found ? StatusSeverity.Success : StatusSeverity.Warning);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer refresh.
        }
    }
}
