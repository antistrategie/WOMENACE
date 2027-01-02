namespace WOMENACE.Code;

public sealed partial class MissileDroneViewSystem
{
    // Before the missile is let go, as it is, and as its rocket catches.
    private static readonly float[] Marks = { 0.1f, 0.735f, 1.434f };
    private int _marked;

    partial void LogLaunchTiming()
    {
        var picture = _cutscene.Time;
        if (picture <= 0f)
            _marked = 0;
        if (_marked >= Marks.Length || picture < Marks[_marked])
            return;
        _marked++;
        Context.Log.Info(LaunchHeard() is { } heard
            ? $"missile drone: launch picture at {picture:F3} s, sound heard at {heard:F3} s, sound late by {(picture - heard) * 1000f:F0} ms, delay {SoundDelay * 1000f:F0} ms, {_phaseTime:F3} s after firing"
            : $"missile drone: launch picture at {picture:F3} s, no sound plays");
    }
}
