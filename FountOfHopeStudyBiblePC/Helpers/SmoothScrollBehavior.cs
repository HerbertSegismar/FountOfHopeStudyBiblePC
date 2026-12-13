using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FountOfHopeStudyBiblePC.Helpers
{
    public static class SmoothScrollBehavior
    {
        private const double LerpFactor = 0.14;
        private const double SnapThreshold = 0.35;
        private const double WheelScrollLines = 3.0;
        private const double VelocityScale = 0.24;
        private const double VelocityDecay = 0.93;
        private const double VelocityCutoff = 0.15;
        private const double MaxVelocity = 60.0;

        private static readonly ConditionalWeakTable<ScrollViewer, ScrollState> States = new();
        private static bool _installed;

        public static readonly DependencyProperty SkipSmoothScrollProperty =
            DependencyProperty.RegisterAttached(
                "SkipSmoothScroll",
                typeof(bool),
                typeof(SmoothScrollBehavior),
                new PropertyMetadata(false));

        public static bool GetSkipSmoothScroll(DependencyObject obj)
            => (bool)obj.GetValue(SkipSmoothScrollProperty);

        public static void SetSkipSmoothScroll(DependencyObject obj, bool value)
            => obj.SetValue(SkipSmoothScrollProperty, value);

        public static void Install()
        {
            if (_installed) return;
            _installed = true;

            EventManager.RegisterClassHandler(
                typeof(ScrollViewer),
                UIElement.PreviewMouseWheelEvent,
                new MouseWheelEventHandler(OnPreviewMouseWheel));
        }

        public static void Stop(ScrollViewer sv)
        {
            if (States.TryGetValue(sv, out var state))
                state.Stop();
        }

        private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is not ScrollViewer sv) return;
            if (GetSkipSmoothScroll(sv)) return;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) return;
            if (e.Delta == 0) return;
            if (sv.ScrollableHeight <= 0) return;

            e.Handled = true;

            var state = States.GetValue(sv, key => new ScrollState((ScrollViewer)key));

            if (!state.IsAnimating)
            {
                state.Target = sv.VerticalOffset;
                state.Velocity = 0;
            }

            double fontSize = sv.FontSize > 0 ? sv.FontSize : 14.0;
            double lineHeight = fontSize * 1.333;
            double notches = e.Delta / 120.0;
            double step = notches * lineHeight * WheelScrollLines;

            double maxOffset = Math.Max(0, sv.ScrollableHeight);
            state.Target = Math.Clamp(state.Target - step, 0, maxOffset);
            state.Velocity += -step * VelocityScale;
            state.Velocity = Math.Clamp(state.Velocity, -MaxVelocity, MaxVelocity);

            state.Start();
        }

        private sealed class ScrollState
        {
            private readonly ScrollViewer _owner;
            public double Target;
            public double Velocity;
            public double LastSetOffset = -1;
            public bool IsAnimating;

            public ScrollState(ScrollViewer owner) => _owner = owner;

            public void Start()
            {
                if (IsAnimating) return;
                IsAnimating = true;
                LastSetOffset = -1;
                _owner.ScrollChanged += OnScrollChanged;
                CompositionTarget.Rendering += OnRendering;
            }

            public void Stop()
            {
                if (!IsAnimating) return;
                IsAnimating = false;
                Velocity = 0;
                _owner.ScrollChanged -= OnScrollChanged;
                CompositionTarget.Rendering -= OnRendering;
            }

            private void OnRendering(object? sender, EventArgs e)
            {
                double maxOffset = Math.Max(0, _owner.ScrollableHeight);

                if (Velocity != 0)
                {
                    Target = Math.Clamp(Target + Velocity, 0, maxOffset);
                    Velocity *= VelocityDecay;
                    if (Math.Abs(Velocity) < VelocityCutoff) Velocity = 0;
                }

                Target = Math.Clamp(Target, 0, maxOffset);

                double current = _owner.VerticalOffset;
                double delta = Target - current;

                if (Velocity == 0 && Math.Abs(delta) <= SnapThreshold)
                {
                    LastSetOffset = Target;
                    _owner.ScrollToVerticalOffset(Target);
                    Stop();
                    return;
                }

                double next = current + delta * LerpFactor;
                LastSetOffset = next;
                _owner.ScrollToVerticalOffset(next);
            }

            private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
            {
                if (e.VerticalChange == 0) return;
                if (Math.Abs(_owner.VerticalOffset - LastSetOffset) < 0.01) return;

                Velocity = 0;
                Target = _owner.VerticalOffset;
                Stop();
            }
        }
    }
}