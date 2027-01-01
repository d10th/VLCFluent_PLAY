using System.Text.Json;

namespace VLCFluent.Audio;

/// <summary>
/// Snapshot of the audio refinements PLAY offers, expressed independently of
/// any playback engine. The Windows effect host deserializes the same shape
/// from the effect configuration, so both engines apply an identical chain.
/// </summary>
public sealed record AudioDspSettings
{
    public bool EqualizerEnabled { get; init; }
    public float[] EqualizerBands { get; init; } = new float[10];
    public float EqualizerPreampDb { get; init; }
    public bool EqualizerTwoPass { get; init; }
    public bool NormalizeLoudness { get; init; }
    public float NormalizeTarget { get; init; } = 1f;
    public bool NightMode { get; init; }
    public bool Compressor { get; init; }
    public bool StereoWiden { get; init; }
    public bool Karaoke { get; init; }
    public bool Chorus { get; init; }
    public bool Spatializer { get; init; }
    public float SpatializerWet { get; init; } = 0.8f;
    public float PitchShiftSemitones { get; init; }
    public float ReplayGainDb { get; init; }
    public float AudioDelaySeconds { get; init; }
    public int SampleRate { get; init; } = 48000;
    public int Channels { get; init; } = 2;

    /// <summary>Target speaker layout channel count (0 = automatic /
    /// pass through). The Windows effect frame layout is fixed by the
    /// pipeline, so this folds surplus channels into the fronts and
    /// mutes the rest — the audible equivalent of libVLC's DirectSound
    /// speaker setup within PLAY's own chain.</summary>
    public int SpeakerTargetChannels { get; init; }

    /// <summary>True when the chain would do anything at all.</summary>
    public bool HasProcessing =>
        (EqualizerEnabled && EqualizerBands.Any(band => Math.Abs(band) > 0.01f))
        || Math.Abs(EqualizerPreampDb) > 0.01f
        || NormalizeLoudness
        || NightMode
        || Compressor
        || StereoWiden
        || Karaoke
        || Chorus
        || Spatializer
        || Math.Abs(PitchShiftSemitones) > 0.01f
        || Math.Abs(ReplayGainDb) > 0.01f
        || Math.Abs(AudioDelaySeconds) > 0.0005f
        || SpeakerTargetChannels > 0;

    public string ToJson() => JsonSerializer.Serialize(this);

    public static AudioDspSettings FromJson(string? json)
        => string.IsNullOrWhiteSpace(json)
            ? new AudioDspSettings()
            : JsonSerializer.Deserialize<AudioDspSettings>(json) ?? new AudioDspSettings();
}

/// <summary>Frequencies of the ten equalizer bands, in Hz.</summary>
public static class AudioDspBands
{
    public static readonly int[] Frequencies = { 60, 170, 310, 600, 1000, 3000, 6000, 12000, 14000, 16000 };
}

/// <summary>
/// Real-time audio processing chain used by the Windows engine. The filter set
/// mirrors the libVLC chain so the same settings do the same thing whichever
/// engine is playing: ten-band equalizer, preamp, loudness normalization,
/// compressor / night mode, stereo widening, karaoke vocal removal, chorus,
/// spatializer and a granular pitch shifter.
/// </summary>
public sealed class AudioDspChain
{
    private readonly int _sampleRate;
    private int _channels;

    private Biquad[][] _bands = Array.Empty<Biquad[]>();
    private float _preampGain = 1f;

    // Loudness normalization / compressor state.
    private float _peakEnvelope;
    private float _rmsEnvelope;
    private float _agcGain = 1f;
    private float _compressorGain = 1f;

    // Chorus state.
    private float[][] _chorusDelay = Array.Empty<float[]>();
    private int _chorusIndex;
    private double _chorusPhase;

    // Spatializer crossfeed delay.
    private float[][] _spatialDelay = Array.Empty<float[]>();
    private int _spatialIndex;

    // Pitch shift state.
    private PitchShifter? _pitch;

    // App-owned audio delay (both engines). Positive delay holds frames
    // in a bounded ring buffer; negative delay drops the head of the
    // incoming stream. The buffer is per-channel interleaved floats.
    private float[] _delayBuffer = Array.Empty<float>();
    private int _delayWrite;
    private int _delayBufferedFrames;
    private int _delayTargetFrames;
    private int _delayDropFrames;

