using System.Numerics;

namespace WOMENACE.Code;

// What is known of a song once it has been heard: the volume to play it at, and how high its bars stand, all of
// one bar's frames after another's, from the bass to the treble.
internal sealed class RhythmHeard
{
    internal float Volume { get; init; }
    internal byte[] Levels { get; init; }
}

// Listens to the whole of a song once, a piece at a time, for what the mod's own songs have worked out
// beforehand: how loud to play it, so that every song is as loud as the next, and how high the bars of the
// stage's screen stand all the way through. It does as scripts/rhythm/make_screen.py and import_osu.py do, and
// their numbers are explained there.
internal sealed class RhythmHearing
{
    internal const int Bars = 15;
    internal const int FramesPerSecond = 30;
    // How loud every song is played, in LUFS, and how loud this one is taken to be before it has been heard.
    private const double Loudness = -14, Usual = -7;
    private const double Lowest = 45, Highest = 11000;
    // How much of the song a frame of the bars is worked out from, in seconds, and the narrowest a bar's
    // share of the pitches may be.
    private const double Window = 2048 / 32000.0, Narrowest = 1.1 / Window;
    private const double Quiet = 0.25, Loud = 0.98, Curve = 1.3, Silence = 1e-3;
    // The loudness is measured over 400 ms at a time, every 100 ms. What is close to silent does not count,
    // and neither does what is this far under the rest.
    private const int StepsPerSecond = 10, StepsAtOnce = 4;
    private const double Silent = -70, Under = -10;

    // A filter of the second order, with what it holds of each channel.
    private sealed class Filter
    {
        private readonly double _b0, _b1, _b2, _a1, _a2;
        private readonly double[] _one, _two;

        internal Filter(int channels, double b0, double b1, double b2, double a1, double a2)
        {
            (_b0, _b1, _b2, _a1, _a2) = (b0, b1, b2, a1, a2);
            (_one, _two) = (new double[channels], new double[channels]);
        }

        internal double Next(int channel, double sample)
        {
            var heard = _b0 * sample + _one[channel];
            _one[channel] = _b1 * sample - _a1 * heard + _two[channel];
            _two[channel] = _b2 * sample - _a2 * heard;
            return heard;
        }
    }

    private readonly int _rate, _channels, _size;
    private readonly Filter _shelf, _pass;
    private readonly List<double> _steps = new();
    private double _energy;
    private int _inStep;
    // What has been heard and is still wanted for a frame, both channels together, and which sample it starts at.
    private float[] _sound;
    private int _kept;
    private long _first, _heard;
    private readonly float[] _window, _real, _imaginary, _cosines, _sines;
    private readonly int[] _from = new int[Bars], _to = new int[Bars];
    private readonly List<float> _levels = new();

    internal static float UsualVolume => VolumeFor(Usual);

