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
    private const int Beams = 5;
    // The lamps' places along the stage picture and down it, in panel units from its middle and top.
    private static readonly (float X, float Y, float Lean)[] Lamps = { (-557, 48, -20), (-252, 4, -9), (-21, 2, 0), (235, 4, 9), (555, 48, 20) };
    private const float DimStage = 0.2f;
    private const int DimDancer = 190;
    // Pieces of paper thrown for each step of strength.
    private const int PaperEach = 26;

    // Kept while the game is closed, so the next song to be played brings on someone else.
    private static string _partner;

    private readonly VisualElement _root, _stage, _sky, _figure, _floor;
    private readonly VisualElement[] _beams = new VisualElement[Beams], _flares = new VisualElement[Beams];
    private readonly RhythmDancer _beside;
    private readonly RhythmDancer[] _dancers;
    private readonly RhythmAir _air = new();
    private readonly RhythmAirLayer _far, _near;
    private readonly RhythmScreen _screen;
    private RhythmScene _scene;
    private RhythmSong _song;
    private bool _present;
    private double _shown, _drifted, _last = RhythmAudio.Now;
    private double _lit, _heat;
    private int _tint = -1;
    // The colour of the light in the air, which goes over to the chosen song's.
    private System.Numerics.Vector3? _colour;
    private double _thrown = double.MaxValue;
    private int _pieces;
    private bool _gold;

    // The sheet of what floats in the air, which the hits throw off sparks from as well.
    internal Texture2D Sheet { get; }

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
        Sheet = context.Assets.Load<Texture2D>("rhythm__air");
        if (Sheet == null)
            context.Log.Warn("rhythm: texture rhythm__air is not in the mod bundles");
        _far = new RhythmAirLayer(Find("air-far"), Sheet);
        _near = new RhythmAirLayer(Find("air-near"), Sheet);
    }

    // Figure is whether Yoohee is in the picture, where the scene has her at all.
    internal void Show(RhythmScene scene, bool figure = true)
    {
        _figure.SetVisible(figure && scene is (RhythmScene.Backstage or RhythmScene.Result));
        if (scene == _scene && _shown > 0)
            return;
        _scene = scene;
        _shown = RhythmAudio.Now;
        foreach (var value in Enum.GetValues<RhythmScene>())
            _root.EnableInClassList("wm-rhythm-back--" + value.ToString().ToLowerInvariant(), value == scene);
        if (scene == RhythmScene.Backstage)
            _screen.Cut();
    }

    // Throws paper for a cleared song in a moment, more of it the stronger its dance, and gold for a full combo.
    internal void Celebrate(int strength, bool fullCombo, double after)
        => (_pieces, _gold, _thrown) = (strength * PaperEach, fullCombo, RhythmAudio.Now + after);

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

    // Beat is where the song that is playing or chosen is, in beats, and NaN when nothing plays. Lit is how
    // far the stage's lamps are up and heat how much they move, both 0 to 1, and both are eased towards.
    internal void Tick(double beat, RhythmSong song, double lit, double heat)
    {
        var now = RhythmAudio.Now;
        var step = Math.Min(now - _last, 0.1);
        _last = now;
        _lit += (lit - _lit) * (1 - Math.Exp(-step * 2.6));
        _heat += (heat - _heat) * (1 - Math.Exp(-step * 2.6));
        Drift(now, beat, song, step);
        if (_scene == RhythmScene.Backstage)
            return;
        var pulse = RhythmTempo.Pulse(beat);
        Light(double.IsNaN(beat) ? now : beat, pulse);
        _screen.Tick(_scene == RhythmScene.Stage && _present, _song == null ? double.NaN : _song.Tempo.TimeOf(beat), pulse, _lit, now, step);
        foreach (var dancer in _dancers)
            switch (_scene)
            {
                case RhythmScene.Failed: dancer.Fall(now - _shown); break;
                case RhythmScene.Stage when !double.IsNaN(beat): dancer.Dance(beat, song.Tempo.Bpm); break;
                default: dancer.Idle(now); break;
            }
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

    // What floats in front of the scene, in the song's colour.
    private void Drift(double now, double beat, RhythmSong song, double step)
    {
        var room = _root.layout;
        if (!(room.height > 1f))
            return;
        var colour = new System.Numerics.Vector3(song.Colour.Red, song.Colour.Green, song.Colour.Blue);
        _colour = _colour is { } last ? System.Numerics.Vector3.Lerp(last, colour, (float)(1 - Math.Exp(-step * 3))) : colour;
        if (_scene == RhythmScene.Stage && now - _drifted < RhythmScreen.PaintSeconds)
            return;
        _drifted = now;
        var air = new RhythmWeather
        {
            Scene = _scene,
            Width = room.width,
            Height = room.height,
            Seconds = now,
            Beat = beat,
            Colour = _colour.Value,
            Heat = _heat,
            Thrown = now - _thrown,
            Pieces = _pieces,
            Gold = _gold,
        };
        _air.Far(air, _far.Quads);
        _air.Near(air, _near.Quads);
        _far.Draw();
        _near.Draw();
    }

    internal static void SetOpacity(VisualElement element, double opacity)
    {
        var value = (float)Math.Clamp(opacity, 0, 1);
        if (Math.Abs(element.resolvedStyle.opacity - value) > 0.004f)
            element.style.opacity = value;
    }
}
