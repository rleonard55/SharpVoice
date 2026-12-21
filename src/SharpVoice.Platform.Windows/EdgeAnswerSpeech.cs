using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SharpVoice.Platform.Windows;

/// <summary>Bundled edge-tts client; stdin text, bounded binary stdout, app-owned temporary audio.</summary>
internal sealed class EdgeSpeechFailure(string reason) : InvalidOperationException(reason);

internal static partial class EdgeAnswerSpeech
{
    internal static async Task SpeakAsync(string text, string voice, Action<string> status, CancellationToken ct)
    {
        status("Preparing Edge voice…");
        var executable = await Task.Run(() => EdgeSpeechBundle.Ensure(Path.Combine(SharpVoice.Core.AppPaths.Root, "speech"), ct), ct).ConfigureAwait(false);
        status("Generating Edge speech…");
        var root = Path.Combine(Path.GetTempPath(), "SharpVoice-speech-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); var file = Path.Combine(root, "answer.mp3");
        try
        {
            await SynthesizeAsync(executable, text, voice, file, ct, privatePython: true).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested(); status("Reading with Edge voice…");
            await Task.Run(() => Play(file, ct), ct).ConfigureAwait(false);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
    internal static async Task SynthesizeAsync(string executable, string text, string voice, string file, CancellationToken ct, bool privatePython = false)
    {
        ct.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(45));
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false), WorkingDirectory = Path.GetDirectoryName(file)! };
        if (privatePython)
        {
            ConfigureClient(start, file);
        }
        foreach (var arg in new[] { "--file", "-", "--voice", voice, "--write-media", "-", "--no-progress" }) start.ArgumentList.Add(arg);
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        using var child = new Process { StartInfo = start };
        if (!child.Start()) throw new InvalidOperationException("Edge speech helper could not start.");
        using var cancel = deadline.Token.Register(() => { try { if (!child.HasExited) child.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } });
        async Task Write()
        { try { await child.StandardInput.WriteAsync(text.AsMemory(), deadline.Token).ConfigureAwait(false); child.StandardInput.Close(); } catch { deadline.Cancel(); throw; } }
        var audioBytes = 0;
        var errors = new StringBuilder();
        async Task ReadAudio()
        {
            try
            {
                await using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, true);
                var bytes = new byte[8192]; var total = 0; int length;
                while ((length = await child.StandardOutput.BaseStream.ReadAsync(bytes, deadline.Token).ConfigureAwait(false)) != 0)
                {
                    total += length; if (total > 8_000_000) throw new InvalidDataException("Edge audio exceeded its limit.");
                    await output.WriteAsync(bytes.AsMemory(0, length), deadline.Token).ConfigureAwait(false);
                }
                audioBytes = total; // Wait for stderr to finish before classifying empty audio.
            }
            catch { deadline.Cancel(); throw; }
        }
        async Task Drain()
        { try { var chars = new char[2048]; var total = 0; int n; while ((n = await child.StandardError.ReadAsync(chars, deadline.Token).ConfigureAwait(false)) != 0) { total += n; if (total > 131072) throw new InvalidDataException("Excessive Edge diagnostics."); errors.Append(chars, 0, n); } } catch { deadline.Cancel(); throw; } }
        var tasks = new[] { Write(), ReadAudio(), Drain(), child.WaitForExitAsync(deadline.Token) };
        try
        {
            await Task.WhenAll(tasks).WaitAsync(deadline.Token).ConfigureAwait(false); ct.ThrowIfCancellationRequested();
            if (child.ExitCode != 0 || audioBytes < 32) throw new EdgeSpeechFailure(Classify(errors.ToString(), child.ExitCode));
        }
        catch (EdgeSpeechFailure) { throw; }
        catch
        {
            var timedOut = deadline.IsCancellationRequested && !tasks.Any(t => t.IsFaulted);
            deadline.Cancel();
            // The token-bound wait may already be cancelled while Kill is still
            // completing. Reap the owned child before removing its working directory.
            try { await child.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); } catch (Exception) { }
            try { await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); } catch (Exception) { }
            ct.ThrowIfCancellationRequested(); throw new EdgeSpeechFailure(timedOut ? "timeout" : "audio transfer");
        }
    }
    // Only fixed labels reach the UI. Never show the helper trace, URLs or input.
    internal static string Classify(string error, int code)
    {
        if (error.Contains("CERTIFICATE_VERIFY_FAILED") || error.Contains("CertificateError")) return "certificate error";
        if (error.Contains("403,")) return "access denied (403)";
        if (error.Contains("429,")) return "rate limited (429)";
        if (error.Contains("ConnectionClosedBeforeAudio")) return "connection closed";
        if (error.Contains("IncompleteAudio")) return "incomplete audio";
        if (error.Contains("NoAudioReceived") || code == 0) return "no audio";
        if (error.Contains("TimeoutError")) return "timeout";
        if (error.Contains("ClientConnector") || error.Contains("ClientProxy")) return "connection failed";
        if (error.Contains("ImportError") || error.Contains("ModuleNotFoundError")) return "runtime import";
        return "helper error " + code;
    }
    internal static void ConfigureClient(ProcessStartInfo start, string file)
    {
        ConfigureInterpreter(start, file);
        // Add the OS trust store to the client's bundled roots. Keep TLS and hostname checks enabled.
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("from edge_tts.network import SSL_CTX; SSL_CTX.load_default_certs(); from edge_tts.cli import main; main()");
    }
    internal static void ConfigureInterpreter(ProcessStartInfo start, string audioFile)
    {
        // -I ignores PYTHON* environment settings. Force UTF-8 for redirected stdin,
        // and avoid using mutable cached bytecode beside the verified source files.
        foreach (var arg in new[] { "-I", "-B", "-X", "utf8", "-X", "pycache_prefix=" + Path.Combine(Path.GetDirectoryName(audioFile)!, "bytecode") })
            start.ArgumentList.Add(arg);
    }
    private static void Play(string file, CancellationToken ct)
    {
        var alias = "sv" + Guid.NewGuid().ToString("N");
        void Command(string command) { if (mciSendStringW(command, null, 0, 0) != 0) throw new EdgeSpeechFailure("MP3 playback"); }
        try
        {
            ct.ThrowIfCancellationRequested(); Command($"open \"{file}\" type mpegvideo alias {alias}"); Command("play " + alias);
            var state = new StringBuilder(64);
            while (true)
            {
                ct.ThrowIfCancellationRequested(); state.Clear();
                if (mciSendStringW("status " + alias + " mode", state, 64, 0) != 0) throw new EdgeSpeechFailure("MP3 playback");
                if (state.ToString().Equals("stopped", StringComparison.OrdinalIgnoreCase)) break;
                Thread.Sleep(30);
            }
        }
        finally { _ = mciSendStringW("stop " + alias, null, 0, 0); _ = mciSendStringW("close " + alias, null, 0, 0); }
    }
    // StringBuilder marshalling is supported by the runtime P/Invoke stub in Native AOT.
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern uint mciSendStringW(string command, StringBuilder? result, uint length, nint callback);
}
