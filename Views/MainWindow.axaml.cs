using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using TruthBullet.ViewModels;

namespace TruthBullet.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        KeyDown += Window_KeyDown;
        Closing += Window_Closing;
        PropertyChanged += Window_PropertyChanged;
        UpdateMaximizeIcon();
    }

    private void Window_PropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
        {
            UpdateMaximizeIcon();
        }
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.FlushPendingConfigSave();
        }
    }

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || !vm.IsAnyOverlayOpen)
            return;

        if (vm.IsSettingsOverlayOpen && vm.SettingsPage.IsCapturingBind)
        {
            if (e.Key == Key.Escape)
            {
                vm.SettingsPage.CancelBindCapture();
            }
            else if (e.Key == Key.R)
            {
                vm.SettingsPage.ClearActiveBind();
            }
            else
            {
                vm.SettingsPage.ApplyCapturedKey(MapAvaloniaKeyToSourceBind(e.Key));
            }
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            vm.CloseOverlaysCommand.Execute(null);
            vm.FlushPendingConfigSave();
            e.Handled = true;
            return;
        }

        if (vm.IsSettingsOverlayOpen && e.Source is not TextBox)
        {
            switch (e.Key)
            {
                case Key.Q:
                    vm.SettingsPage.PreviousSectionCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.E:
                    vm.SettingsPage.NextSectionCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.R:
                    vm.SettingsPage.ResetCurrentSectionCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
        }
    }

    private static string MapAvaloniaKeyToSourceBind(Key key) => key switch
    {
        Key.Space => "space",
        Key.LeftCtrl or Key.RightCtrl => "ctrl",
        Key.LeftShift or Key.RightShift => "shift",
        Key.LeftAlt or Key.RightAlt => "alt",
        Key.Tab => "tab",
        Key.Return => "enter",
        Key.Back => "backspace",
        _ => key.ToString().ToLowerInvariant()
    };

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (e.ClickCount == 2)
        {
            ToggleMaximizeRestore();
        }
        else
        {
            BeginMoveDrag(e);
        }
    }

    private void MinimizeButton_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeRestoreButton_Click(object? sender, RoutedEventArgs e)
    {
        ToggleMaximizeRestore();
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void UpdateMaximizeIcon()
    {
        var isMaximized = WindowState == WindowState.Maximized;
        MaximizeIcon.IsVisible = !isMaximized;
        RestoreIcon.IsVisible = isMaximized;
        ToolTip.SetTip(MaximizeRestoreButton, isMaximized ? "Восстановить" : "Развернуть");
    }
}
