# SharpVoice latency and accuracy checks

21 December 2026 • [Original code](https://github.com/rleonard55/SharpVoice/tree/af3706348c813feda3b16cfe1d13d0d2930c7c20) • [Candidate](https://github.com/rleonard55/SharpVoice/tree/84583a0442ca7a6e70ffde04f882380d5c0cfda3) • [Windows checks](https://github.com/rleonard55/SharpVoice/actions/runs/50882280107)

## What changed

| Area | Behavior |
| --- | --- |
| Speech | Show the waveform immediately. Start drafts at three seconds, skip repeated silence and reconcile recent words at pauses. Keep the full recording for the final decision. |
| Cleanup | Instant applies deterministic rules locally. Smart uses a short prompt for standard prose. Advanced keeps the existing prompt. |
| Q&A | Preview route-first answers and follow-ups on providers that stream. Require a completed response before speech, history or insertion. Optional Windows voice bypasses Edge. |
| Model lifetime | Keep Whisper available during bursts, then free it after two idle minutes on the ordinary path. Silent or canceled preloads are eligible after two seconds. Local AI reuses weights for one minute with fresh per-request contexts. |
| Startup | Create settings controls and icons when settings open. Load only the requested verified native runtime and shared dependencies. The executable still includes all runtimes. |
| Background work | Stop wake checks when the detector is inactive. Run editor focus and timeout checks during handoffs and sessions. Schedule idle cleanup and update checks when due. |
| Recording and insertion | Rent a 1 MiB initial block for ordinary 120-second capture. Join longer recordings off the capture thread. Release PCM before AI work. Count elapsed processing toward clipboard delay and retain Fixed timing as a compatibility option. |

## Windows results

| Measure | Original | Candidate | Change |
| --- | ---: | ---: | ---: |
| Release through insertion dispatch, median | 876 ms | 721 ms | −17.7% |
| Median for 3 seconds of speech | 861 ms | 703 ms | −18.4% |
| Median for 6 seconds of speech | 876 ms | 842 ms | −3.9% |
| Median for 11 seconds of speech | 1198 ms | 721 ms | −39.8% |
| Longest observed dispatch | 1301 ms | 854 ms | −34.4% |
| Desktop initialization, one observation | 126 ms | 23 ms | −81.7% |
| Private bytes after a turn, median | 92.93 MiB | 64.46 MiB | −30.6% |

All nine candidate turns dispatched within 854 ms and produced identical insertion text to the original, once per turn. The configured clipboard wait fell from 100 ms to zero because processing had already covered the required interval. The [earlier paired check](https://github.com/rleonard55/SharpVoice/actions/runs/50881322253) measured 1,642 → 1,495 ms median on a different runner and an earlier candidate. Runner speed matters. Neither result guarantees subsecond performance on a particular device.

The final Windows job passed all 220 automated checks and the additional desktop, playback and insertion tests. On Linux, 219 of 220 passed. The Windows login registration test requires Windows and passed there. The tests did not establish a percentage reduction in idle CPU or measure a physical microphone.

The same Windows Server 2022 runner built both revisions in Release mode. Each process used a fresh isolated desktop, microphone-on-hotkey, Standard Tiny English Q5, live drafts, AI disabled and a 100 ms clipboard delay setting. Three rounds used 3, 6 and 11 seconds of the public JFK sample paced in 250 ms blocks, followed by 200 ms of silence before release and the normal 50 ms ending. Each job ran the original first. The tests invoke the real coordinator and Whisper with a simulated input driver and insertion adapter. The adapter honors the requested delay and records dispatch. The test never writes to another application.

Each revision had nine turns. Do not infer a population p95 from that sample. Initialization covers native desktop construction and initialization only. The logged ready_ms field includes an intentional message pump wait and is unsuitable for estimating physical microphone readiness. Private bytes after each turn include the test host, UI, managed runtime and native allocations. They are distinct from idle working set, peak memory and installation size. The test executable used managed .NET 10. The job also published Native AOT in the runner workspace.

## Speech accuracy

| Replay set | Inputs | Original WER | Candidate WER | Changed audio or output |
| --- | ---: | ---: | ---: | ---: |
| Clean English, one narrator | 73 | 126 / 1,150 (10.96%) | 126 / 1,150 (10.96%) | 0 |
| Synthetic technical speech, clean and noisy | 32 | 117 / 236 (49.58%) | 117 / 236 (49.58%) | 0 |

The Linux replay uses the same pinned Whisper Tiny English Q5 model on both builds, 16 kHz mono audio, 20 ms packets, a fixture gate of −90 dB and 50 ms of post-roll. Each clip goes through capture and full Standard recognition with live drafts off. The comparison fails if fixture IDs, sample counts, SHA-256 hashes of float samples or case-sensitive text differ after collapsing whitespace. WER sums edit distances on lowercase alphanumeric words with internal apostrophes, divided by total reference words. This simple scorer counts some equivalent forms, such as “two” and “2”, as different. The [replay results](replay-results.tsv) contain shared input and output hashes and individual timings without recordings.

On the clean set, median decode time went from 1,381.5 to 1,335.3 ms. P95 went from 2,150.0 to 2,154.1 ms. This is one sequential pass per revision on a shared Linux CPU host. The timings do not establish a consistent raw decoder speedup. Synthetic timings are retained for reproducibility only because the baseline overlapped compilation.

The first ordinary capture, including the test driver, allocated 8,390,920 managed bytes before and 1,051,032 after. Two natural recordings crossed the first block boundary. A separate test checked all 1,920,000 samples in a 120-second recording.

On eligible short releases after silence, SharpVoice can start a full-quality pass while awaiting the final 50 ms. It checks the predicted and captured audio byte for byte and discards a mismatch. The suite tests both a matching tail and a late sound, plus cancellation. Draft text never substitutes for final recognition. This leaves a full decode cost for long recordings. Fast stays optional. On the Windows six-second excerpt Fast ran in 340 ms median versus 779 ms in Standard, but the words differed.

**Limit of the accuracy result.** Both revisions sometimes dropped “not” and confused “CMDB” on synthesized speech. The synthetic stress test cannot predict how well the model will handle human dictation. No tests here establish performance for a specific user's accent, headset or environment. Confirm critical words, names, numbers, identifiers and final syllables with representative recordings before changing model or decoding defaults.

## Cleanup and answers

| Offline Qwen 2.5 0.5B Q4_K_M | First request | Second request | KV buffer | Compute buffer |
| --- | ---: | ---: | ---: | ---: |
| Original full prompt | 33.71 s | — | 192 MiB | 300.25 MiB |
| Advanced | 30.71 s | — | 48 MiB | 300.25 MiB |
| Smart | 4.91 s | 1.65 s | 24 MiB | 75.06 MiB |

These are individual Linux CPU observations using a preinstalled model. Native buffer reservations describe a single context and exclude other process memory. The original created and disposed an extra context. Full-prompt runs used the same instructions and returned “hello world this is a test” unchanged. The compact prompt returned “Hello, world! This is a test.” Both benchmarks force the model call even though short dictations can bypass AI. The compact prompt changes behavior and is opt-in. These timings do not establish semantic equivalence.

Instant preserved every normalized word across the 105 replay transcripts. A 105,000-call rules-only check measured 0.297 microseconds median and 2.419 microseconds p95. This excludes transcription, UI and insertion.

The simulated ChatGPT stream delivered a readable answer fragment and waited 350 ms before its final event. On Linux the original exposed the first text at 369 ms, on completion. The candidate exposed it at 3 ms and completed at 390 ms. The measurement starts with the first readable stream data and ends at the preview callback. It excludes provider wait, network, window painting and speech synthesis. A Windows UI smoke test checks that preview speech is blocked and final playback can be requested.

## Reproduce

The [Windows workflow](../../.github/workflows/voice-performance.yml) checks the pinned model and WAV hashes, builds the baseline with the same timing fixture, and fails on changed insertion text. Use the [test program](../../tests/SharpVoice.Tests/Program.cs) to run the individual checks.

For an offline replay use a folder of mono 16 kHz signed little-endian PCM16 files, each shorter than 119 seconds, plus references.tsv with one ID, a tab and the reference text per line. Use the filename stem for the ID. Supply only test recordings. The local replay output includes transcripts.

1. Use two worktrees. In the original, copy the candidate's ReplayBenchmark.cs into tests/SharpVoice.Tests and copy just the line containing --replay-benchmark into Program.cs after its imports. Keep product sources unchanged.
2. Run the Release test executable in each worktree with the arguments below. Use separate output files. Run the comparison from the candidate root.
3. For the answer check, use --answer-benchmark. To reproduce the original comparison, copy AnswerStreamingChecks.cs and its entry point into the original tests. Remove the preview callback argument, use a plain refiner variable for that older API, and check that no preview occurred. For offline AI use --embedded-smoke and --compact-cleanup-benchmark with the verified Qwen model installed.

```sh
SharpVoice.Tests --replay-benchmark ggml-tiny.en-q5_1.bin fixtures before.tsv
SharpVoice.Tests --replay-benchmark ggml-tiny.en-q5_1.bin fixtures after.tsv
python3 scripts/compare-replays.py fixtures/references.tsv before.tsv after.tsv
dotnet run --file docs/benchmarks/Instant.cs -- after.tsv
```

The clean sample came from [the LibriSpeech ASR dummy validation split](https://huggingface.co/datasets/hf-internal-testing/librispeech_asr_dummy/blob/main/clean/validation-00000-of-00001.parquet), file SHA-256 4e69a06fa5edc90921e5e7e39a7084881f8b3ed9c805c574f4f39c6fde27c603. Decode the embedded FLAC audio to int16 without resampling and use the id and text columns. For synthetic fixtures run [make-technical-fixtures.py](make-technical-fixtures.py) with a new destination directory. It produces eight phrases with two voices, both clean and with seeded 15 dB white noise. Those Python dependencies are for the optional fixture generator only.
