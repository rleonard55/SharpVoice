namespace SharpVoice.Speech;

// Only for local previews. Skip the stable part at pauses and reconcile a one-second overlap.
// Never guess when the overlap is ambiguous. The next complete window resets the text.
public sealed class IncrementalDraft
{
    private string prefix = "";
    public int NextStart { get; private set; }

    public string Append(string transcript, int start, int end, bool pause)
    {
        var result = transcript;
        if (start > 0 && start == NextStart && prefix.Length != 0)
        {
            var oldWords = prefix.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var newWords = transcript.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var n = Math.Min(12, Math.Min(oldWords.Length, newWords.Length)); n >= 2; n--)
            {
                if (!oldWords.AsSpan(oldWords.Length - n).SequenceEqual(newWords.AsSpan(0, n))) continue;
                result = string.Join(" ", oldWords.Take(oldWords.Length - n).Concat(newWords));
                break;
            }
        }
        if (pause && end - start >= 32000)
        {
            NextStart = end - 16000;
            prefix = SharpVoice.Core.TranscriptDraft.Tail(result, 512);
        }
        else if (start != NextStart)
        {
            NextStart = 0; prefix = "";
        }
        return result;
    }
}
