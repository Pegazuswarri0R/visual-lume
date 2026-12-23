using System.Windows;
using VisuaLumeStation.Services;

namespace VisuaLumeStation.Windows;

public partial class UpdateToastWindow : Window
{
    private UpdateCheckResult? _updateInfo;

    public event Action<UpdateCheckResult>? InstallNowRequested;
    public event Action? ViewNotesRequested;

    public UpdateToastWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => PositionBottomRight();
        SizeChanged += (_, _) => PositionBottomRight();
    }

    public void ShowUpdate(UpdateCheckResult info)
    {
        _updateInfo = info;
        TitleText.Text = $"Visual Lume v{info.LatestVersion} disponível!";

        string modeLabel = info.IsPortableMode ? "Modo Portable" : "Instalador Full";
        if (!string.IsNullOrWhiteSpace(info.AssetSizeFormatted))
            modeLabel += $" • {info.AssetSizeFormatted}";
        ModeBadgeText.Text = modeLabel;

        string summary = !string.IsNullOrWhiteSpace(info.ReleaseName)
            ? $"{info.ReleaseName}. Clique abaixo para baixar e instalar preservando suas configurações."
            : "Clique abaixo para baixar, validar SHA-256 e instalar direto do Visual Lume.";
        SubtitleText.Text = summary;

        ProgressPanel.Visibility = Visibility.Collapsed;
        DownloadBar.Value = 0;
        InstallNowBtn.IsEnabled = true;
        InstallBtnLabel.Text = "⬇ Baixar e Instalar Agora";

        Show();
        PositionBottomRight();
    }

    public void UpdateDownloadProgress(UpdateProgressInfo progress)
    {
        ProgressPanel.Visibility = Visibility.Visible;
        DownloadBar.Value = Math.Clamp(progress.Percent, 0, 100);
        ProgressStatusText.Text = string.IsNullOrWhiteSpace(progress.StageText)
            ? $"Baixando atualização: {progress.Percent}%..."
            : progress.StageText;
        InstallNowBtn.IsEnabled = false;
        InstallBtnLabel.Text = $"⏳ Baixando ({progress.Percent}%)...";
        PositionBottomRight();
    }

    public void NotifyDownloadFinished(bool ok, string message)
    {
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressStatusText.Text = message;
        if (ok)
        {
            DownloadBar.Value = 100;
            InstallNowBtn.IsEnabled = false;
            InstallBtnLabel.Text = "✓ Instalando...";
        }
        else
        {
            InstallNowBtn.IsEnabled = true;
            InstallBtnLabel.Text = "↻ Tentar Novamente";
        }
        PositionBottomRight();
    }

    private void PositionBottomRight()
    {
        var work = SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : 185;
        Left = work.Right - w - 12;
        Top = work.Bottom - h - 12;
    }

    private void InstallNowBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_updateInfo == null) return;
        InstallNowBtn.IsEnabled = false;
        InstallBtnLabel.Text = "⏳ Preparando...";
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressStatusText.Text = "Iniciando download seguro do GitHub...";
        InstallNowRequested?.Invoke(_updateInfo);
    }

    private void NotesBtn_Click(object sender, RoutedEventArgs e)
    {
        ViewNotesRequested?.Invoke();
        Hide();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }
}
