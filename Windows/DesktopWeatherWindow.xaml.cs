using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using VisuaLumeStation.Native;
using VisuaLumeStation.Services;

namespace VisuaLumeStation.Windows;

/// <summary>
/// Independent, draggable &amp; manually resizable Desktop Weather widget displaying up to 3 monitored cities
/// matching the HUD width (305px default) with full real-time opacity and scale controls.
/// </summary>
public partial class DesktopWeatherWindow : Window
{
    private bool _locked;
    public event Action<double, double>? PositionDragged;
    public event Action<double>? WidthResized;

    public DesktopWeatherWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyWindowStyles();
    }

    private void ApplyWindowStyles()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
        ex |= Win32Interop.WS_EX_TOOLWINDOW | Win32Interop.WS_EX_NOACTIVATE;
        if (_locked)
            ex |= Win32Interop.WS_EX_TRANSPARENT;
        else
            ex &= ~Win32Interop.WS_EX_TRANSPARENT;

        Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, ex);
        Win32Interop.AttachDesktopBottomPin(this);
    }

    public void ApplyLayout(double customX, double customY, double opacity, double width, double scale, bool locked)
    {
        _locked = locked;

        // Apply opacity directly to the whole widget cleanly (0.15 to 1.0)
        double clampedOp = Math.Clamp(opacity, 0.15, 1.0);
        Opacity = clampedOp;

        // Apply width (default 305 matching DesktopHudWindow) and content scale
        Width = Math.Clamp(width <= 0 ? 305 : width, 250, 520);
        double clampedScale = Math.Clamp(scale <= 0 ? 1.0 : scale, 0.75, 1.5);
        ContentScale.ScaleX = clampedScale;
        ContentScale.ScaleY = clampedScale;

        ResizeThumb.Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
        Cursor = locked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeAll;

        if (customX >= 0 && customY >= 0)
        {
            Left = customX;
            Top = customY;
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - Width - 16;
            Top = wa.Top + 420;
        }

        ApplyWindowStyles();
    }

    public void UpdateWeather(List<WeatherReading> readings)
    {
        Dispatcher.BeginInvoke(() =>
        {
            LocationsPanel.Children.Clear();
            if (readings == null || readings.Count == 0)
            {
                EmptyText.Visibility = Visibility.Visible;
                return;
            }

            EmptyText.Visibility = Visibility.Collapsed;
            foreach (var r in readings.Take(3))
            {
                var card = new Border
                {
                    Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(24, 255, 255, 255)),
                    CornerRadius = new CornerRadius(11),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 7)
                };

                var stack = new StackPanel();

                // Grid guarantees city name NEVER overlaps temperature!
                var topGrid = new Grid();
                topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var iconEl = new TextBlock
                {
                    Text = r.Icon,
                    FontSize = 20,
                    Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                };
                Grid.SetColumn(iconEl, 0);

                var cityStack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                cityStack.Children.Add(new TextBlock
                {
                    Text = r.Name,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = System.Windows.Media.Brushes.White,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                cityStack.Children.Add(new TextBlock
                {
                    Text = r.Condition,
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184)),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                Grid.SetColumn(cityStack, 1);

                var tempStack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right
                };
                tempStack.Children.Add(new TextBlock
                {
                    Text = r.Error ? "--°C" : $"{r.TempC:0.0}°C",
                    FontSize = 19,
                    FontWeight = FontWeights.ExtraBold,
                    Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(140, 255, 26)),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right
                });
                if (!r.Error)
                {
                    tempStack.Children.Add(new TextBlock
                    {
                        Text = $"Sensação {r.FeelsLikeC:0.0}°C",
                        FontSize = 10,
                        Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(125, 211, 252)),
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                        Margin = new Thickness(0, -1, 0, 0)
                    });
                }
                Grid.SetColumn(tempStack, 2);

                topGrid.Children.Add(iconEl);
                topGrid.Children.Add(cityStack);
                topGrid.Children.Add(tempStack);
                stack.Children.Add(topGrid);

                if (!r.Error)
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = $"Mín {r.MinTempC:0}° / Máx {r.MaxTempC:0}°  •  💧 {r.Humidity}%  •  💨 {r.WindKmh:0} km/h",
                        FontSize = 10,
                        Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(180, 195, 212)),
                        Margin = new Thickness(0, 5, 0, 0),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                }

                card.Child = stack;
                LocationsPanel.Children.Add(card);
            }

            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) Win32Interop.SendToDesktopBottom(hwnd);
        });
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_locked) return;
        Width = Math.Clamp(Width + e.HorizontalChange, 250, 520);
    }

    private void ResizeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_locked) return;
        Win32Interop.SendToDesktopBottom(new WindowInteropHelper(this).Handle);
        WidthResized?.Invoke(Math.Round(Width));
    }

    private void Window_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_locked) return;
        if (e.OriginalSource is FrameworkElement fe && fe.Name == "ResizeThumb") return;
        try
        {
            DragMove();
            Win32Interop.SendToDesktopBottom(new WindowInteropHelper(this).Handle);
            PositionDragged?.Invoke(Left, Top);
        }
        catch { }
    }
}
