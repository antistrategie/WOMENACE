"""Charts a song for the rhythm game with ensomi, one osu!mania 4K file for each pace.

    <ensomi's python> scripts/rhythm/make_charts.py --model ~/ensomi-r2 --audio song.flac \
        --tempo -0.5:175 --title "What Am I Fighting For" --artist "AKINO with bless4" --pace steady --out charts/

It runs in ensomi's own environment (https://github.com/ensomi-labs/ensomi-model, with the released
model from https://huggingface.co/sed-i/ensomi-r2), and import_osu.py turns what it writes into a
song. A song has one chart, so --pace names the pace it wants, and leaving it out makes them all to
choose from. A normal song is made at the pace "quick", and --star says how hard: 2.3 comes to about 6
notes a second and 3.2 to about 10, and the busier the song, the more.

ensomi learned from charts of two stars and up, and its easiest is far too fast for someone new to
rhythm games: about as fast as what osu! players call Hard. Its model of when notes fall takes a
workload as well as a star, so every pace but the fastest asks for less than two stars gives. That
stops helping at about three notes a second, so the two slowest keep only the notes that fall on a
beat and leave out some of a long run of them. The faster of the two has a note between two beats
now and then. ensomi then puts what is left into lanes.

ensomi is given the song's tempo and first beat instead of finding them itself, because it misreads
the tempo of a busy song in places and every note there comes out off the beat. tempo.py says how a
song that changes tempo is given.

Each is made a few times over. The one with the least that is awkward for its notes is kept, and what
is still awkward in it is made plain (see "simplify").
"""

import argparse
import json
import os
import pathlib
import sys
import tempfile
import zipfile

import numpy as np

import tempo as tempos

LANES = 4
SEEDS = 6
# The most notes in a row on every beat at a slow pace.
LONGEST_RUN = 3
# The least time from one note between two beats to the next, in beats, at the pace that has them.
HALVES_APART = 2
# How far from a beat a note may be and still count as on it, in beats.
ON_BEAT = 0.12
# The parts of a beat a note may fall on, and how far from one it may be, in milliseconds. In a burst
# ensomi also writes notes that are on none of them, and there is seldom a sound under those.
DIVISIONS = (4, 3, 8, 6)
OFF_BEAT = 10
# How far before the beat ensomi expects its beat lines, in milliseconds. The charts it learned from
# sit that early, and import_osu.py moves the finished chart back.
EARLY = 20
# Two notes in a lane closer than this, in beats, are a fast repeat at every pace that names no other.
FAST_REPEAT = 0.7
# The least time from one press to the next, in milliseconds. ensomi writes 32nds in a busy song, which
# come faster than hands can follow, and this leaves the 16ths of any song up to 200 beats a minute.
CLOSEST = 74
# The least share of a chart's notes that are holds. ensomi leaves them out of some altogether.
LEAST_HELD = 0.05

# What each pace asks ensomi for: a star, or a workload (the log of ensomi's W_H a second), with how
# many notes a moment should have and the share of lanes held. Keep is which of its notes stay,
# shortest is the shortest hold, in beats, and repeat is a fast repeat in milliseconds, for hands that
# are used to them. At 125 beats a minute they come to about 1.5, 2.5, 4.5 and
# 7 notes a second.
PACES = {
    "slow": dict(request=0.6, heads=0.9, held=0.05, keep="beats", shortest=1.0),
    "gentle": dict(request=0.6, heads=1.0, held=0.2, keep="halves", shortest=1.0),
    "steady": dict(request=0.6, heads=1.05, held=0.06, keep="all", shortest=0.5),
    "quick": dict(star=2.5, keep="all", shortest=0.5, repeat=170),
}


