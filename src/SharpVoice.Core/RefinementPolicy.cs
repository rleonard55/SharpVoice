using System.Text;

namespace SharpVoice.Core;

public static class RefinementPolicy
{
    public static bool ShouldSkipCleanup(string transcript, AppConfig config, bool askAi = false, bool hasSelection = false) =>
        config.Backend != "none" && !askAi && !hasSelection && config.MinimumAiWords > 0 && CountWords(transcript) < config.MinimumAiWords;

    // Do not guess sentence endings or recase names and technical identifiers.
    public static string Instant(string text, string mode)
    {
        if (mode == "code" || text.Contains('\n') || text.Contains('\r')) return text;
        var output = new StringBuilder(text.Length);
        var space = false;
        for (int index = 0; index < text.Length; ++index)
        {
            var ch = text[index];
            if (ch is ' ' or '\t') { space = true; continue; }
            bool punctuation = ch is '.' or ',' or '!' or '?' or ':' or ';';
            if (space && output.Length > 0 && (!punctuation || index + 1 < text.Length && !char.IsWhiteSpace(text[index + 1])))
                output.Append(' ');
            output.Append(ch);
            space = false;
        }
        for (var i = 0; i < output.Length; ++i)
            if (output[i] == 'i' && (i == 0 || output[i - 1] == ' ') &&
                (i + 1 == output.Length || output[i + 1] is ' ' or '.' or ',' or '?' or '!')) output[i] = 'I';
        return output.ToString();
    }

    // Count whitespace-delimited tokens containing a letter or digit. Hyphens and apostrophes stay within a word.
    public static int CountWords(string text)
    {
        var count = 0;
        var counted = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune)) counted = false;
            else if (!counted && Rune.IsLetterOrDigit(rune)) { count++; counted = true; }
        }
        return count;
    }
}
