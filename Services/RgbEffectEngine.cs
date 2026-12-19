using VisuaLumeStation.Models;

namespace VisuaLumeStation.Services;

/// <summary>
/// Real-time 30 FPS RGB lighting sequence engine supporting Fans, RAM, Motherboard, GPU, and ARGB Strips
/// with 14 modern effects, thermal sync, wallpaper ambient sync, audio pulse, and multi-backend hardware output.
/// </summary>
public sealed class RgbEffectEngine : IDisposable
{
    private readonly ConfigService _configService;
    private readonly HardwareMonitorService _hardwareMonitor;
    private readonly AudioLevelService _audioLevel;
    private readonly OpenRgbClient _openRgb;
    private readonly GigabyteRgbBridge _gigabyteBridge;
    private readonly System.Threading.Timer _tickTimer;
    private readonly Random _rng = new();

    private double _phase;
    private DateTime _lastTick = DateTime.UtcNow;
    private DateTime _lastOpenRgbRetry = DateTime.MinValue;
    private RgbColor _ambientLeft = new(0, 240, 255);
    private RgbColor _ambientRight = new(255, 28, 247);
    private readonly double[] _twinkleSeeds = new double[64];
    private readonly double[] _rainHeads = new double[16];
    private RgbLiveFrame _latestFrame = new();
    private volatile bool _hibernated;
    private bool _disposed;

    public void SetHibernated(bool hibernated)
    {
        _hibernated = hibernated;
        if (hibernated) _audioLevel.Stop();
    }

    public event Action<RgbLiveFrame>? FrameRendered;

    public RgbLiveFrame LatestFrame => _latestFrame;

    public static IReadOnlyList<RgbEffectPresetInfo> Catalog { get; } = new List<RgbEffectPresetInfo>
    {
        new() { Id = "cyberpunk_wave", Name = "Onda Cyberpunk Neon", Category = "Moderno", Description = "Fluxo sincronizado ciano/magenta percorrendo fans, memórias RAM e placa-mãe.", DefaultPrimary = "#00F0FF", DefaultSecondary = "#FF1CF7", DefaultTertiary = "#7B2FFF" },
        new() { Id = "aurora_borealis", Name = "Aurora Boreal", Category = "Orgânico", Description = "Ondas suaves de esmeralda, turquesa e violeta com brilho etéreo.", DefaultPrimary = "#00FFA3", DefaultSecondary = "#00D4FF", DefaultTertiary = "#8A2BE2" },
        new() { Id = "thermal_sync", Name = "Térmico Inteligente (CPU/GPU)", Category = "Reativo", Description = "Muda a cor dos fans, memórias e placa em tempo real conforme a temperatura do PC.", DefaultPrimary = "#00E5FF", DefaultSecondary = "#FFB800", DefaultTertiary = "#FF2A55" },
        new() { Id = "wallpaper_ambient", Name = "Sincronia com Papel de Parede", Category = "Reativo", Description = "Extrai as cores dominantes do papel de parede (ou vídeo .mp4) e reflete nos LEDs.", DefaultPrimary = "#00F0FF", DefaultSecondary = "#FF1CF7", DefaultTertiary = "#2060FF" },
        new() { Id = "audio_pulse", Name = "Pulso de Áudio / Ritmo", Category = "Reativo", Description = "Reage em tempo real à música ou jogo via áudio do sistema (WASAPI).", DefaultPrimary = "#FF0080", DefaultSecondary = "#00F5D4", DefaultTertiary = "#7209B7" },
        new() { Id = "synthwave_sunset", Name = "Synthwave 2084", Category = "Moderno", Description = "Gradiente retrô-futurista de roxo neon, laranja solar e rosa elétrico.", DefaultPrimary = "#FF6B00", DefaultSecondary = "#FF007F", DefaultTertiary = "#6C00FF" },
        new() { Id = "plasma_vortex", Name = "Vórtice de Plasma", Category = "Sequência", Description = "Interferência harmônica dupla gerando energia contínua nos anéis dos fans.", DefaultPrimary = "#00B4FF", DefaultSecondary = "#FF00CC", DefaultTertiary = "#00FFAA" },
        new() { Id = "meteor_chase", Name = "Cometa / Meteoro", Category = "Sequência", Description = "Feixe luminoso em alta velocidade com cauda em decaimento atravessando o gabinete.", DefaultPrimary = "#38BDF8", DefaultSecondary = "#A855F7", DefaultTertiary = "#0B1120" },
        new() { Id = "starlight_twinkle", Name = "Chuva Estelar", Category = "Elegante", Description = "Base escura profunda com cintilações aleatórias cristalinas em estilo diamante.", DefaultPrimary = "#E0F7FF", DefaultSecondary = "#3B82F6", DefaultTertiary = "#090D1A" },
        new() { Id = "matrix_rain", Name = "Matrix Digital", Category = "Sequência", Description = "Pulsos verdes esmeralda em cascata sincronizados nas memórias e fans.", DefaultPrimary = "#00FF66", DefaultSecondary = "#008833", DefaultTertiary = "#00140A" },
        new() { Id = "spectrum_flow", Name = "Espectro Arco-Íris Fluido", Category = "Clássico", Description = "Transição HSV ultra suave de 360 graus entre todos os componentes.", DefaultPrimary = "#FF0000", DefaultSecondary = "#00FF00", DefaultTertiary = "#0000FF" },
        new() { Id = "neon_breathing", Name = "Respiração Dual Neon", Category = "Elegante", Description = "Alternância sinusoidal suave entre duas cores personalizadas.", DefaultPrimary = "#00F0FF", DefaultSecondary = "#7C3AED", DefaultTertiary = "#000000" },
        new() { Id = "oceanic_pulse", Name = "Oceano Bioluminescente", Category = "Orgânico", Description = "Cáusticas submarinas azul abissal e ciano luminoso.", DefaultPrimary = "#0066FF", DefaultSecondary = "#00FFCC", DefaultTertiary = "#001B44" },
        new() { Id = "static_studio", Name = "Cor Sólida de Estúdio", Category = "Estático", Description = "Cor fixa limpa e precisa (ideal para personalizar cada zona separadamente).", DefaultPrimary = "#00E5FF", DefaultSecondary = "#00E5FF", DefaultTertiary = "#00E5FF" }
    };