    private AudioDspSettings _settings;

    public AudioDspChain(AudioDspSettings settings)
    {
        _settings = settings;
        _sampleRate = Math.Max(8000, settings.SampleRate);
        _channels = Math.Clamp(settings.Channels, 1, 8);
        Rebuild();
    }

    public AudioDspSettings Settings => _settings;

    /// <summary>Applies new settings without dropping buffers, so UI changes are live.</summary>
    public void Update(AudioDspSettings settings)
    {
        var formatsChanged = settings.SampleRate != _settings.SampleRate
            || settings.Channels != _settings.Channels;
        var previousDelay = _settings.AudioDelaySeconds;
        _settings = settings;
        if (formatsChanged)
        {
            _channels = Math.Clamp(settings.Channels, 1, 8);
            Rebuild();
            return;
        }

        var delayChanged = Math.Abs(settings.AudioDelaySeconds - previousDelay) > 0.0005f;
        RebuildFilters();
        if (delayChanged)
        {
            ResetDelayBuffer();
        }
    }

    private void Rebuild()
    {
        RebuildFilters();

        var chorusLength = (int)(_sampleRate * 0.05);
        _chorusDelay = new float[_channels][];
        for (var channel = 0; channel < _channels; channel++)
        {
            _chorusDelay[channel] = new float[chorusLength];
        }
        _chorusIndex = 0;
        _chorusPhase = 0;

        var spatialLength = Math.Max(8, (int)(_sampleRate * 0.004));
        _spatialDelay = new float[_channels][];
        for (var channel = 0; channel < _channels; channel++)
        {
            _spatialDelay[channel] = new float[spatialLength];
        }
        _spatialIndex = 0;

        _pitch = Math.Abs(_settings.PitchShiftSemitones) > 0.01f
            ? new PitchShifter(_sampleRate, _channels, _settings.PitchShiftSemitones)
            : null;
        ResetDelayBuffer();
    }

    private void ResetDelayBuffer()
    {
        var delaySeconds = Math.Clamp(_settings.AudioDelaySeconds, -5f, 5f);
        _delayTargetFrames = delaySeconds > 0
            ? (int)Math.Round(delaySeconds * _sampleRate)
            : 0;
        _delayDropFrames = delaySeconds < 0
            ? (int)Math.Round(-delaySeconds * _sampleRate)
            : 0;
        var capacityFrames = Math.Max(1, _delayTargetFrames);
        _delayBuffer = new float[capacityFrames * _channels];
        _delayWrite = 0;
        _delayBufferedFrames = 0;
    }

    private void RebuildFilters()
    {
        var frequencies = AudioDspBands.Frequencies;
        _bands = new Biquad[Math.Max(1, _channels)][];
        for (var channel = 0; channel < _bands.Length; channel++)
        {
            _bands[channel] = new Biquad[frequencies.Length];
            for (var band = 0; band < frequencies.Length; band++)
            {
                var gain = _settings.EqualizerEnabled
                    ? _settings.EqualizerBands.ElementAtOrDefault(band)
                    : 0f;
                _bands[channel][band] = Biquad.CreatePeaking(_sampleRate, frequencies[band], gain, 1.4f);
            }
        }

        var preamp = _settings.EqualizerEnabled ? _settings.EqualizerPreampDb : 0f;
        _preampGain = DecibelsToGain(preamp + _settings.ReplayGainDb);
    }

