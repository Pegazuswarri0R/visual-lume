using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using VisuaLumeStation.Models;

namespace VisuaLumeStation.Services;

public sealed class NotesCloudStatus
{
    public bool Enabled { get; set; }
    public bool IsActive { get; set; }
    public string Provider { get; set; } = "auto";
    public string ActiveProvider { get; set; } = "none"; // onedrive | googledrive | custom | none
    public string ActiveProviderLabel { get; set; } = "Desativado";
    public bool OneDriveDetected { get; set; }
    public string OneDrivePath { get; set; } = string.Empty;
    public bool GoogleDriveDetected { get; set; }
    public string GoogleDrivePath { get; set; } = string.Empty;
    public string ResolvedSyncFolder { get; set; } = string.Empty;
    public string LastSyncFormatted { get; set; } = "Nunca";
    public int SyncedNotesCount { get; set; }
    public string StatusMessage { get; set; } = "Sincronização em nuvem desativada.";
}

/// <summary>
/// Real-time bidirectional sync for Desktop Notes using the user's native Google Drive for Desktop
/// and/or Microsoft OneDrive folders (or any custom cloud folder).
/// Saves both a structured index (visual-lume-notes.json) and clean human-editable .md files so
/// notes can be viewed and edited from mobile/web directly inside Google Drive or OneDrive.
/// Zero third-party servers, zero exposed OAuth secrets, 100% local + user's own cloud account.
/// </summary>
public sealed class NotesCloudSyncService : IDisposable
{
    private const string IndexFileName = "visual-lume-notes.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private sealed class CloudNotesBundle
    {
        public int SchemaVersion { get; set; } = 1;
        public DateTime SavedAtUtc { get; set; } = DateTime.UtcNow;
        public List<CloudNoteEntry> Notes { get; set; } = new();
    }

