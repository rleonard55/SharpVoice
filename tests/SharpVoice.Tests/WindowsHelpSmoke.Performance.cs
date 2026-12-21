using System.Diagnostics;
using System.Text;
using SharpVoice.App;
using SharpVoice.Core;
using SharpVoice.Platform.Windows;
using SharpVoice.Refiner.Auth;
using SharpVoice.UI;

internal static partial class WindowsHelpSmoke
{
    // This file is compiled unchanged against both revisions. No hardware, paste or live provider.
    public static void RunPipeline(string models, string wav, string output)
    {
        var isolated = CreateDesktopW("SharpVoicePerf" + Guid.NewGuid().ToString("N"), 0, 0, 0, 0x10000000, 0);
        if (isolated == 0) throw new Exception("Cannot create isolated desktop.");
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (SetThreadDesktop(isolated) == 0) throw new Exception("Cannot enter isolated desktop.");
                MeasurePipeline(models, wav, output);
            }
            catch (Exception ex) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex); }
        });
        thread.Start(); thread.Join(); CloseDesktop(isolated); failure?.Throw();
    }

    private static void MeasurePipeline(string models, string wav, string output)
    {
        using var file = File.OpenRead(wav);
        using var reader = new BinaryReader(file);
        file.Position = 12;
        float[] samples = [];
        while (file.Position + 8 <= file.Length)
        {
            var chunk = Encoding.ASCII.GetString(reader.ReadBytes(4));
            var n = reader.ReadUInt32();
            var end = file.Position + n + (n & 1);
            if (chunk == "data")
            {
                samples = new float[n / 2];
                for (int i = 0; i < samples.Length; i++) samples[i] = reader.ReadInt16() / 32768f;
            }
            file.Position = end;
        }
        if (samples.Length < 176000) throw new InvalidDataException("Expected 11s mono 16kHz PCM16 JFK sample.");
        var temp = Directory.CreateTempSubdirectory("sv-performance-");
        try
        {
            var config = new AppConfig { Backend = "none", MicrophoneActivation = "on_hotkey", LiveTranscription = true,
                SetupFinished = true, SpeechModel = "tiny.en-q5_1", Language = "en", Injection = "clipboard", PasteDelayMs = 100 };
            using var http = new HttpClient(new RejectNetwork());
            using var auth = new ChatGptAuthManager(http);
            var init = Stopwatch.StartNew();
            using var desktop = new NativeDesktop(config);
            desktop.Initialize(false, false, audioFeedback: false);
            using var process = Process.GetCurrentProcess();
            Console.WriteLine($"PIPELINE {output} init_ms={init.ElapsedMilliseconds} private_mib={process.PrivateMemorySize64 / 1048576d:F2}");
            using var drivers = new MicrophoneActivationChecks.Drivers();
            var elapsed = new Stopwatch();
            var lines = new List<string>();
            long dispatch = 0;
            int pause = 0;
            var env = new VoiceEnvironment
            {
                CreateRecorder = settings => {
                    var recorder = drivers.Recorder(false, settings.MaxRecordingSeconds);
                    recorder.Configure(settings.NoiseGateDb, false);
                    return recorder;
                },
                CaptureTarget = () => new(1, (uint)(Environment.ProcessId + 1), 1, "notepad"),
                CaptureSelection = (_, _) => Task.FromResult<SelectionSnapshot?>(null),
                Insert = async (text, _, _, delay, token, _) => {
                    pause = delay;
                    if (delay > 0) await Task.Delay(delay, token);
                    dispatch = elapsed.ElapsedMilliseconds;
                    lines.Add(text);
                },
                ModelDirectory = models, EditorIntegration = false, HistoryPath = Path.Combine(temp.FullName, "history.bin")
            };
            using var app = new SharpVoiceApp(config, desktop, http, auth, env);
            app.Start(null); Wait(app.Preparation, 30); Until(() => app.IsMicrophoneReady && app.UpdateIdle, 10);
            for (var round = 0; round < 3; round++)
            foreach (int seconds in new[] { 3, 6, 11 })
            {
                var count = lines.Count;
                var opening = Stopwatch.StartNew();
                desktop.VoicePressed!(VoiceMode.Dictation);
                var next = drivers.Next(); Wait(next, 5);
                var driver = next.Result;
                Wait(driver.Started.Task, 5); Pump();
                var ready = opening.ElapsedMilliseconds;
                var pace = Stopwatch.StartNew();
                for (int i = 0; i < seconds * 4; ++i)
                {
                    int due = 250 * (i + 1) - (int)pace.ElapsedMilliseconds;
                    if (due > 0) Wait(Task.Delay(due), 2);
                    Wait(driver.Emit(samples[(4000 * i)..(4000 * i + 4000)]), 3);
                }
                // Preserve the final word, then deliver the normal post-roll after release.
                for (int i = 0; i < 4; ++i) { Wait(Task.Delay(50), 2); Wait(driver.Emit(new float[800]), 3); }
                elapsed.Restart(); desktop.Released!();
                Wait(Task.Delay(50), 2); Wait(driver.Emit(new float[800]), 3);
                Until(() => app.UpdateIdle, 30);
                if (lines.Count != count + 1 || string.IsNullOrWhiteSpace(lines[^1])) throw new Exception("Missing or duplicate insertion.");
                process.Refresh();
                Console.WriteLine($"PIPELINE {output} round={round} seconds={seconds} ready_ms={ready} dispatch_ms={dispatch} sleep_ms={pause} private_mib={process.PrivateMemorySize64 / 1048576d:F2}");
            }
            File.WriteAllLines(output, lines);
        }
        finally { temp.Delete(true); }
    }
}