    /// <summary>Folds surplus channels into the front pair (ATSC-style
    /// coefficients) and mutes the rest, in place, when the configured
    /// speaker layout is narrower than the stream. Channel indices
    /// follow the WAVE mask order the Windows pipeline produces:
    /// 6ch = FL FR FC LFE BL BR; 8ch adds FLC FRC. Upsampling is never
    /// attempted (nothing sensible to fold into nonexistent channels).</summary>
    private void FoldDownToTargetLayout(Span<float> buffer, int channels, int frames)
    {
        var target = _settings.SpeakerTargetChannels;
        if (target <= 0 || target >= channels)
        {
            return;
        }

        const float fold = 0.7071f;

        for (var frame = 0; frame < frames; frame++)
        {
            var b = frame * channels;
            var fl = buffer[b];
            var fr = channels > 1 ? buffer[b + 1] : fl;
            var fc = channels > 2 ? buffer[b + 2] : 0f;
            var bl = channels > 4 ? buffer[b + 4] : 0f;
            var br = channels > 5 ? buffer[b + 5] : 0f;
            var flc = channels > 6 ? buffer[b + 6] : 0f;
            var frc = channels > 7 ? buffer[b + 7] : 0f;

            switch (target)
            {
                case 1:
                {
                    var left = fl + fold * fc + fold * bl + fold * flc;
                    var right = fr + fold * fc + fold * br + fold * frc;
                    buffer[b] = (left + right) * 0.5f;
                    break;
                }
                case 2:
                    buffer[b] = fl + fold * fc + fold * bl + fold * flc;
                    buffer[b + 1] = fr + fold * fc + fold * br + fold * frc;
                    break;
                case 4:
                    buffer[b] = fl + fold * fc + fold * flc;
                    buffer[b + 1] = fr + fold * fc + fold * frc;
                    break;
                case 6:
                    buffer[b] = fl + fold * flc;
                    buffer[b + 1] = fr + fold * frc;
                    break;
                default:
                    return;
            }

            // Mute every channel outside the target fronts/backs.
            for (var channel = 0; channel < channels; channel++)
            {
                var keep = target switch
                {
                    1 => channel == 0,
                    2 => channel is 0 or 1,
                    4 => channel is 0 or 1 or 4 or 5,
                    6 => channel is 0 or 1 or 2 or 3 or 4 or 5,
                    _ => true
                };
                if (!keep)
                {
                    buffer[b + channel] = 0f;
                }
            }
        }
    }

    /// <summary>Processes interleaved float samples in place.</summary>
    public void Process(Span<float> buffer)
    {
        var count = buffer.Length;
        if (count <= 0 || _settings.HasProcessing is false && _settings.ReplayGainDb == 0)
        {
            return;
        }

        var channels = _channels;
        var frames = count / channels;
        if (frames <= 0)
        {
            return;
        }

        // Speaker fold-down first: surplus channels fold into the
        // fronts (and are muted) before any other stage sees them.
        FoldDownToTargetLayout(buffer, channels, frames);

        // App-owned delay runs first so negative delays drop source
        // audio before EQ/DSP and positive delays hold processed-independent
        // frames in the ring buffer. This makes Audio.Delay identical on
        // both engines instead of depending on a native delay API.
        if (_delayTargetFrames > 0 || _delayDropFrames > 0)
        {
            ApplyAudioDelay(buffer, channels, frames);
        }

        // 1. Preamp and pitch shift (both keep the frame count intact).
        if (Math.Abs(_preampGain - 1f) > 0.0001f)
        {
            for (var index = 0; index < count; index++)
            {
                buffer[index] *= _preampGain;
            }
        }

        if (_pitch is not null)
        {
            _pitch.Process(buffer, frames, channels);
        }

        // 2. Equalizer.
        if (_settings.EqualizerEnabled)
        {
            var passes = _settings.EqualizerTwoPass ? 2 : 1;
            for (var pass = 0; pass < passes; pass++)
            {
                for (var frame = 0; frame < frames; frame++)
                {
                    var baseIndex = frame * channels;
                    for (var channel = 0; channel < channels; channel++)
                    {
                        var value = buffer[baseIndex + channel];
                        var filters = _bands[Math.Min(channel, _bands.Length - 1)];
                        for (var band = 0; band < filters.Length; band++)
                        {
                            value = filters[band].Process(value);
                        }
                        buffer[baseIndex + channel] = value;
                    }
                }
            }
        }

        // 3. Dynamics: compressor, night mode and loudness normalization.
        if (_settings.Compressor || _settings.NightMode)
        {
            ApplyCompressor(buffer, channels, frames);
        }

        if (_settings.NormalizeLoudness)
        {
            ApplyLoudness(buffer, frames);
        }

        // 4. Stereo only stages.
        if (channels >= 2)
        {
            if (_settings.Karaoke)
            {
                ApplyKaraoke(buffer, channels);
            }

            if (_settings.StereoWiden)
            {
                ApplyStereoWiden(buffer, channels);
            }

            if (_settings.Chorus)
            {
                ApplyChorus(buffer, channels);
            }

            if (_settings.Spatializer)
            {
                ApplySpatializer(buffer, channels);
            }
        }

        // 5. Guard against clipping introduced by the stages above.
        SoftLimit(buffer);
    }