    private sealed class CloudNoteEntry
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public string AccentHex { get; set; } = "#FACC15";
        public string MarkdownFile { get; set; } = string.Empty;
        public DateTime UpdatedAtUtc { get; set; }
    }

    private readonly ConfigService _configService;
    private readonly object _syncLock = new();
    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _pushDebounceTimer;
    private System.Threading.Timer? _pullDebounceTimer;
    private string _watchedFolder = string.Empty;
    private DateTime _suppressWatcherUntilUtc = DateTime.MinValue;
    private DateTime _lastSyncLocal = DateTime.MinValue;
    private bool _disposed;

    public NotesCloudStatus LatestStatus { get; private set; } = new();

    public event Action<NotesCloudStatus>? StatusChanged;
    public event Action? NotesUpdatedFromCloud;

    public NotesCloudSyncService(ConfigService configService)
    {
        _configService = configService;
        RefreshStatusAndWatcher(performInitialSync: true);
    }

    public NotesCloudStatus RefreshStatusAndWatcher(bool performInitialSync = false)
    {
        var status = BuildCurrentStatus();
        LatestStatus = status;

        if (status.IsActive && !string.IsNullOrWhiteSpace(status.ResolvedSyncFolder))
        {
            EnsureWatcher(status.ResolvedSyncFolder);
            if (performInitialSync)
            {
                _ = Task.Run(() => SyncNow(pushLocalFirst: false));
            }
        }
        else
        {
            StopWatcher();
        }

        StatusChanged?.Invoke(LatestStatus);
        return LatestStatus;
    }

    public void SchedulePush()
    {
        if (_disposed) return;
        var sync = _configService.Config.NotesSync;
        if (!sync.Enabled || !sync.AutoSync) return;

        _pushDebounceTimer?.Dispose();
        _pushDebounceTimer = new System.Threading.Timer(_ =>
        {
            if (!_disposed) SyncNow(pushLocalFirst: true);
        }, null, TimeSpan.FromMilliseconds(900), Timeout.InfiniteTimeSpan);
    }

    public (bool Ok, string Message, NotesCloudStatus Status) SyncNow(bool pushLocalFirst = true)
    {
        lock (_syncLock)
        {
            var status = BuildCurrentStatus();
            if (!status.Enabled)
            {
                status.StatusMessage = "Ative a sincronização para conectar ao Google Drive ou OneDrive.";
                LatestStatus = status;
                StatusChanged?.Invoke(status);
                return (false, status.StatusMessage, status);
            }

            if (string.IsNullOrWhiteSpace(status.ResolvedSyncFolder))
            {
                status.StatusMessage = "Pasta do Google Drive / OneDrive não encontrada. Escolha uma pasta manualmente.";
                LatestStatus = status;
                StatusChanged?.Invoke(status);
                return (false, status.StatusMessage, status);
            }

            try
            {
                Directory.CreateDirectory(status.ResolvedSyncFolder);
                EnsureWatcher(status.ResolvedSyncFolder);

                string indexPath = Path.Combine(status.ResolvedSyncFolder, IndexFileName);
                bool remoteChangedLocal = false;

                // 1. Read existing cloud state (JSON index + any externally edited .md files)
                CloudNotesBundle? remoteBundle = null;
                if (File.Exists(indexPath))
                {
                    try
                    {
                        string raw = File.ReadAllText(indexPath, Encoding.UTF8);
                        remoteBundle = JsonSerializer.Deserialize<CloudNotesBundle>(raw, JsonOptions);
                    }
                    catch { }
                }

                if (remoteBundle?.Notes != null && remoteBundle.Notes.Count > 0)
                {
                    // Check if any companion .md file was edited externally (e.g., on phone via Google Drive / OneDrive app)
                    foreach (var rn in remoteBundle.Notes)
                    {
                        if (string.IsNullOrWhiteSpace(rn.MarkdownFile)) continue;
                        string mdPath = Path.Combine(status.ResolvedSyncFolder, rn.MarkdownFile);
                        if (!File.Exists(mdPath)) continue;
                        var mdWriteUtc = File.GetLastWriteTimeUtc(mdPath);
                        if (mdWriteUtc > rn.UpdatedAtUtc.AddSeconds(3))
                        {
                            var (parsedTitle, parsedBody) = ParseMarkdownNote(File.ReadAllText(mdPath, Encoding.UTF8), rn.Title);
                            rn.Title = parsedTitle;
                            rn.Content = parsedBody;
                            rn.UpdatedAtUtc = mdWriteUtc;
                        }
                    }

                    // Merge remote notes into local config using last-write-wins (UpdatedAtUtc)
                    _configService.Update(cfg =>
                    {
                        foreach (var rn in remoteBundle.Notes)
                        {
                            if (string.IsNullOrWhiteSpace(rn.Id)) continue;
                            var local = cfg.DesktopNotes.FirstOrDefault(x => x.Id.Equals(rn.Id, StringComparison.OrdinalIgnoreCase));
                            if (local == null)
                            {
                                if (!pushLocalFirst || cfg.DesktopNotes.Count == 0)
                                {
                                    cfg.DesktopNotes.Add(new DesktopNoteConfig
                                    {
                                        Id = rn.Id,
                                        Enabled = true,
                                        Title = string.IsNullOrWhiteSpace(rn.Title) ? "ANOTAÇÃO" : rn.Title,
                                        Content = rn.Content ?? string.Empty,
                                        AccentHex = string.IsNullOrWhiteSpace(rn.AccentHex) ? "#FACC15" : rn.AccentHex,
                                        UpdatedAtUtc = rn.UpdatedAtUtc == default ? DateTime.UtcNow : rn.UpdatedAtUtc
                                    });
                                    remoteChangedLocal = true;
                                }
                            }
                            else if (rn.UpdatedAtUtc > local.UpdatedAtUtc.AddSeconds(2))
                            {
                                local.Title = string.IsNullOrWhiteSpace(rn.Title) ? local.Title : rn.Title;
                                local.Content = rn.Content ?? string.Empty;
                                if (!string.IsNullOrWhiteSpace(rn.AccentHex) && rn.AccentHex.StartsWith('#'))
                                    local.AccentHex = rn.AccentHex;
                                local.UpdatedAtUtc = rn.UpdatedAtUtc;
                                remoteChangedLocal = true;
                            }
                        }
                    });
                }

                // 2. Write merged state back to cloud folder (JSON + readable .md files)
                _suppressWatcherUntilUtc = DateTime.UtcNow.AddSeconds(2.5);

                var notesSnapshot = _configService.Config.DesktopNotes.ToList();
                bool exportMd = _configService.Config.NotesSync.ExportMarkdownFiles;
                var usedMdNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                var outBundle = new CloudNotesBundle
                {
                    SchemaVersion = 1,
                    SavedAtUtc = DateTime.UtcNow,
                    Notes = new List<CloudNoteEntry>()
                };

                foreach (var n in notesSnapshot)
                {
                    string mdFile = BuildSafeMarkdownFileName(n.Title, n.Id, usedMdNames);
                    outBundle.Notes.Add(new CloudNoteEntry
                    {
                        Id = n.Id,
                        Title = n.Title,
                        Content = n.Content,
                        AccentHex = n.AccentHex,
                        MarkdownFile = mdFile,
                        UpdatedAtUtc = n.UpdatedAtUtc
                    });

                    if (exportMd)
                    {
                        string mdPath = Path.Combine(status.ResolvedSyncFolder, mdFile);
                        string mdText = $"# {n.Title}\r\n\r\n{n.Content}";
                        bool needsWrite = !File.Exists(mdPath) || !string.Equals(File.ReadAllText(mdPath, Encoding.UTF8), mdText, StringComparison.Ordinal);
                        if (needsWrite)
                        {
                            File.WriteAllText(mdPath, mdText, new UTF8Encoding(false));
                            File.SetLastWriteTimeUtc(mdPath, n.UpdatedAtUtc);
                        }
                    }
                }

                string serialized = JsonSerializer.Serialize(outBundle, JsonOptions);
                File.WriteAllText(indexPath, serialized, new UTF8Encoding(false));

                _lastSyncLocal = DateTime.Now;
                status = BuildCurrentStatus();
                status.LastSyncFormatted = _lastSyncLocal.ToString("HH:mm:ss");
                status.SyncedNotesCount = notesSnapshot.Count;
                status.StatusMessage = $"✅ Sincronizado com {status.ActiveProviderLabel} às {status.LastSyncFormatted} ({notesSnapshot.Count} bloco{(notesSnapshot.Count == 1 ? "" : "s")}).";
                LatestStatus = status;
                StatusChanged?.Invoke(status);

                if (remoteChangedLocal)
                    NotesUpdatedFromCloud?.Invoke();

                return (true, status.StatusMessage, status);
            }
            catch (Exception ex)
            {
                status.StatusMessage = $"Erro ao sincronizar: {ex.Message}";
                LatestStatus = status;
                StatusChanged?.Invoke(status);
                return (false, status.StatusMessage, status);
            }
        }
    }

    public string? PickCustomSyncFolder()
    {
        string? chosen = null;
        var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Escolha a pasta do Google Drive, OneDrive ou outra nuvem para sincronizar suas anotações",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            chosen = dlg.SelectedPath;
        }
        return chosen;
    }

    public void OpenSyncFolder()
    {
        var st = BuildCurrentStatus();
        if (string.IsNullOrWhiteSpace(st.ResolvedSyncFolder)) return;
        try
        {
            Directory.CreateDirectory(st.ResolvedSyncFolder);
            Process.Start(new ProcessStartInfo { FileName = st.ResolvedSyncFolder, UseShellExecute = true });
        }
        catch { }
    }

    public static void OpenGoogleDriveDownloadPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://www.google.com/drive/download/",
                UseShellExecute = true
            });
        }
        catch { }
    }

    private NotesCloudStatus BuildCurrentStatus()
    {
        var sync = _configService.Config.NotesSync;
        string oneDrive = DetectOneDriveRoot();
        string googleDrive = DetectGoogleDriveRoot();

        string sub = SanitizeSubfolderName(sync.SubfolderName);
        string activeProvider = "none";
        string activeLabel = "Não configurado";
        string resolved = string.Empty;

        string chosenRoot = string.Empty;
        if (sync.Provider == "onedrive" && !string.IsNullOrEmpty(oneDrive))
        {
            activeProvider = "onedrive";
            activeLabel = "OneDrive";
            chosenRoot = oneDrive;
        }
        else if (sync.Provider == "googledrive" && !string.IsNullOrEmpty(googleDrive))
        {
            activeProvider = "googledrive";
            activeLabel = "Google Drive";
            chosenRoot = googleDrive;
        }
        else if (sync.Provider == "custom" && !string.IsNullOrWhiteSpace(sync.CustomFolderPath))
        {
            activeProvider = "custom";
            activeLabel = InferCloudLabel(sync.CustomFolderPath);
            chosenRoot = sync.CustomFolderPath.Trim();
        }
        else if (sync.Provider == "auto")
        {
            if (!string.IsNullOrEmpty(googleDrive))
            {
                activeProvider = "googledrive";
                activeLabel = "Google Drive";
                chosenRoot = googleDrive;
            }
            else if (!string.IsNullOrEmpty(oneDrive))
            {
                activeProvider = "onedrive";
                activeLabel = "OneDrive";
                chosenRoot = oneDrive;
            }
            else if (!string.IsNullOrWhiteSpace(sync.CustomFolderPath))
            {
                activeProvider = "custom";
                activeLabel = InferCloudLabel(sync.CustomFolderPath);
                chosenRoot = sync.CustomFolderPath.Trim();
            }
        }

        if (!string.IsNullOrEmpty(chosenRoot))
        {
            resolved = sync.Provider == "custom"
                ? chosenRoot
                : Path.Combine(chosenRoot, sub);
        }

        bool isActive = sync.Enabled && !string.IsNullOrEmpty(resolved);
        string msg;
        if (!sync.Enabled)
        {
            msg = "Sincronização em nuvem desativada. Suas anotações ficam salvas localmente.";
        }
        else if (string.IsNullOrEmpty(resolved))
        {
            msg = sync.Provider == "googledrive"
                ? "Google Drive para Desktop não detectado automaticamente. Clique em 'Escolher Pasta' ou instale o Google Drive para PC."
                : sync.Provider == "onedrive"
                    ? "OneDrive não detectado automaticamente. Clique em 'Escolher Pasta' para selecionar sua pasta."
                    : "Selecione uma pasta do Google Drive ou OneDrive para ativar a sincronização.";
        }
        else if (_lastSyncLocal != DateTime.MinValue)
        {
            msg = $"✅ Sincronizado com {activeLabel} às {_lastSyncLocal:HH:mm:ss} ({_configService.Config.DesktopNotes.Count} bloco{(_configService.Config.DesktopNotes.Count == 1 ? "" : "s")}).";
        }
        else
        {
            msg = $"Pronto para sincronizar com {activeLabel} em {resolved}";
        }

        return new NotesCloudStatus
        {
            Enabled = sync.Enabled,
            IsActive = isActive,
            Provider = sync.Provider,
            ActiveProvider = activeProvider,
            ActiveProviderLabel = activeLabel,
            OneDriveDetected = !string.IsNullOrEmpty(oneDrive),
            OneDrivePath = oneDrive,
            GoogleDriveDetected = !string.IsNullOrEmpty(googleDrive),
            GoogleDrivePath = googleDrive,
            ResolvedSyncFolder = resolved,
            LastSyncFormatted = _lastSyncLocal == DateTime.MinValue ? "Aguardando" : _lastSyncLocal.ToString("HH:mm:ss"),
            SyncedNotesCount = _configService.Config.DesktopNotes.Count,
            StatusMessage = msg
        };
    }

    private static string DetectOneDriveRoot()
    {
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("OneDrive"),
            Environment.GetEnvironmentVariable("OneDriveConsumer"),
            Environment.GetEnvironmentVariable("OneDriveCommercial"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive")
        };

        foreach (var c in candidates)
        {
            if (!string.IsNullOrWhiteSpace(c) && Directory.Exists(c))
                return c;
        }
        return string.Empty;
    }

    private static string DetectGoogleDriveRoot()
    {
        // 1. Google Drive for Desktop mounted virtual drives (e.g. G:\Meu Drive or G:\My Drive)
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady) continue;
                string root = drive.RootDirectory.FullName;
                string meuDrive = Path.Combine(root, "Meu Drive");
                if (Directory.Exists(meuDrive)) return meuDrive;
                string myDrive = Path.Combine(root, "My Drive");
                if (Directory.Exists(myDrive)) return myDrive;
            }
        }
        catch { }

        // 2. Local mirror folders in UserProfile
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localCandidates = new[]
        {
            Path.Combine(home, "Google Drive", "Meu Drive"),
            Path.Combine(home, "Google Drive", "My Drive"),
            Path.Combine(home, "Google Drive"),
            Path.Combine(home, "Meu Drive"),
            Path.Combine(home, "My Drive")
        };

        foreach (var c in localCandidates)
        {
            if (Directory.Exists(c)) return c;
        }

        // 3. Check user profile subfolders matching "Meu Drive*" or "Google Drive*"
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(home))
            {
                string name = Path.GetFileName(dir);
                if (name.Contains("Google Drive", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Meu Drive", StringComparison.OrdinalIgnoreCase))
                {
                    return dir;
                }
            }
        }
        catch { }

        return string.Empty;
    }

    private static string InferCloudLabel(string path)
    {
        if (path.Contains("Google Drive", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("Meu Drive", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("My Drive", StringComparison.OrdinalIgnoreCase))
            return "Google Drive";
        if (path.Contains("OneDrive", StringComparison.OrdinalIgnoreCase))
            return "OneDrive";
        return "Pasta na Nuvem";
    }

    private static string SanitizeSubfolderName(string name)
    {
        string clean = Regex.Replace((name ?? "Visual Lume Notas").Trim(), @"[<>:""/\\|?*]+", "");
        return string.IsNullOrWhiteSpace(clean) ? "Visual Lume Notas" : clean;
    }

    private static string BuildSafeMarkdownFileName(string title, string id, HashSet<string> used)
    {
        string slug = Regex.Replace((title ?? "Nota").Trim(), @"[^a-zA-Z0-9À-ÿ\-_ ]+", "").Trim();
        slug = Regex.Replace(slug, @"\s+", "-");
        if (slug.Length > 42) slug = slug[..42].TrimEnd('-');
        if (string.IsNullOrWhiteSpace(slug)) slug = $"Nota-{id}";
        string candidate = $"{slug}.md";
        if (!used.Add(candidate))
        {
            candidate = $"{slug}-{id}.md";
            used.Add(candidate);
        }
        return candidate;
    }

    private static (string Title, string Body) ParseMarkdownNote(string raw, string fallbackTitle)
    {
        if (string.IsNullOrEmpty(raw)) return (fallbackTitle, string.Empty);
        var lines = raw.Replace("\r\n", "\n").Split('\n');
        if (lines.Length > 0 && lines[0].StartsWith("# ", StringComparison.Ordinal))
        {
            string title = lines[0][2..].Trim();
            int bodyStart = lines.Length > 1 && string.IsNullOrWhiteSpace(lines[1]) ? 2 : 1;
            string body = string.Join("\r\n", lines.Skip(bodyStart));
            return (string.IsNullOrWhiteSpace(title) ? fallbackTitle : title, body);
        }
        return (fallbackTitle, raw);
    }

    private void EnsureWatcher(string folder)
    {
        if (string.Equals(_watchedFolder, folder, StringComparison.OrdinalIgnoreCase) && _watcher != null)
            return;

        StopWatcher();
        try
        {
            Directory.CreateDirectory(folder);
            _watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            _watcher.Changed += OnCloudFileChanged;
            _watcher.Created += OnCloudFileChanged;
            _watcher.Renamed += OnCloudFileChanged;
            _watchedFolder = folder;
        }
        catch { }
    }

    private void OnCloudFileChanged(object sender, FileSystemEventArgs e)
    {
        if (_disposed) return;
        if (DateTime.UtcNow < _suppressWatcherUntilUtc) return;
        if (!e.Name!.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
            !e.Name!.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            return;

        _pullDebounceTimer?.Dispose();
        _pullDebounceTimer = new System.Threading.Timer(_ =>
        {
            if (!_disposed) SyncNow(pushLocalFirst: false);
        }, null, TimeSpan.FromMilliseconds(1400), Timeout.InfiniteTimeSpan);
    }

    private void StopWatcher()
    {
        try
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
                _watcher = null;
            }
        }
        catch { }
        _watchedFolder = string.Empty;
    }

    public void Dispose()
    {
        _disposed = true;
        _pushDebounceTimer?.Dispose();
        _pullDebounceTimer?.Dispose();
        StopWatcher();
    }
}
