"""Generate short PCM cues. Package branded icons with build-brand-icons.ps1."""
from pathlib import Path
import math
import struct
import sys
import wave

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src/SharpVoice.UI/Assets"
ASSETS.mkdir(parents=True, exist_ok=True)


# The four approved cues are reviewed recordings committed under Assets.
# Never synthesize replacements for them during a routine refresh.
if sys.argv[1:] not in ([], ["--only-follow-up-question"]):
    raise SystemExit("Only the follow-up question is generated. Restore approved recordings from Git.")


def chime(name, notes):
    rate = 44100
    samples = []
    for frequency, seconds in notes:
        for i in range(round(rate * seconds)):
            t = i / rate
            envelope = min(1, t / .004, (seconds - t) / .018)
            value = 0 if frequency == 0 else .12 * envelope * (math.sin(2 * math.pi * frequency * t) + .12 * math.sin(4 * math.pi * frequency * t))
            samples.append(round(value * 32767))
    with wave.open(str(ASSETS / f"{name}.wav"), "wb") as target:
        target.setnchannels(1)
        target.setsampwidth(2)
        target.setframerate(rate)
        target.writeframes(struct.pack(f"<{len(samples)}h", *samples))


chime("follow-up-question", ((784, .085), (0, .065), (1174.66, .12)))
print("Generated follow-up question. Approved cues and branded icons are preserved.")
