using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TruthBullet.Services;

namespace TruthBullet.Behaviors;

public class ButtonSound : AvaloniaObject
{
    public static IUiSoundService? SoundService { get; set; }

    public static readonly AttachedProperty<bool> PlayClickProperty =
        AvaloniaProperty.RegisterAttached<ButtonSound, Button, bool>("PlayClick");

    static ButtonSound()
    {
        PlayClickProperty.Changed.AddClassHandler<Button>(OnPlayClickChanged);
    }

    public static bool GetPlayClick(Button button) => button.GetValue(PlayClickProperty);

    public static void SetPlayClick(Button button, bool value) => button.SetValue(PlayClickProperty, value);

    private static void OnPlayClickChanged(Button button, AvaloniaPropertyChangedEventArgs args)
    {
        button.Click -= OnButtonClick;

        if (args.NewValue is true)
        {
            button.Click += OnButtonClick;
        }
    }

    private static void OnButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { IsEffectivelyEnabled: true })
        {
            SoundService?.PlayClick();
        }
    }
}