    private void ApplyAudioDelay(Span<float> buffer, int channels, int frames)
    {
        if (_delayDropFrames > 0)
        {
            var dropFrames = Math.Min(_delayDropFrames, frames);
            if (dropFrames > 0)
            {
                var samplesToDrop = dropFrames * channels;
                buffer[..^samplesToDrop].CopyTo(buffer[samplesToDrop..]);
                for (var index = buffer.Length - samplesToDrop; index < buffer.Length; index++)
                {
                    buffer[index] = 0f;
                }

                _delayDropFrames -= dropFrames;
            }

            return;
        }

        if (_delayTargetFrames <= 0 || _delayBuffer.Length == 0)
        {
            return;
        }

        var capacityFrames = _delayBuffer.Length / channels;
        for (var frame = 0; frame < frames; frame++)
        {
            var sourceBase = frame * channels;
            for (var channel = 0; channel < channels; channel++)
            {
                _delayBuffer[(_delayWrite + channel) % _delayBuffer.Length] = buffer[sourceBase + channel];
            }

            _delayWrite = (_delayWrite + channels) % _delayBuffer.Length;
            if (_delayBufferedFrames < capacityFrames)
            {
                _delayBufferedFrames++;
                for (var channel = 0; channel < channels; channel++)
                {
                    buffer[sourceBase + channel] = 0f;
                }
            }
            else
            {
                var readBase = _delayWrite;
                for (var channel = 0; channel < channels; channel++)
                {
                    buffer[sourceBase + channel] = _delayBuffer[(readBase + channel) % _delayBuffer.Length];
                }
            }
        }
    }

    private void ApplyCompressor(Span<float> buffer, int channels, int frames)
    {
        // Night mode compresses harder and lifts the quiet parts; the plain
        // compressor keeps more of the original dynamics.
        var thresholdDb = _settings.NightMode ? -34f : -22f;
        var ratio = _settings.NightMode ? 6f : 4f;
        var makeupDb = _settings.NightMode ? 9f : 3f;
        var threshold = DecibelsToGain(thresholdDb);
        var makeup = DecibelsToGain(makeupDb);

        var attack = MathF.Exp(-1f / (_sampleRate * 0.008f));
        var release = MathF.Exp(-1f / (_sampleRate * 0.18f));

        for (var frame = 0; frame < frames; frame++)
        {
            var baseIndex = frame * channels;
            var peak = 0f;
            for (var channel = 0; channel < channels; channel++)
            {
                peak = MathF.Max(peak, MathF.Abs(buffer[baseIndex + channel]));
            }

            var coefficient = peak > _peakEnvelope ? attack : release;
            _peakEnvelope = coefficient * _peakEnvelope + (1 - coefficient) * peak;

            var targetGain = 1f;
            if (_peakEnvelope > threshold && _peakEnvelope > 0.0001f)
            {
                // Above the threshold, only 1/ratio of the excess is kept.
                var over = _peakEnvelope / threshold;
                targetGain = MathF.Pow(over, 1f / ratio - 1f);
            }

            targetGain *= makeup;
            var gainCoefficient = targetGain < _compressorGain ? attack : release;
            _compressorGain = gainCoefficient * _compressorGain + (1 - gainCoefficient) * targetGain;

            for (var channel = 0; channel < channels; channel++)
            {
                buffer[baseIndex + channel] *= _compressorGain;
            }
        }
    }

