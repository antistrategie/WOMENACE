using UnityEngine.UIElements;

namespace WOMENACE.Code;

// A line of text that may be longer than its place. It is cut short with dots until it is chosen, and then
// goes along to its end and back, and waits at both so either can be read.
internal sealed class RhythmMarquee
{
    // How long it waits at an end, in seconds, and how far it goes in one.
    internal const double Wait = 1.2, Speed = 40;

    private readonly VisualElement _place;
    private readonly Label _text;
    private double _since = double.NaN;

    internal RhythmMarquee(VisualElement parent, string text, string classes)
    {
        _place = new VisualElement();
        _place.AddToClassList("wm-rhythm-marquee");
        parent.Add(_place);
        _text = new Label(text);
        foreach (var name in classes.Split(' '))
            _text.AddToClassList(name);
        _text.AddToClassList("wm-rhythm-marquee-text");
        _place.Add(_text);
    }

    // Back to its start, for a line that is not chosen any more.
    internal void Rest()
    {
        if (double.IsNaN(_since))
            return;
        _since = double.NaN;
        MoveTo(0);
    }

    internal void Tick(double now)
    {
        var over = _text.layout.width - _place.layout.width;
        if (!(over > 1f))
        {
            Rest();
            return;
        }
        if (double.IsNaN(_since))
            _since = now;
        MoveTo(Along(now - _since, over));
    }

    private void MoveTo(double along) => _text.style.translate = new StyleTranslate(new Translate(-(float)along, 0f));

    // How far along a line is that is this much too long for its place.
    internal static double Along(double seconds, double over)
    {
        var way = over / Speed;
        var round = 2 * (Wait + way);
        var at = seconds % round;
        return Math.Clamp(Math.Min(at - Wait, round - at) / way, 0, 1) * over;
    }
}
