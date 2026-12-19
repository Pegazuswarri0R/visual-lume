using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VisuaLumeStation.Services;

namespace VisuaLumeStation.Windows;

public partial class SpotlightWindow : Window
{
    private readonly SystemShellService _shell;
    private CancellationTokenSource? _searchCts;

    public event Action<string>? StudioCommandRequested;

    public SpotlightWindow(SystemShellService shell)
    {
        _shell = shell;
        InitializeComponent();
    }

    public void OpenFresh()
    {
        QueryBox.Text = string.Empty;
        PlaceholderText.Visibility = Visibility.Visible;
        ResultsList.ItemsSource = null;
        ResultsList.Visibility = Visibility.Collapsed;
        Divider.Visibility = Visibility.Collapsed;
        FooterHint.Visibility = Visibility.Collapsed;
        Top = Math.Max(90, SystemParameters.PrimaryScreenHeight * 0.17);
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2.0;
        Show();
        Activate();
        QueryBox.Focus();
    }

    private async void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _shell == null || PlaceholderText == null) return;
        string text = QueryBox.Text;
        PlaceholderText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Visible : Visibility.Collapsed;

        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        if (string.IsNullOrWhiteSpace(text))
        {
            ResultsList.ItemsSource = null;
            ResultsList.Visibility = Visibility.Collapsed;
            Divider.Visibility = Visibility.Collapsed;
            FooterHint.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            await Task.Delay(75, ct);
            var items = await _shell.SearchSpotlightAsync(text, ct);
            if (ct.IsCancellationRequested) return;

            ResultsList.ItemsSource = items;
            bool has = items.Count > 0;
            ResultsList.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            Divider.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            FooterHint.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            if (has) ResultsList.SelectedIndex = 0;
        }
        catch (OperationCanceledException) { }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && ResultsList.Items.Count > 0)
        {
            ResultsList.SelectedIndex = Math.Min(ResultsList.Items.Count - 1, ResultsList.SelectedIndex + 1);
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && ResultsList.Items.Count > 0)
        {
            ResultsList.SelectedIndex = Math.Max(0, ResultsList.SelectedIndex - 1);
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            bool reveal = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            LaunchSelected(reveal);
            e.Handled = true;
        }
    }

    private void ResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => LaunchSelected(false);

    private void LaunchSelected(bool revealInFolder)
    {
        if (ResultsList.SelectedItem is SpotlightResult item)
        {
            Hide();
            if (item.ActionType == "command" && item.Target.StartsWith("tab:"))
                StudioCommandRequested?.Invoke(item.Target[4..]);
            else
                _shell.ExecuteTarget(item.ActionType, item.Target, revealInFolder);
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        Hide();
    }
}
