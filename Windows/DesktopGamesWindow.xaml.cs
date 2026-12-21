using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;
using VisuaLumeStation.Services;

namespace VisuaLumeStation.Windows;

/// <summary>
/// Draggable, resizable Desktop Games Shelf widget.
/// Accepts drag-and-drop game shortcuts (.lnk, .url, .exe), shrinks and renders them
/// with clean translucent tiles in an organized grid, and always provides instant rename.
/// </summary>
public partial class DesktopGamesWindow : Window
{
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private DesktopGamesShelfConfig _cfg = new();
    private bool _locked;

    public event Action<double, double>? PositionDragged;
    public event Action<double>? WidthResized;
    public event Action<List<GameShortcutItem>>? ShortcutsDropped;
    public event Action<string, string>? ShortcutRenamed;
    public event Action<string>? ShortcutRemoved;
    public event Action<string, int>? ShortcutMoved;

    public DesktopGamesWindow()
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
        // Never set WS_EX_TRANSPARENT here — even when position is locked,
        // the user must be able to click games, drag-and-drop shortcuts, and rename them.
        ex &= ~Win32Interop.WS_EX_TRANSPARENT;

        Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, ex);
        Win32Interop.SendToDesktopBottom(hwnd);
    }

    public void ApplyConfig(DesktopGamesShelfConfig cfg)
    {
        _cfg = cfg;
        _locked = cfg.Locked;

        double panelOp = Math.Clamp(cfg.Opacity, 0.15, 1.0);
        byte bgAlpha = (byte)Math.Clamp((int)(panelOp * 225), 25, 235);
        RootBorder.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(bgAlpha, 7, 10, 13));
        RootBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(
            (byte)Math.Clamp((int)(panelOp * 95), 30, 110), 140, 255, 26));

        Width = Math.Clamp(cfg.Width <= 0 ? 320 : cfg.Width, 220, 680);
        TitleText.Text = string.IsNullOrWhiteSpace(cfg.Title) ? "JOGOS" : cfg.Title.Trim().ToUpperInvariant();

        ResizeThumb.Visibility = _locked ? Visibility.Collapsed : Visibility.Visible;
        Cursor = _locked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeAll;

        if (cfg.CustomX >= 0 && cfg.CustomY >= 0)
        {
            Left = cfg.CustomX;
            Top = cfg.CustomY;
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Left + 24;
            Top = wa.Top + 48;
        }

        RebuildGrid();
        ApplyWindowStyles();
    }

    private void RebuildGrid()
    {
        GamesWrapPanel.Children.Clear();
        var items = _cfg.Items ?? new List<GameShortcutItem>();

        if (items.Count == 0)
        {
            EmptyStateBox.Visibility = Visibility.Visible;
            CountBadge.Visibility = Visibility.Collapsed;
            return;
        }

        EmptyStateBox.Visibility = Visibility.Collapsed;
        CountBadge.Visibility = Visibility.Visible;
        CountText.Text = items.Count.ToString();

        int iconSize = Math.Clamp(_cfg.IconSize, 24, 56);
        double tileOpacity = Math.Clamp(_cfg.TileOpacity, 0.30, 1.0);
        double tileWidth = Math.Max(68, iconSize + 34);

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            GamesWrapPanel.Children.Add(BuildShortcutTile(item, i, items.Count, iconSize, tileWidth, tileOpacity));
        }
    }

    private UIElement BuildShortcutTile(GameShortcutItem item, int index, int totalCount, int iconSize, double tileWidth, double tileOpacity)
    {
        var normalBg = System.Windows.Media.Brushes.Transparent;
        var hoverBg = new SolidColorBrush(System.Windows.Media.Color.FromArgb(30, 255, 255, 255));
        var normalBorder = System.Windows.Media.Brushes.Transparent;
        var hoverBorder = new SolidColorBrush(System.Windows.Media.Color.FromArgb(95, 140, 255, 26));

        var tile = new Border
        {
            Width = tileWidth,
            Margin = new Thickness(3, 3, 3, 5),
            Padding = new Thickness(5, 7, 5, 6),
            CornerRadius = new CornerRadius(11),
            Background = normalBg,
            BorderBrush = normalBorder,
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand,
            Opacity = tileOpacity,
            ToolTip = $"{item.DisplayName}\nDuplo clique: abrir • ✎ ou botão direito: renomear"
        };

        var rootGrid = new Grid();

        var stack = new StackPanel
        {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };

        // Reduced transparent icon
        UIElement iconEl;
        var iconSrc = GetCachedIcon(item);
        if (iconSrc != null)
        {
            var img = new System.Windows.Controls.Image
            {
                Source = iconSrc,
                Width = iconSize,
                Height = iconSize,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 8,
                    ShadowDepth = 2,
                    Opacity = 0.55
                }
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            iconEl = img;
        }
        else
        {
            iconEl = new Border
            {
                Width = iconSize,
                Height = iconSize,
                CornerRadius = new CornerRadius(Math.Max(7, iconSize * 0.24)),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(75, 140, 255, 26)),
                Child = new TextBlock
                {
                    Text = item.DisplayName.Length > 0 ? item.DisplayName[..1].ToUpperInvariant() : "🎮",
                    FontSize = Math.Max(13, iconSize * 0.44),
                    FontWeight = FontWeights.Bold,
                    Foreground = System.Windows.Media.Brushes.White,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        stack.Children.Add(iconEl);

        var nameText = new TextBlock
        {
            Text = item.DisplayName,
            FontSize = iconSize <= 30 ? 9.5 : 10.5,
            FontWeight = FontWeights.Medium,
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(235, 242, 250)),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 28,
            Margin = new Thickness(0, 5, 0, 0),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 4,
                ShadowDepth = 1,
                Opacity = 0.85
            }
        };
        stack.Children.Add(nameText);

        rootGrid.Children.Add(stack);

        // Always-available quick rename button shown softly on hover
        var renameBadge = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(195, 11, 16, 24)),
            BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(145, 140, 255, 26)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -3, -2, 0),
            Visibility = Visibility.Collapsed,
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "Renomear atalho",
            Child = new TextBlock
            {
                Text = "✎",
                FontSize = 10,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(140, 255, 26)),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        renameBadge.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            PromptRenameShortcut(item);
        };
        rootGrid.Children.Add(renameBadge);

        tile.Child = rootGrid;

        tile.MouseEnter += (_, _) =>
        {
            tile.Background = hoverBg;
            tile.BorderBrush = hoverBorder;
            tile.Opacity = Math.Min(1.0, tileOpacity + 0.14);
            renameBadge.Visibility = Visibility.Visible;
        };

        tile.MouseLeave += (_, _) =>
        {
            tile.Background = normalBg;
            tile.BorderBrush = normalBorder;
            tile.Opacity = tileOpacity;
            renameBadge.Visibility = Visibility.Collapsed;
        };

        // Double click launches game; single click prevents accidental window drag on tiles
        tile.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                GameShortcutService.Launch(item);
            }
        };

        // Right-click context menu with Rename always front and center
        var menu = new System.Windows.Controls.ContextMenu();

        var miLaunch = new System.Windows.Controls.MenuItem { Header = "▶ Jogar / Abrir" };
        miLaunch.Click += (_, _) => GameShortcutService.Launch(item);
        menu.Items.Add(miLaunch);

        var miRename = new System.Windows.Controls.MenuItem { Header = "✎ Renomear atalho" };
        miRename.Click += (_, _) => PromptRenameShortcut(item);
        menu.Items.Add(miRename);

        menu.Items.Add(new Separator());

        if (index > 0)
        {
            var miLeft = new System.Windows.Controls.MenuItem { Header = "← Mover para esquerda" };
            miLeft.Click += (_, _) => ShortcutMoved?.Invoke(item.Id, -1);
            menu.Items.Add(miLeft);
        }
        if (index < totalCount - 1)
        {
            var miRight = new System.Windows.Controls.MenuItem { Header = "→ Mover para direita" };
            miRight.Click += (_, _) => ShortcutMoved?.Invoke(item.Id, +1);
            menu.Items.Add(miRight);
        }

        var miFolder = new System.Windows.Controls.MenuItem { Header = "📁 Abrir local do arquivo" };
        miFolder.Click += (_, _) => GameShortcutService.OpenLocation(item);
        menu.Items.Add(miFolder);

        menu.Items.Add(new Separator());

        var miRemove = new System.Windows.Controls.MenuItem { Header = "✕ Remover da divisão" };
        miRemove.Click += (_, _) =>
        {
            _iconCache.Remove(item.Id);
            ShortcutRemoved?.Invoke(item.Id);
        };
        menu.Items.Add(miRemove);

        tile.ContextMenu = menu;
        return tile;
    }

    private ImageSource? GetCachedIcon(GameShortcutItem item)
    {
        if (_iconCache.TryGetValue(item.Id, out var cached)) return cached;
        var loaded = GameShortcutService.LoadTransparentIcon(item, 64);
        _iconCache[item.Id] = loaded;
        return loaded;
    }

    private void PromptRenameShortcut(GameShortcutItem item)
    {
        var dialog = new Window
        {
            Title = "Renomear atalho",
            Width = 310,
            SizeToContent = SizeToContent.Height,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent,
            ShowInTaskbar = false,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.Manual
        };

        var wa = SystemParameters.WorkArea;
        dialog.Left = Math.Clamp(Left + (ActualWidth - 310) / 2.0, wa.Left + 12, wa.Right - 322);
        dialog.Top = Math.Clamp(Top + 34, wa.Top + 12, wa.Bottom - 160);

        var input = new System.Windows.Controls.TextBox
        {
            Text = item.DisplayName,
            FontSize = 13,
            Padding = new Thickness(9, 7, 9, 7),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(18, 25, 36)),
            Foreground = System.Windows.Media.Brushes.White,
            CaretBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(140, 255, 26)),
            BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(140, 140, 255, 26)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 8, 0, 12)
        };

        var btnCancel = new System.Windows.Controls.Button
        {
            Content = "Cancelar",
            IsCancel = true,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 0, 8, 0),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(35, 255, 255, 255)),
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225)),
            BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(55, 255, 255, 255)),
            Cursor = System.Windows.Input.Cursors.Hand
        };

        var btnSave = new System.Windows.Controls.Button
        {
            Content = "Salvar nome",
            IsDefault = true,
            Padding = new Thickness(14, 5, 14, 5),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(140, 255, 26)),
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(10, 14, 20)),
            FontWeight = FontWeights.Bold,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };

        string? newNameResult = null;
        btnSave.Click += (_, _) =>
        {
            string val = input.Text.Trim();
            if (!string.IsNullOrWhiteSpace(val))
            {
                newNameResult = val;
                dialog.DialogResult = true;
            }
            dialog.Close();
        };

        var btnRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        btnRow.Children.Add(btnCancel);
        btnRow.Children.Add(btnSave);

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "✎ RENOMEAR ATALHO",
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(140, 255, 26))
        });
        stack.Children.Add(input);
        stack.Children.Add(btnRow);

        dialog.Content = new Border
        {
            Margin = new Thickness(8),
            Padding = new Thickness(14),
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(242, 10, 14, 20)),
            BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(145, 140, 255, 26)),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 22, ShadowDepth = 4, Opacity = 0.7 },
            Child = stack
        };

        dialog.Loaded += (_, _) =>
        {
            var dlgHwnd = new WindowInteropHelper(dialog).Handle;
            if (dlgHwnd != IntPtr.Zero)
                Win32Interop.SetForegroundWindow(dlgHwnd);
            dialog.Activate();
            input.Focus();
            input.SelectAll();
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(newNameResult) &&
            !string.Equals(newNameResult, item.DisplayName, StringComparison.Ordinal))
        {
            ShortcutRenamed?.Invoke(item.Id, newNameResult);
        }
    }

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Adicionar atalho de jogo na Divisão",
            Filter = "Atalhos e Executáveis (*.lnk;*.url;*.exe)|*.lnk;*.url;*.exe|Todos os arquivos (*.*)|*.*",
            Multiselect = true,
            DereferenceLinks = false
        };
        if (dlg.ShowDialog() == true && dlg.FileNames.Length > 0)
        {
            ImportFiles(dlg.FileNames);
        }
    }

    private void Window_DragEnter(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
            SetDropHighlight(true);
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void Window_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, System.Windows.DragEventArgs e)
    {
        SetDropHighlight(false);
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        SetDropHighlight(false);
        e.Handled = true;

        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            ImportFiles(files);
        }
    }

    private void ImportFiles(IEnumerable<string> paths)
    {
        var imported = new List<GameShortcutItem>();
        foreach (var path in paths)
        {
            var item = GameShortcutService.ImportDroppedFile(path, _cfg.RemoveOriginalFromDesktop);
            if (item != null) imported.Add(item);
        }

        if (imported.Count > 0)
            ShortcutsDropped?.Invoke(imported);
    }

    private void SetDropHighlight(bool active)
    {
        DropBanner.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        RootBorder.BorderBrush = active
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(140, 255, 26))
            : new SolidColorBrush(System.Windows.Media.Color.FromArgb(
                (byte)Math.Clamp((int)(Math.Clamp(_cfg.Opacity, 0.15, 1.0) * 95), 30, 110), 140, 255, 26));
        RootBorder.BorderThickness = active ? new Thickness(1.6) : new Thickness(1);
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_locked) return;
        Width = Math.Clamp(Width + e.HorizontalChange, 220, 680);
    }

    private void ResizeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_locked) return;
        WidthResized?.Invoke(Math.Round(Width));
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_locked) return;
        if (IsInsideInteractiveControl(e.OriginalSource as DependencyObject)) return;
        try
        {
            DragMove();
            PositionDragged?.Invoke(Left, Top);
        }
        catch { }
    }

    private static bool IsInsideInteractiveControl(DependencyObject? dep)
    {
        while (dep != null)
        {
            if (dep is Thumb or System.Windows.Controls.Primitives.ButtonBase)
                return true;
            dep = VisualTreeHelper.GetParent(dep);
        }
        return false;
    }
}
