using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

internal enum RhythmScene
{
    // The room behind the stage, where the songs and the settings are.
    Backstage,
    Stage,
    Failed,
    Result,
}

// What is behind the lanes and the menus. The stage starts dim, with Yoohee dancing on one side of the
// lanes and her partner on the other, and its lamps come up as a combo grows and go down as life runs
// out. The screen behind them follows the song. Nothing here changes how the game is played, and nothing moves over the lanes.
internal sealed class RhythmBackdrop
{
    private const int Beams = 5, Motes = 18;
    // The lamps' places along the stage picture and down it, in panel units from its middle and top.
    private static readonly (float X, float Y, float Lean)[] Lamps = { (-557, 48, -20), (-252, 4, -9), (-21, 2, 0), (235, 4, 9), (555, 48, 20) };
    private const float DimStage = 0.2f;
    private const int DimDancer = 190;

    private sealed class Mote
    {
        internal VisualElement Element;
        internal float Life, Start, Across, Reach, Size;
    }

    // Kept while the game is closed, so the next song to be played brings on someone else.
    private static string _partner;

    private readonly VisualElement _root, _stage, _sky, _figure, _floor;
    private readonly VisualElement[] _beams = new VisualElement[Beams], _flares = new VisualElement[Beams];
    private readonly RhythmDancer _beside;
    private readonly RhythmDancer[] _dancers;
    private readonly Mote[] _motes = new Mote[Motes];
    private readonly RhythmScreen _screen;
    private RhythmScene _scene;
    private RhythmSong _song;
    private bool _present;
    private double _shown, _last = RhythmAudio.Now;
    private double _lit, _heat;
    private int _tint = -1;

    internal RhythmBackdrop(ModContext context, VisualElement root)
    {
        VisualElement Find(string name) => UI.Find(root, UiSelector.Name("wm-rhythm-" + name)) ?? throw new InvalidOperationException($"no element {name}");
        _root = Find("back");
        _stage = Find("stage-picture");
        _sky = Find("sky");
        _figure = Find("figure");
        _floor = Find("dancers");
        _screen = new RhythmScreen(context, Find);
        _partner ??= RhythmDancers.Next(null, System.Random.Shared);
        _beside = new RhythmDancer(context, Find("dancer-right"), _partner);
        _dancers = new[] { new RhythmDancer(context, Find("dancer-left"), RhythmDancers.Lead), _beside };
        var lamps = Find("lamps");
        for (var i = 0; i < Beams; i++)
        {
            _beams[i] = RhythmField.Make("wm-rhythm-beam", lamps);
            _flares[i] = RhythmField.Make("wm-rhythm-flare", lamps);
            foreach (var part in new[] { _beams[i], _flares[i] })
            {
                part.style.left = new StyleLength(Lamps[i].X);
                part.style.top = new StyleLength(Lamps[i].Y);
                part.style.opacity = 0f;
            }
        }
        var dust = Find("dust");
        var random = new System.Random(7);
        float Next(double from, double to) => (float)(from + random.NextDouble() * (to - from));
        for (var i = 0; i < Motes; i++)
        {
            var mote = _motes[i] = new Mote
            {
                Element = RhythmField.Make("wm-rhythm-mote", dust),
                Life = Next(5, 9),
                Start = Next(0, 9),
                Across = Next(0, 1),
                Reach = Next(0.45, 1),
                Size = Next(7, 18),
            };
            mote.Element.style.width = mote.Element.style.height = mote.Size;
            mote.Element.style.left = new StyleLength(new Length(mote.Across * 100f, LengthUnit.Percent));
        }
    }

    internal void Show(RhythmScene scene)
    {
        if (scene == _scene && _shown > 0)
            return;
        _scene = scene;
        _shown = RhythmAudio.Now;
        foreach (var value in Enum.GetValues<RhythmScene>())
            _root.EnableInClassList("wm-rhythm-back--" + value.ToString().ToLowerInvariant(), value == scene);
        _figure.SetVisible(scene is RhythmScene.Backstage or RhythmScene.Result);
        if (scene == RhythmScene.Backstage)
            _screen.Cut();
    }

    internal string Partner => _beside.Name;
    internal RhythmScreen Screen => _screen;

