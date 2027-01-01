using System.Runtime.InteropServices;
using WinRT;
using Windows.Foundation.Collections;
using Windows.Graphics;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Media;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;

namespace PlayAudioEffects;

/// <summary>
/// In-process Windows video effect that applies PLAY's picture settings
/// (hue, brightness, contrast, saturation, gamma) — the Windows-engine
/// equivalent of libVLC's adjust filter, used by ApplyVideoPictureSettings.
/// Configuration arrives as a PropertySet with numeric values, so a change
/// only needs the effect reconfigured, not the pipeline rebuilt.
/// </summary>
public sealed class PlayVideoEffect : IBasicVideoEffect
{
    private float _hue;
    private float _brightness = 1f;
    private float _contrast = 1f;
    private float _saturation = 1f;
    private float _gamma = 1f;
    private bool _enabled;
    // Deinterlace mode: 0 off, 1 bob (field-repeat), 2 linear (field
    // blend), 3 YADIF-lite (temporal-spatial median using the previous
    // frame), 4 auto (YADIF-lite only when combing is detected).
    // libVLC keeps its native YADIF via SetDeinterlace.
    private int _deinterlaceMode;
    private byte[]? _previousPixels;
    private bool _autoInterlaced;
    private int _autoFramesSinceCheck = int.MaxValue;

    public bool IsReadOnly => false;

    public bool SupportDecodeOutput => false;

    public bool TimeIndependent => true;

    public IReadOnlyList<VideoEncodingProperties> SupportedEncodingProperties { get; } = BuildEncodings();

    public MediaMemoryTypes SupportedMemoryTypes => MediaMemoryTypes.Cpu;

    public DirectXPixelFormat SupportedPixelFormats => DirectXPixelFormat.B8G8R8A8UIntNormalized;

    public void SetEncodingProperties(VideoEncodingProperties encodingProperties, IDirect3DDevice? device)
    {
    }

    public void SetProperties(IPropertySet configuration)
    {
        _hue = Read(configuration, "hue", _hue);
        _brightness = Read(configuration, "brightness", _brightness);
        _contrast = Read(configuration, "contrast", _contrast);
        _saturation = Read(configuration, "saturation", _saturation);
        _gamma = Read(configuration, "gamma", _gamma);
        _deinterlaceMode = (int)Math.Round(Read(configuration, "deinterlace", _deinterlaceMode));
        var pictureEnabled = Math.Abs(_hue) > 0.001f
            || Math.Abs(_brightness - 1f) > 0.001f
            || Math.Abs(_contrast - 1f) > 0.001f
            || Math.Abs(_saturation - 1f) > 0.001f
            || Math.Abs(_gamma - 1f) > 0.001f;
        _enabled = Read(configuration, "enabled", _enabled)
            || pictureEnabled
            || _deinterlaceMode != 0;
    }

    private static float Read(IPropertySet configuration, string key, float fallback)
    {
        if (configuration is not null && configuration.TryGetValue(key, out var value))
        {
            try
            {
                return Convert.ToSingle(value);
            }
            catch (Exception)
            {
                // Keep the previous value on a malformed entry.
            }
        }

        return fallback;
    }

    private static bool Read(IPropertySet configuration, string key, bool fallback)
    {
        if (configuration is not null && configuration.TryGetValue(key, out var value))
        {
            try
            {
                return Convert.ToBoolean(value);
            }
            catch (Exception)
            {
                // Keep the previous value on a malformed entry.
            }
        }

        return fallback;
    }

    public void ProcessFrame(ProcessVideoFrameContext context)
    {
        if (!_enabled)
        {
            return;
        }

        try
        {
            ProcessFrameCore(context);
        }
        catch (Exception)
        {
            // A managed exception must not cross back into the media pipeline.
        }
    }