    public RgbEffectEngine(
        ConfigService configService,
        HardwareMonitorService hardwareMonitor,
        AudioLevelService audioLevel,
        OpenRgbClient openRgb,
        GigabyteRgbBridge gigabyteBridge)
    {
        _configService = configService;
        _hardwareMonitor = hardwareMonitor;
        _audioLevel = audioLevel;
        _openRgb = openRgb;
        _gigabyteBridge = gigabyteBridge;

        for (int i = 0; i < _twinkleSeeds.Length; i++) _twinkleSeeds[i] = _rng.NextDouble() * Math.PI * 2;
        for (int i = 0; i < _rainHeads.Length; i++) _rainHeads[i] = _rng.NextDouble();

        _tickTimer = new System.Threading.Timer(_ => Tick(), null, 300, 40); // ~25 FPS smooth rendering & hardware sync
    }

    public void UpdateAmbientColors(RgbColor left, RgbColor right)
    {
        _ambientLeft = left;
        _ambientRight = right;
    }

    public async Task<bool> ReconnectHardwareAsync()
    {
        var cfg = _configService.Config.Rgb;
        if (cfg.EnableGigabyteHid && !_gigabyteBridge.IsHidConnected)
            _gigabyteBridge.TryOpenHidDevice();

        return await _openRgb.ConnectAsync(cfg.OpenRgbHost, cfg.OpenRgbPort);
    }

