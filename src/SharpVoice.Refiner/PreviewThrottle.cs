using System.Text;

namespace SharpVoice.Refiner;

// Bound cumulative string materialization and UI work. The caller always receives the full final value.
internal sealed class PreviewThrottle(Action<string> preview)
{
    private long last;
    private int length;
    internal void Publish(StringBuilder value)
    {
        var now = Environment.TickCount64;
        if (value.Length == length || length != 0 && now - last < 50) return;
        last = now; length = value.Length;
        preview(value.ToString());
    }
}
