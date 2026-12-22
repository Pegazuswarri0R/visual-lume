using System.IO;
using HidSharp;
using VisuaLumeStation.Models;

namespace VisuaLumeStation.Services;

/// <summary>
/// Direct USB HID bridge for Gigabyte AORUS / RGB Fusion 2.0 ITE controllers (VID 0x048D: IT8297 / IT8295 / IT5702)
/// plus detection of installed Gigabyte RGB Fusion suite on the local machine.
/// </summary>
public sealed class GigabyteRgbBridge : IDisposable
{
    private const int IteVendorId = 0x048D;
    private static readonly int[] KnownItePids = { 0x8297, 0x8295, 0x5702, 0x8296 };

    private HidDevice? _hidDevice;
    private HidStream? _hidStream;
    private readonly object _lock = new();
    private DateTime _lastHidSend = DateTime.MinValue;

    public bool IsHidConnected => _hidStream != null;
    public bool IsGigabyteFusionInstalled { get; }
    public string DeviceName { get; private set; } = string.Empty;

    public GigabyteRgbBridge()
    {
        IsGigabyteFusionInstalled = Directory.Exists(@"C:\Program Files (x86)\Gigabyte\RGBFusion") ||
                                    Directory.Exists(@"C:\Program Files\Gigabyte\RGBFusion");
        _ = Task.Run(TryOpenHidDevice);
    }

    public bool TryOpenHidDevice()
    {
        lock (_lock)
        {
            CloseHidInternal();
            try
            {
                var list = DeviceList.Local;
                foreach (int pid in KnownItePids)
                {
                    var dev = list.GetHidDevices(IteVendorId, pid)
                        .FirstOrDefault(d => d.GetMaxFeatureReportLength() >= 64);
                    if (dev != null && dev.TryOpen(out var stream))
                    {
                        _hidDevice = dev;
                        _hidStream = stream;
                        DeviceName = $"Gigabyte AORUS ITE 0x{pid:X4} (USB HID)";
                        return true;
                    }
                }
            }
            catch
            {
                CloseHidInternal();
            }
            return false;
        }
    }

    /// <summary>
    /// Streams zone colors to Gigabyte ITE IT8297 USB HID controller (Motherboard + ARGB Fan headers)
    /// using the standard 64-byte 0xCC feature report protocol.
    /// </summary>
    public void SendColors(RgbColor motherboardColor, RgbColor fanHeaderColor, RgbColor stripColor)
    {
        lock (_lock)
        {
            if (_hidStream == null) return;
            // Limit HID feature writes to ~15 FPS to keep USB bus ultra-responsive
            if ((DateTime.UtcNow - _lastHidSend).TotalMilliseconds < 65) return;
            _lastHidSend = DateTime.UtcNow;

            try
            {
                SendIteZonePacket(0x20, motherboardColor); // Mainboard LED / VRM
                SendIteZonePacket(0x21, fanHeaderColor);   // RGB / Fan Header 1
                SendIteZonePacket(0x22, fanHeaderColor);   // RGB / Fan Header 2
                SendIteZonePacket(0x23, stripColor);       // D_LED1 Strip
                SendIteZonePacket(0x24, stripColor);       // D_LED2 Strip
                SendIteApplyPacket();
            }
            catch
            {
                CloseHidInternal();
            }
        }
    }

    private void SendIteZonePacket(byte zoneCmd, RgbColor color)
    {
        if (_hidStream == null) return;
        var report = new byte[64];
        report[0] = 0xCC;         // Report ID
        report[1] = zoneCmd;      // Zone 0x20..0x27
        report[2] = (byte)(1 << (zoneCmd - 0x20));
        report[11] = 0x01;        // Static/Direct mode
        report[12] = 0x64;        // Max brightness (already pre-scaled in color)
        report[14] = color.B;     // BGR order on IT8297
        report[15] = color.G;
        report[16] = color.R;
        _hidStream.SetFeature(report);
    }

    private void SendIteApplyPacket()
    {
        if (_hidStream == null) return;
        var report = new byte[64];
        report[0] = 0xCC;
        report[1] = 0x28; // Commit / Apply
        report[2] = 0xFF;
        _hidStream.SetFeature(report);
    }

    private void CloseHidInternal()
    {
        try { _hidStream?.Dispose(); } catch { }
        _hidStream = null;
        _hidDevice = null;
    }

    public void Dispose()
    {
        lock (_lock) CloseHidInternal();
    }
}