    private void Tick()
    {
        if (_disposed || _hibernated) return;
        try
        {
            var now = DateTime.UtcNow;
            double dt = Math.Clamp((now - _lastTick).TotalSeconds, 0.01, 0.15);
            _lastTick = now;

            var cfg = _configService.Config.Rgb;

            // Periodic background reconnect to OpenRGB SDK Server if enabled
            if (cfg.AutoConnectOpenRgb && !_openRgb.IsConnected && (now - _lastOpenRgbRetry).TotalSeconds > 8)
            {
                _lastOpenRgbRetry = now;
                _ = _openRgb.ConnectAsync(cfg.OpenRgbHost, cfg.OpenRgbPort);
            }

            // Start/stop WASAPI audio capture only when audio_pulse is actually in use
            bool usesAudio = cfg.Enabled && (cfg.GlobalEffectId == "audio_pulse" ||
                             cfg.Zones.Values.Any(z => z.Enabled && !z.SyncWithGlobal && z.EffectId == "audio_pulse"));
            if (usesAudio) _audioLevel.EnsureStarted();
            else _audioLevel.Stop();

            double dir = cfg.ReverseDirection ? -1.0 : 1.0;
            _phase += dt * Math.Clamp(cfg.Speed, 0.1, 4.0) * dir;

            var hw = _hardwareMonitor.Latest;
            double maxTemp = Math.Max(hw.CpuTempC, hw.GpuTempC);
            double audio = _audioLevel.CurrentLevel;

            // Render virtual + physical zones
            var fansColors = RenderZone("fans", 16, 0.0, cfg, maxTemp, audio);
            var ramColors = RenderZone("ram", 8, 0.25, cfg, maxTemp, audio);
            var mbColors = RenderZone("motherboard", 12, 0.5, cfg, maxTemp, audio);
            var gpuColors = RenderZone("gpu", 8, 0.72, cfg, maxTemp, audio);
            var stripColors = RenderZone("strips", 16, 0.85, cfg, maxTemp, audio);

            // Dispatch to OpenRGB hardware controllers
            if (_openRgb.IsConnected)
            {
                foreach (var ctrl in _openRgb.Controllers)
                {
                    var zoneColors = ctrl.ZoneCategory switch
                    {
                        "fans" => RenderZone("fans", ctrl.LedCount, 0.0, cfg, maxTemp, audio),
                        "ram" => RenderZone("ram", ctrl.LedCount, 0.25, cfg, maxTemp, audio),
                        "gpu" => RenderZone("gpu", ctrl.LedCount, 0.72, cfg, maxTemp, audio),
                        "strips" => RenderZone("strips", ctrl.LedCount, 0.85, cfg, maxTemp, audio),
                        _ => RenderZone("motherboard", ctrl.LedCount, 0.5, cfg, maxTemp, audio)
                    };
                    _ = _openRgb.UpdateControllerLedsAsync(ctrl.Index, zoneColors);
                }
            }

            // Dispatch to Gigabyte ITE USB HID if present
            if (cfg.EnableGigabyteHid && _gigabyteBridge.IsHidConnected)
            {
                _gigabyteBridge.SendColors(mbColors[0], fansColors[0], stripColors[0]);
            }

            var devices = BuildDeviceList();
            _latestFrame = new RgbLiveFrame
            {
                Fans = fansColors.Select(c => c.ToHex()).ToArray(),
                Ram = ramColors.Select(c => c.ToHex()).ToArray(),
                Motherboard = mbColors.Select(c => c.ToHex()).ToArray(),
                Gpu = gpuColors.Select(c => c.ToHex()).ToArray(),
                Strips = stripColors.Select(c => c.ToHex()).ToArray(),
                AudioLevel = Math.Round(audio, 2),
                OpenRgbConnected = _openRgb.IsConnected,
                GigabyteHidConnected = _gigabyteBridge.IsHidConnected,
                GigabyteFusionDetected = _gigabyteBridge.IsGigabyteFusionInstalled,
                Devices = devices
            };

            FrameRendered?.Invoke(_latestFrame);
        }
        catch { }
    }

    private List<RgbHardwareDeviceInfo> BuildDeviceList()
    {
        var list = new List<RgbHardwareDeviceInfo>();
        if (_openRgb.IsConnected)
        {
            foreach (var c in _openRgb.Controllers)
            {
                list.Add(new RgbHardwareDeviceInfo
                {
                    Id = $"openrgb-{c.Index}",
                    Name = c.Name,
                    Backend = "OpenRGB SDK",
                    ZoneCategory = c.ZoneCategory,
                    LedCount = c.LedCount,
                    Connected = true
                });
            }
        }
        if (_gigabyteBridge.IsHidConnected)
        {
            list.Add(new RgbHardwareDeviceInfo
            {
                Id = "gigabyte-hid",
                Name = _gigabyteBridge.DeviceName,
                Backend = "Gigabyte ITE HID",
                ZoneCategory = "motherboard",
                LedCount = 5,
                Connected = true
            });
        }
        return list;
    }

