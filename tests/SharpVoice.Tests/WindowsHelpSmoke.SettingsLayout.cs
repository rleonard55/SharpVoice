using System.Runtime.InteropServices;
using SharpVoice.Platform.Windows.Native;
using SharpVoice.UI;

internal static partial class WindowsHelpSmoke
{
    private static unsafe void CheckSettingsLayout(NativeDesktop desktop, string? output)
    {
        static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }
        desktop.CanMonitorInput = () => false;
        desktop.OpenOverview();
        var shell = desktop.SettingsShell;
        var viewport = desktop.SettingsViewport;
        var rail = Win32.GetDlgItem(shell, 4910);
        Pump();
        Win32.GetWindowRect(shell, out var original);
        if (output is not null) RenderHelp(shell, output + "-overview.bmp", 70, 20);
        var details = Win32.GetDlgItem(desktop.ToolsWindow, 4922);
        Win32.SendMessageW(details, 0x100, 13, 0);
        Check(desktop.OpenHelpId == 3900, "Overview cannot show full status details on demand.");
        Win32.SendMessageW(details, 0x100, 13, 0);
        Check(desktop.OpenHelpId == 0, "Overview status details did not toggle closed.");
        int[] sizes = [800, 650, 560];
        foreach (var size in sizes)
        {
            ResizeSettingsShell(shell, 0, 0, 0, size, size == 560 ? 430 : 470, 0x16);
            Pump();
            Win32.GetWindowRect(rail, out var firstRail);
            Win32.GetWindowRect(desktop.ToolsWindow, out var initialPanel);
            Win32.SendMessageW(viewport, 0x115, 7, 0); // SB_BOTTOM
            Win32.SendMessageW(viewport, 0x114, 7, 0); // SB_RIGHT
            Win32.GetWindowRect(desktop.ToolsWindow, out var movedPanel);
            Win32.GetWindowRect(rail, out var movedRail);
            Check(movedPanel.Top < initialPanel.Top && movedPanel.Left < initialPanel.Left, "Small shell cannot scroll to the entire content surface.");
            Check(firstRail.Left == movedRail.Left && firstRail.Top == movedRail.Top, "Scrolling moved the fixed navigation.");
            Win32.SendMessageW(rail, 0x100, 13, 0);
            Check(desktop.ToolField("OverviewText") != 0, "Overview ceased to be keyboard accessible after resize.");
            var advanced = Win32.GetDlgItem(shell, 4914);
            Win32.SendMessageW(advanced, 0x100, 13, 0);
            var panel = desktop.SettingsHandle;
            var copy = Win32.GetDlgItem(panel, 104);
            Win32.SendMessageW(viewport, 0x115, 6, 0);
            Win32.SendMessageW(viewport, 0x114, 6, 0);
            Win32.SendMessageW(copy, 7, 0, 0); // native WM_SETFOCUS through control subclass
            Win32.GetWindowRect(copy, out var control);
            Win32.GetWindowRect(viewport, out var view);
            Check(control.Left >= view.Left && control.Top >= view.Top && control.Right <= view.Right && control.Bottom <= view.Bottom, "Keyboard-focused footer control is not scrolled into view.");
            if (output is not null) RenderHelp(shell, output + "-compact-" + size + ".bmp", 70, 20);
            Win32.SendMessageW(rail, 0x100, 13, 0);
        }
        ResizeSettingsShell(shell, 0, 0, 0, original.Right - original.Left, original.Bottom - original.Top, 0x16);
        Win32.SendMessageW(Win32.GetDlgItem(shell, 4914), 0x100, 13, 0);
        desktop.SetStatus("Fixture warning: the selected microphone is unavailable. Choose another input in Audio settings, refresh the list, then apply your settings. This is synthetic preview text only.", isError: true);
        Pump();
        if (output is not null) RenderHelp(shell, output + "-advanced.bmp", 70, 20);
        var statusHelp=Win32.GetDlgItem(desktop.SettingsHandle,3900);
        Win32.SendMessageW(statusHelp,0x100,13,0);
        Win32.GetWindowRect(desktop.HelpWindow,out var help);
        Check(help.Bottom-help.Top<=235 && desktop.OpenHelpId==3900,"Explicit full status help is not a compact scrollable card.");
        Win32.SendMessageW(statusHelp,0x100,27,0);
        Check(Win32.IsWindowVisible(desktop.HelpWindow)==0,"Escape failed to dismiss status details.");
        Console.WriteLine("PASS fixed sidebar, both scrollbar axes, 800/650/560 px compact windows, keyboard auto-scroll, wrapped status and explicit compact help.");
    }
    [LibraryImport("user32.dll",EntryPoint="SetWindowPos")] private static partial int ResizeSettingsShell(nint window,nint insertAfter,int x,int y,int width,int height,uint flags);
}
