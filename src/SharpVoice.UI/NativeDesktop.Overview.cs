using SharpVoice.Core;
using SharpVoice.Platform.Windows.Native;

namespace SharpVoice.UI;

public sealed partial class NativeDesktop
{
    public Action? UseOriginalRequested { get; set; }

    public Action? OpenConversationRequested { get; set; }

    private void OpenConversation()
    {
        if (active) return;
        OpenConversationRequested?.Invoke();
    }

    internal void OpenOverview(bool presets = false)
    {
        StartToolsWindow(presets ? "presets" : "overview", presets ? "Dictation" : "Overview");
        Win32.ShowWindow(toolsList, 0);
        if (presets)
        {
            ToolCombo("Preset", "Dictation cleanup", 104, ["Instant · Local rules", "Balanced · Compact AI", "Thorough · Full instructions"]);
            Win32.SendMessageW(toolFields["Preset"], 0x14E, config.CleanupLevel switch { "smart" => 1u, "advanced" => 2u, _ => 0u }, 0);
            ToolControl("STATIC", config.Backend == "none" ? "AI cleanup is off. Choose a provider in Advanced settings to use Balanced or Thorough." : "Balanced and Thorough use the selected AI provider when dictation meets your minimum word count.", 0, 288, 200, 520, 70);
            ToolCombo("Recognition", "Speech recognition", 296, ["Full context", "Faster recognition for clips up to 15 seconds"]);
            Win32.SendMessageW(toolFields["Recognition"], 0x14E, config.FastTranscription ? 1u : 0u, 0);
            ToolControl("STATIC", "Full context preserves standard recognition accuracy. The faster option can change the wording.", 0, 288, 380, 520, 70);
            ToolButton("Save preferences", 4920, 288, 470, 220);
        }
        else
        {
            Win32.SetWindowTextW(toolsNotice, status);
            var shortcuts = $"Dictate   {HotkeyDefinition.DisplayName(config.Hotkey)}     ·     Ask AI   {HotkeyDefinition.DisplayName(config.AskHotkey)}";
            ToolControl("STATIC", "Keyboard shortcuts", 0, 24, 112, 784, 24);
            ToolControl("STATIC", shortcuts, 0, 24, 143, 784, 34);
            ToolEdit("OverviewText", "Last result", 204, 120, multiline: true, readOnly: true);
            Win32.SetWindowTextW(toolFields["OverviewText"], string.IsNullOrWhiteSpace(lastText) ? "Your next completed dictation will appear here." : lastText);
            ToolEdit("OverviewTiming", "Last dictation timing", 386, 100, multiline: true, readOnly: true);
            Win32.SetWindowTextW(toolFields["OverviewTiming"], lastTiming ?? "Complete a dictation to see its timing.");
            ToolControl("STATIC", "Timing is measured from stopping dictation to insertion dispatch. Results and timing stay in memory unless local history is enabled.", 0, 24, 524, 784, 54);
            var copy = ToolButton("Copy last result", 4921, 24, 692, 208);
            Win32.EnableWindow(copy, lastText.Length > 0 ? 1 : 0);
            ToolButton("Status details", 4922, 640, 20, 168);
        }
        ToolButton("Close", 4205, 640, 692, 168);
        FinishToolsWindow();
    }

    private void SaveDictationPreset()
    {
        if (active) throw new InvalidOperationException("Finish dictation before saving preferences.");
        var cleanup = (int)Win32.SendMessageW(toolFields["Preset"], 0x147, 0, 0) switch
        {
            0 => "instant", 1 => "smart", 2 => "advanced", _ => throw new InvalidOperationException("Choose a cleanup preset.")
        };
        var fast = Win32.SendMessageW(toolFields["Recognition"], 0x147, 0, 0) == 1;
        var next = config with { CleanupLevel = cleanup, FastTranscription = fast };
        next.Validate();
        ConfigChanged?.Invoke(next);
        config = next;
        foreach (var (key, value) in new[] { ("CleanupLevel", cleanup), ("SpeechProcessing", fast ? "fast" : "standard") })
            if (fields.TryGetValue(key, out var field))
                Win32.SendMessageW(field, 0x14E, (nuint)Array.FindIndex(choices[key], c => c.Id == value), 0);
        Win32.SetWindowTextW(toolsNotice, "Preferences saved.");
    }
}
