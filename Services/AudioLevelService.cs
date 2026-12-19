using NAudio.Wave;

namespace VisuaLumeStation.Services;

/// <summary>
/// Captures real-time Windows system audio amplitude via WASAPI Loopback
/// for RGB Rhythm / Audio Pulse lighting sequences. Strictly local, never recorded or sent.
/// </summary>
public sealed class AudioLevelService : IDisposable
{
#pragma warning disable CS0618
    private WasapiLoopbackCapture? _capture;
#pragma warning restore CS0618
    private volatile float _smoothedLevel;
    private bool _running;

    public double CurrentLevel => _smoothedLevel;

    public void EnsureStarted()
    {
        if (_running) return;
        try
        {
#pragma warning disable CS0618
            _capture = new WasapiLoopbackCapture();
#pragma warning restore CS0618
            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += (_, _) => _running = false;
            _capture.StartRecording();
            _running = true;
        }
        catch
        {
            _running = false;
        }
    }

    public void Stop()
    {
        if (!_running) return;
        try
        {
            _capture?.StopRecording();
            _capture?.Dispose();
        }
        catch { }
        _capture = null;
        _running = false;
        _smoothedLevel = 0f;
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded < 4) return;
        float maxSample = 0f;
        for (int i = 0; i + 3 < e.BytesRecorded; i += 4)
        {
            float sample = Math.Abs(BitConverter.ToSingle(e.Buffer, i));
            if (sample > maxSample) maxSample = sample;
        }
        // Smooth envelope with fast attack and pleasing decay
        float prev = _smoothedLevel;
        float next = maxSample > prev ? prev * 0.35f + maxSample * 0.65f : prev * 0.84f + maxSample * 0.16f;
        _smoothedLevel = Math.Clamp(next * 1.45f, 0f, 1f);
    }

    public void Dispose() => Stop();
}
