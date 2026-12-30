namespace WOMENACE.Code;

// Where the rows of the player's own songs are, as they open, close and go past their window. A row is a file,
// and the chosen one is open to its maps. Everything goes to its place at one pace, so the rows stay together. It
// knows no engine, so tests/Rhythm covers it. The heights are those of rhythm.uss.
internal sealed class OsuRows
{
    private const float Row = 50, Gap = 6, Card = 118, Heads = 25, Line = 34;
    // How fast everything goes to where it is wanted, and how much height from there it is put there.
    private const double Glide = 18;
    private const float There = 0.5f;

    private IReadOnlyList<int> _maps = Array.Empty<int>();
    private float[] _open = Array.Empty<float>();
    private float[] _tops = { 0 };
    private int _chosen = -1, _line;
    private float _scroll;

    internal int Count => _maps.Count;
    // How far the rows have gone up past the top of the window, and how high it is.
    internal float Shown { get; private set; }
    internal float High { get; private set; }
    // The height of all of them.
    internal float Whole => Math.Max(0, _tops[^1] - Gap);

    internal float Top(int row) => _tops[row];
    // The height of a row's song, and of the maps under it.
    internal float CardHeight(int row) => Row + (Card - Row) * _open[row];
    internal float MapsHeight(int row) => MapsOf(row) * _open[row];
    // Whether a row needs its maps. The chosen one does before it has begun to open.
    internal bool IsOpen(int row) => row == _chosen || _open[row] > 0;

    private float MapsOf(int row) => Heads + Line * _maps[row];

    // Other rows than before, each with how many maps it has. They are in their places at once.
    internal void Set(IReadOnlyList<int> maps, int chosen, int line)
    {
        _maps = maps;
        (_chosen, _line) = (chosen, line);
        _open = new float[maps.Count];
        if (chosen >= 0)
            _open[chosen] = 1;
        Lay();
        Reach();
        Shown = _scroll;
    }

    // Opens a row, and brings one of its maps into sight.
    internal void Choose(int row, int line)
    {
        (_chosen, _line) = (row, line);
        Reach();
    }

    // A window that is hidden has no height. What is in it stays as it was for when it is shown again.
    internal bool Fit(float high)
    {
        if (!(high > 0) || high == High)
            return false;
        High = high;
        Reach();
        Shown = _scroll;
        return true;
    }

    internal void Scroll(float by) => _scroll = Math.Clamp(_scroll + by, 0, Math.Max(0, Goal(Count) - Gap - High));

    // Where a row is once everything is in its place.
    private float Goal(int row) => row * (Row + Gap) + (_chosen >= 0 && row > _chosen ? Card - Row + MapsOf(_chosen) : 0);

    // Brings the chosen map into sight, with the rest of its file as far as there is room.
    private void Reach()
    {
        if (High <= 0)
            return;
        if (_chosen >= 0)
        {
            float top = Goal(_chosen), bottom = Goal(_chosen + 1) - Gap;
            if (bottom - top > High)
            {
                var line = top + Card + Heads + Line * _line;
                (top, bottom) = line + Line - top <= High ? (top, line + Line) : (line, line + Line);
            }
            _scroll += Math.Min(0, top - _scroll) + Math.Max(0, bottom - _scroll - High);
        }
        Scroll(0);
    }

    // Moves everything on, and says whether anything moved.
    internal bool Tick(double seconds)
    {
        var share = (float)(1 - Math.Exp(-seconds * Glide));
        var moved = false;
        for (var row = 0; row < _open.Length; row++)
            moved |= Move(ref _open[row], row == _chosen ? 1 : 0, share, There / (Card - Row + MapsOf(row)));
        if (moved)
            Lay();
        var shown = Shown;
        moved |= Move(ref shown, _scroll, share, There);
        // A list that gets shorter than its window goes down with its last row, with no space under it on the way.
        Shown = Math.Min(shown, Math.Max(0, Whole - High));
        return moved;
    }

    private static bool Move(ref float at, float goal, float share, float there)
    {
        if (at == goal)
            return false;
        at += (goal - at) * share;
        if (Math.Abs(goal - at) < there)
            at = goal;
        return true;
    }

    private void Lay()
    {
        _tops = new float[Count + 1];
        for (var row = 0; row < Count; row++)
            _tops[row + 1] = _tops[row] + CardHeight(row) + MapsHeight(row) + Gap;
    }

    internal bool InSight(int row) => _tops[row + 1] >= Shown && _tops[row] <= Shown + High;
}
