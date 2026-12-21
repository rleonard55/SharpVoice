using SharpVoice.UI;

internal static class SuccessCueChecks
{
    public static Task QuestionAsset()
    {
        var wav = Read("follow-up-question");
        Check(BitConverter.ToUInt16(wav, 22) == 1 && BitConverter.ToUInt32(wav, 24) == 44100 && BitConverter.ToUInt16(wav, 34) == 16, "Question cue must match PCM output.");
        Check((wav.Length - 44) / 88200d is >= .26 and <= .28, "Question cue should be a short two-note chime.");
        Check(Peak(wav) > 100 && Peak(wav) < 5000, "Question cue should be audible and restrained.");
        Check(Energy(wav, .09, .14) == 0 && Energy(wav, 0, .07) > 0 && Energy(wav, .16, .24) > 0, "Question cue requires separated notes.");
        foreach (var name in new[] { "recording-start", "recording-stop", "warning", "insertion-success" }) Check(!wav.SequenceEqual(Read(name)), "Question cue must be distinct.");
        return Task.CompletedTask;
    }
    public static Task Asset()
    {
        // Validate the exact approved A2 assets after embedding, including the original success chime.
        CheckCue("recording-start", 110, "a7b0d5591056e5b5a3d517fc50bb6e090b64324517f60e721be306bb0501d338");
        CheckCue("recording-stop", 118, "f5770522443d41f2271bff955a8b3c43ac2a1e77276e2b0598696cbdedc70f84");
        CheckCue("warning", 196, "63a5b728e474bd3921d1b835a002820061ce6c8e83564a14f8b2bae18fcf8454");
        CheckCue("insertion-success", 215, "2ed0a1b0fb61db115e8faaf828725470bccd2970dbc7b373edad0d618103049e");
        return Task.CompletedTask;
    }

    private static void CheckCue(string name, int milliseconds, string hash)
    {
        var wav = Read(name);
        Check(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(wav)) == hash, $"Unexpected audio for {name}.");
        Check(wav.Length >= 44 && wav.AsSpan(0, 4).SequenceEqual("RIFF"u8)
            && wav.AsSpan(8, 8).SequenceEqual("WAVEfmt "u8)
            && BitConverter.ToUInt32(wav, 16) == 16 && BitConverter.ToUInt16(wav, 20) == 1
            && BitConverter.ToUInt16(wav, 22) == 1 && BitConverter.ToUInt32(wav, 24) == 44100
            && BitConverter.ToUInt32(wav, 28) == 88200 && BitConverter.ToUInt16(wav, 32) == 2
            && BitConverter.ToUInt16(wav, 34) == 16 && wav.AsSpan(36, 4).SequenceEqual("data"u8)
            && BitConverter.ToUInt32(wav, 40) == wav.Length - 44, $"{name} must match prepared mono 44.1 kHz PCM16 output.");
        Check(Math.Abs((wav.Length - 44) / 88.2 - milliseconds) < 1, $"{name} duration changed.");
        Check(Peak(wav) is > 100 and < 5000, $"{name} should be audible and restrained.");
        Check(Energy(wav, 0, .025) > 100, $"{name} has excessive leading silence.");
    }

    private static byte[] Read(string name)
    {
        using var stream = typeof(NativeDesktop).Assembly.GetManifestResourceStream($"SharpVoice.UI.Assets.{name}.wav") ?? throw new Exception("Missing cue asset: " + name);
        using var result = new MemoryStream();
        stream.CopyTo(result);
        return result.ToArray();
    }
    private static int Peak(byte[] wav)
    {
        var peak = 0;
        for (var i = 44; i < wav.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(wav, i)));
        return peak;
    }
    private static double Energy(byte[] wav, double start, double end)
    {
        double energy = 0;
        for (var sample = (int)(start * 44100); sample < (int)(end * 44100); sample++)
        {
            var value = (double)BitConverter.ToInt16(wav, 44 + 2 * sample);
            energy += value * value;
        }
        return energy / ((end - start) * 44100);
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
}
