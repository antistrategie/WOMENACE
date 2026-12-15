using UnityEngine.InputSystem;

namespace WOMENACE.Code;

internal static class MouseWheel
{
    // A wheel's turn in notches. The input system reports a notch as 120 on Windows and as 1
    // elsewhere (and through some layers between), so a small figure is already in notches.
    internal static float Notches(float raw) => MathF.Abs(raw) >= 20f ? raw / 120f : raw;

    // This frame's turn of the mouse wheel, in notches.
    internal static float Notches()
    {
        var mouse = Mouse.current;
        return mouse == null ? 0f : Notches(mouse.scroll.ReadValue().y);
    }
}