def load(model):
    os.environ["TORCH_FORCE_WEIGHTS_ONLY_LOAD"] = "1"
    import torch
    # The model files are read as plain data, so nothing in them can run.
    kinds = [type(np.dtype(kind)) for kind in "f2 f4 f8 i1 i2 i4 i8 u1 u2 u4 u8 ?".split()]
    torch.serialization.add_safe_globals(
        [np.core.multiarray._reconstruct, np.core.multiarray.scalar, np.ndarray, np.dtype] + kinds)
    torch.set_num_threads(max(1, (os.cpu_count() or 2) // 4))
    from ensomi_model.system.make import System
    return System.load(json.loads((model / "system.json").read_text()), model)


def listen(system, audio, tempo):
    """What ensomi hears in the song, on the song's measured beat."""
    from ensomi_model.audio_rows import grid as grids
    prepared = system.rows.prepare(str(audio))
    # ensomi takes a tempo near a whole number to be that number, which is wrong for one that was measured:
    # at 148.25 beats a minute its notes would be a 16th off the music every minute.
    grids.BPM_ROUNDING = 0
    grid, seg = grids.corrected_grid(
        [(at - EARLY + grids.LAG_MS, 60000 / bpm) for at, bpm in zip(tempo.at, tempo.bpm)], prepared["song_ms"])
    return dict(prepared, grid=grid, seg=seg)


def in_beats(times, tempo):
    """Times as beats of the song. ensomi's sit a little early as a whole, which is taken out."""
    at = tempo.beats(times)
    return at - np.median((at * 4 + 0.5) % 1 - 0.5) / 4


def on_the_beat(times, tempo, halves):
    """The notes that fall on a beat. With halves, also some that fall between two."""
    kept, last, run, half = [], None, 0, -HALVES_APART
    for time, at in zip(times, in_beats(times, tempo)):
        whole = round(at)
        if abs(at - whole) > ON_BEAT:
            if halves and abs(at - np.floor(at) - 0.5) <= ON_BEAT and at - half >= HALVES_APART - ON_BEAT:
                half = at
                kept.append(time)
            continue
        follows = last is not None and whole == last + 1
        # The first and third beats of a bar are the ones that stay.
        if follows and run >= LONGEST_RUN and whole % 2 == 1:
            continue
        run = run + 1 if follows else 1
        last = whole
        kept.append(time)
    return np.array(kept)


def read_objects(text):
    head, _, body = text.partition("[HitObjects]\n")
    notes = []
    for line in body.strip().split("\n"):
        cells = line.split(",")
        start = int(cells[2])
        notes.append([start, min(LANES - 1, int(float(cells[0]) * LANES / 512)),
                      int(cells[5].split(":")[0]) if int(cells[3]) & 128 else start])
    return head, sorted(notes)


def write_objects(head, notes):
    lines = [f"{lane * 128 + 64},192,{start},{128 if end > start else 1},0,"
             + (f"{end}:0:0:0:0:" if end > start else "0:0:0:0:") for start, lane, end in sorted(notes)]
    return head + "[HitObjects]\n" + "\n".join(lines) + "\n"


def fast_repeat(pace, tempo, time):
    """Two notes in a lane closer than this are a fast repeat for one finger, in milliseconds."""
    return PACES[pace].get("repeat", FAST_REPEAT * tempo.each(time))


def simplify(notes, pace, tempo):
    """Never more than two notes at once nor two presses too close to tell apart, none that is off the
    beat, and at a slow pace two only on a strong beat and nothing to press during a hold. Short holds
    are taps, and a fast repeat goes to the next lane that is free."""
    each = tempo.each
    notes = [note for note, at in zip(notes, in_beats([n[0] for n in notes], tempo))
             if min(abs(at - round(at * parts) / parts) for parts in DIVISIONS) * each(note[0]) <= OFF_BEAT]
    slow = PACES[pace]["keep"] != "all"
    strong = {start for (start, _, _), at in zip(notes, in_beats([n[0] for n in notes], tempo))
              if abs(at - round(at)) <= ON_BEAT and round(at) % 2 == 0}
    kept = []
    # Of two that are too close, the one on a 16th stays.
    moments = []
    fine = {start: abs((at * 4 + 0.5) % 1 - 0.5) > 0.25
            for (start, _, _), at in zip(notes, in_beats([n[0] for n in notes], tempo))}
    for start in sorted(fine):
        if moments and start - moments[-1] < CLOSEST:
            if fine[start] or not fine[moments[-1]]:
                continue
            moments.pop()
        moments.append(start)
    for start in moments:
        together = [n for n in notes if n[0] == start]
        kept += together[:2 if not slow or start in strong else 1]
    if slow:
        for note in kept:
            inside = [start for start, _, _ in kept if note[0] < start <= note[2] + each(note[2]) / 4]
            if inside:
                note[2] = max(note[0], int(min(inside) - each(note[2]) / 2))
    for note in kept:
        if note[2] - note[0] < PACES[pace]["shortest"] * each(note[0]) * 0.98:
            note[2] = note[0]
    for i, note in enumerate(kept):
        fast = fast_repeat(pace, tempo, note[0])

        def clash(lane):
            return any(other[1] == lane and other[0] - fast < note[2] and note[0] < other[2] + fast
                       for j, other in enumerate(kept) if j != i)
        if any(other[1] == note[1] and 0 < note[0] - other[2] < fast for other in kept[max(0, i - 8):i]):
            free = [lane for lane in range(LANES) if not clash(lane)]
            if free:
                note[1] = min(free, key=lambda lane: abs(lane - note[1]))
    return kept


def awkward(notes, pace, tempo):
    """What makes a chart hard for its number of notes: fast repeats, more than one note at once, and
    notes to press while another is held. A chart with next to no holds is dull, and counts as badly."""
    ends, repeats, during, last = {}, 0, 0, None
    for start, lane, end in notes:
        repeats += lane in ends and start - ends[lane] < fast_repeat(pace, tempo, start)
        during += any(other != lane and until > start + 60 for other, until in ends.items())
        ends[lane] = end
    together = len(notes) - len({n[0] for n in notes})
    lanes = np.bincount([n[1] for n in notes], minlength=LANES)
    dull = sum(end > start for start, _, end in notes) < LEAST_HELD * len(notes)
    return (3 * repeats + together + during + lanes.max() - lanes.min()) / len(notes) + dull


def chart(system, prepared, pace, seed, args, tempo):
    facts = PACES[pace]
    heads, predict = system.rows.heads, system.prior.predict
    try:
        if "request" in facts:
            def fewer(prepared, *, star=None, **rest):
                rows = heads(prepared, request=facts["request"], **rest)
                if facts["keep"] != "all":
                    rows["head_ms"] = on_the_beat(rows["head_ms"], tempo, facts["keep"] == "halves")
                    rows["K"] = len(rows["head_ms"])
                return rows
            system.rows.heads = fewer
            system.prior.predict = lambda *given: dict(predict(*given), heads=facts["heads"], held=facts["held"])
        with tempfile.TemporaryDirectory() as folder:
            path = pathlib.Path(folder) / f"{pace}.osz"
            star = (args.star or facts["star"]) if "star" in facts else 2.0
            system.make(str(args.audio), star, path, seed=seed, name=pace, title=args.title, artist=args.artist,
                        prepared=prepared, **({"difficulty_q": "off"} if "request" in facts else {}))
            with zipfile.ZipFile(path) as bundle:
                return bundle.read("generated.osu").decode()
    finally:
        system.rows.heads, system.prior.predict = heads, predict


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--model", required=True, type=pathlib.Path, help="the folder ensomi-r2 was downloaded to")
    parser.add_argument("--audio", required=True, type=pathlib.Path)
    tempos.add_argument(parser)
    parser.add_argument("--title", required=True)
    parser.add_argument("--artist", required=True)
    parser.add_argument("--pace", action="append", choices=list(PACES))
    parser.add_argument("--star", type=float, help="how hard the quick pace is, 2.5 without it")
    parser.add_argument("--out", required=True, type=pathlib.Path)
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)

    tempo = tempos.Tempo(args.tempo)
    system = load(args.model)
    prepared = listen(system, args.audio, tempo)
    for pace in args.pace or PACES:
        tries = []
        for seed in range(SEEDS):
            head, notes = read_objects(chart(system, prepared, pace, seed, args, tempo))
            notes = simplify(notes, pace, tempo)
            tries.append((awkward(notes, pace, tempo), seed, write_objects(head, notes)))
        print(f"{pace}: " + ", ".join(f"seed {seed} {cost:.2f}" for cost, seed, _ in tries), file=sys.stderr)
        text = min(tries)[2]
        (args.out / f"{pace}.osu").write_text(text, encoding="utf-8")
        print(f"{pace}: {len(read_objects(text)[1])} notes")


if __name__ == "__main__":
    main()