    // The song that is played on the stage next.
    internal void ShowSong(RhythmSong song)
    {
        _song = song;
        _screen.Show(song);
    }

    // Brings on someone else beside Yoohee, or the doll that is named.
    internal void ChangePartner(string name = null)
        => _beside.Become(_partner = name ?? RhythmDancers.Next(_partner, System.Random.Shared));

    // The dancers come on and the screen behind them lights up together.
    internal void ShowDancers(bool show)
    {
        _present = show;
        _floor.EnableInClassList("wm-rhythm-dancers--away", !show);
    }

    // Beat is where the song is, in beats, and NaN when nothing plays. Lit is how far the stage's
    // lamps are up and heat how much they move, both 0 to 1, and both are eased towards.
    internal void Tick(double beat, double bpm, double lit, double heat)
    {
        var now = RhythmAudio.Now;
        var step = Math.Min(now - _last, 0.1);
        _last = now;
        _lit += (lit - _lit) * (1 - Math.Exp(-step * 2.6));
        _heat += (heat - _heat) * (1 - Math.Exp(-step * 2.6));
        Drift(now);
        if (_scene == RhythmScene.Backstage)
            return;
        var pulse = Pulse(beat);
        Light(double.IsNaN(beat) ? now : beat, pulse);
        _screen.Tick(_scene == RhythmScene.Stage && _present, _song == null ? double.NaN : _song.Tempo.TimeOf(beat), pulse, _lit, now, step);
        foreach (var dancer in _dancers)
            switch (_scene)
            {
                case RhythmScene.Failed: dancer.Fall(now - _shown); break;
                case RhythmScene.Stage when !double.IsNaN(beat): dancer.Dance(beat, bpm); break;
                default: dancer.Idle(now); break;
            }
    }

    // A beat as something to move by: 1 as it lands and falling away to the next.
    internal static double Pulse(double beat)
    {
        if (double.IsNaN(beat))
            return 0;
        var left = 1 - (beat - Math.Floor(beat));
        return left * left;
    }

    private void Light(double beat, double pulse)
    {
        var grey = (int)Math.Round(255 * (DimStage + (1 - DimStage) * _lit * (0.92 + 0.08 * pulse)));
        if (grey != _tint)
        {
            _tint = grey;
            _stage.style.unityBackgroundImageTintColor = new Color { r = grey / 255f, g = grey / 255f, b = grey / 255f, a = 1f };
            foreach (var dancer in _dancers)
                dancer.Tint = (byte)(DimDancer + (255 - DimDancer) * _lit);
            _sky.style.opacity = 0.3f + 0.7f * grey / 255f;
        }
        for (var i = 0; i < Beams; i++)
        {
            // The lamps come on from the outside in, so the lanes' own are the last.
            var turn = i == 2 ? 2 : i is 1 or 3 ? 1 : 0;
            var on = Math.Clamp(_heat * 3.2 - turn, 0, 1);
            SetOpacity(_beams[i], on * (0.24 + 0.26 * pulse));
            SetOpacity(_flares[i], Math.Max(_lit * 0.35, on * (0.6 + 0.4 * pulse)));
            if (on > 0)
                _beams[i].style.rotate = new StyleRotate(new Rotate(new Angle(
                    (float)(Lamps[i].Lean + 9 * Math.Sin(beat * Math.PI / 8 + i * 1.7)), AngleUnit.Degree)));
        }
    }

    // Dust in the light, rising slowly and swaying, more of it to be seen as the lamps come up.
    private void Drift(double now)
    {
        var height = _root.layout.height;
        if (!(height > 1f))
            return;
        foreach (var mote in _motes)
        {
            var at = (now + mote.Start) / mote.Life % 1;
            mote.Element.style.translate = new StyleTranslate(new Translate(
                (float)Math.Sin(now * 0.4 + mote.Start) * 14f, height * (float)(1.05 - at * mote.Reach)));
            SetOpacity(mote.Element, Math.Sin(at * Math.PI) * (0.22 + 0.5 * _heat));
        }
    }

    internal static void SetOpacity(VisualElement element, double opacity)
    {
        var value = (float)Math.Clamp(opacity, 0, 1);
        if (Math.Abs(element.resolvedStyle.opacity - value) > 0.004f)
            element.style.opacity = value;
    }
}
