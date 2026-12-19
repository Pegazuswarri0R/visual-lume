using VisuaLumeStation.Native;

namespace VisuaLumeStation.Services;

/// <summary>
/// Active Hot Corners monitor (zero hooks, pauses automatically in fullscreen games &amp; Game Mode hibernation).
/// Detects cursor dwell at TopLeft, TopRight, BottomLeft, BottomRight and dispatches the user-chosen action.
/// </summary>
public sealed class HotCornersService : IDisposable
{
    private readonly ConfigService _configService;
    private readonly System.Threading.Timer _timer;
    private string _activeCorner = string.Empty;
    private DateTime _enteredAt = DateTime.MinValue;
    private bool _triggered;
    private volatile bool _hibernated;
    private bool _disposed;

    public event Action<string>? ActionTriggered;

    public HotCornersService(ConfigService configService)
    {
        _configService = configService;
        _timer = new System.Threading.Timer(_ => PollSafe(), null, 800, 110);
    }

    public void SetHibernated(bool hibernated) => _hibernated = hibernated;

    private void PollSafe()
    {
        if (_disposed || _hibernated) return;
        try
        {
            var hc = _configService.Config.HotCorners;
            if (!hc.Enabled) return;
            if (Win32Interop.IsForegroundFullscreen()) return;
            if (!Win32Interop.GetCursorPos(out var pt)) return;

            var bounds = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
            const int margin = 6;

            string corner = string.Empty;
            if (pt.X <= bounds.Left + margin && pt.Y <= bounds.Top + margin) corner = "top_left";
            else if (pt.X >= bounds.Right - margin && pt.Y <= bounds.Top + margin) corner = "top_right";
            else if (pt.X <= bounds.Left + margin && pt.Y >= bounds.Bottom - margin) corner = "bottom_left";
            else if (pt.X >= bounds.Right - margin && pt.Y >= bounds.Bottom - margin) corner = "bottom_right";

            if (string.IsNullOrEmpty(corner))
            {
                _activeCorner = string.Empty;
                _triggered = false;
                return;
            }

            if (corner != _activeCorner)
            {
                _activeCorner = corner;
                _enteredAt = DateTime.UtcNow;
                _triggered = false;
                return;
            }

            int dwell = Math.Clamp(hc.DwellMs, 120, 1000);
            if (!_triggered && (DateTime.UtcNow - _enteredAt).TotalMilliseconds >= dwell)
            {
                _triggered = true;
                string action = corner switch
                {
                    "top_left" => hc.TopLeft,
                    "top_right" => hc.TopRight,
                    "bottom_left" => hc.BottomLeft,
                    "bottom_right" => hc.BottomRight,
                    _ => "none"
                };

                if (!string.IsNullOrEmpty(action) && action != "none")
                {
                    ActionTriggered?.Invoke(action);
                }
            }
        }
        catch { }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
    }
}
