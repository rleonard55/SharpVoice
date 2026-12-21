"""Optional test fixtures, no user audio. Run on Linux with espeakng-loader 0.2.4, numpy 2.5.5 and soxr 1.2.0."""
import ctypes as c
from pathlib import Path
import sys
import espeakng_loader
import numpy as np
import soxr

phrases = [
    "Do not close the incident.",
    "Please change priority three to priority two.",
    "There are zero active alerts.",
    "Check the C M D B before running the report.",
    "Use GlideRecord to query ServiceNow.",
    "It is one point five, not fifteen.",
    "Move the update set to test.|Do not deploy to production.",
    "The meeting is on Tuesday.|Sorry, I meant Thursday.",
]
folder = Path(sys.argv[1])
folder.mkdir(exist_ok=False)
engine = espeakng_loader.load_library()
rate = engine.espeak_Initialize(2, 0, espeakng_loader.get_data_path().encode(), 0)
if rate <= 0:
    raise RuntimeError("Unable to initialize eSpeak")
chunks = []


@c.CFUNCTYPE(c.c_int, c.POINTER(c.c_short), c.c_int, c.c_void_p)
def receive(data, count, _):
    if data and count:
        chunks.append(np.ctypeslib.as_array(data, shape=(count,)).copy())
    return 0


def synthesize(text):
    chunks.clear()
    raw = text.encode() + b"\0"
    if engine.espeak_Synth(raw, len(raw), 0, 1, 0, 1, None, None):
        raise RuntimeError("Unable to synthesize test input")
    return np.concatenate(chunks).astype(np.float32) / 32768


engine.espeak_SetSynthCallback(receive)
rng = np.random.default_rng(12345)
with (folder / "references.tsv").open("w", encoding="utf-8") as refs:
    for voice in ["en-us", "en"]:
        if engine.espeak_SetVoiceByName(voice.encode()):
            raise RuntimeError("Requested voice unavailable")
        for i, sentence in enumerate(phrases):
            parts = [synthesize(part) for part in sentence.split("|")]
            if len(parts) > 1:
                parts.insert(1, np.zeros(rate, dtype=np.float32))
            speech = soxr.resample(np.concatenate(parts), rate, 16000)
            # Pair each clean utterance with the same audio plus 15 dB SNR white noise.
            noise = rng.normal(0, np.sqrt(np.mean(speech ** 2)) / 10**(15/20), len(speech))
            for tag, data in [("clean", speech), ("noisy", speech + noise)]:
                key = f"{voice}-{i:02d}-{tag}"
                (np.clip(data, -1, 1) * 32767).round().astype("<i2").tofile(folder / (key + ".pcm"))
                print(key, sentence.replace("|", " "), sep="\t", file=refs)
engine.espeak_Terminate()
