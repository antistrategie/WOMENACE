# /// script
# requires-python = ">=3.11"
# dependencies = ["numpy"]
# ///
"""Turns an osu!mania 4K chart into a song file for the rhythm game.

    uv run scripts/rhythm/import_osu.py --id what_am_i_fighting_for \
        --title "What Am I Fighting For" --artist "AKINO with bless4" --mapper beanpuppy \
        --audio song.flac --tempo -0.5:175 \
        --chart steady.osu --difficulty beginner

It writes code/Systems/Rhythm/Songs/<id>.txt, which the game embeds, and the music as
assets/audio/rhythm/<id>.ogg, and reports what it changed. The volume it writes brings every song to
the same loudness.

--difficulty is what the player is told, and how strong the song can make its dance.

Charts made by ensomi (make_charts.py) sit about 20 ms early, so the chart is moved as a whole onto the song's
beat, which --tempo gives (tempo.py says how, and how a song that changes tempo is given). Notes after the sound ends are
cut, and so is a note that lands on another in its lane. A hold too short to tell from a tap becomes
a tap. A stretch that is off the beat on its own is reported and left alone, because it means the
charting tool misread the song's tempo there and moving it would only hide that.

ensomi also writes triplets and other odd parts of a beat where the music has none. Notes that are not on
a 16th are moved onto the nearest one, unless more is heard to start where they are, as in a real triplet.
"""

import argparse
import pathlib
import re
import subprocess
import sys

import numpy as np

import tempo as tempos

REPO = pathlib.Path(__file__).resolve().parents[2]
SONGS = REPO / "code/Systems/Rhythm/Songs"
MUSIC = REPO / "assets/audio/rhythm"
DIFFICULTIES = ("beginner", "easy", "normal")
LANES = 4
# The parts of a beat charts are written in.
DIVISIONS = (4, 3, 8, 6)
# A hold shorter than this cannot be told from a tap, because it may be let go of 150 ms early.
SHORTEST_HOLD = 160
# The least time from one note's end to the next note in its lane.
LANE_GAP = 40
# A stretch is off the beat when this share of its notes is further than this from every division.
# Notes placed at random are, about half the time, and notes on the beat almost never.
STRETCH_SECONDS = 4
STRETCH_OFF = 10
STRETCH_SHARE = 0.2
# A 16th is as fine as most music goes. A note further than this from one is on an odd part of the beat, and
# such notes are judged together when they are no more than this many beats apart.
ODD = 2
ODD_APART = 2
# How much more has to start where odd notes are than on the 16ths beside them for them to stay.
ODD_HEARD = 1.25
# Notes in one lane closer than this are more than a finger can repeat with ease.
FAST_REPEAT = 170
# How loud every song is played, in LUFS, before the player's own volume. It is what streamed music is
# levelled to, and leaves the hit sounds a few decibels above the music they fall on.
LOUDNESS = -14


def read_notes(path):
    text = path.read_text(encoding="utf-8", errors="replace").replace("\r", "")
    head, _, body = text.partition("[HitObjects]\n")
    facts = dict(line.split(":", 1) for line in head.split("\n") if ":" in line)
    if int(facts.get("Mode", "0")) != 3 or round(float(facts["CircleSize"])) != LANES:
        sys.exit(f"{path}: not a four-lane osu!mania chart")
    notes = []
    for line in body.split("\n"):
        cells = line.split(",")
        if len(cells) < 5:
            continue
        lane = min(LANES - 1, int(float(cells[0]) * LANES / 512))
        start = float(cells[2])
        end = float(cells[5].split(":")[0]) if int(cells[3]) & 128 else start
        notes.append((start, lane, end))
    return sorted(notes)


def sound_end(audio):
    rate = 2000
    raw = subprocess.run(
        ["ffmpeg", "-v", "error", "-i", str(audio), "-ac", "1", "-ar", str(rate), "-f", "f32le", "-"],
        capture_output=True, check=True).stdout
    loud = np.flatnonzero(np.abs(np.frombuffer(raw, np.float32)) > 0.01)
    return loud[-1] * 1000 / rate + 100


