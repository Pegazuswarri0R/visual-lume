using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Windows;

public partial class DesktopNoteWindow : Window
{
    private readonly DispatcherTimer _saveDebounceTimer;
    private bool _locked;
    private bool _suppressTextChange;
    private string _noteId = "note-1";
    private string _currentTitle = "ANOTAÇÕES";

    public string NoteId => _noteId;

    public event Action<string>? ContentChangedDebounced;
    public event Action<double, double>? PositionDragged;
    public event Action<double, double>? SizeChangedByUser;
    public event Action<string>? NoteRenamed;
    public event Action? ToggleLockRequested;
    public event Action? NewNoteRequested;
    public event Action? SyncNowRequested;
    public event Action? ConfigureNotesRequested;
    public event Action? HideNoteRequested;

    public DesktopNoteWindow()
    {
        InitializeComponent();

        _saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        _saveDebounceTimer.Tick += (_, _) =>
        {
            _saveDebounceTimer.Stop();
            ContentChangedDebounced?.Invoke(NoteTextBox.Text);
        };

        Loaded += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
                ex |= Win32Interop.WS_EX_TOOLWINDOW;
                ex &= ~Win32Interop.WS_EX_TRANSPARENT;
                Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, ex);
            }
            Win32Interop.AttachDesktopBottomPin(this, allowTextFocus: true);
        };

        HeaderPanel.ContextMenu = BuildHeaderContextMenu();
    }

    public void ApplyConfig(DesktopNoteConfig cfg, int noteIndex, bool cloudSyncActive, string cloudProviderLabel)
    {
        _noteId = cfg.Id;
        _locked = cfg.Locked;
        _currentTitle = string.IsNullOrWhiteSpace(cfg.Title) ? "ANOTAÇÕES" : cfg.Title.Trim();

        TitleText.Text = _currentTitle.ToUpperInvariant();
        NoteTextBox.FontSize = Math.Clamp(cfg.FontSize, 11, 22);
        PlaceholderText.FontSize = Math.Max(11, NoteTextBox.FontSize - 0.5);

        if (!NoteTextBox.IsKeyboardFocusWithin && !string.Equals(NoteTextBox.Text, cfg.Content ?? string.Empty, StringComparison.Ordinal))
        {
            _suppressTextChange = true;
            NoteTextBox.Text = cfg.Content ?? string.Empty;
            _suppressTextChange = false;
        }
        UpdatePlaceholderAndFooter(cloudSyncActive, cloudProviderLabel);

        // Apply Obsidian glass panel opacity & accent tint
        var accent = ParseColor(cfg.AccentHex, System.Windows.Media.Color.FromRgb(0xFA, 0xCC, 0x15));
        byte bgAlpha = (byte)Math.Clamp((int)(cfg.Opacity * 255), 35, 248);
        RootBorder.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(bgAlpha, 7, 11, 16));
        RootBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(128, accent.R, accent.G, accent.B));
        TitleText.Foreground = new SolidColorBrush(accent);
        NoteTextBox.CaretBrush = new SolidColorBrush(accent);

        CloudBadge.Visibility = cloudSyncActive ? Visibility.Visible : Visibility.Collapsed;
        CloudBadge.ToolTip = cloudSyncActive
            ? $"Sincronização ativa com {cloudProviderLabel}"
            : "Sincronização em nuvem desativada";

        double targetW = Math.Clamp(cfg.Width <= 0 ? 300 : cfg.Width, 210, 680);
        double targetH = Math.Clamp(cfg.Height <= 0 ? 250 : cfg.Height, 160, 720);
        if (Math.Abs(Width - targetW) > 1) Width = targetW;
        if (Math.Abs(Height - targetH) > 1) Height = targetH;

        ResizeThumb.Visibility = _locked ? Visibility.Collapsed : Visibility.Visible;
        HeaderPanel.Cursor = _locked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeAll;

        var work = SystemParameters.WorkArea;
        if (cfg.CustomX >= 0 && cfg.CustomY >= 0)
        {
            Left = Math.Clamp(cfg.CustomX, work.Left - 40, work.Right - 90);
            Top = Math.Clamp(cfg.CustomY, work.Top - 20, work.Bottom - 80);
        }
        else
        {
            int col = noteIndex % 3;
            int row = noteIndex / 3;
            Left = Math.Clamp(work.Left + 360 + (col * 36), work.Left + 18, work.Right - targetW - 18);
            Top = Math.Clamp(work.Top + 42 + (row * 44), work.Top + 18, work.Bottom - targetH - 18);
        }
    }

    public void UpdateCloudIndicator(bool cloudSyncActive, string cloudProviderLabel)
    {
        CloudBadge.Visibility = cloudSyncActive ? Visibility.Visible : Visibility.Collapsed;
        CloudBadge.ToolTip = cloudSyncActive
            ? $"Sincronização ativa com {cloudProviderLabel}"
            : "Sincronização em nuvem desativada";
        UpdatePlaceholderAndFooter(cloudSyncActive, cloudProviderLabel);
    }

    private void UpdatePlaceholderAndFooter(bool cloudSyncActive, string cloudProviderLabel)
    {
        bool empty = string.IsNullOrEmpty(NoteTextBox.Text);
        PlaceholderText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;

        int chars = NoteTextBox.Text.Length;
        string syncPart = cloudSyncActive ? $"☁ {cloudProviderLabel}" : "Local";
        FooterStatusText.Text = chars > 0 ? $"{syncPart} • {chars} car." : $"{syncPart} • Clique para digitar";
    }

    private void NoteTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressTextChange) return;
        PlaceholderText.Visibility = string.IsNullOrEmpty(NoteTextBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
    }

    private void ChecklistBtn_Click(object sender, RoutedEventArgs e)
    {
        int caret = NoteTextBox.CaretIndex;
        string text = NoteTextBox.Text ?? string.Empty;
        int lineStart = text.LastIndexOf('\n', Math.Max(0, Math.Min(caret, text.Length) - 1));
        lineStart = lineStart < 0 ? 0 : lineStart + 1;

        if (text.Length >= lineStart + 6 && text.Substring(lineStart, 6) == "- [ ] ")
        {
            NoteTextBox.Text = text.Remove(lineStart, 6).Insert(lineStart, "- [x] ");
            NoteTextBox.CaretIndex = Math.Min(NoteTextBox.Text.Length, caret);
        }
        else if (text.Length >= lineStart + 6 && text.Substring(lineStart, 6) == "- [x] ")
        {
            NoteTextBox.Text = text.Remove(lineStart, 6).Insert(lineStart, "- [ ] ");
            NoteTextBox.CaretIndex = Math.Min(NoteTextBox.Text.Length, caret);
        }
        else
        {
            NoteTextBox.Text = text.Insert(lineStart, "- [ ] ");
            NoteTextBox.CaretIndex = Math.Min(NoteTextBox.Text.Length, caret + 6);
        }
        NoteTextBox.Focus();
    }

    private void NewNoteBtn_Click(object sender, RoutedEventArgs e)
    {
        NewNoteRequested?.Invoke();
    }

    private void HeaderPanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            PromptRenameNote();
            e.Handled = true;
            return;
        }

        if (_locked) return;
        try
        {
            DragMove();
            PositionDragged?.Invoke(Left, Top);
            Win32Interop.SendToDesktopBottom(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        }
        catch { }
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_locked) return;
        Width = Math.Clamp(Width + e.HorizontalChange, 210, 680);
        Height = Math.Clamp(Height + e.VerticalChange, 160, 720);
    }

    private void ResizeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_locked) return;
        SizeChangedByUser?.Invoke(Math.Round(Width), Math.Round(Height));
    }

    private System.Windows.Controls.ContextMenu BuildHeaderContextMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu();

        var miRename = new System.Windows.Controls.MenuItem { Header = "✎ Renomear bloco de anotações" };
        miRename.Click += (_, _) => PromptRenameNote();

        var miNew = new System.Windows.Controls.MenuItem { Header = "➕ Novo bloco de anotações" };
        miNew.Click += (_, _) => NewNoteRequested?.Invoke();

        var miSync = new System.Windows.Controls.MenuItem { Header = "☁ Sincronizar agora (Google Drive / OneDrive)" };
        miSync.Click += (_, _) => SyncNowRequested?.Invoke();

        var miLock = new System.Windows.Controls.MenuItem { Header = "🔒 Travar / Destravar posição" };
        miLock.Click += (_, _) => ToggleLockRequested?.Invoke();

        var miCfg = new System.Windows.Controls.MenuItem { Header = "⚙ Configurar no Visual Lume" };
        miCfg.Click += (_, _) => ConfigureNotesRequested?.Invoke();

        var miHide = new System.Windows.Controls.MenuItem { Header = "✕ Ocultar do Desktop" };
        miHide.Click += (_, _) => HideNoteRequested?.Invoke();

        menu.Items.Add(miRename);
        menu.Items.Add(miNew);
        menu.Items.Add(miSync);
        menu.Items.Add(new Separator());
        menu.Items.Add(miLock);
        menu.Items.Add(miCfg);
        menu.Items.Add(miHide);
        return menu;
    }

    private void PromptRenameNote()
    {
        var dlg = new Window
        {
            Title = "Renomear Bloco de Anotações",
            Width = 340,
            Height = 148,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(11, 17, 25)),
            Foreground = System.Windows.Media.Brushes.White
        };

        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock
        {
            Text = "Novo título do bloco:",
            FontSize = 12,
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225)),
            Margin = new Thickness(0, 0, 0, 8)
        });

        var box = new System.Windows.Controls.TextBox
        {
            Text = _currentTitle,
            FontSize = 13,
            Padding = new Thickness(8, 5, 8, 5),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(17, 25, 38)),
            Foreground = System.Windows.Media.Brushes.White,
            BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 229, 255)),
            CaretBrush = System.Windows.Media.Brushes.White
        };
        box.SelectAll();
        stack.Children.Add(box);

        var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var btnCancel = new System.Windows.Controls.Button { Content = "Cancelar", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var btnOk = new System.Windows.Controls.Button { Content = "Salvar", Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
        btnOk.Click += (_, _) => { dlg.DialogResult = true; dlg.Close(); };
        row.Children.Add(btnCancel);
        row.Children.Add(btnOk);
        stack.Children.Add(row);

        dlg.Content = stack;
        dlg.Loaded += (_, _) => box.Focus();

        if (dlg.ShowDialog() == true)
        {
            var trimmed = (box.Text ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
                NoteRenamed?.Invoke(trimmed);
        }
    }

    private static System.Windows.Media.Color ParseColor(string hex, System.Windows.Media.Color fallback)
    {
        try
        {
            var obj = System.Windows.Media.ColorConverter.ConvertFromString(hex);
            if (obj is System.Windows.Media.Color c) return c;
        }
        catch { }
        return fallback;
    }
}
