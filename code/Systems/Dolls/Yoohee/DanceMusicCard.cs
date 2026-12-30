using Il2CppInterop.Runtime;
using Jiangyu.Game.Audio;
using Jiangyu.Game.Ui.Components;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;
using Tooltip = Jiangyu.Game.Ui.Components.Tooltip;

namespace WOMENACE.Code;

// The song of a dance on the mission's HUD, in the colours of its Objectives panel: the cover, the title
// and the artist, how long is left, Skip and "Always skip". The bar along its foot is the song's own
// loudness from start to end, coloured as far as it has been played. Without music the card is one low
// row, and Play is where Skip was.
//
// It stands under the mission's name at the top left, beside the place of the column of squads. The column
// slides off the screen once the unit that is up has acted, and the card stays where it is. Barks come up
// in the middle of the top.
internal sealed class DanceMusicCard
{
    private const string Name = "wm-dance-music";
    // The column of squads ends at 66.
    private const float Top = 44f, Left = 74f;
    private const float Width = 264f, Padding = 7f;
    private const int Columns = 62;
    private const float ColumnPitch = 4f, ColumnWidth = 3f, ShapeHeight = 16f;
    // The time left is in whole seconds.
    private const float RefreshSeconds = 0.25f;

    private static readonly Color Backdrop = new(16f / 255f, 15f / 255f, 13f / 255f, 0.95f);
    private static readonly Color Frame = new(110f / 255f, 116f / 255f, 100f / 255f);
    private static readonly Color Bright = new(250f / 255f, 250f / 255f, 249f / 255f);
    private static readonly Color Dim = new(169f / 255f, 173f / 255f, 163f / 255f);
    private static readonly Color Gold = new(217f / 255f, 183f / 255f, 104f / 255f);
    private static readonly Color GoldFrame = new(125f / 255f, 108f / 255f, 73f / 255f);
    private static readonly Color ButtonFace = new(28f / 255f, 24f / 255f, 17f / 255f);
    private static readonly Color ButtonLit = new(52f / 255f, 44f / 255f, 30f / 255f);
    private static readonly Color Unplayed = new(91f / 255f, 95f / 255f, 87f / 255f);

    private readonly ModContext _context;
    private VisualElement _root, _played;
    private Label _left;
    private float _nextRefresh;

    internal Action Skipped { get; init; }
    internal Action Played { get; init; }
    internal Action<bool> AlwaysSkipSet { get; init; }

    // Whether the pointer is over it.
    internal bool Hovered { get; private set; }

    internal DanceMusicCard(ModContext context) => _context = context;

    internal void Open(RhythmSong song, bool playing)
    {
        Close();
        if (MissionHud.Root() == null)
        {
            _context.Log.Warn("dance: no mission screen to show the song on");
            return;
        }
        _root = Build(song, playing);
        MissionHud.UseFont(_root);
        MissionHud.Add(_root);
        _nextRefresh = 0f;
    }

    internal void Close()
    {
        if (_root == null)
            return;
        try { _root.RemoveFromHierarchy(); }
        catch { }
        Forget();
    }

    // The scene took it.
    internal void Forget()
    {
        _root = _played = null;
        _left = null;
        Hovered = false;
    }

    // Seconds into the song and its length, which is 0 until the song has been loaded.
    internal void Refresh(float seconds, float length)
    {
        if (_root == null || Time.unscaledTime < _nextRefresh)
            return;
        _nextRefresh = Time.unscaledTime + RefreshSeconds;
        if (_left == null || length <= 0f)
            return;
        var left = Mathf.Max(0, Mathf.CeilToInt(length - seconds));
        _left.text = $"{left / 60}:{left % 60:00}";
        _played.style.width = new StyleLength(Mathf.Clamp01(seconds / length) * Columns * ColumnPitch);
    }