    private void ProcessFrameCore(ProcessVideoFrameContext context)
    {
        // VideoFrame has no CPU lock in this projection. Convert the
        // input to the declared BGRA8 CPU format and write the result
        // into the pipeline's output frame; mutating a detached
        // SoftwareBitmap copy alone never reaches the display.
        var source = context.InputFrame.SoftwareBitmap;
        if (source is null)
        {
            return;
        }

        var bitmap = SoftwareBitmap.Convert(source, BitmapPixelFormat.Bgra8);
        if (bitmap is null)
        {
            return;
        }

        var outputBitmap = SoftwareBitmap.Convert(
            context.OutputFrame.SoftwareBitmap, BitmapPixelFormat.Bgra8);
        if (outputBitmap is null)
        {
            return;
        }

        using var inputBuffer = bitmap.LockBuffer(BitmapBufferAccessMode.Read);
        using var inputReference = inputBuffer.CreateReference();
        using var buffer = outputBitmap.LockBuffer(BitmapBufferAccessMode.ReadWrite);
        using var reference = buffer.CreateReference();
        unsafe
        {
            inputReference.As<IMemoryBufferByteAccess>().GetBuffer(out var inputData, out var inputCapacity);
            reference.As<IMemoryBufferByteAccess>().GetBuffer(out var data, out var capacity);
            if (data is null || capacity == 0 || inputData is null || inputCapacity == 0)
            {
                return;
            }

            var inputPixels = new ReadOnlySpan<byte>(inputData, (int)inputCapacity);
            var pixels = new Span<byte>(data, (int)capacity);
            var hueRadians = _hue * (MathF.PI / 180f);
            var cosHue = MathF.Cos(hueRadians);
            var sinHue = MathF.Sin(hueRadians);
            var invGamma = _gamma > 0 ? 1f / _gamma : 1f;
            // HSL-style saturation lerp factor (1 = unchanged).
            var sat = _saturation;

            var width = bitmap.PixelWidth;
            var height = bitmap.PixelHeight;
            var deinterlacing = _deinterlaceMode != 0 && width > 0;

            // Previous frame's pixels for the temporal YADIF-lite path
            // (modes 3/4). Null on the first frame or after a resize.
            ReadOnlySpan<byte> previous = _previousPixels is not null
                && _previousPixels.Length >= inputPixels.Length
                ? _previousPixels
                : default;
            var yadifActive = _deinterlaceMode == 3
                || (_deinterlaceMode == 4 && DetectInterlaced(inputPixels, width, height));
            for (var i = 0; i + 3 < pixels.Length && i + 3 < inputPixels.Length; i += 4)
            {
                var sourceIndex = i;
                var hasDeinterlaced = false;
                byte deinterlacedB = 0, deinterlacedG = 0, deinterlacedR = 0;
                if (deinterlacing)
                {
                    var pixelIndex = i / 4;
                    var x = pixelIndex % width;
                    var y = pixelIndex / width;
                    // Bob: repeat the nearest field line. Linear:
                    // average this line with the line above (previous
                    // field) — a cheap weave-free approximation.
                    var sourceLine = _deinterlaceMode == 1
                        ? (y & 1) == 0 ? y : Math.Max(0, y - 1)
                        : y;
                    sourceIndex = (sourceLine * width + x) * 4;

                    // YADIF-lite: on odd lines, median of the temporal
                    // (previous frame, same position) and spatial
                    // (line above/below) neighbors. Combed weave edges
                    // collapse to a neighbor value; static detail and
                    // genuine motion survive far better than linear
                    // blending, at the cost of one frame of history.
                    if (yadifActive && !previous.IsEmpty && (y & 1) == 1 && y + 1 < height)
                    {
                        var upIndex = ((y - 1) * width + x) * 4;
                        var downIndex = ((y + 1) * width + x) * 4;
                        if (downIndex + 3 < inputPixels.Length && downIndex + 3 < previous.Length)
                        {
                            deinterlacedB = (byte)Median(previous[i], inputPixels[upIndex], inputPixels[downIndex]);
                            deinterlacedG = (byte)Median(previous[i + 1], inputPixels[upIndex + 1], inputPixels[downIndex + 1]);
                            deinterlacedR = (byte)Median(previous[i + 2], inputPixels[upIndex + 2], inputPixels[downIndex + 2]);
                            hasDeinterlaced = true;
                        }
                    }
                    if (_deinterlaceMode == 2 && y > 0)
                    {
                        var above = ((y - 1) * width + x) * 4;
                        if (above + 3 <= inputPixels.Length)
                        {
                            var blendedB = (inputPixels[sourceIndex] + inputPixels[above]) * 0.5f / 255f;
                            var blendedG = (inputPixels[sourceIndex + 1] + inputPixels[above + 1]) * 0.5f / 255f;
                            var blendedR = (inputPixels[sourceIndex + 2] + inputPixels[above + 2]) * 0.5f / 255f;
                            blendedR = Clamp01(((blendedR - 0.5f) * _contrast + 0.5f) * _brightness);
                            blendedG = Clamp01(((blendedG - 0.5f) * _contrast + 0.5f) * _brightness);
                            blendedB = Clamp01(((blendedB - 0.5f) * _contrast + 0.5f) * _brightness);
                            ApplyColour(ref blendedR, ref blendedG, ref blendedB, cosHue, sinHue, sat, invGamma);
                            pixels[i] = (byte)(Clamp01(blendedB) * 255f);
                            pixels[i + 1] = (byte)(Clamp01(blendedG) * 255f);
                            pixels[i + 2] = (byte)(Clamp01(blendedR) * 255f);
                            continue;
                        }
                    }
                }

                var b = hasDeinterlaced ? deinterlacedB / 255f : inputPixels[sourceIndex] / 255f;
                var g = hasDeinterlaced ? deinterlacedG / 255f : inputPixels[sourceIndex + 1] / 255f;
                var r = hasDeinterlaced ? deinterlacedR / 255f : inputPixels[sourceIndex + 2] / 255f;

                // Brightness/contrast (libVLC adjust semantics).
                r = Clamp01(((r - 0.5f) * _contrast + 0.5f) * _brightness);
                g = Clamp01(((g - 0.5f) * _contrast + 0.5f) * _brightness);
                b = Clamp01(((b - 0.5f) * _contrast + 0.5f) * _brightness);

                // Hue rotation (YIQ colour-rotation approximation).
                if (Math.Abs(sinHue) > 0.0001f)
                {
                    var nr = r * (0.299f + 0.701f * cosHue + 0.168f * sinHue)
                        + g * (0.587f - 0.587f * cosHue + 0.330f * sinHue)
                        + b * (0.114f - 0.114f * cosHue - 0.500f * sinHue);
                    var ng = r * (0.299f - 0.299f * cosHue - 0.328f * sinHue)
                        + g * (0.587f + 0.413f * cosHue + 0.035f * sinHue)
                        + b * (0.114f - 0.114f * cosHue + 0.292f * sinHue);
                    var nb = r * (0.299f - 0.300f * cosHue + 1.250f * sinHue)
                        + g * (0.587f - 0.588f * cosHue - 1.050f * sinHue)
                        + b * (0.114f + 0.886f * cosHue - 0.203f * sinHue);
                    r = Clamp01(nr);
                    g = Clamp01(ng);
                    b = Clamp01(nb);
                }

                // Saturation: lerp toward/away from luminance.
                if (Math.Abs(sat - 1f) > 0.001f)
                {
                    var lum = 0.299f * r + 0.587f * g + 0.114f * b;
                    r = Clamp01(lum + (r - lum) * sat);
                    g = Clamp01(lum + (g - lum) * sat);
                    b = Clamp01(lum + (b - lum) * sat);
                }

                // Gamma.
                if (Math.Abs(_gamma - 1f) > 0.001f)
                {
                    r = MathF.Pow(r, invGamma);
                    g = MathF.Pow(g, invGamma);
                    b = MathF.Pow(b, invGamma);
                }

                pixels[i] = (byte)(Clamp01(b) * 255f);
                pixels[i + 1] = (byte)(Clamp01(g) * 255f);
                pixels[i + 2] = (byte)(Clamp01(r) * 255f);
            }

            // Remember this frame's input for the next frame's temporal
            // deinterlacing (modes 3/4 only).
            if (_deinterlaceMode >= 3)
            {
                if (_previousPixels is null || _previousPixels.Length < inputPixels.Length)
                {
                    _previousPixels = new byte[inputPixels.Length];
                }

                inputPixels.CopyTo(_previousPixels);
            }
        }
    }

