using System.Runtime.InteropServices;
using VLCFluent.Audio;
using WinRT;
using Windows.Foundation.Collections;
using Windows.Media;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;

namespace PlayAudioEffects;

/// <summary>
/// In-process Windows media effect that runs PLAY's DSP chain on the decoded
/// audio of the Windows playback engine. Configuration arrives as a JSON
/// snapshot of <see cref="AudioDspSettings"/> in the "settings" property, so
/// the same settings that drive the libVLC chain drive this one too.
/// </summary>
public sealed class PlayAudioEffect : IBasicAudioEffect
{
    private const string SettingsKey = "settings";

    private AudioDspSettings _settings = new();
    private AudioDspChain? _chain;
    private bool _isFloat;
    private float[] _scratch = Array.Empty<float>();

    public bool UseInputFrameForOutput => true;

    public IReadOnlyList<AudioEncodingProperties> SupportedEncodingProperties { get; } = BuildEncodings();

    public void SetEncodingProperties(AudioEncodingProperties encodingProperties)
    {
        var sampleRate = (int)encodingProperties.SampleRate;
        var channels = (int)encodingProperties.ChannelCount;
        _isFloat = encodingProperties.BitsPerSample == 32
            && string.Equals(encodingProperties.Subtype, MediaEncodingSubtypes.Float,
                StringComparison.OrdinalIgnoreCase);

        _settings = _settings with
        {
            SampleRate = sampleRate > 0 ? sampleRate : 48000,
            Channels = channels > 0 ? channels : 2
        };
        _chain = new AudioDspChain(_settings);
    }

    public void SetProperties(IPropertySet configuration)
    {
        if (configuration is null || !configuration.TryGetValue(SettingsKey, out var value)
            || value is not string json)
        {
            return;
        }

        var parsed = AudioDspSettings.FromJson(json);
        _settings = parsed with
        {
            SampleRate = _settings.SampleRate,
            Channels = _settings.Channels
        };
        _chain?.Update(_settings);
    }

    public void ProcessFrame(ProcessAudioFrameContext context)
    {
        if (_chain is null)
        {
            return;
        }

        try
        {
            ProcessFrameCore(context);
        }
        catch (Exception)
        {
            // A managed exception must not cross back into the media pipeline:
            // doing so stalls playback for the rest of the session.
        }
    }

    private void ProcessFrameCore(ProcessAudioFrameContext context)
    {
        var chain = _chain;
        if (chain is null)
        {
            return;
        }

        using var buffer = context.InputFrame.LockBuffer(AudioBufferAccessMode.ReadWrite);
        using var reference = buffer.CreateReference();
        unsafe
        {
            reference.As<IMemoryBufferByteAccess>().GetBuffer(out var data, out var capacity);
            if (data is null || capacity == 0)
            {
                return;
            }

            if (_isFloat)
            {
                var samples = new Span<float>(data, (int)(capacity / sizeof(float)));
                chain.Process(samples);
                return;
            }

            var count = (int)(capacity / sizeof(short));
            if (_scratch.Length < count)
            {
                _scratch = new float[count];
            }

            var input = new ReadOnlySpan<short>(data, count);
            for (var index = 0; index < count; index++)
            {
                _scratch[index] = input[index] / 32768f;
            }

            chain.Process(_scratch.AsSpan(0, count));

            var output = new Span<short>(data, count);
            for (var index = 0; index < count; index++)
            {
                output[index] = (short)Math.Clamp(_scratch[index] * 32767f, short.MinValue, short.MaxValue);
            }
        }
    }

    public void DiscardQueuedFrames()
    {
        // Rebuilding drops delay lines and filter state so a seek does not
        // replay audio from the previous position.
        _chain = new AudioDspChain(_settings);
    }

    public void Close(MediaEffectClosedReason reason)
    {
        _chain = null;
    }

    private static IReadOnlyList<AudioEncodingProperties> BuildEncodings()
    {
        var rates = new uint[] { 8000, 11025, 16000, 22050, 32000, 44100, 48000, 88200, 96000, 176400, 192000 };
        var channels = new uint[] { 1, 2, 6, 8 };
        var encodings = new List<AudioEncodingProperties>();

        foreach (var rate in rates)
        {
            foreach (var channel in channels)
            {
                var pcm16 = AudioEncodingProperties.CreatePcm(rate, channel, 16);
                encodings.Add(pcm16);

                var pcmFloat = AudioEncodingProperties.CreatePcm(rate, channel, 32);
                pcmFloat.Subtype = MediaEncodingSubtypes.Float;
                encodings.Add(pcmFloat);
            }
        }

        return encodings;
    }

    [ComImport]
    [Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface IMemoryBufferByteAccess
    {
        void GetBuffer(out byte* buffer, out uint capacity);
    }
}


