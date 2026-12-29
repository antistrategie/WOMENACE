"""A song's tempo, for the scripts that chart it.

It is written "ms:bpm", where a bar starts and the tempo from there on. A song that changes tempo has
one for each change, in order, and every one of them starts a bar of the tempo before it too. A song
that speeds up steadily has one a bar, and a stretch without a beat has the tempo that fits whole
bars into it. RhythmTempo reads the same in the game.
"""

import argparse

import numpy as np

BEATS_PER_BAR = 4
# How far a change may be from a bar line of the tempo before it, in beats.
OFF_THE_BAR = 0.02


class Tempo:
    def __init__(self, parts):
        self.at, self.bpm = np.array(parts, float).T
        self.first = [0.0]
        for i in range(1, len(self.at)):
            beats = (self.at[i] - self.at[i - 1]) * self.bpm[i - 1] / 60000
            whole = round(beats / BEATS_PER_BAR) * BEATS_PER_BAR
            if whole < BEATS_PER_BAR or abs(beats - whole) > OFF_THE_BAR:
                raise SystemExit(f"the tempo at {self.at[i]:g} ms comes {beats:.3f} beats after the one before, not on a bar line")
            self.first.append(self.first[-1] + whole)
        self.first = np.array(self.first)

    def part(self, times):
        return np.maximum(0, np.searchsorted(self.at, np.asarray(times, float), side="right") - 1)

    def beats(self, times):
        """Times in milliseconds as beats from the song's first bar."""
        part = self.part(times)
        return self.first[part] + (np.asarray(times, float) - self.at[part]) * self.bpm[part] / 60000

    def each(self, times):
        """How long a beat is at each time, in milliseconds."""
        return 60000 / self.bpm[self.part(times)]

    def off(self, times, division):
        """How far each time is from the nearest of a beat's equal parts, in milliseconds."""
        return ((self.beats(times) * division + 0.5) % 1 - 0.5) / division * self.each(times)

    def lines(self):
        return [f"tempo {at:.10g} {bpm:.10g}" for at, bpm in zip(self.at, self.bpm)]


def part(text):
    at, _, bpm = text.partition(":")
    try:
        return float(at), float(bpm)
    except ValueError:
        raise argparse.ArgumentTypeError(f"{text} is not ms:bpm") from None


def add_argument(parser):
    parser.add_argument("--tempo", required=True, action="append", type=part, metavar="MS:BPM",
                        help="where a bar starts and the tempo from there, once for each tempo")