    private void ApplyLoudness(Span<float> buffer, int frames)
    {
        var target = Math.Clamp(_settings.NormalizeTarget, 0.05f, 4f);
        var attack = MathF.Exp(-1f / (_sampleRate * 0.25f));
        var release = MathF.Exp(-1f / (_sampleRate * 1.5f));

        for (var frame = 0; frame < frames; frame++)
        {
            var index = frame * _channels;
            var sum = 0f;
            for (var channel = 0; channel < _channels; channel++)
            {
                var value = buffer[index + channel];
                sum += value * value;
            }

            var rms = MathF.Sqrt(sum / _channels);
            _rmsEnvelope = 0.999f * _rmsEnvelope + 0.001f * rms;

            // Aim for roughly -12 dBFS RMS at a target of 1.0, and never boost
            // a silent passage into noise.
            var desired = target * 0.25f;
            var targetGain = _rmsEnvelope > 0.0005f
                ? Math.Clamp(desired / _rmsEnvelope, 0.25f, 4f)
                : 1f;

            var coefficient = targetGain < _agcGain ? attack : release;
            _agcGain = coefficient * _agcGain + (1 - coefficient) * targetGain;

            for (var channel = 0; channel < _channels; channel++)
            {
                buffer[index + channel] *= _agcGain;
            }
        }
    }

    private static void ApplyKaraoke(Span<float> buffer, int channels)
    {
        for (var index = 0; index + channels - 1 < buffer.Length; index += channels)
        {
            var left = buffer[index];
            var right = buffer[index + 1];
            buffer[index] = (left - 0.9f * right) * 0.55f;
            buffer[index + 1] = (right - 0.9f * left) * 0.55f;
        }
    }

    private static void ApplyStereoWiden(Span<float> buffer, int channels)
    {
        const float sideGain = 1.7f;
        for (var index = 0; index + channels - 1 < buffer.Length; index += channels)
        {
            var left = buffer[index];
            var right = buffer[index + 1];
            var mid = (left + right) * 0.5f;
            var side = (left - right) * 0.5f * sideGain;
            buffer[index] = mid + side;
            buffer[index + 1] = mid - side;
        }
    }

    private void ApplyChorus(Span<float> buffer, int channels)
    {
        var length = _chorusDelay[0].Length;
        var lfoStep = 2 * Math.PI * 0.8 / _sampleRate;

        for (var index = 0; index + channels - 1 < buffer.Length; index += channels)
        {
            _chorusPhase += lfoStep;
            if (_chorusPhase > 2 * Math.PI)
            {
                _chorusPhase -= 2 * Math.PI;
            }

            for (var channel = 0; channel < 2; channel++)
            {
                var delay = (int)((0.012 + 0.006 * Math.Sin(_chorusPhase + channel * Math.PI / 2)) * _sampleRate);
                delay = Math.Clamp(delay, 1, length - 1);
                var readIndex = (_chorusIndex - delay + length) % length;
                var delayed = _chorusDelay[channel][readIndex];
                _chorusDelay[channel][_chorusIndex] = buffer[index + channel];
                buffer[index + channel] = buffer[index + channel] * 0.72f + delayed * 0.38f;
            }

            _chorusIndex = (_chorusIndex + 1) % length;
        }
    }

    private void ApplySpatializer(Span<float> buffer, int channels)
    {
        var length = _spatialDelay[0].Length;
        var wet = Math.Clamp(_settings.SpatializerWet, 0f, 1f);
        var dry = 1f - wet * 0.5f;

        for (var index = 0; index + channels - 1 < buffer.Length; index += channels)
        {
            for (var channel = 0; channel < 2; channel++)
            {
                var other = 1 - channel;
                var readIndex = (_spatialIndex - length / 2 + length) % length;
                var cross = _spatialDelay[other][readIndex];
                _spatialDelay[channel][_spatialIndex] = buffer[index + channel];
                buffer[index + channel] = buffer[index + channel] * dry + cross * wet * 0.45f;
            }

            _spatialIndex = (_spatialIndex + 1) % length;
        }
    }

    private static void SoftLimit(Span<float> buffer)
    {
        const float threshold = 0.95f;
        for (var index = 0; index < buffer.Length; index++)
        {
            var value = buffer[index];
            if (value > threshold)
            {
                buffer[index] = threshold + (1 - threshold) * MathF.Tanh((value - threshold) / (1 - threshold));
            }
            else if (value < -threshold)
            {
                buffer[index] = -threshold - (1 - threshold) * MathF.Tanh((-value - threshold) / (1 - threshold));
            }
        }
    }