    private RgbColor[] RenderZone(
        string zoneKey,
        int ledCount,
        double phaseOffset,
        RgbConfig globalCfg,
        double maxTempC,
        double audioLevel)
    {
        var output = new RgbColor[Math.Max(1, ledCount)];
        if (!globalCfg.Enabled) return output;

        globalCfg.Zones.TryGetValue(zoneKey, out var zCfg);
        if (zCfg != null && !zCfg.Enabled) return output;

        bool synced = zCfg == null || zCfg.SyncWithGlobal;
        string effect = synced ? globalCfg.GlobalEffectId : zCfg!.EffectId;
        var c1 = RgbColor.FromHex(synced ? globalCfg.PrimaryColor : zCfg!.PrimaryColor, new RgbColor(0, 240, 255));
        var c2 = RgbColor.FromHex(synced ? globalCfg.SecondaryColor : zCfg!.SecondaryColor, new RgbColor(255, 28, 247));
        var c3 = RgbColor.FromHex(globalCfg.TertiaryColor, new RgbColor(123, 47, 255));
        double bright = Math.Clamp(globalCfg.Brightness * (synced ? 1.0 : zCfg!.Brightness), 0.0, 1.0);
        double t = _phase * (synced ? 1.0 : Math.Clamp(zCfg!.Speed, 0.2, 3.0)) + phaseOffset * 2.0;

        for (int i = 0; i < output.Length; i++)
        {
            double u = output.Length > 1 ? (double)i / (output.Length - 1) : 0.0;
            RgbColor px = effect switch
            {
                "cyberpunk_wave" => EvalCyberpunkWave(u, t, c1, c2, c3),
                "aurora_borealis" => EvalAurora(u, t, c1, c2, c3),
                "thermal_sync" => EvalThermal(u, t, maxTempC),
                "wallpaper_ambient" => EvalAmbient(u, t),
                "audio_pulse" => EvalAudioPulse(u, t, audioLevel, c1, c2),
                "synthwave_sunset" => EvalSynthwave(u, t, c1, c2, c3),
                "plasma_vortex" => EvalPlasma(u, t, c1, c2, c3),
                "meteor_chase" => EvalMeteor(u, t, c1, c2),
                "starlight_twinkle" => EvalStarlight(i, t, c1, c2),
                "matrix_rain" => EvalMatrixRain(u, t, c1, c2),
                "spectrum_flow" => RgbColor.FromHsv((u * 360.0 + t * 90.0) % 360.0, 0.95, 1.0),
                "neon_breathing" => EvalBreathing(t, c1, c2),
                "oceanic_pulse" => EvalOceanic(u, t, c1, c2),
                "static_studio" => c1,
                _ => EvalCyberpunkWave(u, t, c1, c2, c3)
            };
            output[i] = px.Scale(bright);
        }

        return output;
    }

    private static RgbColor EvalCyberpunkWave(double u, double t, RgbColor c1, RgbColor c2, RgbColor c3)
    {
        double w1 = 0.5 + 0.5 * Math.Sin((u * Math.PI * 2.0) - t * 2.4);
        double w2 = 0.5 + 0.5 * Math.Cos((u * Math.PI * 3.0) + t * 1.5);
        var mix = RgbColor.Lerp(c1, c2, w1);
        return RgbColor.Lerp(mix, c3, w2 * 0.35);
    }

    private static RgbColor EvalAurora(double u, double t, RgbColor c1, RgbColor c2, RgbColor c3)
    {
        double a = 0.5 + 0.5 * Math.Sin(u * 4.2 + t * 1.1 + Math.Sin(t * 0.6));
        double b = 0.5 + 0.5 * Math.Cos(u * 2.5 - t * 0.8);
        var baseCol = RgbColor.Lerp(c1, c2, a);
        return RgbColor.Lerp(baseCol, c3, b * 0.55).Scale(0.65 + 0.35 * a);
    }

    private static RgbColor EvalThermal(double u, double t, double tempC)
    {
        double clamped = tempC <= 0 ? 42.0 : Math.Clamp(tempC, 30.0, 90.0);
        double norm = (clamped - 30.0) / 60.0; // 0 = 30°C, 1 = 90°C
        var cryo = new RgbColor(0, 229, 255);
        var emerald = new RgbColor(16, 245, 140);
        var amber = new RgbColor(255, 174, 0);
        var lava = new RgbColor(255, 32, 68);

        RgbColor target = norm < 0.33
            ? RgbColor.Lerp(cryo, emerald, norm / 0.33)
            : norm < 0.66
                ? RgbColor.Lerp(emerald, amber, (norm - 0.33) / 0.33)
                : RgbColor.Lerp(amber, lava, (norm - 0.66) / 0.34);

        double pulse = 0.78 + 0.22 * Math.Sin(t * (1.8 + norm * 3.5) + u * 3.0);
        return target.Scale(pulse);
    }