    internal RhythmHearing(int rate, int channels)
    {
        (_rate, _channels) = (rate, channels);
        var length = (int)Math.Round(Window * rate);
        _size = (int)BitOperations.RoundUpToPowerOf2((uint)length);
        _window = new float[length];
        // As loud as the scripts have it, whatever the rate.
        for (var i = 0; i < length; i++)
            _window[i] = (float)((0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (length - 1))) * 2048 / length);
        (_real, _imaginary) = (new float[_size], new float[_size]);
        (_cosines, _sines) = (new float[_size / 2], new float[_size / 2]);
        for (var i = 0; i < _size / 2; i++)
            (_cosines[i], _sines[i]) = ((float)Math.Cos(2 * Math.PI * i / _size), -(float)Math.Sin(2 * Math.PI * i / _size));
        // The first frame is around the start of the song, so half of what it takes is before it.
        _sound = new float[_size * 4];
        _kept = length / 2;
        _first = -_kept;
        for (var bar = 0; bar < Bars; bar++)
        {
            double low = Lowest * Math.Pow(Highest / Lowest, bar / (double)Bars), high = Lowest * Math.Pow(Highest / Lowest, (bar + 1) / (double)Bars);
            _from[bar] = Math.Min(_size / 2, (int)Math.Ceiling(low * _size / rate));
            _to[bar] = Math.Min(_size / 2 + 1, (int)Math.Ceiling(Math.Max(high, low + Narrowest) * _size / rate));
        }
        // What an ear makes of it, by ITU-R BS.1770, for any rate.
        double k = Math.Tan(Math.PI * 1681.974450955533 / rate), q = 0.7071752369554196, vh = Math.Pow(10, 3.999843853973347 / 20), vb = Math.Pow(vh, 0.4996667741545416);
        var over = 1 + k / q + k * k;
        _shelf = new Filter(channels, (vh + vb * k / q + k * k) / over, 2 * (k * k - vh) / over, (vh - vb * k / q + k * k) / over, 2 * (k * k - 1) / over, (1 - k / q + k * k) / over);
        (k, q) = (Math.Tan(Math.PI * 38.13547087602444 / rate), 0.5003270373238773);
        over = 1 + k / q + k * k;
        _pass = new Filter(channels, 1, -2, 1, 2 * (k * k - 1) / over, (1 - k / q + k * k) / over);
    }

    // The next piece of it, with the channels' samples in turn.
    internal void Add(ReadOnlySpan<float> samples)
    {
        var count = samples.Length / _channels;
        Room(count);
        for (var i = 0; i < count; i++)
        {
            var both = 0f;
            for (var channel = 0; channel < _channels; channel++)
            {
                var sample = samples[i * _channels + channel];
                both += sample;
                var heard = _pass.Next(channel, _shelf.Next(channel, sample));
                _energy += heard * heard;
            }
            _sound[_kept++] = both / _channels;
            if (++_inStep < _rate / StepsPerSecond)
                continue;
            _steps.Add(_energy / _inStep);
            (_energy, _inStep) = (0, 0);
        }
        _heard += count;
        Frames(_first + _kept);
    }

    // Everything has been heard.
    internal RhythmHeard Finish()
    {
        Room(_window.Length);
        Array.Clear(_sound, _kept, _window.Length);
        _kept += _window.Length;
        Frames(long.MaxValue);
        return new RhythmHeard { Volume = VolumeFor(Measure()), Levels = Stand() };
    }

    private void Room(int count)
    {
        if (_kept + count > _sound.Length)
            Array.Resize(ref _sound, Math.Max(_sound.Length * 2, _kept + count));
    }

    // Every frame that ends before this sample, and then lets go of what no other needs.
    private void Frames(long until)
    {
        while (true)
        {
            var frame = _levels.Count / Bars;
            var start = (long)frame * _rate / FramesPerSecond - _window.Length / 2;
            if (start + _window.Length > until || (long)frame * _rate / FramesPerSecond >= _heard)
            {
                var done = (int)Math.Clamp(start - _first, 0, _kept);
                Array.Copy(_sound, done, _sound, 0, _kept - done);
                (_kept, _first) = (_kept - done, _first + done);
                return;
            }
            var at = (int)(start - _first);
            Array.Clear(_real);
            Array.Clear(_imaginary);
            for (var i = 0; i < _window.Length; i++)
                _real[i] = _sound[at + i] * _window[i];
            Transform(_real, _imaginary);
            for (var bar = 0; bar < Bars; bar++)
            {
                var most = 0f;
                for (var i = _from[bar]; i < _to[bar]; i++)
                    most = Math.Max(most, _real[i] * _real[i] + _imaginary[i] * _imaginary[i]);
                _levels.Add((float)Math.Log(Math.Sqrt(most) + Silence));
            }
        }
    }

    // A fast Fourier transform, in place.
    private void Transform(float[] real, float[] imaginary)
    {
        var size = _size;
        for (int i = 1, j = 0; i < size; i++)
        {
            var bit = size >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;
            if (i < j)
                (real[i], real[j], imaginary[i], imaginary[j]) = (real[j], real[i], imaginary[j], imaginary[i]);
        }
        for (var length = 2; length <= size; length <<= 1)
        {
            var half = length / 2;
            var every = size / length;
            for (var k = 0; k < half; k++)
            {
                var (c, s) = (_cosines[k * every], _sines[k * every]);
                for (var a = k; a < size; a += length)
                {
                    var b = a + half;
                    float x = real[b] * c - imaginary[b] * s, y = real[b] * s + imaginary[b] * c;
                    (real[b], imaginary[b]) = (real[a] - x, imaginary[a] - y);
                    (real[a], imaginary[a]) = (real[a] + x, imaginary[a] + y);
                }
            }
        }
    }

    private static float VolumeFor(double loudness) => (float)Math.Min(1, Math.Pow(10, (Loudness - loudness) / 20));

    private double Measure()
    {
        var blocks = new List<double>();
        for (var i = 0; i + StepsAtOnce <= _steps.Count; i++)
        {
            var energy = 0.0;
            for (var step = 0; step < StepsAtOnce; step++)
                energy += _steps[i + step] / StepsAtOnce;
            if (Decibels(energy) > Silent)
                blocks.Add(energy);
        }
        if (blocks.Count == 0)
            return Usual;
        var gate = Decibels(blocks.Average()) + Under;
        return Decibels(blocks.Where(energy => Decibels(energy) > gate).Average());
    }

    private static double Decibels(double energy) => -0.691 + 10 * Math.Log10(Math.Max(energy, 1e-20));

    // Each bar from its own quietest to its own loudest.
    private byte[] Stand()
    {
        var frames = _levels.Count / Bars;
        var stood = new byte[_levels.Count];
        var line = new float[frames];
        for (var bar = 0; bar < Bars && frames > 0; bar++)
        {
            for (var frame = 0; frame < frames; frame++)
                line[frame] = _levels[frame * Bars + bar];
            var ordered = (float[])line.Clone();
            Array.Sort(ordered);
            double floor = Share(ordered, Quiet), top = Share(ordered, Loud);
            for (var frame = 0; frame < frames; frame++)
                stood[bar * frames + frame] = (byte)Math.Round(255 * Math.Pow(Math.Clamp((line[frame] - floor) / Math.Max(top - floor, Silence), 0, 1), Curve));
        }
        return stood;
    }

    private static double Share(float[] ordered, double share)
    {
        var at = share * (ordered.Length - 1);
        var under = (int)at;
        return ordered[under] + (ordered[Math.Min(under + 1, ordered.Length - 1)] - ordered[under]) * (at - under);
    }
}
