namespace VLCFluent.Audio;

/// <summary>
/// Translates PLAY's stored preferences into the engine-independent DSP
/// snapshot. Kept outside the DSP assembly so the Windows audio effect stays
/// free of UI/settings dependencies.
/// </summary>
public static class AudioSettingsBridge
{
    public static AudioDspSettings Current(int sampleRate = 48000, int channels = 2)
        => new()
        {
            EqualizerEnabled = SettingsService.IsOn(SettingsService.AudioEqualizer),
            EqualizerBands = SettingsService.GetEqualizerBands(),
            EqualizerPreampDb = (float)SettingsService.GetNumber(SettingsService.AudioEqualizerPreamp, 0),
            EqualizerTwoPass = SettingsService.IsOn(SettingsService.AudioEqualizerTwoPass),
            NormalizeLoudness = SettingsService.IsOn(SettingsService.AudioNormalizeLoudness),
            NormalizeTarget = (float)SettingsService.GetNumber(SettingsService.AudioNormalizeTarget, 1),
            NightMode = SettingsService.IsOn(SettingsService.AudioNightMode),
            Compressor = SettingsService.IsOn(SettingsService.AudioCompressor),
            StereoWiden = SettingsService.IsOn(SettingsService.AudioStereoWiden),
            Karaoke = SettingsService.IsOn(SettingsService.AudioKaraoke),
            Chorus = SettingsService.IsOn(SettingsService.AudioChorus),
            Spatializer = SettingsService.IsOn(SettingsService.AudioSpatial),
            SpatializerWet = SettingsService.Get(SettingsService.AudioSpatialMode, "Headphone virtualization")
                .Equals("Surround", StringComparison.OrdinalIgnoreCase) ? 1.0f : 0.8f,
            PitchShiftSemitones = (float)SettingsService.GetNumber(SettingsService.AudioPitchShift, 0),
            ReplayGainDb = GetReplayGainDb(),
            AudioDelaySeconds = (float)SettingsService.GetAudioDelaySeconds(),
            SpeakerTargetChannels = SettingsService.Get(SettingsService.AudioSpeakerSetup, "Automatic") switch
            {
                "Stereo" => 2,
                "5.1" => 6,
                "7.1" => 8,
                "Quad" => 4,
                "Mono" => 1,
                _ => 0
            },
            SampleRate = sampleRate,
            Channels = channels
        };

    private static float GetReplayGainDb()
    {
        var preamp = (float)SettingsService.GetNumber(SettingsService.AudioReplayGainPreamp, 0);
        return SettingsService.Get(SettingsService.AudioReplayGain, "Off")
            .Equals("Off", StringComparison.OrdinalIgnoreCase) ? 0f : preamp;
    }
}
