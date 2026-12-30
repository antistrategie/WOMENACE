using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;

namespace WOMENACE.Code;

// The folder the player puts their songs in, and what is in it. It is looked through again every so often
// while the list is up, away from the frame, so a file is there soon after it has been put in the folder. A
// file that is still being copied cannot be read, and is once it has changed again.
internal sealed class OsuFolder
{
    private const double Every = 2;
    private const int AtOnce = 4;

    private readonly string _path;
    private readonly ConcurrentDictionary<string, OsuFile> _known = new(StringComparer.Ordinal);
    private Task<OsuFile[]> _reading;
    private double _next;
    private bool _asked, _answering;

    // By title, and those that are no good last. Null until the folder has been looked through once.
    internal IReadOnlyList<OsuFile> Files { get; private set; }

    internal OsuFolder(string path) => _path = path;

    // Looks through it now, for a player who does not wait. What could not be read is tried again, even where
    // nothing about the file has changed.
    internal void Rescan() => _asked = true;

    // Until that is done.
    internal bool Rescanning => _asked || _answering;

    // Whether what is in the folder has changed.
    internal bool Tick(double now)
    {
        if (_reading == null)
        {
            if (now < _next && !_asked)
                return false;
            var again = _answering = _asked;
            _asked = false;
            _reading = Task.Run(() => Read(again));
            return false;
        }
        if (!_reading.IsCompleted)
            return false;
        // A file that went as it was looked at spoils one time through, and the next is soon enough.
        var files = _reading.IsCompletedSuccessfully ? _reading.Result : Files ?? Array.Empty<OsuFile>();
        _reading = null;
        _answering = false;
        _next = now + Every;
        if (Files != null && Files.SequenceEqual(files))
            return false;
        Files = files;
        return true;
    }

    private OsuFile[] Read(bool again)
    {
        if (!Directory.Exists(_path))
            return Array.Empty<OsuFile>();
        var there = new DirectoryInfo(_path).GetFiles()
            .Where(file => string.Equals(file.Extension, OsuFile.Extension, StringComparison.OrdinalIgnoreCase)).ToArray();
        Parallel.ForEach(there, new ParallelOptions { MaxDegreeOfParallelism = AtOnce }, file =>
        {
            var still = _known.TryGetValue(file.FullName, out var known) && known.IsStill(file);
            if (still && (known.Trouble == OsuTrouble.None || !again))
                return;
            var read = OsuFile.Read(file);
            if (!still || read.Trouble != known.Trouble)
                _known[file.FullName] = read;
        });
        return there.Select(file => _known[file.FullName])
            .OrderBy(file => file.Trouble != OsuTrouble.None).ThenBy(TitleOf, StringComparer.OrdinalIgnoreCase).ThenBy(file => file.Path, StringComparer.Ordinal).ToArray();
    }

    private static string TitleOf(OsuFile file) => file.Maps.Count > 0 ? file.Maps[0].Title : file.Name;
}
