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

    public void ReloadFromConfig(LauncherConfig config)
    {
        _gmodPath = config.GModPath ?? string.Empty;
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

        RefreshConsoleLogInternal(announceStatus: false);
    }

    [RelayCommand(CanExecute = nameof(CanRefreshServers))]
    private async Task RefreshServersAsync()
    {
        IsLoadingServers = true;
        ServerSourceLabel = "Опрос UDP...";

        try
        {
            var result = await _serverListService.QueryServersAsync(_localConfiguredServers);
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
        finally
        {
            IsLoadingServers = false;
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
    private void PlaySelectedServer()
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

        PlayServer(target);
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
    private void PlayServer(ServerEntry? server)
    {
        if (server is null)
            return;

        SelectedServer = server;
        PrepareAndLaunch(server.Address);
    }

    private void PrepareAndLaunch(string address)
    {
        var effectiveArgs = _launchArguments;

        if (_syncInGameEscMenu && _fileService.IsValidGModPath(_gmodPath))
        {
            _menuService.InstallOrUpdate(_gmodPath, _accentColorHex);
        }

        if (_gameSettings.ApplyGameConfig)
        {
            var cfgResult = _fileService.WriteGModSettingsConfig(_gmodPath, _gameSettings);
            effectiveArgs = _fileService.BuildEffectiveLaunchArguments(_launchArguments, _gameSettings, cfgResult.Success);
        }

        var result = _steamLauncherService.LaunchServer(address, effectiveArgs, _gmodPath, _useDirectSteamConnect);
        _setStatus(result.Message, result.Severity);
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

    [RelayCommand(CanExecute = nameof(HasLastIp))]
    private void ReconnectLastIp()
    {
        if (string.IsNullOrWhiteSpace(LastFoundIp))
            return;

        PrepareAndLaunch(LastFoundIp);
    }

    [RelayCommand]
    private void RefreshConsoleLog()
    {
        RefreshConsoleLogInternal(announceStatus: true);
    }

    [RelayCommand]
    private void LaunchWithoutParams()
    {
        var result = _steamLauncherService.LaunchWithoutParameters();
        _setStatus(result.Message, result.Severity);
    }

    private bool CanRefreshServers() => !IsLoadingServers;
    private bool CanPlaySelectedServer() => SelectedServer is not null;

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

    private void RefreshConsoleLogInternal(bool announceStatus)
    {
        var result = _fileService.GetLastServerIpFromConsoleLog(_gmodPath);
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
}
