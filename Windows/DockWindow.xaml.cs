using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Windows;

/// <summary>
/// Liquid Crystal / Glass macOS-style Floating Dock with 60 FPS cosine-wave magnification,
/// spring bounce animations, real running Windows app detection + icons, and 100% granular user toggles.
/// Zero explorer.exe DLL injection.
/// </summary>
public partial class DockWindow : Window
{
    private sealed class DockItemSlot
    {
        public Border Container { get; init; } = null!;
        public ScaleTransform Scale { get; init; } = null!;
        public TranslateTransform Lift { get; init; } = null!;
        public TranslateTransform Bounce { get; init; } = null!;
        public double CurrentScale { get; set; } = 1.0;
        public double CurrentLift { get; set; }
        public double CurrentMargin { get; set; }
    }

    private sealed record RunningAppInfo(IntPtr Hwnd, string Title, string ExePath, ImageSource? Icon);

    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _animTimer;
    private readonly List<DockItemSlot> _slots = new();
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    private DockConfig _cfg = new();
    private string _lastRunningSignature = string.Empty;
    private bool _autoHidden;
    private double _shimmerOffset;

    public event Action<string>? OpenStudioTabRequested;
    public event Action? OpenSpotlightRequested;
    public event Action? OpenControlCenterRequested;
    public event Action? OpenStartMenuRequested;

    public DockWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        _refreshTimer.Tick += (_, _) => PeriodicSync();
        _refreshTimer.Start();

