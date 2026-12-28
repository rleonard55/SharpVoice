namespace SharpVoice.Audio;

/// <summary>Safe capture-specific guidance; never disclose exception strings or device identifiers.</summary>
public sealed class AudioCaptureFailure : IOException
{
    public int NativeCode { get; }
    public bool Transient { get; }
    private AudioCaptureFailure(string message, int code, bool transient) : base(message)
    { NativeCode = code; Transient = transient; HResult = code; }
    internal static AudioCaptureFailure From(Exception error)
    {
        if (error is AudioCaptureFailure known) return known;
        var code = error.HResult;
        return unchecked((uint)code) switch
        {
            0x80070005 => new("Windows denied microphone access. Check microphone permissions, then press the shortcut again.", code, false),
            0x88890004 or 0x88890026 or 0x80070490 => new("Microphone disconnected or changed. Press the shortcut to reconnect; check Audio settings if it persists.", code, true),
            0x88890010 => new("Windows audio service is unavailable. Press the shortcut to retry after audio returns.", code, true),
            0x8889000A => new("The microphone is busy. Close the app using it, then press the shortcut again.", code, false),
            0x88890008 => new("The selected microphone does not support this capture format. Choose another microphone in Audio settings.", code, false),
            _ => new("Microphone capture stopped. Press the shortcut to reconnect; check Audio settings if it persists.", code, false)
        };
    }
}
