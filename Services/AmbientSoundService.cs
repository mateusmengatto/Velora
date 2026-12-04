using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Velora.Services;

public sealed record AmbientChannelInfo(string Id, string Label, string Icon);

/// <summary>
/// Multi-channel real-time procedural ambient soundscape synthesizer built on NAudio.
/// Generates lush, zero-loop-seam nature &amp; focus sounds without requiring external audio assets.
/// </summary>
public sealed class AmbientSoundService : IDisposable
{
    public static readonly IReadOnlyList<AmbientChannelInfo> Channels = new[]
    {
        new AmbientChannelInfo("rain",   "Chuva",     "🌧"),
        new AmbientChannelInfo("ocean",  "Oceano",    "🌊"),
        new AmbientChannelInfo("wind",   "Vento",     "🍃"),
        new AmbientChannelInfo("fire",   "Lareira",   "🔥"),
        new AmbientChannelInfo("forest", "Floresta",  "🌲"),
        new AmbientChannelInfo("brown",  "Brown Noise","🎧"),
        new AmbientChannelInfo("focus",  "Foco 40Hz", "✦"),
        new AmbientChannelInfo("night",  "Noite",     "🌙"),
    };

    private const int SampleRate = 44100;
    private readonly Dictionary<string, ProceduralVoice> _voices = new();
    private WaveOutEvent? _output;
    private MixingSampleProvider? _mixer;
    private double _masterVolume = 0.65;
    private bool _muted;

