using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Windows;

/// <summary>
/// Mond / Anurati style Desktop Day, Date &amp; Time overlay pinned behind desktop windows,
/// supporting bundled Mond fonts (Anurati, Aquatico, Quicksand), any installed Windows font,
/// custom imported .ttf/.otf fonts, scale, color, spacing, and drag-to-position mode.
/// </summary>
public partial class DesktopClockWindow : Window
{
    private static readonly CultureInfo PtBr = new("pt-BR");
    private readonly DispatcherTimer _timer;
    private DesktopClockConfig _cfg = new();
    private bool _locked;

    public event Action<double, double>? PositionDragged;

    public DesktopClockWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => UpdateClockText();
        _timer.Start();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyWindowStyles();
        ApplyPosition();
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

    public void SetDragMode(bool unlocked)
    {
        _locked = !unlocked;
        DragHint.Visibility = Visibility.Collapsed;
        DragFrame.Background = System.Windows.Media.Brushes.Transparent;
        DragFrame.BorderBrush = System.Windows.Media.Brushes.Transparent;
        DragFrame.BorderThickness = new Thickness(0);
        Cursor = _locked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeAll;
        ApplyWindowStyles();
    }

    public void ApplyConfig(DesktopClockConfig cfg)
    {
        _cfg = cfg;
        double scale = Math.Clamp(cfg.Scale, 0.5, 2.8);

        DayText.Visibility = cfg.ShowDay ? Visibility.Visible : Visibility.Collapsed;
        DateText.Visibility = cfg.ShowDate ? Visibility.Visible : Visibility.Collapsed;
        TimeText.Visibility = cfg.ShowTime ? Visibility.Visible : Visibility.Collapsed;

        DayText.FontSize = 48 * scale;
        DateText.FontSize = 18 * scale;
        TimeText.FontSize = 18 * scale;

        DayText.FontFamily = ResolveFont(cfg.DayFont, cfg.CustomFontPath);
        DateText.FontFamily = ResolveFont(cfg.DateFont, cfg.CustomFontPath);
        TimeText.FontFamily = ResolveFont(cfg.DateFont, cfg.CustomFontPath);

        var brush = ParseBrush(cfg.TextColor);
        DayText.Foreground = brush;
        DateText.Foreground = brush;
        TimeText.Foreground = brush;
        Opacity = Math.Clamp(cfg.Opacity, 0.15, 1.0);
        _locked = cfg.Locked;
        Cursor = _locked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeAll;

        UpdateClockText();
        UpdateLayout();
        ApplyPosition();
        ApplyWindowStyles();
    }

    private void UpdateClockText()
    {
        var now = DateTime.Now;
        string rawDay = now.ToString("dddd", PtBr).Replace("-feira", "", StringComparison.OrdinalIgnoreCase).Trim().ToUpper(PtBr);

        int spaces = Math.Clamp(_cfg.LetterSpacing, 0, 5);
        if (spaces > 0 && rawDay.Length > 1)
        {
            string gap = new string(' ', spaces);
            DayText.Text = string.Join(gap, rawDay.ToCharArray());
        }
        else
        {
            DayText.Text = rawDay;
        }

        string month = now.ToString("MMMM", PtBr).ToUpper(PtBr);
        DateText.Text = $"{now.Day:00}  {month},  {now.Year}.";

        string timeFmt = _cfg.ShowSeconds ? "HH:mm:ss" : "HH:mm";
        TimeText.Text = $"- {now.ToString(timeFmt)} -";

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) Win32Interop.SendToDesktopBottom(hwnd);
    }

    private void ApplyPosition()
    {
        var wa = SystemParameters.WorkArea;
        double w = ActualWidth > 10 ? ActualWidth : 520;
        double h = ActualHeight > 10 ? ActualHeight : 180;

        if (_cfg.PositionPreset == "custom" && _cfg.CustomX >= 0 && _cfg.CustomY >= 0)
        {
            Left = _cfg.CustomX;
            Top = _cfg.CustomY;
            return;
        }

        switch (_cfg.PositionPreset)
        {
            case "top-center":
                Left = wa.Left + (wa.Width - w) / 2.0;
                Top = wa.Top + 68;
                break;
            case "top-left":
                Left = wa.Left + 48;
                Top = wa.Top + 68;
                break;
            case "top-right":
                Left = wa.Right - w - 48;
                Top = wa.Top + 68;
                break;
            case "bottom-center":
                Left = wa.Left + (wa.Width - w) / 2.0;
                Top = wa.Bottom - h - 76;
                break;
            default: // center
                Left = wa.Left + (wa.Width - w) / 2.0;
                Top = wa.Top + (wa.Height - h) * 0.34;
                break;
        }
    }

    private static System.Windows.Media.FontFamily ResolveFont(string fontName, string customFontPath)
    {
        string fontsDir = Path.Combine(AppContext.BaseDirectory, "Assets", "fonts");
        Uri baseUri = new(fontsDir.TrimEnd('\\') + "\\", UriKind.Absolute);

        if (fontName == "Anurati (Mond)")
            return new System.Windows.Media.FontFamily(baseUri, "./#Anurati");
        if (fontName == "Aquatico (Mond)")
            return new System.Windows.Media.FontFamily(baseUri, "./#Aquatico");
        if (fontName == "Quicksand (Mond)")
            return new System.Windows.Media.FontFamily(baseUri, "./#Quicksand");

        if (fontName == "Fonte Personalizada (.ttf/.otf)" && !string.IsNullOrWhiteSpace(customFontPath) && File.Exists(customFontPath))
        {
            try
            {
                var dir = Path.GetDirectoryName(customFontPath)!;
                var families = Fonts.GetFontFamilies(customFontPath);
                var first = families.FirstOrDefault();
                if (first != null) return first;
                return new System.Windows.Media.FontFamily(new Uri(dir.TrimEnd('\\') + "\\", UriKind.Absolute), $"./#{Path.GetFileNameWithoutExtension(customFontPath)}");
            }
            catch { }
        }

        return new System.Windows.Media.FontFamily(string.IsNullOrWhiteSpace(fontName) ? "Segoe UI" : fontName);
    }

    private static SolidColorBrush ParseBrush(string hex)
    {
        try
        {
            var col = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
            return new SolidColorBrush(col);
        }
        catch
        {
            return System.Windows.Media.Brushes.White;
        }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_locked) return;
        try
        {
            DragMove();
            Win32Interop.SendToDesktopBottom(new WindowInteropHelper(this).Handle);
            PositionDragged?.Invoke(Left, Top);
        }
        catch { }
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
