using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Windows;

public partial class DesktopWallpaperWindow : Window
{
    private bool _initialized;

    public event Action<RgbColor, RgbColor>? AmbientColorDetected;

    public DesktopWallpaperWindow()
    {
        InitializeComponent();
        var bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
    }

    public void AttachToDesktop()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int exStyle = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
        exStyle |= Win32Interop.WS_EX_TOOLWINDOW | Win32Interop.WS_EX_NOACTIVATE | Win32Interop.WS_EX_TRANSPARENT;
        Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, exStyle);

        var workerW = Win32Interop.GetDesktopWorkerW();
        var screen = System.Windows.Forms.SystemInformation.VirtualScreen;
        if (workerW != IntPtr.Zero)
        {
            Win32Interop.SetParent(hwnd, workerW);
            Win32Interop.MoveWindow(hwnd, 0, 0, screen.Width, screen.Height, true);
        }
        else
        {
            Win32Interop.SendToDesktopBottom(hwnd);
        }
    }

    private async Task EnsureWebViewInitializedAsync()
    {
        if (_initialized) return;

        var userDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VisuaLumeStation",
            "WebView2Wallpaper");

        var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
        await PlayerWebView.EnsureCoreWebView2Async(env);

        var settings = PlayerWebView.CoreWebView2.Settings;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;

        PlayerWebView.CoreWebView2.WebMessageReceived += (_, e) =>
        {
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                if (doc.RootElement.TryGetProperty("type", out var t) && t.GetString() == "ambient")
                {
                    var left = RgbColor.FromHex(doc.RootElement.GetProperty("left").GetString(), new RgbColor(140, 255, 26));
                    var right = RgbColor.FromHex(doc.RootElement.GetProperty("right").GetString(), new RgbColor(0, 240, 255));
                    AmbientColorDetected?.Invoke(left, right);
                }
            }
            catch { }
        };

        _initialized = true;
    }

    public async Task LoadVideoAsync(string videoUrl, AppConfig cfg)
    {
        await EnsureWebViewInitializedAsync();

        string fit = cfg.VideoFit is "contain" or "fill" ? cfg.VideoFit : "cover";
        string mutedAttr = cfg.VideoMuted ? "muted" : "";
        double vol = Math.Clamp(cfg.VideoVolume, 0.0, 1.0);
        double speed = Math.Clamp(cfg.VideoSpeed, 0.25, 2.0);
        double bright = Math.Clamp(cfg.WallpaperBrightness, 0.3, 1.6);
        double sat = Math.Clamp(cfg.WallpaperSaturation, 0.0, 2.0);
        double blur = Math.Clamp(cfg.WallpaperBlur, 0.0, 20.0);

        var html = $$"""
        <!DOCTYPE html>
        <html>
        <head>
        <meta charset="utf-8" />
        <style>
          html, body { margin:0; padding:0; width:100%; height:100%; overflow:hidden; background:#070A0D; }
          video {
            width:100vw; height:100vh;
            object-fit: {{fit}};
            filter: brightness({{bright.ToString(System.Globalization.CultureInfo.InvariantCulture)}}) saturate({{sat.ToString(System.Globalization.CultureInfo.InvariantCulture)}}) blur({{blur.ToString(System.Globalization.CultureInfo.InvariantCulture)}}px);
            transform: scale({{(blur > 0 ? "1.04" : "1.0")}});
          }
        </style>
        </head>
        <body>
          <video id="bgv" autoplay loop playsinline {{mutedAttr}} crossorigin="anonymous" src="{{videoUrl}}"></video>
          <canvas id="sampler" width="16" height="9" style="display:none"></canvas>
          <script>
            const v = document.getElementById('bgv');
            const c = document.getElementById('sampler');
            const ctx = c.getContext('2d', { willReadFrequently: true });
            v.volume = {{vol.ToString(System.Globalization.CultureInfo.InvariantCulture)}};
            v.playbackRate = {{speed.ToString(System.Globalization.CultureInfo.InvariantCulture)}};
            v.play().catch(()=>{});

            function toHex(r,g,b){
              return '#' + [r,g,b].map(x => Math.max(0,Math.min(255,Math.round(x))).toString(16).padStart(2,'0')).join('');
            }

            setInterval(() => {
              try {
                if (v.paused || v.readyState < 2) return;
                ctx.drawImage(v, 0, 0, 16, 9);
                const d = ctx.getImageData(0, 0, 16, 9).data;
                let r1=0,g1=0,b1=0,c1=0, r2=0,g2=0,b2=0,c2=0;
                for (let y=0; y<9; y++){
                  for (let x=0; x<16; x++){
                    const i = (y*16 + x)*4;
                    if (x < 8) { r1+=d[i]; g1+=d[i+1]; b1+=d[i+2]; c1++; }
                    else { r2+=d[i]; g2+=d[i+1]; b2+=d[i+2]; c2++; }
                  }
                }
                if (c1 > 0 && c2 > 0) {
                  window.chrome.webview.postMessage({
                    type: 'ambient',
                    left: toHex(r1/c1, g1/c1, b1/c1),
                    right: toHex(r2/c2, g2/c2, b2/c2)
                  });
                }
              } catch(_) {}
            }, 350);

            window.vlUpdate = (opts) => {
              v.muted = !!opts.muted;
              v.volume = Math.max(0, Math.min(1, opts.volume ?? 0));
              v.playbackRate = Math.max(0.25, Math.min(2.0, opts.speed ?? 1));
              v.style.objectFit = opts.fit || 'cover';
              const b = opts.blur || 0;
              v.style.filter = `brightness(${opts.brightness ?? 1}) saturate(${opts.saturation ?? 1}) blur(${b}px)`;
              v.style.transform = b > 0 ? 'scale(1.04)' : 'scale(1)';
            };
            window.vlPause = (paused) => {
              if (paused) v.pause();
              else v.play().catch(()=>{});
            };
          </script>
        </body>
        </html>
        """;

        PlayerWebView.NavigateToString(html);
    }

    public async Task ApplyPlaybackSettingsAsync(AppConfig cfg)
    {
        if (!_initialized) return;
        var payload = JsonSerializer.Serialize(new
        {
            muted = cfg.VideoMuted,
            volume = cfg.VideoVolume,
            speed = cfg.VideoSpeed,
            fit = cfg.VideoFit,
            brightness = cfg.WallpaperBrightness,
            saturation = cfg.WallpaperSaturation,
            blur = cfg.WallpaperBlur
        });
        try { await PlayerWebView.ExecuteScriptAsync($"window.vlUpdate && window.vlUpdate({payload});"); } catch { }
    }

    public async Task SetPausedAsync(bool paused)
    {
        if (!_initialized) return;
        try { await PlayerWebView.ExecuteScriptAsync($"window.vlPause && window.vlPause({(paused ? "true" : "false")});"); } catch { }
    }
}
