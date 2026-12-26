using Avalonia.Controls;
using Avalonia.Input;
using TruthBullet.ViewModels;

namespace TruthBullet.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    private void SettingRow_PointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Control { Tag: string rawTag } && DataContext is SettingsViewModel vm)
        {
            var sepIndex = rawTag.IndexOf('|');
            if (sepIndex > 0)
            {
                var title = rawTag[..sepIndex].Trim();
                var body = rawTag[(sepIndex + 1)..].Trim();
                vm.ShowDescription(title, body);
            }
        }
    }
}
