using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;

namespace DisplayFlow.Services;

public static class IdentifyService
{
    public static void ShowIdentifyOverlays()
    {
        var screens = Screen.AllScreens;
        var windows = new List<Window>();

        for (int i = 0; i < screens.Length; i++)
        {
            var screen = screens[i];
            int number = i + 1;

            var badge = new Border
            {
                Width = 156,
                Height = 156,
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(232, 24, 24, 28)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(220, 38, 38)),
                BorderThickness = new Thickness(2),
                Opacity = 0,
                RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(0.88, 0.88),
                Child = new TextBlock
                {
                    Text = number.ToString(),
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 72,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };

            var win = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                Topmost = true,
                ShowInTaskbar = false,
                ShowActivated = false,
                IsHitTestVisible = false,
                Width = 180,
                Height = 180,
                Left = screen.Bounds.Left + (screen.Bounds.Width - 180) / 2.0,
                Top = screen.Bounds.Top + (screen.Bounds.Height - 180) / 2.0,
                Content = badge
            };

            // Use exact physical pixel placement for mixed-DPI multi-monitor setups
            win.SourceInitialized += (_, _) =>
            {
                var source = PresentationSource.FromVisual(win);
                double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
                win.Left = (screen.Bounds.Left + screen.Bounds.Width / 2.0) / dpiX - 90;
                win.Top = (screen.Bounds.Top + screen.Bounds.Height / 2.0) / dpiY - 90;
            };

            win.Loaded += (_, _) =>
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                badge.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
                var st = (ScaleTransform)badge.RenderTransform;
                st.BeginAnimation(ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(0.88, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
                st.BeginAnimation(ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(0.88, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            };

            win.Show();
            windows.Add(win);
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2100) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            foreach (var win in windows)
            {
                try { win.Close(); } catch { }
            }
        };
        timer.Start();
    }
}
