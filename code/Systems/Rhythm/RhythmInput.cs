using Il2CppInterop.Runtime;
using Jiangyu.Sdk;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace WOMENACE.Code;

// A watched key going down or up, and when on the stopwatch.
internal readonly record struct RhythmKeyEvent(int Slot, bool Down, double At);

internal interface IRhythmKeys
{
    bool IsDown(int slot);
    void Read(List<RhythmKeyEvent> into);
}

// The player's keys. Unity's keyboard events are listened to, so a key pressed and let go of inside
// one frame is still seen, and whatever they did not tell is made up from the keyboard's state.
//
// Unity reads the keyboard once a frame and stamps an event with the time it was read, so a stamp
// says no more than the frame does. The press came at some moment since the frame before, and the
// middle of that is the nearest guess. RhythmView raises the frame rate during a song to make it a
// near one.
internal sealed class RhythmInput : IRhythmKeys, IDisposable
{
    // "STAT", the type code of an event that carries a device's whole state.
    private const int StateEventType = 'S' << 24 | 'T' << 16 | 'A' << 8 | 'T';
    // An event's header, and the format code between it and the state.
    private const int StateOffset = 24;
    private const double LongestFrame = 0.05;

    private readonly ModContext _context;
    private readonly Key[] _keys;
    private readonly bool[] _down;
    private readonly List<(int Slot, bool Down)> _pending = new();
    private Il2CppSystem.Action<InputEventPtr, InputDevice> _listener;
    private double _lastRead;

    internal int EventsSeen { get; private set; }
    internal int StateReads { get; private set; }

    internal RhythmInput(ModContext context, IEnumerable<Key> keys)
    {
        _context = context;
        _keys = keys.ToArray();
        _down = new bool[_keys.Length];
        for (var i = 0; i < _keys.Length; i++)
            _down[i] = Pressed(_keys[i]);
        _lastRead = RhythmAudio.Now;
        try
        {
            _listener = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<InputEventPtr, InputDevice>>(
                (Action<InputEventPtr, InputDevice>)OnEvent);
            InputSystem.onEvent += _listener;
        }
        catch (Exception ex)
        {
            _listener = null;
            _context.Log.Warn($"rhythm: keyboard events cannot be listened to, keys are read once a frame: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool Pressed(Key key)
    {
        var keyboard = Keyboard.current;
        return keyboard != null && key != Key.None && keyboard[key].isPressed;
    }

    public bool IsDown(int slot) => _down[slot];

    private unsafe void OnEvent(InputEventPtr input, InputDevice device)
    {
        try
        {
            var data = (byte*)input.m_EventPtr;
            if (data == null || *(int*)data != StateEventType || device == null || device.Pointer != Keyboard.current?.Pointer)
                return;
            var size = *(ushort*)(data + 4) - StateOffset;
            var state = data + StateOffset;
            EventsSeen++;
            for (var i = 0; i < _keys.Length; i++)
            {
                var bit = (int)_keys[i];
                if (bit <= 0 || bit / 8 >= size)
                    continue;
                Set(i, (state[bit / 8] & 1 << bit % 8) != 0);
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"[Rhythm] keyboard event: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void Set(int slot, bool down)
    {
        if (_down[slot] == down)
            return;
        _down[slot] = down;
        _pending.Add((slot, down));
    }

    // The keys' changes since the last call, in order. Called once a frame, after Unity has read
    // the keyboard.
    public void Read(List<RhythmKeyEvent> into)
    {
        var now = RhythmAudio.Now;
        for (var i = 0; i < _keys.Length; i++)
        {
            var down = Pressed(_keys[i]);
            if (down != _down[i])
                StateReads++;
            Set(i, down);
        }
        // After a stall, or a while without a reading, the frame before says nothing.
        var at = now - Math.Min(now - _lastRead, LongestFrame) / 2;
        foreach (var (slot, down) in _pending)
            into.Add(new RhythmKeyEvent(slot, down, at));
        _pending.Clear();
        _lastRead = now;
    }

    public void Dispose()
    {
        if (_listener == null)
            return;
        InputSystem.onEvent -= _listener;
        _listener = null;
    }
}