    public AmbientSoundService()
    {
        var fmt = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);
        _mixer = new MixingSampleProvider(fmt) { ReadFully = true };
        foreach (var ch in Channels)
        {
            var voice = new ProceduralVoice(ch.Id, fmt);
            _voices[ch.Id] = voice;
            _mixer.AddMixerInput(voice);
        }
    }

    public void ApplyVolumes(Dictionary<string, double> volumes, double master, bool muted)
    {
        _masterVolume = Math.Clamp(master, 0, 1);
        _muted = muted;
        bool anyActive = false;

        foreach (var (id, voice) in _voices)
        {
            double v = volumes.TryGetValue(id, out var raw) ? Math.Clamp(raw, 0, 1) : 0;
            voice.TargetGain = _muted ? 0f : (float)(v * _masterVolume);
            if (v > 0.005 && !_muted) anyActive = true;
        }

        if (anyActive) EnsureStarted();
        else StopOutputIfSilent();
    }

    private void EnsureStarted()
    {
        if (_output != null) return;
        try
        {
            _output = new WaveOutEvent { DesiredLatency = 120 };
            _output.Init(_mixer);
            _output.Play();
        }
        catch
        {
            _output?.Dispose();
            _output = null;
        }
    }

    private void StopOutputIfSilent()
    {
        if (_output == null) return;
        try
        {
            _output.Stop();
            _output.Dispose();
            _output = null;
        }
        catch { }
    }

    public void Dispose() => StopOutputIfSilent();

    private sealed class ProceduralVoice : ISampleProvider
    {
        private readonly string _kind;
        private readonly Random _rng;
        public WaveFormat WaveFormat { get; }
        public volatile float TargetGain;
        private float _gain;

        // DSP filter state
        private float _lp1L, _lp1R, _lp2L, _brownL, _brownR;
        private float _b0, _b1, _b2, _b3, _b4, _b5, _b6;
        private double _phase1, _phase2, _lfo1, _lfo2;
        private float _env, _birdFreq, _birdPhase;
        private int _eventCountdown;

        public ProceduralVoice(string kind, WaveFormat fmt)
        {
            _kind = kind;
            WaveFormat = fmt;
            _rng = new Random(kind.GetHashCode() ^ Environment.TickCount);
            _eventCountdown = _rng.Next(2000, 30000);
        }

        private float NextWhite() => (float)(_rng.NextDouble() * 2.0 - 1.0);

        private float NextPink()
        {
            float w = NextWhite();
            _b0 = 0.99886f * _b0 + w * 0.0555179f;
            _b1 = 0.99332f * _b1 + w * 0.0750759f;
            _b2 = 0.96900f * _b2 + w * 0.1538520f;
            _b3 = 0.86650f * _b3 + w * 0.3104856f;
            _b4 = 0.55000f * _b4 + w * 0.5329522f;
            _b5 = -0.7616f * _b5 - w * 0.0168980f;
            float pink = (_b0 + _b1 + _b2 + _b3 + _b4 + _b5 + _b6 + w * 0.5362f) * 0.11f;
            _b6 = w * 0.115926f;
            return pink;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            float tgt = TargetGain;
            if (tgt < 0.0005f && _gain < 0.0005f)
            {
                Array.Clear(buffer, offset, count);
                return count;
            }

            const float dt = 1f / SampleRate;
            for (int i = 0; i < count; i += 2)
            {
                _gain += (tgt - _gain) * 0.0015f;
                float l = 0f, r = 0f;

                switch (_kind)
                {
                    case "rain":
                    {
                        float p = NextPink();
                        float wL = NextWhite() * 0.12f;
                        float wR = NextWhite() * 0.12f;
                        _lp1L += (p + wL - _lp1L) * 0.24f;
                        _lp1R += (p + wR - _lp1R) * 0.24f;
                        // Occasional subtle droplet pings
                        if (--_eventCountdown <= 0)
                        {
                            _env = 0.35f + (float)_rng.NextDouble() * 0.35f;
                            _birdFreq = 1200f + (float)_rng.NextDouble() * 2200f;
                            _eventCountdown = _rng.Next(600, 4800);
                        }
                        float drop = 0f;
                        if (_env > 0.001f)
                        {
                            _birdPhase += 2 * MathF.PI * _birdFreq * dt;
                            drop = MathF.Sin(_birdPhase) * _env * 0.07f;
                            _env *= 0.992f;
                        }
                        l = (_lp1L * 0.55f + drop) * 0.75f;
                        r = (_lp1R * 0.55f + drop * 0.8f) * 0.75f;
                        break;
                    }
                    case "ocean":
                    {
                        _lfo1 += 2 * Math.PI * 0.11 * dt;
                        _lfo2 += 2 * Math.PI * 0.073 * dt;
                        float swell = 0.35f + 0.65f * MathF.Pow(0.5f + 0.5f * (float)Math.Sin(_lfo1), 2.0f);
                        float cutoff = 0.03f + swell * 0.18f;
                        float nL = NextPink() * 1.4f;
                        float nR = NextPink() * 1.4f;
                        _lp1L += (nL - _lp1L) * cutoff;
                        _lp1R += (nR - _lp1R) * cutoff;
                        float pan = 0.5f + 0.25f * (float)Math.Sin(_lfo2);
                        l = _lp1L * swell * (0.65f + pan * 0.35f) * 0.65f;
                        r = _lp1R * swell * (1.0f - pan * 0.35f) * 0.65f;
                        break;
                    }
                    case "wind":
                    {
                        _lfo1 += 2 * Math.PI * 0.16 * dt;
                        _lfo2 += 2 * Math.PI * 0.05 * dt;
                        float gust = 0.25f + 0.75f * (0.5f + 0.5f * (float)Math.Sin(_lfo1)) * (0.6f + 0.4f * (float)Math.Sin(_lfo2));
                        float w = NextPink();
                        float c = 0.02f + gust * 0.09f;
                        _lp1L += (w - _lp1L) * c;
                        _lp2L += (_lp1L - _lp2L) * (c * 0.7f);
                        float bp = (_lp1L - _lp2L) * 2.4f;
                        l = bp * gust * 0.85f;
                        r = (_lp1L * 0.4f + bp * 0.7f) * gust * 0.85f;
                        break;
                    }
                    case "fire":
                    {
                        // Deep warm rumble
                        float w = NextWhite();
                        _brownL = Math.Clamp(_brownL * 0.992f + w * 0.03f, -1f, 1f);
                        _lp1L += (_brownL - _lp1L) * 0.04f;
                        // Crackles
                        if (--_eventCountdown <= 0)
                        {
                            _env = 0.5f + (float)_rng.NextDouble() * 0.8f;
                            _eventCountdown = _rng.Next(450, 9500);
                        }
                        float crackle = 0f;
                        if (_env > 0.005f)
                        {
                            crackle = NextWhite() * _env * 0.45f;
                            _env *= 0.955f;
                        }
                        l = _lp1L * 0.85f + crackle * 0.6f;
                        r = _lp1L * 0.85f + crackle * 0.4f;
                        break;
                    }
                    case "forest":
                    {
                        // Gentle breeze through leaves
                        float p = NextPink();
                        _lp1L += (p - _lp1L) * 0.12f;
                        _lp1R += (p - _lp1R) * 0.10f;
                        // Occasional soft bird chirp
                        if (--_eventCountdown <= 0)
                        {
                            _env = 0.55f;
                            _birdFreq = 2100f + (float)_rng.NextDouble() * 1400f;
                            _eventCountdown = _rng.Next(35000, 140000);
                        }
                        float chirp = 0f;
                        if (_env > 0.002f)
                        {
                            _birdPhase += 2 * MathF.PI * (_birdFreq + 380f * MathF.Sin(_env * 16f)) * dt;
                            chirp = MathF.Sin(_birdPhase) * _env * 0.14f;
                            _env *= 0.9993f;
                        }
                        l = _lp1L * 0.25f + chirp * 0.7f;
                        r = _lp1R * 0.25f + chirp * 0.9f;
                        break;
                    }
                    case "brown":
                    {
                        _brownL = Math.Clamp(_brownL * 0.994f + NextWhite() * 0.032f, -1f, 1f);
                        _brownR = Math.Clamp(_brownR * 0.994f + NextWhite() * 0.032f, -1f, 1f);
                        l = _brownL * 0.65f;
                        r = _brownR * 0.65f;
                        break;
                    }
                    case "focus":
                    {
                        // Smooth 180Hz / 220Hz warm binaural 40Hz gamma focus drone
                        _phase1 += 2 * Math.PI * 180.0 * dt;
                        _phase2 += 2 * Math.PI * 220.0 * dt;
                        _lfo1 += 2 * Math.PI * 0.08 * dt;
                        float breath = 0.75f + 0.25f * (float)Math.Sin(_lfo1);
                        l = (MathF.Sin((float)_phase1) * 0.22f + MathF.Sin((float)(_phase1 * 0.5)) * 0.12f) * breath;
                        r = (MathF.Sin((float)_phase2) * 0.22f + MathF.Sin((float)(_phase2 * 0.5)) * 0.12f) * breath;
                        break;
                    }
                    case "night":
                    {
                        // Soft air + gentle cricket pulse at 4.1kHz
                        _brownL = Math.Clamp(_brownL * 0.99f + NextWhite() * 0.015f, -1f, 1f);
                        _lfo1 += 2 * Math.PI * 2.4 * dt;
                        _lfo2 += 2 * Math.PI * 0.35 * dt;
                        _phase1 += 2 * Math.PI * 4150.0 * dt;
                        float gate = MathF.Max(0f, (float)Math.Sin(_lfo1)) * MathF.Max(0f, (float)Math.Sin(_lfo2));
                        float cricket = MathF.Sin((float)_phase1) * gate * 0.065f;
                        l = _brownL * 0.35f + cricket * 0.8f;
                        r = _brownL * 0.35f + cricket * 0.5f;
                        break;
                    }
                }

                buffer[offset + i] = Math.Clamp(l * _gain, -0.95f, 0.95f);
                buffer[offset + i + 1] = Math.Clamp(r * _gain, -0.95f, 0.95f);
            }
            return count;
        }
    }
}