        // Smooth 60 FPS macOS magnification & crystal shimmer loop
        _animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _animTimer.Tick += (_, _) => AnimateFrame();
        _animTimer.Start();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
        ex |= Win32Interop.WS_EX_TOOLWINDOW | Win32Interop.WS_EX_NOACTIVATE;
        Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, ex);

        ApplyConfig(_cfg);
    }

    public void ApplyConfig(DockConfig cfg)
    {
        _cfg = cfg;
        ApplyCrystalVisualStyle(cfg);
        RebuildItems(force: true);
        PositionBottomCenter();
    }

    private void ApplyCrystalVisualStyle(DockConfig cfg)
    {
        byte alpha = (byte)Math.Clamp((int)(cfg.GlassOpacity * 255), 22, 242);
        var tint = RgbColor.FromHex(cfg.GlassTintHex, new RgbColor(140, 255, 26));

        switch (cfg.GlassStyle)
        {
            case "crystal":
                // Translucent Ice Crystal Liquid Glass (like macOS / video 5:32!)
                DockPill.Background = new LinearGradientBrush(
                    System.Windows.Media.Color.FromArgb(alpha, 230, 244, 255),
                    System.Windows.Media.Color.FromArgb((byte)Math.Max(18, alpha - 25), 185, 215, 240),
                    new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
                DockPill.BorderBrush = new LinearGradientBrush(
                    System.Windows.Media.Color.FromArgb(195, 255, 255, 255),
                    System.Windows.Media.Color.FromArgb(80, 180, 230, 255),
                    new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
                CrystalSpecular.Visibility = Visibility.Visible;
                break;

            case "tinted":
                // Colored Crystal Glass (user-selected tint!)
                DockPill.Background = new LinearGradientBrush(
                    System.Windows.Media.Color.FromArgb(alpha, tint.R, tint.G, tint.B),
                    System.Windows.Media.Color.FromArgb((byte)Math.Min(245, alpha + 25), (byte)(tint.R * 0.35), (byte)(tint.G * 0.35), (byte)(tint.B * 0.35)),
                    new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
                DockPill.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(170, tint.R, tint.G, tint.B));
                CrystalSpecular.Visibility = Visibility.Visible;
                break;

            case "solid":
                DockPill.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(242, 11, 16, 22));
                DockPill.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(95, 148, 163, 184));
                CrystalSpecular.Visibility = Visibility.Collapsed;
                break;

            default: // dark_acrylic (Lume Obsidian Crystal)
                DockPill.Background = new LinearGradientBrush(
                    System.Windows.Media.Color.FromArgb(alpha, 16, 22, 32),
                    System.Windows.Media.Color.FromArgb((byte)Math.Min(245, alpha + 35), 7, 10, 15),
                    new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
                DockPill.BorderBrush = new LinearGradientBrush(
                    System.Windows.Media.Color.FromArgb(145, 255, 255, 255),
                    System.Windows.Media.Color.FromArgb(85, 140, 255, 26),
                    new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
                CrystalSpecular.Visibility = Visibility.Visible;
                break;
        }

        CrystalShimmerBar.Visibility = cfg.CrystalShimmerEnabled && cfg.GlassStyle != "solid"
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void PeriodicSync()
    {
        if (Win32Interop.IsForegroundFullscreen())
        {
            Visibility = Visibility.Hidden;
            return;
        }

        Visibility = Visibility.Visible;

        if (_cfg.ShowRunningApps)
            RebuildItems(force: false);
    }

    private void RebuildItems(bool force)
    {
        var runningApps = _cfg.ShowRunningApps ? GetRunningWindows() : new List<RunningAppInfo>();
        string sig = string.Join("|", runningApps.Select(a => $"{a.Hwnd}:{a.Title}"));
        if (!force && sig == _lastRunningSignature) return;
        _lastRunningSignature = sig;

        ItemsHost.Children.Clear();
        _slots.Clear();

        int iconSz = Math.Clamp(_cfg.IconSize, 34, 64);

        // 1. Pinned VisuaLumeStation & Quick System Shortcuts
        if (_cfg.ShowPinnedShortcuts)
        {
            AddGlyphButton("⊞", "Menu Iniciar em Tela Cheia (Alt + S)", "#FFFFFF", "#192634", iconSz, false, () => OpenStartMenuRequested?.Invoke());
            AddGlyphButton("VL", "Visual Lume — Lume Ecosystem", "#8CFF1A", "#152613", iconSz, false, () => OpenStudioTabRequested?.Invoke("wallpapers"));
            AddGlyphButton("🖼", "Papéis de Parede & .MP4", "#38BDF8", "#102032", iconSz, false, () => OpenStudioTabRequested?.Invoke("wallpapers"));
            AddGlyphButton("🌡", "Monitoramento & Clima", "#22E58B", "#0F241D", iconSz, false, () => OpenStudioTabRequested?.Invoke("monitor"));
            AddGlyphButton("🌈", "Estúdio RGB", "#F472B6", "#271324", iconSz, false, () => OpenStudioTabRequested?.Invoke("rgb"));
            AddGlyphButton("🎛", "Central de Controle (Alt + A)", "#00F0FF", "#0E232B", iconSz, false, () => OpenControlCenterRequested?.Invoke());
            AddGlyphButton("⌕", "Spotlight (Alt + Espaço)", "#E2E8F0", "#18202B", iconSz, false, () => OpenSpotlightRequested?.Invoke());

            AddSeparator(iconSz);
        }

        // 2. Live Running Windows Apps with real icons + Mac active dot
        if (runningApps.Count > 0)
        {
            foreach (var app in runningApps.Take(10))
            {
                AddRunningAppButton(app, iconSz);
            }
            if (_cfg.ShowPinnedShortcuts) AddSeparator(iconSz);
        }

        // 3. Classic Mac End Items (Explorer, Downloads, Settings, Recycle Bin)
        if (_cfg.ShowPinnedShortcuts)
        {
            AddGlyphButton("📁", "Explorador de Arquivos", "#FBBF24", "#272010", iconSz, false, () => StartSafe("explorer.exe", ""));
            AddGlyphButton("⬇", "Downloads", "#38BDF8", "#102130", iconSz, false, () =>
            {
                var dl = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                StartSafe("explorer.exe", $"\"{dl}\"");
            });
            AddGlyphButton("⚙", "Configurações do Windows", "#CBD5E1", "#1B222C", iconSz, false, () => StartSafe("ms-settings:", ""));
            AddGlyphButton("🗑", "Lixeira", "#94A3B8", "#1B1F28", iconSz, false, () => StartSafe("explorer.exe", "shell:RecycleBinFolder"));
        }

        UpdateLayout();
        PositionBottomCenter();
    }

    private void AddSeparator(int iconSz)
    {
        ItemsHost.Children.Add(new Border
        {
            Width = 1.5,
            Height = Math.Max(22, iconSz * 0.68),
            Margin = new Thickness(7, 0, 7, 8),
            CornerRadius = new CornerRadius(1),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(80, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Bottom
        });
    }

    private void AddGlyphButton(string glyph, string tooltip, string fgHex, string bgHex, int iconSz, bool isRunning, Action onClick)
    {
        var fg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(fgHex);
        var bg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(bgHex);

        var content = new TextBlock
        {
            Text = glyph,
            FontSize = Math.Max(16, iconSz * 0.44),
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(fg),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        AddDockSlot(content, tooltip, new SolidColorBrush(System.Windows.Media.Color.FromArgb(205, bg.R, bg.G, bg.B)), iconSz, isRunning, onClick);
    }

    private void AddRunningAppButton(RunningAppInfo app, int iconSz)
    {
        UIElement content;
        if (app.Icon != null)
        {
            content = new System.Windows.Controls.Image
            {
                Source = app.Icon,
                Width = iconSz * 0.66,
                Height = iconSz * 0.66,
                Stretch = Stretch.Uniform
            };
        }
        else
        {
            content = new TextBlock
            {
                Text = app.Title.Length > 0 ? app.Title[..1].ToUpperInvariant() : "•",
                FontSize = iconSz * 0.42,
                FontWeight = FontWeights.Bold,
                Foreground = System.Windows.Media.Brushes.White,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        AddDockSlot(
            content,
            app.Title,
            new SolidColorBrush(System.Windows.Media.Color.FromArgb(65, 255, 255, 255)),
            iconSz,
            isRunning: true,
            () => FocusOrToggleWindow(app.Hwnd));
    }

    private void AddDockSlot(UIElement inner, string tooltip, System.Windows.Media.Brush bgBrush, int iconSz, bool isRunning, Action onClick)
    {
        var scale = new ScaleTransform(1.0, 1.0);
        var lift = new TranslateTransform(0, 0);
        var bounce = new TranslateTransform(0, 0);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(lift);
        group.Children.Add(bounce);

        var tile = new Border
        {
            Width = iconSz,
            Height = iconSz,
            CornerRadius = new CornerRadius(Math.Max(10, iconSz * 0.28)),
            Background = bgBrush,
            BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(95, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = inner,
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = tooltip
        };

        var dot = new Ellipse
        {
            Width = 5,
            Height = 5,
            Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(140, 255, 26)),
            Opacity = isRunning ? 1.0 : 0.0
        };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        stack.Children.Add(tile);
        stack.Children.Add(dot);

        var holder = new Border
        {
            Margin = new Thickness(4, 0, 4, 0),
            Child = stack,
            RenderTransformOrigin = new System.Windows.Point(0.5, 1.0),
            RenderTransform = group,
            VerticalAlignment = VerticalAlignment.Bottom
        };

        var slot = new DockItemSlot
        {
            Container = holder,
            Scale = scale,
            Lift = lift,
            Bounce = bounce
        };

        tile.MouseLeftButtonUp += (_, _) =>
        {
            if (_cfg.MacBounceEnabled)
                TriggerMacBounce(slot);
            onClick();
        };

        _slots.Add(slot);
        ItemsHost.Children.Add(holder);
    }

    private static void TriggerMacBounce(DockItemSlot slot)
    {
        var anim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(560) };
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(-20, KeyTime.FromPercent(0.22), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(0.46), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(-10, KeyTime.FromPercent(0.68), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(0.86), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(-4, KeyTime.FromPercent(0.94)));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1.0)));
        slot.Bounce.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    private void AnimateFrame()
    {
        if (Visibility != Visibility.Visible) return;

        // 1. Optional Crystal Glass Shimmer sweep
        if (_cfg.CrystalShimmerEnabled && CrystalShimmerBar.Visibility == Visibility.Visible)
        {
            _shimmerOffset = (_shimmerOffset + 0.0045) % 2.4;
            double p = _shimmerOffset - 0.7;
            ShimmerBrush.StartPoint = new System.Windows.Point(p, 0);
            ShimmerBrush.EndPoint = new System.Windows.Point(p + 0.9, 0.35);
        }

        // 2. Cursor position for Auto-Hide & Mac Cosine Wave Magnification
        if (!Win32Interop.GetCursorPos(out var pt)) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        double mouseX = pt.X / dpi.DpiScaleX;
        double mouseY = pt.Y / dpi.DpiScaleY;

        var screen = SystemParameters.WorkArea;
        double screenBottom = SystemParameters.PrimaryScreenHeight;

        if (_cfg.AutoHide)
        {
            bool nearBottom = mouseY >= screenBottom - 6 || (mouseY >= Top && mouseX >= Left - 20 && mouseX <= Left + ActualWidth + 20);
            if (nearBottom && _autoHidden)
            {
                _autoHidden = false;
                BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(180)));
            }
            else if (!nearBottom && !_autoHidden)
            {
                _autoHidden = true;
                BeginAnimation(OpacityProperty, new DoubleAnimation(0.02, TimeSpan.FromMilliseconds(220)));
            }
        }
        else if (_autoHidden)
        {
            _autoHidden = false;
            BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150)));
        }

        bool hoverActive = _cfg.MacMagnificationEnabled &&
                           !_autoHidden &&
                           mouseX >= Left - 40 && mouseX <= Left + ActualWidth + 40 &&
                           mouseY >= Top + 16 && mouseY <= Top + ActualHeight + 18;

        double maxScale = Math.Clamp(_cfg.MagnificationScale, 1.05, 2.0);
        double range = Math.Clamp(_cfg.MagnificationRange, 55, 240);
        double maxLift = Math.Clamp(_cfg.MagnificationLift, 0, 28);

        foreach (var slot in _slots)
        {
            double targetScale = 1.0;
            double targetLift = 0.0;
            double targetMargin = 4.0;

            if (hoverActive)
            {
                try
                {
                    var topLeft = slot.Container.PointToScreen(new System.Windows.Point(0, 0));
                    double centerX = (topLeft.X / dpi.DpiScaleX) + (slot.Container.ActualWidth / 2.0);
                    double dist = Math.Abs(mouseX - centerX);

                    if (dist < range)
                    {
                        // Smooth macOS cosine-squared magnification curve
                        double norm = Math.Cos((dist / range) * (Math.PI / 2.0));
                        double curve = norm * norm;
                        targetScale = 1.0 + (maxScale - 1.0) * curve;
                        targetLift = -maxLift * curve;
                        targetMargin = 4.0 + (_cfg.IconSize * (targetScale - 1.0) * 0.45);
                    }
                }
                catch { }
            }

            // Smooth exponential damping at 60 FPS
            slot.CurrentScale += (targetScale - slot.CurrentScale) * 0.24;
            slot.CurrentLift += (targetLift - slot.CurrentLift) * 0.24;
            slot.CurrentMargin += (targetMargin - slot.CurrentMargin) * 0.24;

            slot.Scale.ScaleX = slot.CurrentScale;
            slot.Scale.ScaleY = slot.CurrentScale;
            slot.Lift.Y = slot.CurrentLift;
            slot.Container.Margin = new Thickness(slot.CurrentMargin, 0, slot.CurrentMargin, 0);
        }

        // Keep horizontally centered while neighbors expand smoothly
        double targetLeft = screen.Left + (screen.Width - ActualWidth) / 2.0;
        if (Math.Abs(Left - targetLeft) > 0.5)
            Left = targetLeft;
    }

    private void PositionBottomCenter()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - ActualWidth) / 2.0;
        Top = wa.Bottom - ActualHeight + 4;
    }

    private List<RunningAppInfo> GetRunningWindows()
    {
        var list = new List<RunningAppInfo>();
        IntPtr selfHwnd = new WindowInteropHelper(this).Handle;
        var seenPids = new HashSet<uint>();

        Win32Interop.EnumWindows((hwnd, _) =>
        {
            if (hwnd == selfHwnd || !Win32Interop.IsWindowVisible(hwnd)) return true;

            int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
            if ((ex & Win32Interop.WS_EX_TOOLWINDOW) != 0) return true;

            var sb = new StringBuilder(128);
            int len = Win32Interop.GetWindowText(hwnd, sb, sb.Capacity);
            if (len <= 0) return true;
            string title = sb.ToString();
            if (title is "Program Manager" or "Windows Input Experience" or "Configurações" or "VisuaLumeStation") return true;

            Win32Interop.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || !seenPids.Add(pid)) return true;

            try
            {
                using var proc = Process.GetProcessById((int)pid);
                if (proc.ProcessName.Equals("VisuaLumeStation", StringComparison.OrdinalIgnoreCase) ||
                    proc.ProcessName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) ||
                    proc.ProcessName.Equals("TextInputHost", StringComparison.OrdinalIgnoreCase))
                    return true;

                string exePath = string.Empty;
                try { exePath = proc.MainModule?.FileName ?? string.Empty; } catch { }
                ImageSource? icon = GetCachedExeIcon(exePath);
                list.Add(new RunningAppInfo(hwnd, title, exePath, icon));
            }
            catch { }

            return list.Count < 10;
        }, IntPtr.Zero);

        return list;
    }

    private ImageSource? GetCachedExeIcon(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return null;
        if (_iconCache.TryGetValue(exePath, out var cached)) return cached;

        try
        {
            using var ico = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
            if (ico != null)
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(
                    ico.Handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(48, 48));
                src.Freeze();
                _iconCache[exePath] = src;
                return src;
            }
        }
        catch { }

        _iconCache[exePath] = null;
        return null;
    }

    private static void FocusOrToggleWindow(IntPtr hwnd)
    {
        try
        {
            if (Win32Interop.IsIconic(hwnd))
                Win32Interop.ShowWindow(hwnd, Win32Interop.SW_RESTORE);
            else if (Win32Interop.GetForegroundWindow() == hwnd)
            {
                Win32Interop.ShowWindow(hwnd, Win32Interop.SW_MINIMIZE);
                return;
            }
            Win32Interop.SetForegroundWindow(hwnd);
        }
        catch { }
    }

    private static void StartSafe(string file, string args)
    {
        try { Process.Start(new ProcessStartInfo { FileName = file, Arguments = args, UseShellExecute = true }); }
        catch { }
    }

    protected override void OnClosed(EventArgs e)
    {
        _refreshTimer.Stop();
        _animTimer.Stop();
        base.OnClosed(e);
    }
}