    internal static float DecibelsToGain(float decibels)
        => MathF.Pow(10f, decibels / 20f);
}

/// <summary>Single precision biquad section (RBJ cookbook).</summary>
internal struct Biquad
{
    private float _b0, _b1, _b2, _a1, _a2;
    private float _x1, _x2, _y1, _y2;

    public static Biquad CreatePeaking(int sampleRate, double frequency, double gainDb, double q)
    {
        if (Math.Abs(gainDb) < 0.01)
        {
            return new Biquad { _b0 = 1f };
        }

        var a = Math.Pow(10, gainDb / 40.0);
        var w0 = 2 * Math.PI * Math.Clamp(frequency, 20, sampleRate * 0.45) / sampleRate;
        var alpha = Math.Sin(w0) / (2 * q);
        var cos = Math.Cos(w0);

        var b0 = 1 + alpha * a;
        var b1 = -2 * cos;
        var b2 = 1 - alpha * a;
        var a0 = 1 + alpha / a;
        var a1 = -2 * cos;
        var a2 = 1 - alpha / a;

        return new Biquad
        {
            _b0 = (float)(b0 / a0),
            _b1 = (float)(b1 / a0),
            _b2 = (float)(b2 / a0),
            _a1 = (float)(a1 / a0),
            _a2 = (float)(a2 / a0)
        };
    }

    public float Process(float input)
    {
        var output = _b0 * input + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
        _x2 = _x1;
        _x1 = input;
        _y2 = _y1;
        _y1 = output;
        return output;
    }
}

/// <summary>
/// Granular pitch shifter with two crossfaded read heads. It keeps the frame
/// count identical to the input, which is what an audio graph expects, at the
/// cost of some smearing on sustained tones.
/// </summary>
internal sealed class PitchShifter
{
    private const int GrainSamples = 2048;

    private readonly double _ratio;
    private readonly float[][] _buffers;
    private readonly int _length;
    private readonly double[] _readA;
    private readonly double[] _readB;
    private double _phase;
    private int _write;

    public PitchShifter(int sampleRate, int channels, float semitones)
    {
        _ratio = Math.Pow(2, semitones / 12.0);
        _length = Math.Max(GrainSamples * 4, (int)(sampleRate * 0.25));
        _buffers = new float[channels][];
        _readA = new double[channels];
        _readB = new double[channels];
        for (var channel = 0; channel < channels; channel++)
        {
            _buffers[channel] = new float[_length];
            _readA[channel] = -GrainSamples;
            _readB[channel] = -GrainSamples / 2.0;
        }
    }

    public void Process(Span<float> buffer, int frames, int channels)
    {
        var step = 1.0 / GrainSamples;
        for (var frame = 0; frame < frames; frame++)
        {
            _phase += step;
            if (_phase >= 1.0)
            {
                _phase -= 1.0;
            }

            // Crossfade between the two read heads so grain restarts are masked.
            var mix = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * _phase));
            var baseIndex = frame * channels;

            for (var channel = 0; channel < Math.Min(channels, _buffers.Length); channel++)
            {
                var input = buffer[baseIndex + channel];
                _buffers[channel][_write] = input;

                var a = Read(_buffers[channel], _readA[channel] + _write);
                var b = Read(_buffers[channel], _readB[channel] + _write);
                buffer[baseIndex + channel] = a * (1 - mix) + b * mix;

                _readA[channel] += _ratio;
                _readB[channel] += _ratio;

                if (_readA[channel] > 0)
                {
                    _readA[channel] -= GrainSamples;
                }
                if (_readB[channel] > 0)
                {
                    _readB[channel] -= GrainSamples;
                }
            }

            _write = (_write + 1) % _length;
        }
    }

    private float Read(float[] buffer, double position)
    {
        var index = (int)Math.Floor(position);
        var index0 = ((index % _length) + _length) % _length;
        var index1 = (index0 + 1) % _length;
        var fraction = (float)(position - index);
        return buffer[index0] * (1 - fraction) + buffer[index1] * fraction;
    }
}
