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
        CloseTools();
        OpenConversationRequested?.Invoke();
    }

    private void AddOverviewNavigation()
    {
        ToolButton("Overview", 4910, 24, 104, 216);
        ToolButton("Dictation", 4911, 24, 152, 216);
        ToolButton("Ask AI", 4912, 24, 200, 216);
        ToolButton("History", 4913, 24, 248, 216);
        ToolButton("Ask AI settings", 4915, 24, 316, 216);
        ToolButton("Advanced settings", 4914, 24, 364, 216);
    }

    internal void OpenOverview(bool presets = false)
    {
        StartToolsWindow(presets ? "presets" : "overview", presets ? "Dictation" : "SharpVoice");
        Win32.ShowWindow(toolsList, 0);
        AddOverviewNavigation();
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
            ToolControl("STATIC", shortcuts, 0, 288, 104, 520, 50);
            ToolEdit("OverviewText", "Last result", 170, 130, multiline: true, readOnly: true);
            Win32.SetWindowTextW(toolFields["OverviewText"], lastText);
            ToolEdit("OverviewTiming", "Release to insertion", 362, 198, multiline: true, readOnly: true);
            Win32.SetWindowTextW(toolFields["OverviewTiming"], lastTiming ?? "Complete a dictation to see its timing.");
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
