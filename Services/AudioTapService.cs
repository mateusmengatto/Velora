using NAudio.Wave;

namespace Velora.Services;

/// <summary>
/// Real-time system audio loopback capture + 1024-pt Radix-2 FFT mapped to 32 logarithmic frequency bands.
/// </summary>
public sealed class AudioTapService : IDisposable
{
    public const int Bands = 32;
    private const int FftSize = 1024;

    private readonly object _lock = new();
    private readonly float[] _ring = new float[FftSize];
    private readonly float[] _hann = new float[FftSize];
    private readonly float[] _real = new float[FftSize];
    private readonly float[] _imag = new float[FftSize];
    private readonly int[] _loBin = new int[Bands];
    private readonly int[] _hiBin = new int[Bands];

    private int _writePos;
    private WasapiLoopbackCapture? _capture;
    private int _sampleRate = 48000;
    private bool _running;
    private DateTime _lastAudioAt = DateTime.MinValue;

    public float[] Levels { get; } = new float[Bands];
    public float[] Peaks { get; } = new float[Bands];
    public float Bass { get; private set; }
    public bool IsLive => _running && (DateTime.UtcNow - _lastAudioAt).TotalMilliseconds < 1500;

    public AudioTapService()
    {
        for (int i = 0; i < FftSize; i++)
            _hann[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (FftSize - 1)));
        BuildBandMap(48000);
    }

    public void Start()
    {
        if (_running) return;
        try
        {
            _capture = new WasapiLoopbackCapture();
            _sampleRate = _capture.WaveFormat.SampleRate;
            BuildBandMap(_sampleRate);
            _capture.DataAvailable += OnData;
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
        _running = false;
        try
        {
            if (_capture != null)
            {
                _capture.DataAvailable -= OnData;
                _capture.StopRecording();
                _capture.Dispose();
                _capture = null;
            }
        }
        catch { }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded == 0 || _capture == null) return;
        var fmt = _capture.WaveFormat;
        int ch = Math.Max(1, fmt.Channels);
        int bytesPerSample = fmt.BitsPerSample / 8;
        int frameBytes = ch * bytesPerSample;
        if (frameBytes <= 0) return;

        float peakAmp = 0f;
        lock (_lock)
        {
            for (int offset = 0; offset + frameBytes <= e.BytesRecorded; offset += frameBytes)
            {
                float mono = 0f;
                for (int c = 0; c < ch; c++)
                {
                    int idx = offset + c * bytesPerSample;
                    float s = fmt.Encoding == WaveFormatEncoding.IeeeFloat
                        ? BitConverter.ToSingle(e.Buffer, idx)
                        : bytesPerSample == 2 ? BitConverter.ToInt16(e.Buffer, idx) / 32768f : 0f;
                    mono += s;
                }
                mono /= ch;
                float a = MathF.Abs(mono);
                if (a > peakAmp) peakAmp = a;

                _ring[_writePos] = mono;
                _writePos = (_writePos + 1) & (FftSize - 1);
            }
        }
        if (peakAmp > 0.0005f) _lastAudioAt = DateTime.UtcNow;
    }

    public void Poll(double sensitivity = 1.25)
    {
        lock (_lock)
        {
            for (int i = 0; i < FftSize; i++)
            {
                int idx = (_writePos + i) & (FftSize - 1);
                _real[i] = _ring[idx] * _hann[i];
                _imag[i] = 0f;
            }
        }

        Fft(_real, _imag);

        float sens = (float)Math.Clamp(sensitivity, 0.3, 3.0);
        float bassAcc = 0f;
        for (int b = 0; b < Bands; b++)
        {
            float sum = 0f;
            int lo = _loBin[b], hi = _hiBin[b];
            for (int k = lo; k <= hi; k++)
            {
                float mag = MathF.Sqrt(_real[k] * _real[k] + _imag[k] * _imag[k]) / (FftSize * 0.5f);
                if (mag > sum) sum = mag;
            }
            // Frequency tilt so highs remain lively
            float tilt = 1f + (b / (float)Bands) * 1.9f;
            float val = MathF.Sqrt(Math.Clamp(sum * tilt * sens * 6.5f, 0f, 1.5f));
            val = Math.Clamp(val, 0f, 1f);

            // Smooth attack / release
            float prev = Levels[b];
            Levels[b] = val > prev ? prev + (val - prev) * 0.58f : prev * 0.80f;
            if (Levels[b] > Peaks[b]) Peaks[b] = Levels[b];
            else Peaks[b] = MathF.Max(Levels[b], Peaks[b] - 0.016f);

            if (b < 5) bassAcc += Levels[b];
        }
        Bass = bassAcc / 5f;
    }

    private void BuildBandMap(int rate)
    {
        double loHz = 32, hiHz = Math.Min(14000, rate * 0.45);
        double binHz = rate / (double)FftSize;
        for (int b = 0; b < Bands; b++)
        {
            double f0 = loHz * Math.Pow(hiHz / loHz, b / (double)Bands);
            double f1 = loHz * Math.Pow(hiHz / loHz, (b + 1) / (double)Bands);
            int k0 = Math.Clamp((int)Math.Floor(f0 / binHz), 1, FftSize / 2 - 1);
            int k1 = Math.Clamp((int)Math.Ceiling(f1 / binHz), k0, FftSize / 2 - 1);
            _loBin[b] = k0;
            _hiBin[b] = k1;
        }
    }

    private static void Fft(float[] real, float[] imag)
    {
        int n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            float ang = -2f * MathF.PI / len;
            float wlenR = MathF.Cos(ang), wlenI = MathF.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                float wR = 1f, wI = 0f;
                int half = len >> 1;
                for (int j = 0; j < half; j++)
                {
                    int u = i + j, v = u + half;
                    float tR = real[v] * wR - imag[v] * wI;
                    float tI = real[v] * wI + imag[v] * wR;
                    real[v] = real[u] - tR;
                    imag[v] = imag[u] - tI;
                    real[u] += tR;
                    imag[u] += tI;
                    float nextR = wR * wlenR - wI * wlenI;
                    wI = wR * wlenI + wI * wlenR;
                    wR = nextR;
                }
            }
        }
    }

    public void Dispose() => Stop();
}
