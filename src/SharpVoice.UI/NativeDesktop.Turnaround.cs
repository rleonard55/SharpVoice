using SharpVoice.Platform.Windows.Native;

namespace SharpVoice.UI;

public sealed partial class NativeDesktop
{
    private string? lastTiming;
    public void SetTurnaround(string breakdown)
    {
        lastTiming = breakdown;
        if (toolFields.TryGetValue("OverviewTiming", out var field)) Win32.SetWindowTextW(field, breakdown);
        UpdateHelp("Turnaround", breakdown + "\n\nMeasured from stopping dictation to dispatching insertion; the target app may render on its next frame. AI/network time and your configured insertion delay are included. Only the last successful ordinary insertion is shown, in memory. Fast speech processing is optional; Standard preserves full Whisper context.");
    }
}
