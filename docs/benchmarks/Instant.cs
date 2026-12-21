#:project ../../src/SharpVoice.Core/SharpVoice.Core.csproj
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SharpVoice.Core;

// Optional .NET 10 file-based test. Times the local rule function alone on replay outputs.
var texts = args.SelectMany(path => File.ReadLines(path).Skip(1)).Select(row => row.Split('\t')[4]).ToArray();
if (texts.Length == 0) throw new ArgumentException("Supply replay TSV files.");
string[] Words(string s) => Regex.Matches(s.ToLowerInvariant().Replace('’', '\''), "[a-z0-9]+(?:'[a-z0-9]+)*").Select(m => m.Value).ToArray();
foreach (var line in texts)
    if (!Words(line).SequenceEqual(Words(RefinementPolicy.Instant(line, "prose"))))
        throw new Exception("An Instant cleanup changed a word.");
var times = new long[texts.Length * 1000];
int checksum = 0;
for (int i = 0; i < times.Length; ++i)
{
    var text = texts[i % texts.Length];
    var start = Stopwatch.GetTimestamp();
    var value = RefinementPolicy.Instant(text, "prose");
    times[i] = Stopwatch.GetTimestamp() - start;
    checksum += value.Length;
}
Array.Sort(times);
double Micros(double p) => times[(int)Math.Ceiling(times.Length * p) - 1] * 1e6 / Stopwatch.Frequency;
Console.WriteLine($"Instant {texts.Length} transcripts, {times.Length} calls, {checksum} characters, p50={Micros(.50):F3} us p95={Micros(.95):F3} us");
