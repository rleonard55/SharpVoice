"""Compare offline SharpVoice replays. No transcripts are printed or uploaded."""
import csv
import math
import re
import statistics
import sys


def words(text):
    return re.findall(r"[a-z0-9]+(?:'[a-z0-9]+)*", text.lower().replace("’", "'"))


def distance(reference, hypothesis):
    row = list(range(len(hypothesis) + 1))
    for i, word in enumerate(reference, 1):
        previous, row = row, [i]
        for j, guess in enumerate(hypothesis, 1):
            row.append(min(row[-1] + 1, previous[j] + 1, previous[j-1] + (word != guess)))
    return row[-1]


def load(path, header):
    with open(path, encoding="utf-8-sig") as stream:
        rows = list(csv.DictReader(stream, fieldnames=header, delimiter="\t", quoting=csv.QUOTE_NONE))
    data = {row["id"]: row for row in rows}
    if not data or len(rows) != len(data):
        raise ValueError("Duplicate or missing replay IDs")
    return data


def main(ref, before, after):
    refs = load(ref, ["id", "text"])
    a, b = load(before, None), load(after, None)
    if a.keys() != b.keys() or a.keys() != refs.keys():
        raise ValueError("Replay and reference IDs must agree")
    denominator = sum(len(words(row["text"])) for row in refs.values())
    for name, rows in (("before", a), ("after", b)):
        times = sorted(float(row["decode_ms"]) for row in rows.values())
        errors = sum(distance(words(refs[key]["text"]), words(row["text"])) for key, row in rows.items())
        print(f"{name}: {errors}/{denominator} errors, WER {errors/denominator:.2%}, "
              f"decode p50 {statistics.median(times):.1f} ms, p95 {times[math.ceil(len(times)*.95)-1]:.1f} ms")
    changed = False
    for field in ("frames", "audio_sha256", "text"):
        mismatches = [key for key in a if a[key][field] != b[key][field]]
        print(f"{field}: {len(mismatches)} of {len(a)} changed")
        changed |= bool(mismatches)
    return int(changed)


if __name__ == "__main__":
    if len(sys.argv) != 4:
        sys.exit("Usage: compare-replays.py references.tsv before.tsv after.tsv")
    sys.exit(main(*sys.argv[1:]))
