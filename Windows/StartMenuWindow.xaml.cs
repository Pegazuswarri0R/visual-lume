using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;
using VisuaLumeStation.Services;

namespace VisuaLumeStation.Windows;

public partial class StartMenuWindow : Window
{
    private static readonly string[] SwatchColors =
    {
        "#0A1422", "#070A0D", "#0E2414", "#1A1033", "#2A0F1F",
        "#0F2233", "#1F2937", "#2B1E0F", "#FFFFFF", "#121826"
    };

    private readonly ConfigService _configService;
    private readonly SystemShellService _shellService;
    private readonly SystemControlService _controlService;
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    private string _activeCategory = "Todos";
    private bool _suppressUiEvents;

    public event Action? ConfigUpdatedFromMenu;

    public StartMenuWindow(ConfigService configService, SystemShellService shellService, SystemControlService controlService)
    {
        _configService = configService;
        _shellService = shellService;
        _controlService = controlService;
        _suppressUiEvents = true;
        InitializeComponent();
        _suppressUiEvents = false;
        BuildTintSwatches();
    }

    public void ToggleOpen()
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        var wa = SystemParameters.WorkArea;
        Left = wa.Left;
        Top = wa.Top;
        Width = wa.Width;
        Height = wa.Height;

        LoadCurrentWallpaperBackdrop();
        ApplyVisualConfig(_configService.Config.StartMenu);
        SearchBox.Text = string.Empty;
        SearchHint.Visibility = Visibility.Visible;
        AppearancePanel.Visibility = Visibility.Collapsed;
        _activeCategory = "Todos";
        RebuildCategoriesAndApps();

