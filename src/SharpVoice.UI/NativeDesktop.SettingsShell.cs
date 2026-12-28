using System.Runtime.InteropServices;
using SharpVoice.Platform.Windows.Native;

namespace SharpVoice.UI;

public sealed partial class NativeDesktop
{
    private nint settingsShell, settingsViewport;
    private int scrollX, scrollY;
    private uint lastSection;
    private const int PanelHeight = 755;
    internal nint SettingsViewport => settingsViewport;
    private bool returnToAdvanced;
    private const int RailWidth = 176;
    private const int SettingsPanelWidth = 836, AdvancedRight = SettingsPanelWidth - 24, AdvancedExtra = AdvancedRight - 704;
    private static readonly string[] SectionLabels = ["Overview", "Dictation", "Ask AI", "History", "Advanced"];
    internal nint SettingsShell => settingsShell;

    private uint ActiveSectionId => toolsKind switch
    {
        "overview" => 4910, "presets" => 4911, "smartask" => 4912, "history" => 4913, _ => 4914
    };

    private nint CreateSettingsPanel(string title) =>
        Create(0x10000, "SharpVoice.Native", title, 0x42000000, -scrollX, -scrollY, SettingsPanelWidth, PanelHeight, settingsViewport, 0);

    private unsafe void CreateSettingsShell(Win32.Rect area)
    {
        var width = Math.Min(RailWidth + 876, area.Right - area.Left);
        var height = Math.Min(824, area.Bottom - area.Top);
        settingsShell = Create(0, "SharpVoice.Native", "SharpVoice · Settings", 0x02CE0000,
            Math.Max(area.Left, (area.Left + area.Right - width) / 2),
            Math.Max(area.Top, (area.Top + area.Bottom - height) / 2), width, height, 0, 0);
        // Keep the sidebar fixed. The independent scroll viewport clips long content
        // and preserves existing native controls, editing and accessible tab order.
        settingsViewport = Create(0x10000, "SharpVoice.Native", "Settings content", 0x56300000,
            RailWidth, 0, SettingsPanelWidth, PanelHeight, settingsShell, 0);
        for (var i = 0; i < SectionLabels.Length; i++)
        {
            var button = Create(0, "BUTTON", SectionLabels[i], 0x5001000B,
                10, 88 + 46 * i, RailWidth - 20, 40, settingsShell, 4910 + i);
            Win32.SendMessageW(button, 0x30, (nuint)font, 0);
            InstallControlHover(button, "BUTTON");
            settingsButtons[button] = 4910 + i;
            if (Win32.SetWindowSubclass(button, &SettingsButtonProcedure, 4, 0) == 0)
                throw new InvalidOperationException("Could not initialize settings navigation.");
        }
        settingsWindow = CreateSettingsPanel("Advanced settings");
        Win32.ShowWindow(settingsWindow, 5);
        LayoutSettingsViewport();
    }

    private void ShowSettingsShell()
    {
        if (Win32.IsWindowVisible(settingsShell) == 0 || settingsMinimized)
            Win32.ShowWindow(settingsShell, settingsMinimized ? 9 : 5);
        if (Win32.GetForegroundWindow() != settingsShell) Win32.SetForegroundWindow(settingsShell);
        if (lastSection != ActiveSectionId) { scrollX = scrollY = 0; lastSection = ActiveSectionId; }
        LayoutSettingsViewport();
        for (var i = 0; i < SectionLabels.Length; i++)
            Win32.InvalidateRect(Win32.GetDlgItem(settingsShell, 4910 + i), 0, 0);
    }