    /// <summary>Auto mode: estimates interlacing from weave combing —
    /// pixels on odd lines whose value differs sharply from the average
    /// of neighbors above/below (the second-derivative signature of
    /// two fields woven together). The decision is cached for 30
    /// frames so progressive content pays one sample pass, not one per
    /// frame. Conservative threshold: detailed progressive frames can
    /// spike locally, genuine interlace combs across most edges.</summary>
    private bool DetectInterlaced(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (_autoFramesSinceCheck < 30)
        {
            _autoFramesSinceCheck++;
            return _autoInterlaced;
        }

        _autoFramesSinceCheck = 0;
        if (width < 16 || height < 16)
        {
            _autoInterlaced = false;
            return false;
        }

        var stepX = Math.Max(1, width / 160);
        var sampled = 0;
        var combed = 0;
        for (var y = 1; y + 1 < height; y += 2)
        {
            var row = y * width * 4;
            var upRow = (y - 1) * width * 4;
            var downRow = (y + 1) * width * 4;
            for (var x = 0; x < width; x += stepX)
            {
                var i = row + x * 4;
                if (i + 2 >= pixels.Length || downRow + x * 4 + 2 >= pixels.Length)
                {
                    continue;
                }

                var secondDerivative = 0;
                for (var c = 0; c < 3; c++)
                {
                    var cur = pixels[i + c];
                    var neighbors = pixels[upRow + x * 4 + c] + pixels[downRow + x * 4 + c];
                    secondDerivative = Math.Max(secondDerivative, Math.Abs(2 * cur - neighbors));
                }

                sampled++;
                if (secondDerivative > 40)
                {
                    combed++;
                }
            }
        }

        _autoInterlaced = sampled > 0 && combed > sampled * 0.12;
        return _autoInterlaced;
    }