        Show();
        Activate();
        SearchBox.Focus();
    }

    public void ApplyVisualConfig(StartMenuConfig cfg)
    {
        BackdropBlur.Radius = Math.Clamp(cfg.BlurRadius, 0, 45);

        var tint = RgbColor.FromHex(cfg.TintColor, new RgbColor(10, 20, 34));
        byte darkAlpha = (byte)Math.Clamp((int)(cfg.DarkenAmount * 255), 0, 240);
        DarkenLayer.Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(darkAlpha, tint.R, tint.G, tint.B));

        byte veilAlpha = (byte)Math.Clamp((int)(cfg.VeilAmount * 255), 0, 180);
        VeilLayer.Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(veilAlpha, 255, 255, 255));

        _suppressUiEvents = true;
        try
        {
            SldBlur.Value = cfg.BlurRadius;
            LblBlur.Text = $"Desfoque: {Math.Round(cfg.BlurRadius)}px";
            SldDarken.Value = Math.Round(cfg.DarkenAmount * 100);
            LblDarken.Text = $"Escurecer: {Math.Round(cfg.DarkenAmount * 100)}%";
            SldVeil.Value = Math.Round(cfg.VeilAmount * 100);
            LblVeil.Text = $"Véu (névoa): {Math.Round(cfg.VeilAmount * 100)}%";
            SldIconSz.Value = cfg.IconSize;
            LblIconSz.Text = $"Tamanho dos ícones: {cfg.IconSize}px";
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    public static void ApplyStylePresetValues(StartMenuConfig cfg, string preset)
    {
        cfg.StylePreset = preset;
        switch (preset)
        {
            case "vidro_claro":
                cfg.BlurRadius = 26; cfg.DarkenAmount = 0.22; cfg.VeilAmount = 0.28; cfg.TintColor = "#FFFFFF";
                break;
            case "desfocado":
                cfg.BlurRadius = 38; cfg.DarkenAmount = 0.34; cfg.VeilAmount = 0.14; cfg.TintColor = "#0F2233";
                break;
            case "nitido":
                cfg.BlurRadius = 3; cfg.DarkenAmount = 0.42; cfg.VeilAmount = 0.04; cfg.TintColor = "#070A0D";
                break;
            case "bem_escuro":
                cfg.BlurRadius = 18; cfg.DarkenAmount = 0.82; cfg.VeilAmount = 0.03; cfg.TintColor = "#070A0D";
                break;
            default: // escuro_elegante
                cfg.BlurRadius = 22; cfg.DarkenAmount = 0.52; cfg.VeilAmount = 0.10; cfg.TintColor = "#0A1422";
                break;
        }
    }

    private void LoadCurrentWallpaperBackdrop()
    {
        try
        {
            string wp = Win32Interop.GetCurrentWallpaperPath();
            if (!string.IsNullOrWhiteSpace(wp) && File.Exists(wp))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 1280;
                bmp.UriSource = new Uri(wp, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                WallpaperBackdrop.Source = bmp;
                return;
            }
        }
        catch { }
        WallpaperBackdrop.Source = null;
    }

    private void BuildTintSwatches()
    {
        TintSwatches.Children.Clear();
        foreach (var hex in SwatchColors)
        {
            var col = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
            var btn = new System.Windows.Controls.Button
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(3),
                Background = new SolidColorBrush(col),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(140, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = hex
            };
            btn.Click += (_, _) =>
            {
                _configService.Update(c => c.StartMenu.TintColor = hex);
                ApplyVisualConfig(_configService.Config.StartMenu);
                ConfigUpdatedFromMenu?.Invoke();
            };
            TintSwatches.Children.Add(btn);
        }
    }

    private void RebuildCategoriesAndApps()
    {
        var allApps = _shellService.GetInstalledApps();
        var cats = new List<string> { "Todos" };
        cats.AddRange(allApps.Select(a => a.Category).Distinct().OrderBy(c => c));

        CategoryBar.Children.Clear();
        foreach (var cat in cats)
        {
            bool active = cat == _activeCategory;
            var btn = new System.Windows.Controls.Button
            {
                Content = cat,
                Margin = new Thickness(4),
                Padding = new Thickness(12, 5, 12, 5),
                FontSize = 12,
                FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = active ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.White,
                Background = active
                    ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(140, 255, 26))
                    : new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += (_, _) =>
            {
                _activeCategory = cat;
                RebuildCategoriesAndApps();
            };
            CategoryBar.Children.Add(btn);
        }

        RenderApps(allApps);
    }

    private void RenderApps(List<InstalledAppEntry> allApps)
    {
        AppsWrap.Children.Clear();
        string q = SearchBox.Text.Trim();
        int iconSz = Math.Clamp(_configService.Config.StartMenu.IconSize, 44, 96);

        var filtered = allApps.Where(a =>
            (_activeCategory == "Todos" || a.Category == _activeCategory) &&
            (string.IsNullOrEmpty(q) || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase)));

        foreach (var app in filtered.Take(140))
        {
            var stack = new StackPanel
            {
                Width = iconSz + 52,
                Margin = new Thickness(10, 10, 10, 14),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };

            var iconImg = GetShortcutIcon(app.ShortcutPath, iconSz);
            UIElement glyph = iconImg != null
                ? new System.Windows.Controls.Image { Source = iconImg, Width = iconSz * 0.72, Height = iconSz * 0.72, Stretch = Stretch.Uniform }
                : new TextBlock
                {
                    Text = app.Name.Length > 0 ? app.Name[..1].ToUpperInvariant() : "•",
                    FontSize = iconSz * 0.42,
                    FontWeight = FontWeights.Bold,
                    Foreground = System.Windows.Media.Brushes.White,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

            var tile = new Border
            {
                Width = iconSz,
                Height = iconSz,
                CornerRadius = new CornerRadius(Math.Max(12, iconSz * 0.26)),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(46, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(60, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = glyph,
                Cursor = System.Windows.Input.Cursors.Hand
            };

            var ctx = new System.Windows.Controls.ContextMenu();
            var mOpen = new System.Windows.Controls.MenuItem { Header = "Abrir" };
            mOpen.Click += (_, _) => { Hide(); _shellService.ExecuteTarget("app", app.ShortcutPath); };
            var mAdmin = new System.Windows.Controls.MenuItem { Header = "Executar como Administrador" };
            mAdmin.Click += (_, _) => { Hide(); _shellService.LaunchAppAsAdmin(app.ShortcutPath); };
            var mLoc = new System.Windows.Controls.MenuItem { Header = "Abrir local do arquivo" };
            mLoc.Click += (_, _) => { Hide(); _shellService.ExecuteTarget("app", app.ShortcutPath, revealInFolder: true); };
            ctx.Items.Add(mOpen);
            ctx.Items.Add(mAdmin);
            ctx.Items.Add(mLoc);
            tile.ContextMenu = ctx;

            tile.MouseLeftButtonUp += (_, _) =>
            {
                Hide();
                _shellService.ExecuteTarget("app", app.ShortcutPath);
            };
            tile.MouseEnter += (_, _) => tile.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(85, 140, 255, 26));
            tile.MouseLeave += (_, _) => tile.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(46, 255, 255, 255));

            var label = new TextBlock
            {
                Text = app.Name,
                FontSize = 11.5,
                Foreground = System.Windows.Media.Brushes.White,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 32,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            };

            stack.Children.Add(tile);
            stack.Children.Add(label);
            AppsWrap.Children.Add(stack);
        }
    }

    private ImageSource? GetShortcutIcon(string path, int sz)
    {
        if (_iconCache.TryGetValue(path, out var cached)) return cached;
        try
        {
            using var ico = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (ico != null)
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(sz, sz));
                src.Freeze();
                _iconCache[path] = src;
                return src;
            }
        }
        catch { }
        _iconCache[path] = null;
        return null;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _shellService == null || SearchHint == null) return;
        SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        RenderApps(_shellService.GetInstalledApps());
    }

    private void PresetStyle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag is string preset)
        {
            _configService.Update(c => ApplyStylePresetValues(c.StartMenu, preset));
            ApplyVisualConfig(_configService.Config.StartMenu);
            ConfigUpdatedFromMenu?.Invoke();
        }
    }

    private void VisualSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || !IsLoaded || _configService == null ||
            SldBlur == null || SldDarken == null || SldVeil == null || SldIconSz == null)
            return;
        int prevSz = _configService.Config.StartMenu.IconSize;
        int nextSz = (int)Math.Round(SldIconSz.Value);
        _configService.Update(c =>
        {
            c.StartMenu.BlurRadius = Math.Round(SldBlur.Value);
            c.StartMenu.DarkenAmount = Math.Round(SldDarken.Value / 100.0, 2);
            c.StartMenu.VeilAmount = Math.Round(SldVeil.Value / 100.0, 2);
            c.StartMenu.IconSize = nextSz;
        });
        ApplyVisualConfig(_configService.Config.StartMenu);
        if (nextSz != prevSz) RenderApps(_shellService.GetInstalledApps());
        ConfigUpdatedFromMenu?.Invoke();
    }

    private void ToggleAppearanceDrawer_Click(object sender, RoutedEventArgs e)
    {
        AppearancePanel.Visibility = AppearancePanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Window_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        // Only open appearance panel if user right-clicked empty backdrop (not an app tile)
        if (e.OriginalSource is FrameworkElement fe && (fe == RootGrid || fe == AppsWrap || fe is ScrollViewer))
        {
            ToggleAppearanceDrawer_Click(sender, e);
        }
    }

    private void PowerLock_Click(object sender, RoutedEventArgs e) { Hide(); _controlService.LockWorkstation(); }
    private void PowerSuspend_Click(object sender, RoutedEventArgs e) { Hide(); _controlService.SuspendPc(); }
    private void PowerRestart_Click(object sender, RoutedEventArgs e) { Hide(); TryPower("shutdown", "/r /t 0"); }
    private void PowerShutdown_Click(object sender, RoutedEventArgs e) { Hide(); TryPower("shutdown", "/s /t 0"); }
    private void CloseMenu_Click(object sender, RoutedEventArgs e) => Hide();

    private static void TryPower(string cmd, string args)
    {
        try { Process.Start(new ProcessStartInfo { FileName = cmd, Arguments = args, UseShellExecute = false, CreateNoWindow = true }); } catch { }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (AppearancePanel.Visibility == Visibility.Visible) AppearancePanel.Visibility = Visibility.Collapsed;
            else Hide();
            e.Handled = true;
        }
    }
}