def attacks(audio):
    """How much starts to sound at each millisecond of the music: the rise of its spectrum."""
    rate, hop, width, back = 16000, 16, 256, 8
    raw = subprocess.run(
        ["ffmpeg", "-v", "error", "-i", str(audio), "-ac", "1", "-ar", str(rate), "-f", "f32le", "-"],
        capture_output=True, check=True).stdout
    sound = np.pad(np.frombuffer(raw, np.float32), (width // 2, width))
    frames = np.lib.stride_tricks.sliding_window_view(sound, width)[::hop]
    rise, before = [], np.zeros((back, width // 2 + 1))
    for at in range(0, len(frames), 20000):
        level = np.concatenate([before, np.log1p(50 * np.abs(np.fft.rfft(frames[at:at + 20000] * np.hanning(width))))])
        rise.append(np.maximum(level[back:] - level[:-back], 0).sum(1))
        before = level[-back:]
    return np.concatenate(rise)


def onto_sixteenths(notes, tempo, rise):
    """The notes with the odd ones moved, and how many moved, were dropped for want of room, and stayed."""
    times = np.array(sorted({n[0] for n in notes}), float)
    off = tempo.off(times, 4)
    # The rise is at its highest about 3 ms after a sound starts.
    def heard(time):
        return rise[max(0, round(time) - 2):round(time) + 9].max(initial=0)
    to, stayed, run = {}, 0, []
    odd = np.flatnonzero(np.abs(off) > ODD)
    for i, at in enumerate(odd):
        run.append(at)
        if i + 1 < len(odd) and tempo.beats(times[odd[i + 1]]) - tempo.beats(times[at]) <= ODD_APART:
            continue
        if sum(heard(times[j]) for j in run) > ODD_HEARD * sum(heard(times[j] - off[j]) for j in run):
            stayed += len(run)
        else:
            to.update({int(times[j]): round(times[j] - off[j]) for j in run})
        run = []
    # The other notes stay where they are, and each of these goes in round them.
    out = [note for note in notes if note[0] not in to]
    dropped = 0
    for start, lane, end in notes:
        if start not in to:
            continue
        start, end = to[start], end + to[start] - start

        def free(lane, gap):
            return all(other != lane or until + gap <= start or begin >= end + gap for begin, other, until in out)
        near = sorted(range(LANES), key=lambda other: abs(other - lane))
        lanes = [other for other in near if free(other, FAST_REPEAT)] or [other for other in near if free(other, LANE_GAP)]
        if not lanes or sum(begin == start for begin, _, _ in out) >= 2:
            dropped += 1
            continue
        out.append((start, lanes[0], end))
    return sorted(out), len(to), dropped, stayed


def loudness(audio):
    report = subprocess.run(
        ["ffmpeg", "-hide_banner", "-nostats", "-i", str(audio), "-af", "ebur128", "-f", "null", "-"],
        capture_output=True, text=True, check=True).stderr
    return float(re.findall(r"I:\s+(-?[\d.]+) LUFS", report)[-1])


def convert(notes, tempo, end):
    shift = -float(np.median(tempo.off([n[0] for n in notes], DIVISIONS[0])))
    out, free = [], [-10**9] * LANES
    late = crowded = shortened = 0
    for start, lane, stop in notes:
        start, stop = round(start + shift), round(stop + shift)
        if start > end:
            late += 1
            continue
        if start < free[lane] + LANE_GAP:
            crowded += 1
            continue
        if stop > start and stop - start < SHORTEST_HOLD:
            stop = start
            shortened += 1
        free[lane] = stop
        out.append((start, lane, min(stop, round(end)) if stop > start else start))
    return out, shift, late, crowded, shortened


def stray_stretches(notes, tempo):
    """Where the notes leave the beat for a while, as [from, to, share of notes off it], in seconds."""
    times = np.array(sorted({n[0] for n in notes}), float)
    off = np.min([np.abs(tempo.off(times, d)) for d in DIVISIONS], axis=0)
    found = []
    for at in np.arange(0, times[-1] / 1000, STRETCH_SECONDS / 2):
        here = off[(times >= at * 1000) & (times < (at + STRETCH_SECONDS) * 1000)]
        share = float(np.mean(here > STRETCH_OFF)) if len(here) >= 6 else 0.0
        if share < STRETCH_SHARE:
            continue
        if found and found[-1][1] >= at:
            found[-1][1:] = [at + STRETCH_SECONDS, max(found[-1][2], share)]
        else:
            found.append([at, at + STRETCH_SECONDS, share])
    return found


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--id", required=True)
    parser.add_argument("--title", required=True)
    parser.add_argument("--artist", required=True)
    parser.add_argument("--mapper", required=True, help="who made the chart, for the song list")
    parser.add_argument("--audio", required=True, type=pathlib.Path)
    tempos.add_argument(parser)
    parser.add_argument("--chart", required=True, type=pathlib.Path)
    parser.add_argument("--difficulty", required=True, choices=DIFFICULTIES)
    parser.add_argument("--preview", type=float, default=0, help="where the song list plays it from, in milliseconds")
    parser.add_argument("--colour", default="ff5b1f", help="the colour of its bars on the stage's screen, as six hex digits")
    parser.add_argument("--out", type=pathlib.Path, help="write both files here instead of into the mod")
    args = parser.parse_args()

    tempo = tempos.Tempo(args.tempo)
    end = sound_end(args.audio)
    loud = loudness(args.audio)
    volume = min(1.0, 10 ** ((LOUDNESS - loud) / 20))
    print(f"{args.title}: sound ends at {end / 1000:.1f} s, {loud:.1f} LUFS, played at {volume:.2f}")
    lines = [f"title {args.title}", f"artist {args.artist}", f"mapper {args.mapper}", *tempo.lines(),
             f"volume {volume:.3f}", f"preview {args.preview:g}", f"colour {args.colour}"]
    notes, shift, late, crowded, shortened = convert(read_notes(args.chart), tempo, end)
    notes, odd, dropped, stayed = onto_sixteenths(notes, tempo, attacks(args.audio))
    lines += ["", f"chart {args.difficulty}"]
    lines += [f"{s} {lane} {e}" if e > s else f"{s} {lane}" for s, lane, e in notes]
    holds = sum(e > s for s, _, e in notes)
    print(f"  {len(notes)} notes, {holds} holds, moved {shift:+.1f} ms, cut {late} after the end"
          f" and {crowded} crowded, {shortened} short holds made taps")
    print(f"  {odd} moments moved onto the 16ths, {dropped} of their notes dropped for want of room, {stayed} moments left off them")
    for start, stop, share in stray_stretches(notes, tempo):
        print(f"    OFF THE BEAT from {start:.0f} s to {stop:.0f} s, up to {share:.0%} of the notes, check it by ear")
    songs, music = (args.out, args.out) if args.out else (SONGS, MUSIC)
    for folder in (songs, music):
        folder.mkdir(parents=True, exist_ok=True)
    (songs / f"{args.id}.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", str(args.audio), "-map", "0:a", "-map_metadata", "-1",
                    "-c:a", "libvorbis", "-q:a", "8", str(music / f"{args.id}.ogg")], check=True)


if __name__ == "__main__":
    main()
