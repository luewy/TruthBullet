using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace TruthBullet.Behaviors;

public class SmoothScroll : AvaloniaObject
{
    private const double WheelStep = 78.0;
    private const double SmoothingFactor = 0.22;

    private static readonly ConditionalWeakTable<ScrollViewer, SmoothScrollState> States = new();

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<SmoothScroll, ScrollViewer, bool>("IsEnabled");

    static SmoothScroll()
    {
        IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);
    }

    public static bool GetIsEnabled(ScrollViewer viewer) => viewer.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(ScrollViewer viewer, bool value) => viewer.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(ScrollViewer viewer, AvaloniaPropertyChangedEventArgs args)
    {
        if (States.TryGetValue(viewer, out var existing))
        {
            existing.Detach();
            States.Remove(viewer);
        }

        if (args.NewValue is true)
        {
            var state = new SmoothScrollState(viewer);
            state.Attach();
            States.Add(viewer, state);
        }
    }

    private sealed class SmoothScrollState
    {
        private readonly ScrollViewer _viewer;
        private readonly DispatcherTimer _timer;
        private double _targetY;
        private bool _isAnimating;

        public SmoothScrollState(ScrollViewer viewer)
        {
            _viewer = viewer;
            _timer = new DispatcherTimer(
                TimeSpan.FromMilliseconds(14),
                DispatcherPriority.Render,
                OnTick);
        }

        public void Attach()
        {
            _viewer.AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel);
            _viewer.DetachedFromVisualTree += OnDetached;
        }

        public void Detach()
        {
            _timer.Stop();
            _isAnimating = false;
            _viewer.RemoveHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged);
            _viewer.DetachedFromVisualTree -= OnDetached;
        }

        private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            _timer.Stop();
            _isAnimating = false;
        }

        private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
        {
            if (Math.Abs(e.Delta.Y) < 0.001)
                return;

            var maxY = Math.Max(0.0, _viewer.Extent.Height - _viewer.Viewport.Height);
            if (maxY <= 0.5)
                return;

            if (!_isAnimating)
            {
                _targetY = _viewer.Offset.Y;
            }

            _targetY = Math.Clamp(_targetY - (e.Delta.Y * WheelStep), 0.0, maxY);
            e.Handled = true;

            if (!_isAnimating)
            {
                _isAnimating = true;
                _timer.Start();
            }
        }

        private void OnTick(object? sender, EventArgs e)
        {
            var maxY = Math.Max(0.0, _viewer.Extent.Height - _viewer.Viewport.Height);
            _targetY = Math.Clamp(_targetY, 0.0, maxY);

            var currentY = _viewer.Offset.Y;
            var delta = _targetY - currentY;

            if (Math.Abs(delta) < 0.6)
            {
                _viewer.Offset = new Vector(_viewer.Offset.X, _targetY);
                _timer.Stop();
                _isAnimating = false;
                return;
            }

            var nextY = currentY + (delta * SmoothingFactor);
            _viewer.Offset = new Vector(_viewer.Offset.X, nextY);
        }
    }
}
