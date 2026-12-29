# /// script
# requires-python = ">=3.11"
# dependencies = ["numpy", "pillow"]
# ///
"""Works out what the stage's screen shows for a song: how high its bars stand, and the colours behind them.

    uv run scripts/rhythm/make_screen.py [<song id> ...]

It reads a song's music and its cover from assets/ and writes code/Systems/Rhythm/Songs/<id>.screen,
which the game embeds. With no ids it does every song. Run it again whenever a song's music or cover
changes. The colour of the bars is not in this file: it is the "colour" line of the song's own text.

The bars are worked out here because the game would otherwise have to listen to the music as it
plays, which costs time in every frame of a song and hears each moment too late to show it.

The file is gzipped, and is, in order:

    4 bytes   bars, colours across, colours down, how brightly the cover is shown (255 is as it is)
    1 uint16  frames, FPS of them to a second
    bytes     the colours, red green blue, along each row from the top
    bytes     how high each bar stands, 0 to 255, all of one bar's frames after another's, each as the
              difference from the frame before, from the bass to the treble
"""

import argparse
import gzip
import pathlib
import struct
import subprocess

import numpy as np
from PIL import Image, ImageFilter

ROOT = pathlib.Path(__file__).resolve().parents[2]
SONGS, MUSIC, ART = ROOT / "code/Systems/Rhythm/Songs", ROOT / "assets/audio/rhythm", ROOT / "assets/textures/rhythm"

RATE, FPS, WINDOW = 32000, 30, 2048
BARS, LOWEST, HIGHEST = 15, 45, 11000
# A bar is on the floor at the loudness its notes are under for this much of the song, and at the top
# at the loudness they pass for the rest, so every bar moves over its whole height in every song.
QUIET, LOUD, CURVE = 25, 98, 1.3
ACROSS, DOWN = 8, 4
SHAPE = (1018, 430)  # the screen, in panel units
# The most of a colour's brightness that is kept, and what the picture may come to on average. The
# notes have to stay the brightest thing on the stage, whatever the cover is.
BACK, BACK_MEAN = 0.42, 38
COVER, COVER_MEAN = 0.84, 118


def bars(music):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", str(music), "-ac", "1", "-ar", str(RATE), "-f", "f32le", "-"],
                         capture_output=True, check=True).stdout
    sound = np.frombuffer(raw, np.float32)
    frames = int(np.ceil(len(sound) / RATE * FPS))
    padded = np.pad(sound, (WINDOW // 2, WINDOW))
    starts = (np.arange(frames) * RATE / FPS).astype(int)
    heard = np.abs(np.fft.rfft(padded[starts[:, None] + np.arange(WINDOW)] * np.hanning(WINDOW), axis=1))
    pitch = np.fft.rfftfreq(WINDOW, 1 / RATE)
    edges = np.geomspace(LOWEST, HIGHEST, BARS + 1)
    level = np.stack([heard[:, (pitch >= low) & (pitch < max(high, low + RATE / WINDOW * 1.1))].max(1)
                      for low, high in zip(edges, edges[1:])])
    level = np.log(level + 1e-3)
    floor, top = np.percentile(level, [QUIET, LOUD], axis=1, keepdims=True)
    return np.round(np.clip((level - floor) / np.maximum(top - floor, 1e-3), 0, 1) ** CURVE * 255).astype(np.uint8)


def colours(cover):
    """The cover, out of focus and dim, as a few colours the game blends between."""
    wide, high = SHAPE
    middle = cover.resize((wide, wide), Image.LANCZOS).crop((0, (wide - high) // 2, wide, (wide + high) // 2))
    soft = np.asarray(middle.filter(ImageFilter.GaussianBlur(60)), np.float32)
    x, y = np.linspace(0, wide - 1, ACROSS).astype(int), np.linspace(0, high - 1, DOWN).astype(int)
    return np.round(soft[y][:, x] * min(BACK, BACK_MEAN / max(soft.mean(), 1))).astype(np.uint8)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("songs", nargs="*", metavar="song id")
    args = parser.parse_args()
    for song in args.songs or sorted(path.stem for path in SONGS.glob("*.txt")):
        cover = Image.open(ART / f"cover_{song}.png").convert("RGB")
        level = bars(MUSIC / f"{song}.ogg")
        shown = round(255 * min(COVER, COVER_MEAN / np.asarray(cover, np.float32).mean()))
        steps = np.diff(level, axis=1, prepend=np.uint8(0))
        data = struct.pack("<4BH", BARS, ACROSS, DOWN, shown, level.shape[1]) + colours(cover).tobytes() + steps.tobytes()
        packed = gzip.compress(data, 9, mtime=0)
        (SONGS / f"{song}.screen").write_bytes(packed)
        print(f"{song}: {level.shape[1] / FPS:.1f} s, bars {level.mean() / 255:.0%} high on average, cover at {shown / 255:.0%},"
              f" {len(packed) / 1024:.0f} KB")


if __name__ == "__main__":
    main()