    private static int Median(int a, int b, int c) =>
        Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));

    public void DiscardQueuedFrames()
    {
    }

    public void Close(MediaEffectClosedReason reason)
    {
    }

    private void ApplyColour(
        ref float r, ref float g, ref float b,
        float cosHue, float sinHue, float sat, float invGamma)
    {
        if (Math.Abs(sinHue) > 0.0001f)
        {
            var nr = r * (0.299f + 0.701f * cosHue + 0.168f * sinHue)
                + g * (0.587f - 0.587f * cosHue + 0.330f * sinHue)
                + b * (0.114f - 0.114f * cosHue - 0.500f * sinHue);
            var ng = r * (0.299f - 0.299f * cosHue - 0.328f * sinHue)
                + g * (0.587f + 0.413f * cosHue + 0.035f * sinHue)
                + b * (0.114f - 0.114f * cosHue + 0.292f * sinHue);
            var nb = r * (0.299f - 0.300f * cosHue + 1.250f * sinHue)
                + g * (0.587f - 0.588f * cosHue - 1.050f * sinHue)
                + b * (0.114f + 0.886f * cosHue - 0.203f * sinHue);
            r = Clamp01(nr);
            g = Clamp01(ng);
            b = Clamp01(nb);
        }

        if (Math.Abs(sat - 1f) > 0.001f)
        {
            var lum = 0.299f * r + 0.587f * g + 0.114f * b;
            r = Clamp01(lum + (r - lum) * sat);
            g = Clamp01(lum + (g - lum) * sat);
            b = Clamp01(lum + (b - lum) * sat);
        }

        if (Math.Abs(_gamma - 1f) > 0.001f)
        {
            r = MathF.Pow(r, invGamma);
            g = MathF.Pow(g, invGamma);
            b = MathF.Pow(b, invGamma);
        }
    }

    private static float Clamp01(float value) => Math.Clamp(value, 0f, 1f);

    private static IReadOnlyList<VideoEncodingProperties> BuildEncodings()
    {
        var properties = new List<VideoEncodingProperties>();
        foreach (var size in new[]
        {
            (3840u, 2160u), (2560u, 1440u), (1920u, 1080u), (1280u, 720u),
            (854u, 480u), (640u, 360u), (176u, 144u)
        })
        {
            var encoding = new VideoEncodingProperties
            {
                Subtype = MediaEncodingSubtypes.Bgra8,
                Width = size.Item1,
                Height = size.Item2,
                Bitrate = 7969177
            };
            properties.Add(encoding);
        }

        return properties;
    }

    [ComImport]
    [Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface IMemoryBufferByteAccess
    {
        void GetBuffer(out byte* buffer, out uint capacity);
    }
}
