# /// script
# requires-python = ">=3.11"
# dependencies = ["numpy"]
# ///
"""Makes the rhythm game's own small sounds under assets/audio/rhythm: the tick its buttons make,
tick.ogg, and the two sounds a hit can have, hit_clap.wav and hit_glass.wav.

    uv run scripts/rhythm/small_sounds.py <Clap_rr1.wav> <glass_005.ogg>

Both hits are cut from recordings anyone may use for anything (CC0). The clap is
"Idiophones/Struck Idiophones/Claps/Clap_rr1.wav" of the Versilian Community Sample Library
(github.com/sgossner/VCSL), and the glass is glass_005.ogg of Kenney's Interface Sounds (kenney.nl).

A hit has to be heard as the key goes down and be gone before the next one, so each is cut to start
on its attack and faded out in about a tenth of a second. Both are as loud as each other to the ear.
They are written at 96 kHz, which the compile keeps uncompressed, with nothing to decode between the
press and the sound.
"""

import pathlib
import subprocess
import sys

import numpy as np

OUT = pathlib.Path(__file__).resolve().parents[2] / "assets/audio/rhythm"
RATE = 48000
FINE = 96000
# The loudest 50 ms of a hit, as an A-weighted level.
LOUDNESS = 0.1151


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    # A soft knock with a little ring to it.
    at = np.arange(int(0.12 * RATE)) / RATE
    write("tick", 0.45 * np.sin(2 * np.pi * (420 + 900 * np.exp(-at / 0.006)) * at) * np.exp(-at / 0.018), RATE)
    write("hit_clap", hit(sys.argv[1], 0.13, 250), FINE)
    write("hit_glass", hit(sys.argv[2], 0.09, 150), FINE)


def hit(source, seconds, lowest):
    """The first moments of a recording from its attack on, without what lies under the lowest pitch."""
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", source, "-ac", "1", "-ar", str(RATE), "-f", "f32le", "-"],
                         capture_output=True, check=True).stdout
    sound = np.frombuffer(raw, np.float32).astype(float)
    level = np.abs(sound)
    start = max(0, int(np.argmax(level > level.max() * 0.12)) - 12)
    sound = sound[start:start + int(seconds * RATE)]
    at = np.arange(len(sound)) / RATE
    hold = 0.012
    fade = np.cos(np.clip((at - hold) / (seconds - hold), 0, 1) * np.pi / 2) ** 2
    sound = shape(sound * np.minimum(1, at / 0.0003) * fade, lambda f: 1 / np.sqrt(1 + (lowest / np.maximum(f, 1)) ** 6))
    return sound / loudness(sound) * LOUDNESS


def loudness(sound):
    window = int(0.05 * RATE)
    heard = shape(np.concatenate([sound, np.zeros(window)]), a_weight)
    return np.sqrt(np.convolve(heard ** 2, np.ones(window) / window, "valid").max())


def a_weight(f):
    square = np.maximum(f, 1) ** 2
    return 1.2589 * 12194 ** 2 * square ** 2 / (
        (square + 20.6 ** 2) * np.sqrt((square + 107.7 ** 2) * (square + 737.9 ** 2)) * (square + 12194 ** 2))


def shape(sound, gain):
    size = len(sound) + RATE // 10
    return np.fft.irfft(np.fft.rfft(sound, size) * gain(np.fft.rfftfreq(size, 1 / RATE)), size)[:len(sound)]


def write(name, sound, rate):
    OUT.mkdir(parents=True, exist_ok=True)
    form = ["-ar", str(rate), "-c:a", "pcm_s16le", str(OUT / f"{name}.wav")] if rate == FINE else ["-c:a", "libvorbis", "-q:a", "7", str(OUT / f"{name}.ogg")]
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ar", str(RATE), "-ac", "1", "-i", "-", *form],
                   input=sound.astype(np.float32).tobytes(), check=True)


if __name__ == "__main__":
    main()
