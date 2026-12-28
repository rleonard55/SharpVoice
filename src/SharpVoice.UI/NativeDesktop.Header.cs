using SharpVoice.Platform.Windows.Native;

namespace SharpVoice.UI;

public sealed partial class NativeDesktop
{
    // The same compact brand treatment is shared by Settings and first-run setup.
    private void PaintSettingsHeader(nint dc, int originX = 0, int originY = 0, Win32.Rect? clip = null)
    {
        var area = clip ?? new Win32.Rect { Left = 16, Top = 12, Right = 712, Bottom = 94 };
        Win32.FillRect(dc, in area, background);
        if (clip is not null) return;
        var mark = new Win32.Rect { Left = 32, Top = 24, Right = 80, Bottom = 72 };
        Rounded(dc, mark, accent, 18);
        DrawMenuGlyph(dc, "\uE720", mark, theme.AccentText);
    }

    private void PaintSettingsRail(nint dc, Win32.Rect area)
    {
        var rail = area; rail.Right = RailWidth;
        Win32.FillRect(dc, in rail, surfaceBrush);
        var line = rail; line.Left = line.Right - 1;
        Win32.FillRect(dc, in line, borderBrush);
        var mark = new Win32.Rect { Left = 14, Top = 18, Right = 48, Bottom = 52 };
        Rounded(dc, mark, accent, 10); DrawMenuGlyph(dc, "\uE720", mark, theme.AccentText);
        DrawLabel(dc, "SharpVoice", new Win32.Rect { Left = 58, Top = 18, Right = RailWidth - 8, Bottom = 39 }, theme.Text);
        DrawLabel(dc, "Settings", new Win32.Rect { Left = 58, Top = 39, Right = RailWidth - 8, Bottom = 55 }, theme.Muted);
    }
    private static readonly string[] SectionIcons = ["\uE80F", "\uE720", "\uE8F2", "\uE81C", "\uE713"];
    private unsafe void PaintSection(Win32.DrawItem* draw)
    {
        var box = draw->Rect;
        Win32.FillRect(draw->Dc, in box, surfaceBrush);
        var selected = draw->Id == ActiveSectionId;
        var hot = ControlIsHovered(draw->Window);
        if (selected || hot) Rounded(draw->Dc, box, selectionBrush, 9);
        if (selected) { var edge = box; edge.Top += 7; edge.Bottom -= 7; edge.Right = edge.Left + 3; Rounded(draw->Dc, edge, accent, 3); }
        var icon = box; icon.Left += 13; icon.Right = icon.Left + 20;
        DrawMenuGlyph(draw->Dc, SectionIcons[draw->Id - 4910], icon, selected ? theme.Accent : theme.Muted);
        box.Left += 43; box.Right -= 7;
        DrawLabel(draw->Dc, Text(draw->Window), box, selected || hot ? theme.Text : theme.Muted);
        if ((draw->State & 0x10) != 0) DrawKeyboardFocus(draw->Dc, draw->Rect);
    }
    private void DrawKeyboardFocus(nint dc, Win32.Rect box)
    {
        // A continuous accent outline is visible on both themes, unlike the
        // native dotted focus rectangle. Keep it distinct from selection.
        box.Left += 2; box.Top += 2; box.Right -= 2; box.Bottom -= 2;
        var pen = Win32.SelectObject(dc, Win32.GetStockObject(19)); // DC_PEN
        var brush = Win32.SelectObject(dc, Win32.GetStockObject(5)); // NULL_BRUSH
        var oldColor = SetDCPenColor(dc, theme.Accent);
        Win32.RoundRect(dc, box.Left, box.Top, box.Right, box.Bottom, 8, 8);
        SetDCPenColor(dc, oldColor); Win32.SelectObject(dc, brush); Win32.SelectObject(dc, pen);
    }
    private unsafe bool DrawStatusBanner(Win32.DrawItem* draw)
    {
        if (draw->Window != statusControl && !(toolsKind == "overview" && draw->Window == toolsNotice)) return false;
        var box = draw->Rect;
        Win32.FillRect(draw->Dc, in box, background);
        Rounded(draw->Dc, box, surfaceBrush, 9);
        var edge = box; edge.Top += 7; edge.Bottom -= 7; edge.Right = edge.Left + 3;
        var marker = Win32.GetStockObject(18);
        var oldColor = SetDCBrushColor(draw->Dc, settingsStatusError ? theme.Danger : theme.Accent);
        Rounded(draw->Dc, edge, marker, 3); SetDCBrushColor(draw->Dc, oldColor);
        box.Left += 12; box.Right -= 10; box.Top += 1; box.Bottom -= 1;
        DrawLabel(draw->Dc, Text(draw->Window), box, theme.Text, 0x8810); // word-wrap + end ellipsis; full text via Status help
        return true;
    }
    [System.Runtime.InteropServices.LibraryImport("gdi32.dll")] private static partial uint SetDCPenColor(nint dc, uint color);

    private unsafe bool DrawHeaderControl(Win32.DrawItem* draw)
    {
        var title = draw->Window == settingsTitle || draw->Window == setupTitle;
        var tagline = draw->Window == settingsTagline || draw->Window == setupTagline;
        if (!title && !tagline) return false;
        Win32.FillRect(draw->Dc, in draw->Rect, background);
        var previous = Win32.SelectObject(draw->Dc, title ? headingFont : font);
        try
        {
            Win32.SetBkMode(draw->Dc, 1);
            Win32.SetTextColor(draw->Dc, title ? theme.Text : theme.Muted);
            var rect = draw->Rect;
            Win32.DrawTextW(draw->Dc, Text(draw->Window), -1, ref rect, 0x8824);
        }
        finally { Win32.SelectObject(draw->Dc, previous); }
        return true;
    }

    private void PaintCard(nint dc, Win32.Rect bounds, int section)
    {
        Rounded(dc, bounds, borderBrush, 18);
        bounds.Left++; bounds.Top++; bounds.Right--; bounds.Bottom--;
        Rounded(dc, bounds, surfaceBrush, 16);
        var line = new Win32.Rect { Left = bounds.Left + 15, Right = bounds.Left + 55, Top = bounds.Top, Bottom = bounds.Top + 3 };
        var brush = Win32.GetStockObject(18);
        var previous = SetDCBrushColor(dc, theme.TabAccent(section));
        Win32.FillRect(dc, in line, brush);
        SetDCBrushColor(dc, previous);
    }
}