    private VisualElement Build(RhythmSong song, bool playing)
    {
        var root = new VisualElement { name = Name };
        root.style.position = new StyleEnum<Position>(Position.Absolute);
        root.style.top = new StyleLength(Top);
        root.style.left = new StyleLength(Left);
        root.style.width = new StyleLength(Width);
        Pad(root, Padding, Padding);
        root.style.backgroundColor = new StyleColor(Backdrop);
        SetBorder(root, Frame, 1f);
        root.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
            (Action<PointerEnterEvent>)(_ => Hovered = true)));
        root.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
            (Action<PointerLeaveEvent>)(_ => Hovered = false)));

        var row = Row();
        root.Add(row);
        row.Add(MakeCover(song, playing ? 50f : 24f));
        if (playing)
        {
            var body = new VisualElement { pickingMode = PickingMode.Ignore };
            body.style.flexGrow = new StyleFloat(1f);
            body.style.flexShrink = new StyleFloat(1f);
            row.Add(body);

            var head = Row();
            body.Add(head);
            head.Add(Text(song.Title, 13f, Bright, grows: true));
            _left = Text("", 10f, Dim, grows: false);
            _left.style.marginLeft = new StyleLength(6f);
            head.Add(_left);
            body.Add(Text(song.Artist, 10f, Dim, grows: false));

            var foot = Row();
            foot.style.marginTop = new StyleLength(3f);
            foot.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            body.Add(foot);
            foot.Add(MakeButton(Locale.Text("WOMENACE::ui/dance_music_skip", "Skip"), Skipped));
            foot.Add(MakeAlwaysSkip());
            root.Add(MakeShape(song));
        }
        else
        {
            var names = new VisualElement { pickingMode = PickingMode.Ignore };
            names.style.flexGrow = new StyleFloat(1f);
            names.style.flexShrink = new StyleFloat(1f);
            names.Add(Text(song.Title, 11f, Bright, grows: false));
            names.Add(Text(song.Artist, 9f, Dim, grows: false));
            row.Add(names);
            row.Add(MakeButton(Locale.Text("WOMENACE::ui/dance_music_play", "Play"), Played));
            var always = MakeAlwaysSkip();
            always.style.marginLeft = new StyleLength(8f);
            row.Add(always);
        }
        return root;
    }

    private VisualElement MakeCover(RhythmSong song, float size)
    {
        var cover = new VisualElement { pickingMode = PickingMode.Ignore };
        cover.style.width = cover.style.height = new StyleLength(size);
        cover.style.flexShrink = new StyleFloat(0f);
        cover.style.marginRight = new StyleLength(8f);
        cover.style.backgroundSize = new StyleBackgroundSize(new BackgroundSize(BackgroundSizeType.Cover));
        if (RhythmSongList.Cover(_context, song) is { } picture)
            cover.style.backgroundImage = new StyleBackground(picture);
        return cover;
    }

    // The song's loudness twice over: grey, and in the song's colour behind an edge that moves along it.
    private VisualElement MakeShape(RhythmSong song)
    {
        var loudness = RhythmSongs.LoadScreen(song).Loudness(Columns);
        var shape = new VisualElement { pickingMode = PickingMode.Ignore };
        shape.style.height = new StyleLength(ShapeHeight);
        shape.style.marginTop = new StyleLength(6f);
        AddColumns(shape, loudness, Unplayed);
        _played = new VisualElement { pickingMode = PickingMode.Ignore };
        _played.style.position = new StyleEnum<Position>(Position.Absolute);
        _played.style.left = _played.style.top = _played.style.bottom = _played.style.width = new StyleLength(0f);
        _played.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
        AddColumns(_played, loudness, new Color(song.Colour.Red / 255f, song.Colour.Green / 255f, song.Colour.Blue / 255f));
        shape.Add(_played);
        return shape;
    }

    private static void AddColumns(VisualElement parent, float[] loudness, Color colour)
    {
        for (var i = 0; i < loudness.Length; i++)
        {
            var column = new VisualElement { pickingMode = PickingMode.Ignore };
            column.style.position = new StyleEnum<Position>(Position.Absolute);
            column.style.left = new StyleLength(i * ColumnPitch);
            column.style.bottom = new StyleLength(0f);
            column.style.width = new StyleLength(ColumnWidth);
            column.style.height = new StyleLength(Mathf.Max(1.5f, loudness[i] * ShapeHeight));
            column.style.backgroundColor = new StyleColor(colour);
            parent.Add(column);
        }
    }

    private static Button MakeButton(string text, Action pressed)
    {
        var button = new Button { focusable = false, text = text };
        button.style.height = new StyleLength(20f);
        button.style.fontSize = new StyleLength(10f);
        button.style.color = new StyleColor(Gold);
        button.style.backgroundColor = new StyleColor(ButtonFace);
        button.style.flexShrink = new StyleFloat(0f);
        ClearMargin(button);
        Pad(button, 11f, 0f);
        SetBorder(button, GoldFrame, 1f);
        button.clickable.clicked += (Action)(() =>
        {
            Sound.Click();
            pressed();
        });
        Light(button, ButtonFace, ButtonLit);
        return button;
    }

    private Button MakeAlwaysSkip()
    {
        var on = PlayerSettingsSystem.DanceMusicSkipped;
        var button = new Button { focusable = false };
        button.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
        button.style.alignItems = new StyleEnum<Align>(Align.Center);
        button.style.height = new StyleLength(20f);
        button.style.flexShrink = new StyleFloat(0f);
        button.style.backgroundColor = new StyleColor(Color.clear);
        ClearMargin(button);
        Pad(button, 0f, 0f);
        SetBorder(button, Color.clear, 0f);

        var box = new VisualElement { pickingMode = PickingMode.Ignore };
        box.style.width = box.style.height = new StyleLength(11f);
        box.style.marginRight = new StyleLength(5f);
        Pad(box, 1.5f, 1.5f);
        SetBorder(box, on ? Gold : Frame, 1f);
        var tick = new VisualElement { pickingMode = PickingMode.Ignore };
        tick.style.flexGrow = new StyleFloat(1f);
        tick.style.backgroundColor = new StyleColor(on ? Gold : Color.clear);
        box.Add(tick);
        button.Add(box);
        button.Add(Text(Locale.Text("WOMENACE::ui/dance_music_always", "Always skip"), 10f, Dim, grows: false));

        button.clickable.clicked += (Action)(() =>
        {
            Sound.Click();
            var skip = !PlayerSettingsSystem.DanceMusicSkipped;
            SetBorder(box, skip ? Gold : Frame, 1f);
            tick.style.backgroundColor = new StyleColor(skip ? Gold : Color.clear);
            AlwaysSkipSet(skip);
        });
        Tooltip.OnHover(button, () => new Tooltip("wm-dance-music-tip", 220)
            .Paragraph(Locale.Text("WOMENACE::ui/dance_music_always_tip", "Skip dance songs from now on. Dance buffs still apply.")));
        return button;
    }

    private static VisualElement Row()
    {
        var row = new VisualElement { pickingMode = PickingMode.Ignore };
        row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
        row.style.alignItems = new StyleEnum<Align>(Align.Center);
        return row;
    }

    // A long title is cut short with an ellipsis.
    private static Label Text(string text, float size, Color colour, bool grows)
    {
        var label = new Label(text) { pickingMode = PickingMode.Ignore };
        label.style.fontSize = new StyleLength(size);
        label.style.color = new StyleColor(colour);
        label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
        label.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
        label.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
        ClearMargin(label);
        Pad(label, 0f, 0f);
        if (grows)
        {
            label.style.flexGrow = new StyleFloat(1f);
            label.style.flexShrink = new StyleFloat(1f);
            label.style.flexBasis = new StyleLength(0f);
        }
        return label;
    }

    // Inline styles outrank a stylesheet's :hover, so a button lights itself.
    private static void Light(VisualElement element, Color rest, Color lit)
    {
        element.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
            (Action<PointerEnterEvent>)(_ => element.style.backgroundColor = new StyleColor(lit))));
        element.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
            (Action<PointerLeaveEvent>)(_ => element.style.backgroundColor = new StyleColor(rest))));
    }

    private static void ClearMargin(VisualElement element)
        => element.style.marginLeft = element.style.marginRight = element.style.marginTop = element.style.marginBottom = new StyleLength(0f);

    private static void Pad(VisualElement element, float across, float down)
    {
        element.style.paddingLeft = element.style.paddingRight = new StyleLength(across);
        element.style.paddingTop = element.style.paddingBottom = new StyleLength(down);
    }

    private static void SetBorder(VisualElement element, Color colour, float width)
    {
        element.style.borderLeftWidth = element.style.borderRightWidth = new StyleFloat(width);
        element.style.borderTopWidth = element.style.borderBottomWidth = new StyleFloat(width);
        element.style.borderLeftColor = element.style.borderRightColor = new StyleColor(colour);
        element.style.borderTopColor = element.style.borderBottomColor = new StyleColor(colour);
    }
}
