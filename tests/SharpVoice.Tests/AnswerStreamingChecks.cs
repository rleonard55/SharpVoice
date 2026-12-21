using System.Diagnostics;
using System.Net;
using System.Text;
using SharpVoice.Core;
using SharpVoice.Refiner;
using SharpVoice.Refiner.Auth;

// A fixed inter-event gap isolates application latency from a remote model.
internal static class AnswerStreamingChecks
{
    private sealed class Session : IChatGptSessionProvider
    {
        public Task<ChatGptSession> GetSessionAsync(CancellationToken ct) =>
            Task.FromResult(new ChatGptSession("fixture", "", "", DateTimeOffset.UtcNow.AddHours(1)));
    }
    private sealed class Handler(Parts parts) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var content = new StreamContent(parts);
            content.Headers.ContentType = new("text/event-stream");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
    private sealed class Parts : MemoryStream
    {
        private const string First = "data: {\"type\":\"response.output_text.delta\",\"delta\":\"{\\\"route\\\":\\\"answer\\\",\\\"text\\\":\\\"The first\"}\n\n";
        private const string Last = "data: {\"type\":\"response.output_text.delta\",\"delta\":\" sentence.\\\"}\"}\n\ndata: {\"type\":\"response.completed\"}\n\n";
        public readonly Stopwatch Clock = new();
        private int reads;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (++reads == 1) Clock.Start();
            else if (reads == 2) await Task.Delay(350, token);
            else return 0;
            return Encoding.UTF8.GetBytes(reads == 1 ? First : Last, buffer.Span);
        }
    }
    public static async Task Run()
    {
        using var stream = new Parts();
        using var http = new HttpClient(new Handler(stream));
        using var refiner = new UnifiedRefiner(http, new Session());
        var config = new AppConfig { Backend = "chatgpt_oauth", RefinementModel = "fixture", SmartAsk = true };
        long? first = null;
        void Preview(string chunk)
        {
            if (first is null && chunk != "The first") throw new Exception("Expected the first partial answer.");
            first ??= stream.Clock.ElapsedMilliseconds;
        }
        var result = await new SmartAskRefiner(refiner).GenerateAsync("What?", null, "notepad", config, default, preview: Preview);
        var complete = stream.Clock.ElapsedMilliseconds;
        Console.WriteLine($"ANSWER first_ms={first ?? complete} complete_ms={complete} preview={first.HasValue}");
        if (first is null || first >= complete || result != new SmartAskResult("answer", "The first sentence."))
            throw new Exception("Answer stream did not preview before completion or changed the result.");
    }
}
