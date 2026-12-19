using System.Buffers.Binary;
using System.IO;
using System.Net.Sockets;
using System.Text;
using VisuaLumeStation.Models;

namespace VisuaLumeStation.Services;

/// <summary>
/// Pure-C# OpenRGB SDK TCP client (Protocol v3) for controlling Fans, ARGB headers,
/// RAM sticks, Motherboards, GPUs, and LED strips via OpenRGB SDK Server (default 127.0.0.1:6742).
/// </summary>
public sealed class OpenRgbClient : IDisposable
{
    private const uint PacketRequestControllerCount = 0;
    private const uint PacketRequestControllerData = 1;
    private const uint PacketRequestProtocolVersion = 40;
    private const uint PacketSetClientName = 50;
    private const uint PacketUpdateLeds = 1050;
    private const uint PacketSetCustomMode = 1100;

    private static readonly byte[] Magic = "ORGB"u8.ToArray();

    private TcpClient? _client;
    private NetworkStream? _stream;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private uint _protocolVersion = 3;

    public bool IsConnected => _client?.Connected == true && _stream != null;
    public List<OpenRgbController> Controllers { get; private set; } = new();

    public sealed class OpenRgbController
    {
        public uint Index { get; init; }
        public int DeviceType { get; init; }
        public string Name { get; init; } = string.Empty;
        public string ZoneCategory { get; init; } = "motherboard";
        public int LedCount { get; init; }
    }

