using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using TruthBullet.Behaviors;
using TruthBullet.Services;
using TruthBullet.ViewModels;
using TruthBullet.Views;

namespace TruthBullet;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var fileService = new GModFileService();
            var steamLauncherService = new SteamLauncherService();
            var configService = new ConfigService(fileService);
            var serverListService = new ServerListService();
            var themeService = new ThemeService();
            var menuService = new GModMenuService(fileService, themeService);
            var workshopService = new WorkshopService(fileService);
            var discordPresenceService = new DiscordPresenceService(fileService);
            var soundService = new UiSoundService();

            ButtonSound.SoundService = soundService;

            MainWindow? mainWindow = null;
            var platformUiService = new AvaloniaPlatformUiService(() => TopLevel.GetTopLevel(mainWindow));

            var viewModel = new MainWindowViewModel(
                fileService,
                steamLauncherService,
                configService,
                serverListService,
                platformUiService,
                themeService,
                menuService,
                workshopService,
                discordPresenceService,
                soundService);

            discordPresenceService.Start();

            mainWindow = new MainWindow
            {
                DataContext = viewModel
            };

            desktop.MainWindow = mainWindow;
            desktop.Exit += (_, _) =>
            {
                viewModel.FlushPendingConfigSave();
                viewModel.DisposeBackgroundAnimation();
                discordPresenceService.Dispose();
                soundService.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