    private RgbColor EvalAmbient(double u, double t)
    {
        double blend = Math.Clamp(u + 0.12 * Math.Sin(t * 1.2), 0.0, 1.0);
        return RgbColor.Lerp(_ambientLeft, _ambientRight, blend);
    }

    private static RgbColor EvalAudioPulse(double u, double t, double level, RgbColor c1, RgbColor c2)
    {
        double energy = Math.Clamp(level, 0.08, 1.0);
        double distFromCenter = Math.Abs(u - 0.5) * 2.0;
        double lit = Math.Clamp((energy * 1.25 - distFromCenter) * 3.0, 0.12, 1.0);
        var col = RgbColor.Lerp(c1, c2, distFromCenter * 0.8 + 0.2 * Math.Sin(t * 2.0));
        return col.Scale(lit);
    }

    private static RgbColor EvalSynthwave(double u, double t, RgbColor c1, RgbColor c2, RgbColor c3)
    {
        double pos = (u + (t * 0.22 % 1.0) + 1.0) % 1.0;
        return pos < 0.5
            ? RgbColor.Lerp(c1, c2, pos * 2.0)
            : RgbColor.Lerp(c2, c3, (pos - 0.5) * 2.0);
    }

    private static RgbColor EvalPlasma(double u, double t, RgbColor c1, RgbColor c2, RgbColor c3)
    {
        double v = Math.Sin(u * 8.0 + t * 2.2) + Math.Sin(u * 4.0 - t * 3.1) + Math.Cos(t * 1.7);
        double norm = (v + 3.0) / 6.0;
        return norm < 0.5
            ? RgbColor.Lerp(c1, c2, norm * 2.0)
            : RgbColor.Lerp(c2, c3, (norm - 0.5) * 2.0);
    }

    private static RgbColor EvalMeteor(double u, double t, RgbColor head, RgbColor tail)
    {
        double headPos = ((t * 0.65) % 1.0 + 1.0) % 1.0;
        double dist = (headPos - u + 1.0) % 1.0;
        if (dist < 0.06) return head;
        if (dist < 0.45)
        {
            double fade = 1.0 - (dist - 0.06) / 0.39;
            return RgbColor.Lerp(tail, head, fade * 0.6).Scale(fade * fade);
        }
        return tail.Scale(0.06);
    }

    private RgbColor EvalStarlight(int idx, double t, RgbColor star, RgbColor baseCol)
    {
        double seed = _twinkleSeeds[idx % _twinkleSeeds.Length];
        double s = Math.Pow(Math.Max(0.0, Math.Sin(t * 2.6 + seed * 3.0)), 6.0);
        return RgbColor.Lerp(baseCol.Scale(0.18), star, s);
    }

    private static RgbColor EvalMatrixRain(double u, double t, RgbColor brightGreen, RgbColor deepGreen)
    {
        double wave = ((t * 0.9 - u * 1.4) % 1.0 + 1.0) % 1.0;
        if (wave < 0.12) return brightGreen;
        if (wave < 0.55)
        {
            double f = 1.0 - (wave - 0.12) / 0.43;
            return RgbColor.Lerp(deepGreen, brightGreen, f * 0.5).Scale(f);
        }
        return deepGreen.Scale(0.08);
    }

    private static RgbColor EvalBreathing(double t, RgbColor c1, RgbColor c2)
    {
        double cycle = (t * 0.35) % 2.0;
        if (cycle < 0) cycle += 2.0;
        var active = cycle < 1.0 ? c1 : c2;
        double breath = 0.15 + 0.85 * Math.Sin((cycle % 1.0) * Math.PI);
        return active.Scale(breath);
    }

    private static RgbColor EvalOceanic(double u, double t, RgbColor deep, RgbColor bio)
    {
        double caustic = 0.5 + 0.5 * Math.Sin(u * 7.0 + t * 1.6) * Math.Cos(u * 3.5 - t * 1.2);
        return RgbColor.Lerp(deep, bio, Math.Pow(caustic, 1.8));
    }

    public void Dispose()
    {
        _disposed = true;
        _tickTimer.Dispose();
        _audioLevel.Dispose();
    }
}