    public async Task<bool> ConnectAsync(string host, int port, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            DisconnectInternal();
            _client = new TcpClient { NoDelay = true };
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(1200);
            await _client.ConnectAsync(host, port, timeoutCts.Token);
            _stream = _client.GetStream();
            _stream.ReadTimeout = 1500;
            _stream.WriteTimeout = 1500;

            // Negotiate protocol version 3
            var verPayload = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(verPayload, 3);
            await SendPacketAsync(0, PacketRequestProtocolVersion, verPayload, timeoutCts.Token);
            var (_, _, verResp) = await ReadPacketAsync(timeoutCts.Token);
            if (verResp.Length >= 4)
                _protocolVersion = Math.Min(3, BinaryPrimitives.ReadUInt32LittleEndian(verResp));

            // Identify client
            var nameBytes = Encoding.ASCII.GetBytes("VisuaLumeStation\0");
            await SendPacketAsync(0, PacketSetClientName, nameBytes, timeoutCts.Token);

            // Request controller count
            await SendPacketAsync(0, PacketRequestControllerCount, Array.Empty<byte>(), timeoutCts.Token);
            var (_, _, countResp) = await ReadPacketAsync(timeoutCts.Token);
            uint count = countResp.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(countResp) : 0;

            var list = new List<OpenRgbController>();
            var protoBytes = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(protoBytes, _protocolVersion);

            for (uint i = 0; i < count && i < 64; i++)
            {
                await SendPacketAsync(i, PacketRequestControllerData, protoBytes, timeoutCts.Token);
                var (_, _, data) = await ReadPacketAsync(timeoutCts.Token);
                var parsed = ParseControllerData(i, data);
                if (parsed != null)
                {
                    list.Add(parsed);
                    // Switch controller to Direct / Custom mode for smooth software animations
                    await SendPacketAsync(i, PacketSetCustomMode, Array.Empty<byte>(), timeoutCts.Token);
                }
            }

            Controllers = list;
            return true;
        }
        catch
        {
            DisconnectInternal();
            return false;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task UpdateControllerLedsAsync(uint deviceIndex, RgbColor[] colors)
    {
        if (!IsConnected || colors.Length == 0) return;
        if (!await _ioLock.WaitAsync(10)) return;
        try
        {
            if (_stream == null) return;
            // Payload: uint32 total_size + uint16 num_colors + num_colors * (r,g,b,0)
            int payloadLen = 4 + 2 + colors.Length * 4;
            var payload = new byte[payloadLen];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), (uint)payloadLen);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), (ushort)colors.Length);
            int pos = 6;
            for (int i = 0; i < colors.Length; i++)
            {
                payload[pos++] = colors[i].R;
                payload[pos++] = colors[i].G;
                payload[pos++] = colors[i].B;
                payload[pos++] = 0;
            }
            await SendPacketAsync(deviceIndex, PacketUpdateLeds, payload, CancellationToken.None);
        }
        catch
        {
            DisconnectInternal();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private OpenRgbController? ParseControllerData(uint index, byte[] data)
    {
        try
        {
            if (data.Length < 16) return null;
            int pos = 4; // skip uint32 data_size
            int devType = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos, 4));
            pos += 4;

            string name = ReadOrgbString(data, ref pos);
            int ledCount = EstimateLedCountFromProtocol(data, _protocolVersion);
            if (ledCount <= 0) ledCount = MapDefaultLedCount(devType);

            return new OpenRgbController
            {
                Index = index,
                DeviceType = devType,
                Name = string.IsNullOrWhiteSpace(name) ? $"Dispositivo RGB #{index + 1}" : name,
                ZoneCategory = MapDeviceTypeToZone(devType, name),
                LedCount = ledCount
            };
        }
        catch
        {
            return null;
        }
    }

    private static int EstimateLedCountFromProtocol(byte[] data, uint proto)
    {
        try
        {
            int pos = 8; // data_size + device_type
            _ = ReadOrgbString(data, ref pos); // name
            if (proto >= 1) _ = ReadOrgbString(data, ref pos); // vendor
            _ = ReadOrgbString(data, ref pos); // description
            _ = ReadOrgbString(data, ref pos); // version
            _ = ReadOrgbString(data, ref pos); // serial
            _ = ReadOrgbString(data, ref pos); // location

            ushort numModes = ReadU16(data, ref pos);
            pos += 4; // active_mode
            for (int m = 0; m < numModes; m++)
            {
                _ = ReadOrgbString(data, ref pos);
                pos += 4; // mode_value
                pos += 4; // mode_flags
                pos += 4; // mode_speed_min
                pos += 4; // mode_speed_max
                if (proto >= 3) pos += 8; // brightness_min, brightness_max
                pos += 4; // mode_colors_min
                pos += 4; // mode_colors_max
                pos += 4; // mode_speed
                if (proto >= 3) pos += 4; // mode_brightness
                pos += 4; // mode_direction
                pos += 4; // mode_color_mode
                ushort modeColors = ReadU16(data, ref pos);
                pos += modeColors * 4;
            }

            ushort numZones = ReadU16(data, ref pos);
            int totalZoneLeds = 0;
            for (int z = 0; z < numZones; z++)
            {
                _ = ReadOrgbString(data, ref pos); // zone_name
                pos += 4; // zone_type
                pos += 4; // leds_min
                pos += 4; // leds_max
                uint ledsCount = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4));
                pos += 4;
                totalZoneLeds += (int)ledsCount;
                ushort matrixLen = ReadU16(data, ref pos);
                pos += matrixLen;
            }

            if (pos + 2 <= data.Length)
            {
                ushort numLeds = ReadU16(data, ref pos);
                if (numLeds > 0 && numLeds <= 2048) return numLeds;
            }
            return Math.Clamp(totalZoneLeds, 1, 512);
        }
        catch
        {
            return 0;
        }
    }

    private static string MapDeviceTypeToZone(int devType, string name)
    {
        string lower = name.ToLowerInvariant();
        if (lower.Contains("fan") || lower.Contains("cooler") || lower.Contains("aio")) return "fans";
        if (lower.Contains("ram") || lower.Contains("dram") || lower.Contains("xpg") || lower.Contains("vengeance") || lower.Contains("trident")) return "ram";
        if (lower.Contains("rtx") || lower.Contains("gtx") || lower.Contains("radeon") || lower.Contains("gpu")) return "gpu";
        if (lower.Contains("strip") || lower.Contains("led")) return "strips";

        // OpenRGB DeviceType enum: 0=Motherboard, 1=DRAM, 2=GPU, 3=Cooler, 4=LedStrip, 5=Keyboard, 6=Mouse...
        return devType switch
        {
            0 => "motherboard",
            1 => "ram",
            2 => "gpu",
            3 => "fans",
            4 => "strips",
            _ => "motherboard"
        };
    }

    private static int MapDefaultLedCount(int devType) => devType switch
    {
        1 => 8,
        2 => 6,
        3 => 16,
        4 => 24,
        _ => 12
    };

    private static string ReadOrgbString(byte[] data, ref int pos)
    {
        if (pos + 2 > data.Length) return string.Empty;
        ushort len = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos, 2));
        pos += 2;
        if (len == 0 || pos + len > data.Length) return string.Empty;
        string str = Encoding.UTF8.GetString(data, pos, len).TrimEnd('\0');
        pos += len;
        return str;
    }

    private static ushort ReadU16(byte[] data, ref int pos)
    {
        if (pos + 2 > data.Length) return 0;
        ushort v = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos, 2));
        pos += 2;
        return v;
    }

    private async Task SendPacketAsync(uint devIdx, uint pktId, byte[] payload, CancellationToken ct)
    {
        if (_stream == null) return;
        var header = new byte[16];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4, 4), devIdx);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8, 4), pktId);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12, 4), (uint)payload.Length);

        await _stream.WriteAsync(header, ct);
        if (payload.Length > 0)
            await _stream.WriteAsync(payload, ct);
    }

    private async Task<(uint DevIdx, uint PktId, byte[] Data)> ReadPacketAsync(CancellationToken ct)
    {
        if (_stream == null) return (0, 0, Array.Empty<byte>());
        var header = new byte[16];
        await ReadExactAsync(_stream, header, ct);
        uint devIdx = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
        uint pktId = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8, 4));
        uint dataLen = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12, 4));
        var data = dataLen > 0 && dataLen < 10_000_000 ? new byte[dataLen] : Array.Empty<byte>();
        if (data.Length > 0)
            await ReadExactAsync(_stream, data, ct);
        return (devIdx, pktId, data);
    }

    private static async Task ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), ct);
            if (n == 0) throw new IOException("OpenRGB connection closed");
            read += n;
        }
    }

    private void DisconnectInternal()
    {
        try { _stream?.Dispose(); } catch { }
        try { _client?.Close(); } catch { }
        _stream = null;
        _client = null;
        Controllers = new List<OpenRgbController>();
    }

    public void Disconnect()
    {
        _ioLock.Wait();
        try { DisconnectInternal(); }
        finally { _ioLock.Release(); }
    }

    public void Dispose()
    {
        DisconnectInternal();
        _ioLock.Dispose();
    }
}