    private unsafe bool HandleShellMessage(uint message, nuint wParam, nint lParam)
    {
        if (message == 0x10) { CloseSettings(); return true; }
        if (message == 0x24 && lParam != 0)
        {
            var info = (ShellMinMax*)lParam;
            info->MinTrack = new Win32.Point { X = 560, Y = 430 };
            info->MaxTrack.X = RailWidth + 876;
            return true;
        }
        if (message == 0x5 && wParam != 1) LayoutSettingsViewport();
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
    [StructLayout(LayoutKind.Sequential)] private struct ShellMinMax { public Win32.Point Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack; }
    [StructLayout(LayoutKind.Sequential)] private struct ShellScrollInfo { public uint Size, Mask; public int Min, Max; public uint Page; public int Pos, TrackPos; }
    [LibraryImport("user32.dll")] private static partial int SetScrollInfo(nint window, int bar, in ShellScrollInfo info, int redraw);
    [LibraryImport("user32.dll")] private static partial int ShowScrollBar(nint window, int bar, int show);
    [LibraryImport("user32.dll")] private static partial int GetScrollInfo(nint window, int bar, ref ShellScrollInfo info);
    [LibraryImport("user32.dll")] private static partial int IsChild(nint parent, nint child);
    [LibraryImport("user32.dll")] private static unsafe partial int ScreenToClient(nint window, Win32.Point* point);

    private void LayoutSettingsViewport()
    {
        if (settingsViewport == 0) return;
        Win32.GetClientRect(settingsShell, out var client);
        SetWindowPos(settingsViewport, 0, RailWidth, 0, Math.Max(1, client.Right - RailWidth), Math.Max(1, client.Bottom), 0x14);
        // Start with the unoccluded viewport so unused native white scrollbars
        // never consume space at the preferred window size.
        ShowScrollBar(settingsViewport, 3, 0);
        // Both scrollbars can affect the other axis; recalculate after Windows
        // chooses which bars are needed, without touching the native field layout.
        for (int pass = 0; pass < 3; pass++)
        {
            Win32.GetClientRect(settingsViewport, out var rect);
            scrollX = Math.Clamp(scrollX, 0, Math.Max(0, SettingsPanelWidth - rect.Right));
            scrollY = Math.Clamp(scrollY, 0, Math.Max(0, PanelHeight - rect.Bottom));
            var horizontal = new ShellScrollInfo { Size = 28, Mask = 7, Max = SettingsPanelWidth - 1, Page = (uint)Math.Max(1, rect.Right), Pos = scrollX };
            var vertical = new ShellScrollInfo { Size = 28, Mask = 7, Max = PanelHeight - 1, Page = (uint)Math.Max(1, rect.Bottom), Pos = scrollY };
            SetScrollInfo(settingsViewport, 0, in horizontal, 1); SetScrollInfo(settingsViewport, 1, in vertical, 1);
        }
        foreach (var panel in new[] { settingsWindow, toolsWindow })
            if (panel != 0) SetWindowPos(panel, 0, -scrollX, -scrollY, 0, 0, 0x15);
        Win32.InvalidateRect(settingsShell, 0, 1);
    }
    private bool HandleViewportMessage(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        if (hwnd != settingsViewport || settingsViewport == 0) return false;
        if ((message is 0x114 or 0x115) && lParam == 0)
        {
            var bar = message == 0x114 ? 0 : 1;
            Win32.GetClientRect(settingsViewport, out var rect);
            var pos = bar == 0 ? scrollX : scrollY;
            var length = bar == 0 ? rect.Right : rect.Bottom;
            var info = new ShellScrollInfo { Size = 28, Mask = 0x10 };
            GetScrollInfo(settingsViewport, bar, ref info);
            var next = (wParam & 0xffff) switch { 0 => pos - 40, 1 => pos + 40, 2 => pos - length, 3 => pos + length, 4 or 5 => info.TrackPos, 6 => 0, 7 => int.MaxValue, _ => pos };
            if (bar == 0) scrollX = next; else scrollY = next;
            HideHelp(); LayoutSettingsViewport(); return true;
        }
        if (message == 0x20A) { ScrollViewportWheel(wParam); return true; }
        return false;
    }
    private void ScrollViewportWheel(nuint wParam)
    {
        scrollY -= (short)((wParam >> 16) & 0xffff) / 120 * 90;
        HideHelp(); LayoutSettingsViewport();
    }
    private unsafe void EnsureSettingsVisible(nint control)
    {
        if (settingsViewport == 0 || control == 0 || IsChild(settingsViewport, control) == 0 || Win32.IsWindowVisible(control) == 0) return;
        Win32.GetWindowRect(control, out var screen);
        Win32.GetClientRect(settingsViewport, out var area);
        var topLeft = new Win32.Point { X = screen.Left, Y = screen.Top };
        var bottomRight = new Win32.Point { X = screen.Right, Y = screen.Bottom };
        ScreenToClient(settingsViewport, &topLeft); ScreenToClient(settingsViewport, &bottomRight);
        var x = scrollX; var y = scrollY;
        if (topLeft.X < 0) scrollX += topLeft.X;
        else if (bottomRight.X > area.Right) scrollX += Math.Min(topLeft.X, bottomRight.X - area.Right);
        if (topLeft.Y < 0) scrollY += topLeft.Y;
        else if (bottomRight.Y > area.Bottom) scrollY += Math.Min(topLeft.Y, bottomRight.Y - area.Bottom);
        if (x != scrollX || y != scrollY) { HideHelp(); LayoutSettingsViewport(); }
    }
}
