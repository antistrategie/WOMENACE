using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// The music of a song, from the mod's bundles or from a file of the player's. One from a file is copied out of
// its archive, loaded, and for a run listened to all the way through the first time (RhythmHearing), which is
// done a piece a frame while the song's name is up. The song list plays only a stretch of it.
internal sealed class RhythmMusic : IDisposable
{
    private const string Folder = "womenace-rhythm";
    // How much of it is read in a frame, in seconds.
    private const int Piece = 4;

    // The copies there are, by what they are called. The list and a run may want the same one at once.
    private static readonly Dictionary<string, (string Path, double? Begins)> Copies = new(StringComparer.Ordinal);

    private readonly ModContext _context;
    private readonly bool _whole;
    private readonly Task<(string Path, double? Begins)> _copying;
    private readonly BlockingCollection<float[]> _pieces;
    private AudioClip _bundled;
    private OsuClip _clip;
    private Task<RhythmHeard> _hearing;
    private int _read;

    internal RhythmSong Song { get; }
    // Where the song list plays it from, and where in the song the clip begins, in seconds.
    internal double From { get; private set; }
    internal double Begins { get; private set; }
    internal AudioClip Clip => _clip != null ? _clip.Clip : _bundled;
    // Whether there is no music to wait for.
    internal bool Missing { get; private set; }

    // Stretch is how much of it the song list plays, in seconds, which it has without the wait. Without one it is
    // for a run, which needs all of it unpacked to start exactly where it is told to.
    internal RhythmMusic(ModContext context, RhythmSong song, double? stretch = null)
    {
        _context = context;
        Song = song;
        _whole = stretch == null;
        From = song.Preview / 1000;
        if (song.Map is not { } map)
        {
            _bundled = context.Assets.Load<AudioClip>(RhythmSongs.ClipName(song));
            if (_bundled == null)
                Fail($"clip {RhythmSongs.ClipName(song)} is not in the mod bundles");
            return;
        }
        _pieces = new BlockingCollection<float[]>();
        (double, double)? part = stretch is { } seconds ? (From, seconds) : null;
        _copying = Task.Run(() => Copy(map, part));
    }

    // Whether two songs are played from the same music.
    internal static bool Same(RhythmSong one, RhythmSong other)
        => one == other || one?.Map is { } a && other?.Map is { } b && a.File == b.File && a.Music == b.Music;

    private void Fail(string why)
    {
        _context.Log.Warn($"rhythm: {why}");
        Missing = true;
    }

    private static string Root => Path.Combine(Path.GetTempPath(), Folder);

    // A song is copied once for as long as the game is open.
    private static (string Path, double? Begins) Copy(OsuMap map, (double From, double Seconds)? stretch)
    {
        var name = FormattableString.Invariant($"{(uint)HashCode.Combine(map.File.Path, map.File.Written, map.File.Length, map.Music, stretch):x8}");
        lock (Copies)
        {
            if (Copies.TryGetValue(name, out var copy))
                return copy;
            Directory.CreateDirectory(Root);
            return Copies[name] = OsuFile.CopyMusic(map, Path.Combine(Root, name), stretch);
        }
    }

    // Takes the copies away, those of a game that did not shut properly as well.
    internal static void Sweep()
    {
        lock (Copies)
        {
            Copies.Clear();
            try
            {
                if (Directory.Exists(Root))
                    Directory.Delete(Root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // What is left is taken away the next time.
            }
        }
    }

    // Whether it can be played now. It is asked once a frame, and gets on with whatever is still to do.
    internal bool Ready(RhythmAudio audio)
    {
        if (Missing)
            return false;
        if (Song.Map == null)
        {
            if (_bundled.loadState != AudioDataLoadState.Failed)
                return audio.Load(_bundled);
            Fail($"{_bundled.name} did not load");
            return false;
        }
        if (_clip == null)
        {
            if (!_copying.IsCompleted || !audio.Settled)
                return false;
            if (_copying.IsCompletedSuccessfully)
            {
                var (path, begins) = _copying.Result;
                // A stretch starts at its first sample, so that the game has no place to look for.
                if (begins is { } at)
                    From = Begins = at;
                _clip = new OsuClip(path, packed: !_whole);
            }
            else
                Fail($"{Song.Map.Music} in {Song.Map.File.Name} was not copied: {_copying.Exception?.GetBaseException().Message}");
            return false;
        }
        if (!_clip.Done())
            return false;
        if (_clip.Failed)
        {
            Fail($"{Song.Map.Music} in {Song.Map.File.Name} did not load");
            return false;
        }
        return !_whole || Song.Map.Heard != null || Hear();
    }

    private bool Hear()
    {
        var clip = _clip.Clip;
        if (_hearing == null)
        {
            var (rate, channels) = (clip.frequency, clip.channels);
            _hearing = Task.Run(() => Listen(_pieces, rate, channels));
        }
        if (_read < clip.samples)
        {
            var piece = new float[Math.Min(Piece * clip.frequency, clip.samples - _read) * clip.channels];
            // What cannot be read is silence.
            _clip.Read(piece, _read);
            _pieces.Add(piece);
            _read += piece.Length / clip.channels;
            if (_read >= clip.samples)
                _pieces.CompleteAdding();
            return false;
        }
        if (!_hearing.IsCompleted)
            return false;
        if (!_hearing.IsCompletedSuccessfully)
        {
            Fail($"{Song.Map.Music} in {Song.Map.File.Name} was not heard: {_hearing.Exception?.GetBaseException().Message}");
            return false;
        }
        foreach (var map in Song.Map.File.Maps)
            if (map.Music == Song.Map.Music)
                map.Heard = _hearing.Result;
        return true;
    }

    private static RhythmHeard Listen(BlockingCollection<float[]> pieces, int rate, int channels)
    {
        var hearing = new RhythmHearing(rate, channels);
        foreach (var piece in pieces.GetConsumingEnumerable())
            hearing.Add(piece);
        return hearing.Finish();
    }

    public void Dispose()
    {
        // Whoever is still listening is not kept waiting for the rest.
        _pieces?.CompleteAdding();
        _clip?.Dispose();
        Missing = true;
    }
}
