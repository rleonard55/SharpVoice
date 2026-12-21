using SharpVoice.Platform.Windows.Native;

namespace SharpVoice.UI;

public sealed partial class NativeDesktop
{
    private nint settingsShell;
    private bool returnToAdvanced;
    private const int RailWidth = 160;
    private const int SettingsPanelWidth = 836, AdvancedRight = SettingsPanelWidth - 24, AdvancedExtra = AdvancedRight - 704;
    private static readonly string[] SectionLabels = ["Overview", "Dictation", "Ask AI", "History", "Advanced"];
    internal nint SettingsShell => settingsShell;

    private uint ActiveSectionId => toolsKind switch
    {
        "overview" => 4910, "presets" => 4911, "smartask" => 4912, "history" => 4913, _ => 4914
    };

    private nint CreateSettingsPanel(string title) =>
        Create(0x10000, "SharpVoice.Native", title, 0x42000000, RailWidth, 0, SettingsPanelWidth, 755, settingsShell, 0);

    private unsafe void CreateSettingsShell(Win32.Rect area)
    {
        const int width = RailWidth + 856;
        settingsShell = Create(0, "SharpVoice.Native", "SharpVoice · Settings", 0x02CA0000,
            Math.Max(area.Left, (area.Left + area.Right - width) / 2),
            Math.Max(area.Top, (area.Top + area.Bottom - 800) / 2), width, 800, 0, 0);
        for (var i = 0; i < SectionLabels.Length; i++)
        {
            var button = Create(0, "BUTTON", SectionLabels[i], 0x5001000B,
                12, 20 + 48 * i, RailWidth - 18, 36, settingsShell, 4910 + i);
            Win32.SendMessageW(button, 0x30, (nuint)font, 0);
            InstallControlHover(button, "BUTTON");
            settingsButtons[button] = 4910 + i;
            if (Win32.SetWindowSubclass(button, &SettingsButtonProcedure, 4, 0) == 0)
                throw new InvalidOperationException("Could not initialize settings navigation.");
        }
        settingsWindow = CreateSettingsPanel("Advanced settings");
        Win32.ShowWindow(settingsWindow, 5);
    }

    private void ShowSettingsShell()
    {
        if (Win32.IsWindowVisible(settingsShell) == 0 || settingsMinimized)
            Win32.ShowWindow(settingsShell, settingsMinimized ? 9 : 5);
        if (Win32.GetForegroundWindow() != settingsShell) Win32.SetForegroundWindow(settingsShell);
        for (var i = 0; i < SectionLabels.Length; i++)
            Win32.InvalidateRect(Win32.GetDlgItem(settingsShell, 4910 + i), 0, 0);
    }

    private bool HandleShellMessage(uint message, nuint wParam)
    {
        if (message == 0x10) { CloseSettings(); return true; }
        if (message is 0x5 or 0x18 or 0x6 or 0x3 or 0x216)
            HandleSettingsMessage(message, wParam, 0);
        if (message != 0x111 || (wParam >> 16) != 0) return false;
        var id = (int)(wParam & 0xffff);
        if (id == 2) { CloseSettings(); return true; }
        if (id == ActiveSectionId && (id != 4914 || toolsWindow == 0)) return true;
        if (active && id != 4914) return true;
        switch (id)
        {
            case 4910: OpenOverview(); break;
            case 4911: OpenOverview(presets: true); break;
            case 4912: OpenSmartAsk(); break;
            case 4913: OpenHistory(); break;
            case 4914: ShowSettings(); break;
            default: return false;
        }
        return true;
    }
}
