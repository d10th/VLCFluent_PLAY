namespace VLCFluent.Audio;

/// <summary>
/// One selectable audio render endpoint, normalized across playback engines.
/// libVLC and the Windows media stack describe devices with different ids, so
/// the picker only ever deals with this shape.
/// </summary>
public sealed record AudioDeviceOption(string Id, string Name);
