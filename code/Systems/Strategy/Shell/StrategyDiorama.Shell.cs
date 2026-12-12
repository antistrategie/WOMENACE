using Il2CppMenace.UI;
using Jiangyu.Game.Audio;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The shell: a strip of contents along the top and bottom of a strategy screen, over the room. The
// top one holds the title and the resources. The bottom one holds the destinations: every screen
// in one row, grouped by the room it is in.
//
// The shell is ours (diorama/shell), added to the vanilla screen's own root so the game's dialogs
// and tooltips stay above it. Everything it does is vanilla's: a destination clicks the vanilla tab
// bar's button for that screen, and the resources are the vanilla displays, moved into the top bar
// by shell.uss, which is attached to the screen root and switched on by a class. Taking the class
// off returns the screen to vanilla.
//
// The home screens (mission select during an operation, the system map outside one) have two views.
// Home is the room from its own camera with the vanilla panels put away. Operations is the holotable
// with them shown.
public sealed partial class StrategyDiorama
{
    private static readonly HashSet<string> HomeScreens = new() { VanillaUi.Screens.MissionSelect, VanillaUi.Screens.SystemMap };

    // What the shell shows for a screen: the room and, where the room holds more than one screen,
    // the screen.
    private readonly record struct ShellLook(LocalisedText Room, LocalisedText Screen)
    {
        public string RoomKey => Room.Key;
    }

    private static readonly HashSet<string> ShellScreens = new()
    {
        VanillaUi.Screens.MissionSelect, VanillaUi.Screens.SystemMap, VanillaUi.Screens.Armory, VanillaUi.Screens.Hiring,
        VanillaUi.Screens.BlackMarket, VanillaUi.Screens.Workshop, VanillaUi.Screens.ShipUpgrades,
        VanillaUi.Screens.OperationSelect, VanillaUi.Screens.MissionPrep, VanillaUi.Screens.OperationResult,
    };

    // A screen's own actions on the bottom bar: the vanilla buttons the two actions press, their
    // labels (none for the words on the vanilla button), whether the lesser one is a retreat or a
    // loss, the vanilla label that names what they act on, and whether the main one goes out
    // through the bars.
    private readonly record struct ShellActions(string Primary, LocalisedText PrimaryLabel,
        string Secondary, LocalisedText SecondaryLabel, bool SecondaryDanger, string Info, bool ThroughBars);

    private ShellActions? ActionsFor(string screenName, bool onOperations) => screenName switch
    {
        VanillaUi.Screens.MissionSelect when onOperations => new(VanillaUi.Elements.PlanMissionButton, new LocalisedText("WOMENACE::ui/shell/plan_mission", "PLAN MISSION"),
            VanillaUi.Elements.AbortButton, new LocalisedText("WOMENACE::ui/shell/abort_operation", "ABORT OPERATION"), true, VanillaUi.Elements.MissionName, false),
        VanillaUi.Screens.OperationSelect => new(VanillaUi.Elements.StartOperationButton, new LocalisedText("WOMENACE::ui/shell/start_operation", "START OPERATION"),
            VanillaUi.Elements.CloseButton, new LocalisedText("WOMENACE::ui/shell/back", "BACK"), false, VanillaUi.Elements.OperationNameRow, false),
        VanillaUi.Screens.MissionPrep => new(VanillaUi.Elements.StartMissionButton, new LocalisedText("WOMENACE::ui/shell/start_mission", "START MISSION"),
            VanillaUi.Elements.AbortButton, new LocalisedText("WOMENACE::ui/shell/back", "BACK"), false, null, true),
        VanillaUi.Screens.OperationResult => new(ReportForward(), default, VanillaUi.Elements.ReportBack, default, false, null, false),
        _ => null,
    };

    // The report's actions stand under its column, side by side, with nothing between them.
    private static bool ActsUnderColumn(string screenName) => screenName == VanillaUi.Screens.OperationResult;

    private static readonly LocalisedText OpsRoom = new LocalisedText("WOMENACE::ui/shell/ops_room", "OPS ROOM");
    private static readonly LocalisedText WeaponRoom = new LocalisedText("WOMENACE::ui/shell/weapon_room", "WEAPON ROOM");
    private static readonly LocalisedText RefittingRoom = new LocalisedText("WOMENACE::ui/shell/refitting_room", "REFITTING ROOM");

    private static ShellLook LookFor(string screenName) => screenName switch
    {
        VanillaUi.Screens.Armory => new(RefittingRoom, new LocalisedText("WOMENACE::ui/shell/tab_roster", "ROSTER")),
        VanillaUi.Screens.Hiring => new(RefittingRoom, new LocalisedText("WOMENACE::ui/shell/nav_recruitment", "RECRUITMENT")),
        VanillaUi.Screens.BlackMarket => new(OpsRoom, new LocalisedText("WOMENACE::ui/shell/market", "MARKET")),
        // Kalina's shop is hosted on the workshop screen and stands in the ops room.
        VanillaUi.Screens.Workshop when ShopSystem.IsShopOpen => new(OpsRoom, new LocalisedText("WOMENACE::ui/shell/tab_kalina", "KALINA'S SHOP")),
        // The workshop's stations change without a screen change, which applies the screen again.
        VanillaUi.Screens.Workshop => WorkshopStation switch
        {
            CalibrateStation => new(WeaponRoom, new LocalisedText("WOMENACE::ui/shell/nav_calibration", "CALIBRATION")),
            DisassembleStation => new(WeaponRoom, new LocalisedText("WOMENACE::ui/shell/nav_disassembly", "DISASSEMBLY")),
            _ => new(WeaponRoom, new LocalisedText("WOMENACE::ui/shell/nav_assembly", "ASSEMBLY")),
        },
        VanillaUi.Screens.ShipUpgrades => new(OpsRoom, new LocalisedText("WOMENACE::ui/shell/oci", "O.C.I.")),
        VanillaUi.Screens.OperationSelect => new(OpsRoom, new LocalisedText("WOMENACE::ui/shell/operations_title", "OPERATIONS")),
        VanillaUi.Screens.MissionPrep => new(OpsRoom, new LocalisedText("WOMENACE::ui/shell/mission_prep", "DEPLOYMENT")),
        VanillaUi.Screens.OperationResult => new(OpsRoom, new LocalisedText("WOMENACE::ui/shell/operation_report", "OPERATION REPORT")),
        _ => new(OpsRoom, default),
    };

    // A screen that is stepped into and backed out of (an operation's briefing, mission
    // preparation, the operation's report) has its own two actions along the bottom and no
    // destinations.
    private static bool ShowsDestinations(string screenName) =>
        screenName is not (VanillaUi.Screens.OperationSelect or VanillaUi.Screens.MissionPrep or VanillaUi.Screens.OperationResult);
    // The running operation's name, as mission select's header shows it.
    private string _operationName;
    private const string ShellUxml = "diorama/shell";
    private const string ShellOnClass = "wm-shell-on";
    private const string HomeViewClass = "wm-view-home";
    private const string OperationsViewClass = "wm-view-operations";
    private const string CaptionClass = "wui-res-caption";

    private enum HomeView { Home, Operations }

    private HomeView _homeView;
    private string _policyScreen;
    private VisualElement _shell;
    private VisualElement _shellRoot;

    private static readonly (string Element, LocalisedText Caption)[] ResourceCaptions =
    {
        (VanillaUi.Elements.PromotionPoints, new LocalisedText("WOMENACE::ui/shell/promotion", "PROMOTION")),
        (VanillaUi.Elements.OciPoints, new LocalisedText("WOMENACE::ui/shell/oci_points", "O.C.I.")),
        (VanillaUi.Elements.Authority, new LocalisedText("WOMENACE::ui/shell/authority", "AUTHORITY")),
        (VanillaUi.Elements.Squaddies, new LocalisedText("WOMENACE::ui/shell/dummies", "DUMMIES")),
    };

    // A destination on the bottom row: its button, the room whose group it stands in, where it
    // goes, and for the Workshop, which is one screen doing three things, the station.
    private readonly record struct Destination(string Element, string RoomKey, VanillaNavigation.Target Target, int Station = -1);

    private static readonly Destination[] Destinations =
    {
        new("wm-nav-oci", OpsRoom.Key, VanillaNavigation.Target.Oci),
        new("wm-nav-market", OpsRoom.Key, VanillaNavigation.Target.Market),
        new("wm-nav-kalina", OpsRoom.Key, VanillaNavigation.Target.Shop),
        new("wm-nav-roster", RefittingRoom.Key, VanillaNavigation.Target.Armory),
        new("wm-nav-recruit", RefittingRoom.Key, VanillaNavigation.Target.Hiring),
        new("wm-nav-assembly", WeaponRoom.Key, VanillaNavigation.Target.Workshop, AssembleStation),
        new("wm-nav-disassembly", WeaponRoom.Key, VanillaNavigation.Target.Workshop, DisassembleStation),
        new("wm-nav-calibration", WeaponRoom.Key, VanillaNavigation.Target.Workshop, CalibrateStation),
    };

    private static readonly (string Element, string RoomKey)[] DestinationGroups =
    {
        ("wm-nav-group-ops", OpsRoom.Key),
        ("wm-nav-group-refitting", RefittingRoom.Key),
        ("wm-nav-group-weapon", WeaponRoom.Key),
    };

    private static bool IsHere(Destination destination, string screenName) => destination.Target switch
    {
        VanillaNavigation.Target.Oci => screenName == VanillaUi.Screens.ShipUpgrades,
        VanillaNavigation.Target.Market => screenName == VanillaUi.Screens.BlackMarket,
        VanillaNavigation.Target.Shop => screenName == VanillaUi.Screens.Workshop && ShopSystem.IsShopOpen,
        VanillaNavigation.Target.Armory => screenName == VanillaUi.Screens.Armory,
        VanillaNavigation.Target.Hiring => screenName == VanillaUi.Screens.Hiring,
        VanillaNavigation.Target.Workshop => screenName == VanillaUi.Screens.Workshop && !ShopSystem.IsShopOpen
            && WorkshopStation == destination.Station,
        _ => false,
    };

    private const float ArriveAtStationSeconds = 5f;
    // The Workshop's own switches, which are there once its panels are.
    private const string WorkshopPanelsName = "wm-workshop-tabs";

    private void GoTo(Destination destination)
    {
        _scene.ArriveAtStation = null;
        if (destination.Station < 0)
        {
            // Kalina's shop opens over the Workshop's own screen, where calibration's panels
            // would stay under it.
            if (destination.Target == VanillaNavigation.Target.Shop && _policyScreen == VanillaUi.Screens.Workshop)
                CalibrationUISystem.Instance?.Close();
            GoTo(destination.Target);
            return;
        }
        if (_policyScreen == VanillaUi.Screens.Workshop && !ShopSystem.IsShopOpen)
        {
            GoToStation(destination.Station);
            return;
        }
        _scene.ArriveAtStation = destination.Station;
        _scene.ArriveAtStationUntil = UnityEngine.Time.unscaledTime + ArriveAtStationSeconds;
        GoTo(VanillaNavigation.Target.Workshop);
    }

    // Arriving on a home screen shows Home. Closing an operation's briefing returns to the map it
    // was opened from.
    private void TrackHomeView(string screenName)
    {
        var arriving = screenName != _policyScreen && screenName != null && HomeScreens.Contains(screenName);
        // The view is kept where the home screen was only stepped away from: a briefing or mission
        // preparation backed out of, or screens without the shell that covered it (the pause menu).
        // Judged by the last screen that wore the shell, since vanilla passes through others between.
        var steppedBack = _lastShellScreen == VanillaUi.Screens.OperationSelect || _lastShellScreen == VanillaUi.Screens.MissionPrep
            || _lastShellScreen == screenName;
        if (arriving && (!steppedBack || _scene.ArriveOnOperations))
        {
            _homeView = _scene.ArriveOnOperations ? HomeView.Operations : HomeView.Home;
            _scene.ArriveOnOperations = false;
        }
        if (arriving && _intelOnReturn)
        {
            _intelOnReturn = false;
            _homeView = HomeView.Home;
            Context.Coroutines.Start(OpenIntelOnArrival());
        }
        if (screenName != null && ShellScreens.Contains(screenName))
            _lastShellScreen = screenName;
        _policyScreen = screenName;
    }

    // The last screen that wore the shell in this scene.
    private string _lastShellScreen;

    private bool OnHomeView(string screenName) =>
        screenName != null && HomeScreens.Contains(screenName) && _homeView == HomeView.Home;

    private void SetHomeView(HomeView view)
    {
        if (_homeView == view)
            return;
        _homeView = view;
        Sound.Click();
        // Both views are in the ops room, so the camera travels between them (see Frame).
        ApplyScreenPolicy();
    }

    private const float GlideSeconds = 0.9f;

    private const string PanHintName = "wm-pan-hint";

    // A view the player can turn says so at the foot of the frame, midway between the panels:
    // the Squads hall, mission preparation's map, mission select's planet and O.C.I.'s ship.
    // Not while the equipment picker is open over that part of the frame.
    private void DrivePanHint(VisualElement shell, bool covered)
    {
        var on = !covered && !_staging.SquadPickerOpen && ((_policyScreen == VanillaUi.Screens.MissionPrep && _prep.OrbitOn) || ((_policyScreen == ArmoryScreen || _policyScreen == VanillaUi.Screens.Hiring) && _staging.Stage != null)
            || _missions.PlanetOrbitOn || _oci.On);
        // Asked every frame: the hint is found once a shell, and its style touched on a change.
        if (_panHint?.parent != shell)
            (_panHint, _panHintOn) = (null, false);
        if (on == _panHintOn)
            return;
        _panHintOn = on;
        var hint = _panHint;
        if (hint == null)
        {
            hint = new VisualElement { name = PanHintName, pickingMode = PickingMode.Ignore };
            hint.AddToClassList("wm-pan-hint");
            foreach (var (key, action) in new[]
            {
                (new LocalisedText("WOMENACE::ui/shell/pan_key", "MMB"), new LocalisedText("WOMENACE::ui/shell/pan_action", "ROTATE")),
                (new LocalisedText("WOMENACE::ui/shell/zoom_key", "SCROLL"), new LocalisedText("WOMENACE::ui/shell/zoom_action", "ZOOM")),
            })
            {
                var input = new Label(key.Resolve()) { pickingMode = PickingMode.Ignore };
                input.AddToClassList("wm-pan-hint__key");
                var does = new Label(action.Resolve()) { pickingMode = PickingMode.Ignore };
                does.AddToClassList("wm-pan-hint__action");
                hint.Add(input);
                hint.Add(does);
            }
            shell.Add(hint);
            _panHint = hint;
            PlacePanHint();
        }
        hint.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
    }

    private VisualElement _panHint;
    private bool _panHintOn;

    // The screen's root keeps to 16:9 in the middle of a wider or a taller screen, as vanilla lays
    // it out. The shell covers the whole screen, so what it draws over the room (the tags, the
    // cards' click targets, the black) is placed in the screen's own coordinates and reaches its
    // edges, while the bars' contents keep to the root. These are how far the root stands in
    // from the screen's left, top, right and bottom.
    private (float Left, float Top, float Right, float Bottom)? _shellInset;
    private const float BarPadding = 32f;

    private static UnityEngine.Rect Middle16By9(UnityEngine.Rect screen)
    {
        var (width, height) = (MathF.Min(screen.width, screen.height * 16f / 9f), MathF.Min(screen.height, screen.width * 9f / 16f));
        return new UnityEngine.Rect(screen.x + (screen.width - width) / 2f, screen.y + (screen.height - height) / 2f, width, height);
    }

    // Kalina's shop is added to the workshop screen's root by its own injection, which can land
    // after the shell has gone last in the root and so stand over the shutters. It goes back under
    // the shell whenever the shutters move.
    private static void KeepShopUnderShell(VisualElement shell)
    {
        var root = shell.parent;
        var shop = root != null ? UI.Find(root, UiSelector.Name(ShopSystem.RootName)) : null;
        if (shop != null && shop.parent == root && root.IndexOf(shop) > root.IndexOf(shell))
            shop.PlaceBehind(shell);
    }

    private void PlaceShell(VisualElement shell)
    {
        KeepShopUnderShell(shell);
        var root = shell.parent;
        var whole = root?.panel?.visualTree;
        if (whole == null)
            return;
        var (inner, outer) = (root.worldBound, whole.worldBound);
        if (!(outer.width > 1f) || !(outer.height > 1f))
            return;
        // A screen just opened has no layout on its first frame, which is the frame its shell is
        // made on, and a shell left to the root's size then shows the room either side of its
        // black. Its root will be the screen's middle 16:9, so that is where it is taken to be.
        if (!(inner.width > 1f))
            inner = Middle16By9(outer);
        var inset = (MathF.Max(inner.xMin - outer.xMin, 0f), MathF.Max(inner.yMin - outer.yMin, 0f),
            MathF.Max(outer.xMax - inner.xMax, 0f), MathF.Max(outer.yMax - inner.yMax, 0f));
        if (_shellInset is { } was && MathF.Abs(was.Left - inset.Item1) + MathF.Abs(was.Top - inset.Item2)
            + MathF.Abs(was.Right - inset.Item3) + MathF.Abs(was.Bottom - inset.Item4) < 0.5f)
            return;
        _shellInset = inset;
        var (left, top, right, bottom) = inset;
        shell.style.left = -left;
        shell.style.top = -top;
        shell.style.right = -right;
        shell.style.bottom = -bottom;
        foreach (var (name, above) in new[] { ("wm-shell-top", true), ("wm-shell-bottom", false) })
        {
            var bar = UI.Find(shell, UiSelector.Name(name));
            if (bar == null)
                continue;
            bar.style.paddingLeft = BarPadding + left;
            bar.style.paddingRight = BarPadding + right;
            if (above)
                bar.style.marginTop = top;
            else
                bar.style.marginBottom = bottom;
        }
        PlaceActions();
        PlacePanHint();
        // The black is half the shell's height each, and stands by the shell's edges.
        if (!shell.ClassListContains(BarsClosedClass))
            MoveBars(shell, shell.ClassListContains(BarsEventClass) ? BarEventHeight : BarsOpen);
        // A screen's own layout reaches the screen's edges where it has to (see LayOutMarket).
        ApplyHome(_homeScreen, _homeRoomShown);
    }

    // Raised over the destinations, the actions stand at the root's two sides.
    private void PlaceActions()
    {
        var row = _shell != null ? UI.Find(_shell, UiSelector.Name("wm-shell-actions")) : null;
        if (row == null)
            return;
        var raised = row.ClassListContains("wui-act-row--raised");
        row.style.left = raised && _shellInset is { } a ? BarPadding + a.Left : StyleKeyword.Null;
        row.style.right = raised && _shellInset is { } b ? BarPadding + b.Right : StyleKeyword.Null;
    }

    // The hint is placed by its rules from the root's left and foot.
    private void PlacePanHint()
    {
        if (_panHint == null || _shellInset is not { } inset)
            return;
        _panHint.style.marginLeft = inset.Left;
        _panHint.style.marginBottom = inset.Bottom;
    }

    private static readonly string[] OperationsPanels = { VanillaUi.Elements.Hud, VanillaUi.Elements.MissionBoard, VanillaUi.Elements.MissionDetails, OpsRowsName };

    // The Operations view's panels, found once for the screen root they were found under: the
    // fade runs every frame of a camera travel.
    private readonly VisualElement[] _operationsPanels = new VisualElement[OperationsPanels.Length];
    private VisualElement _operationsPanelsRoot;

    // How far the Operations view has arrived, 0 to 1: the hologram's strength and its panels' opacity.
    private void SetOperationsFade(float k)
    {
        try
        {
            SetMarkersFade(k);
            if (_shellRoot == null)
                return;
            if (_operationsPanelsRoot != _shellRoot)
            {
                _operationsPanelsRoot = _shellRoot;
                for (var i = 0; i < OperationsPanels.Length; i++)
                    _operationsPanels[i] = UI.Find(_shellRoot, UiSelector.Name(OperationsPanels[i]));
            }
            foreach (var panel in _operationsPanels)
                if (panel != null && panel.parent == _shellRoot)
                    panel.style.opacity = k >= 1f ? StyleKeyword.Null : k;
        }
        catch { }
    }

    private bool _homePending;
    private string _homeScreen;
    private bool _homeRoomShown;

    // The shell goes on in the frame the screen opens, so the screen never shows without it. The
    // screen policy runs inside the UI manager's own calls, and a panel in the middle of a layout
    // pass refuses hierarchy changes: then the shell is applied on the next frame instead.
    private void ApplyHome(string screenName, bool roomShown)
    {
        _homeScreen = screenName;
        _homeRoomShown = roomShown;
        // Asked from inside the shell going on (a new shell's first frame runs at once and places
        // it), the apply under way lays the screen out after it.
        if (_homePending || _showingShell)
            return;
        try
        {
            ApplyHomeNow();
        }
        catch (Exception)
        {
            _homePending = true;
            Context.Coroutines.Start(ApplyHomeNextFrame());
        }
    }

    private System.Collections.IEnumerator ApplyHomeNextFrame()
    {
        yield return null;
        _homePending = false;
        try
        {
            ApplyHomeNow();
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"strategy UI: shell failed, the screen stays vanilla: {ex.GetType().Name}: {ex.Message}");
            ClearHome();
        }
    }

    private void ApplyHomeNow()
    {
        if (!Enabled)
        {
            ClearHome();
            return;
        }
        var active = UIManager.Get()?.GetActiveScreen();
        var screenName = active != null ? active.GetIl2CppType().Name : null;
        // A screen without the shell (the pause menu, a conversation) covers the one that wears it.
        // The shell stays on, so the screen underneath comes back as it was left.
        if (!_homeRoomShown || screenName != _homeScreen || screenName == null || !ShellScreens.Contains(screenName))
            return;
        bool shown;
        _showingShell = true;
        try
        {
            shown = ShowShell(screenName);
        }
        finally
        {
            _showingShell = false;
        }
        if (!shown)
        {
            ClearHome();
            return;
        }
        var home = HomeScreens.Contains(screenName);
        SetHomeLayout(home && _homeView == HomeView.Operations, screenName);
        LayOutScreen(screenName, _shellRoot);
    }

    private bool _showingShell;

    private bool ShowShell(string screenName)
    {
        var document = UIManager.Get()?.GetActiveScreen()?.m_Container?.rootVisualElement;
        var root = document != null ? UI.Find(document, UiSelector.Class(VanillaUi.Elements.ScreenRootClass)) : null;
        // Mission preparation has no tab bar, and so no resources on its top bar, as in vanilla.
        var bar = VanillaNavigation.ActiveTabBar();
        if (root == null || (bar == null && screenName != VanillaUi.Screens.MissionPrep)
            || (bar != null && !VanillaUi.Require(Context, screenName, bar, VanillaUi.Elements.TabBarButtons, VanillaUi.Elements.TabBarResources)))
            return false;

        var fresh = _shell == null || _shellRoot != root || _shell.parent != root;
        if (fresh)
        {
            RemoveShell();
            var tree = Context.Assets.Load<VisualTreeAsset>(ShellUxml);
            FontWarmupSystem.WarmLoaded();
            if (tree == null)
                return false;
            _shell = tree.Instantiate();
            _shell.pickingMode = PickingMode.Ignore;
            _shell.style.position = Position.Absolute;
            _shell.style.left = 0;
            _shell.style.top = 0;
            _shell.style.right = 0;
            _shell.style.bottom = 0;
            _shellInset = null;
            UI.Localise(_shell);
            // The ship's name is found by name (the O.C.I. screen gives it to vanilla's ship panel), so it is set here rather than through a localised UXML name.
            SetText("wm-shell-ship", Locale.Text("WOMENACE::ui/shell/ship", "MCV ELMO"));
            // MENACE's bold face (Jura-Bold), set outright as the shell's font.
            VanillaNavigation.ApplyGameFont(_shell);
            root.Add(_shell);
            _shellRoot = root;
            ShareStyles(root);
            // Open, unless an arrival below shuts them to open them.
            MoveBars(_shell, BarsOpen);
            WireShell();
            if (bar != null)
            {
                AddResourceCaptions(bar);
                LayOutResources(bar);
            }
        }
        // The bars open on arriving in another room and on the first arrival of all, which make a
        // new shell, and after a cut that stayed on this screen (Kalina's shop to the workshop
        // under it), which keeps the shell it shut.
        var arrivedIn = LookFor(screenName).RoomKey;
        if (_scene.ArrivedThroughBars || (fresh && _scene.ShellRoom != arrivedIn))
        {
            _scene.ShellRoom = arrivedIn;
            Context.Coroutines.Start(OpenBars(_shell));
        }
        _scene.ArrivedThroughBars = false;
        // The shell goes last in the root, over the screen's panels, with the tab bar that holds
        // the vanilla resources and the Intel board's vanilla lists over it.
        var messages = UI.Find(root, UiSelector.TypeName(VanillaUi.Elements.MessagesPanel));
        var factions = UI.Find(root, UiSelector.TypeName(VanillaUi.Elements.StoryFactionList));
        if (messages != null && messages.parent != root)
            messages = null;
        if (factions != null && factions.parent != root)
            factions = null;
        RememberOrder(root, bar, messages, factions);
        OrderLast(root, _shell, bar, messages, factions);
        RefreshIntel(messages, factions);

        root.EnableInClassList(ShellOnClass, true);
        var homeScreen = HomeScreens.Contains(screenName);
        root.EnableInClassList(HomeViewClass, homeScreen && _homeView == HomeView.Home);
        root.EnableInClassList(OperationsViewClass, homeScreen && _homeView == HomeView.Operations);
        RefreshShell(document, screenName, bar);
        // Last, once the shell is all there: the drive's first frame runs at once.
        if (fresh)
            Context.Coroutines.Start(DriveShell(_shell));
        return true;
    }

    private bool _shellShop;

    // The vanilla buttons the bottom bar's two actions press, by name, on the Operations view.
    private string _actionPrimary;
    private string _actionSecondary;

    private void ClickVanilla(string name)
    {
        var button = VanillaButton(name);
        if (button == null || !button.IsInteractable())
            return;
        button.OnClicked(MouseButton.LeftMouse);
    }

    private InteractiveElement VanillaButton(string name) =>
        name != null && _shellRoot != null ? UI.Find(_shellRoot, UiSelector.Name(name))?.TryCast<InteractiveElement>() : null;

    private bool VanillaUsable(string name) => VanillaButton(name)?.IsInteractable() ?? false;

    // An action's label: the shell's own, or the words on the vanilla button it presses.
    private string ActionLabel(LocalisedText label, string vanilla) =>
        label.HasText ? label.Resolve() : VanillaText(vanilla).ToUpperInvariant();

    private bool _actionThroughBars;

    // The text of a vanilla label by name, or of the first label inside the element of that name.
    private string VanillaText(string name)
    {
        var element = _shellRoot != null ? UI.Find(_shellRoot, UiSelector.Name(name)) : null;
        if (element == null)
            return "";
        var label = element.TryCast<Label>() ?? UI.Find(element, UiSelector.Type<Label>())?.TryCast<Label>();
        return label?.text ?? "";
    }

    // A screen's own actions, each a press of the vanilla button. They stand along the bottom
    // where the screen has no destinations, and over the destinations where it has.
    private void RefreshActions(string screenName, bool onOperations)
    {
        var actions = ActionsFor(screenName, onOperations);
        Show("wm-shell-actions", actions != null);
        var row = UI.Find(_shell, UiSelector.Name("wm-shell-actions"));
        row?.EnableInClassList("wui-act-row--raised", ShowsDestinations(screenName));
        row?.EnableInClassList("wui-act-row--column", ActsUnderColumn(screenName));
        PlaceActions();
        _actionPrimary = actions?.Primary;
        _actionSecondary = actions?.Secondary;
        _actionThroughBars = actions?.ThroughBars ?? false;
        if (actions is not { } a || _shellRoot == null)
            return;
        SetText("wm-act-primary-label", ActionLabel(a.PrimaryLabel, a.Primary));
        SetText("wm-act-secondary-label", ActionLabel(a.SecondaryLabel, a.Secondary));
        UI.Find(_shell, UiSelector.Name("wm-act-secondary"))?.EnableInClassList("wui-act--danger", a.SecondaryDanger);
        SetText("wm-act-info", a.Info != null ? VanillaText(a.Info).ToUpperInvariant() : "");
        foreach (var (element, vanilla) in new[] { ("wm-act-primary", a.Primary), ("wm-act-secondary", a.Secondary) })
            UI.Find(_shell, UiSelector.Name(element))?.EnableInClassList("wui-act--off", !VanillaUsable(vanilla));
    }

    private readonly List<(VisualElement Child, VisualElement After)> _shellOrder = new();

    // Where vanilla's children stood among their siblings before the shell reordered them, so they
    // go back there when it comes off. Their vanilla layout depends on it.
    private void RememberOrder(VisualElement root, params VisualElement[] children)
    {
        foreach (var child in children)
        {
            if (child == null || child.parent != root || _shellOrder.Any(o => o.Child == child))
                continue;
            var index = root.IndexOf(child);
            _shellOrder.Add((child, index > 0 ? root.ElementAt(index - 1) : null));
        }
    }

    private void RestoreOrder()
    {
        // Twice: a child placed after a sibling that itself moves later lands right on the second pass.
        foreach (var (child, after) in _shellOrder.Concat(_shellOrder).ToList())
        {
            try
            {
                if (child?.parent == null)
                    continue;
                if (after != null && after.parent == child.parent)
                    child.PlaceInFront(after);
                else
                    child.SendToBack();
            }
            catch { }
        }
        _shellOrder.Clear();
    }

    // Puts the given children last in the root, in this order, and only when they are not already.
    private static void OrderLast(VisualElement root, params VisualElement[] children)
    {
        var wanted = children.Where(c => c != null).ToList();
        var first = root.childCount - wanted.Count;
        var ordered = first >= 0;
        for (var i = 0; ordered && i < wanted.Count; i++)
            ordered = root.ElementAt(first + i) == wanted[i];
        if (ordered)
            return;
        foreach (var child in wanted)
            child.BringToFront();
    }

    private bool _intelOpen;

    // Whether vanilla's event dialog plays over the screen. The room's clickable parts (the
    // Dinergate, the holotable) answer no clicks under it, as their tags show none.
    private bool _eventShowing;

    // Applies an inline style to a vanilla element and remembers how to take it off again.
    private void Inline(VisualElement element, Action<VisualElement> apply, Action<VisualElement> undo)
    {
        if (element == null)
            return;
        apply(element);
        Remember(element, undo.Method, () => undo(element));
    }

    // Inline, for a layout written against an element's style alone.
    private void InlineStyle(VisualElement element, Action<IStyle> apply, Action<IStyle> undo)
    {
        if (element == null)
            return;
        apply(element.style);
        Remember(element, undo.Method, () => undo(element.style));
    }

    // How to put a vanilla element back where it stands now among its siblings, after the shell
    // has moved it elsewhere: its vanilla layout depends on its place.
    private static Action PutBack(VisualElement element)
    {
        var (home, index) = (element.parent, element.parent?.IndexOf(element) ?? 0);
        return () =>
        {
            if (home != null)
                home.Insert(Math.Min(index, home.childCount), element);
        };
    }

    private void Remember(VisualElement element, System.Reflection.MethodInfo undoMethod, Action undo)
    {
        // Once for each style on each element, however often the layout is applied: an element
        // styled from several places has each of them taken off.
        if (_inlinedStyles.Add((element.Pointer, undoMethod)))
            _shellUndo.Add(undo);
        // Layouts that take a style's value before they change it ask this set whether
        // the value is still vanilla's.
        _inlined.Add(element.Pointer);
    }

    private readonly HashSet<IntPtr> _inlined = new();
    private readonly HashSet<(IntPtr, System.Reflection.MethodInfo)> _inlinedStyles = new();

    // The shell's own work every frame, for as long as it is the screen's: its tags, the Intel
    // board, the actions, a story event over the screen and the workshop's stations. The
    // Dinergate's tag follows it on screen. It shows on the Home view while the board is shut,
    // and lights up while the pointer is over the Dinergate. The room's own work is RoomDriver's.
    private System.Collections.IEnumerator DriveShell(VisualElement shell)
    {
        var tag = UI.Find(shell, UiSelector.Name("wm-dg-tag"));
        var tableTag = _life.TableTag = UI.Find(shell, UiSelector.Name("wm-table-tag"));
        var restyle = 0f;
        var events = 0f;
        var actions = 0f;
        var placed = 0f;
        var eventPlaying = false;
        var resumeIntel = false;
        var recount = 0f;
        var boardScan = UI.Find(UI.Find(shell, UiSelector.Name("wm-board")), UiSelector.Class("wui-board__scan"));
        while (tag != null && _shell == shell)
        {
            var camera = RoomCamera;
            var covered = shell.ClassListContains(BarsClosedClass);
            var visible = !eventPlaying && _life.Dinergate != null && _life.Dinergate.activeInHierarchy && camera != null && camera.isActiveAndEnabled
                && _policyScreen != null && HomeScreens.Contains(_policyScreen) && _homeView == HomeView.Home && !_intelOpen
                && !covered;
            tag.EnableInClassList("wui-tag--off", !visible);
            tag.EnableInClassList("wui-tag--hover", visible && _life.DinergateHover);
            // The holotable's tag: a click on the table goes to Operations.
            var tableVisible = !eventPlaying && camera != null && camera.isActiveAndEnabled && _scene.Room != null
                && OnHomeView(_policyScreen) && !_intelOpen && !covered;
            if (tableTag != null)
            {
                tableTag.EnableInClassList("wui-tag--off", !tableVisible);
                tableTag.EnableInClassList("wui-tag--hover", tableVisible && _life.TableHover);
                if (tableVisible && shell.panel != null)
                {
                    var at = camera.WorldToScreenPoint(_scene.Room.transform.TransformPoint(TableTagPoint));
                    var place = RuntimePanelUtils.ScreenToPanel(shell.panel, new UnityEngine.Vector2(at.x, UnityEngine.Screen.height - at.y));
                    tableTag.style.left = place.x - tableTag.resolvedStyle.width / 2f;
                    tableTag.style.top = place.y - tableTag.resolvedStyle.height;
                }
            }
            DrivePanHint(shell, covered);
            // The screen's size can change under the shell (a resolution chosen in the options).
            if ((placed -= UnityEngine.Time.unscaledDeltaTime) <= 0f)
            {
                placed = 0.25f;
                PlaceShell(shell);
            }
            // Vanilla places its faction window again as it opens it.
            if (_intelOpen && _factionWindow?.panel != null && _factionWindow.resolvedStyle.display != DisplayStyle.None)
                PlaceFactionWindow();
            if (_intelOpen)
            {
                DriftScan(boardScan, UnityEngine.Time.unscaledTime);
                DriftScan(_factionScan, UnityEngine.Time.unscaledTime);
            }
            // Vanilla shows its lists again when messages arrive. Off the board, and the faction
            // list off the event's trust panel, they stay put away.
            if (!(_intelOpen && _intelListsShown == _intelSeq))
            {
                PutAway(_boardMessages);
                if (!_eventFactions.Listed)
                    PutAway(_boardFactions);
            }
            // The actions follow the vanilla buttons they press (the selected mission, what is allowed).
            if (_policyScreen != null && (actions -= UnityEngine.Time.unscaledDeltaTime) <= 0f)
            {
                actions = 0.25f;
                var operations = HomeScreens.Contains(_policyScreen) && _homeView == HomeView.Operations;
                if (ActionsFor(_policyScreen, operations) != null)
                    RefreshActions(_policyScreen, operations);
                // The report's lists are filled in after the screen opens, and its page turns.
                if (ReportWindow() is { } report)
                    DressReport(report);
            }
            // Messages arrive after the screen opens and are read while it shows.
            if ((recount -= UnityEngine.Time.unscaledDeltaTime) <= 0f)
            {
                recount = 0.5f;
                if (CountMessages(_boardMessages) != (_intelListed, _intelMessages))
                    ApplyHome(_homeScreen, _homeRoomShown);
            }
            // A story event playing over the screen.
            if ((events -= UnityEngine.Time.unscaledDeltaTime) <= 0f)
            {
                events = 0.15f;
                var layers = UIManager.Get()?.GetPermanentLayersRoot();
                var dialog = layers != null ? UI.Find(layers, UiSelector.TypeName(VanillaUi.Elements.EventDialog)) : null;
                var playing = dialog != null;
                _eventShowing = playing;
                // The bars come in for it, as for a cutscene. Their contents stay where they are.
                if (playing != eventPlaying && !covered)
                {
                    eventPlaying = playing;
                    MoveBars(shell, playing ? BarEventHeight : BarsOpen);
                    // The bars' own contents go for it. The vanilla resources stay on the top bar,
                    // and the factions' trust shows beside the dialog, so a choice is not made blind.
                    shell.EnableInClassList(BarsEventClass, playing);
                }
                // Before the board comes back, which takes the faction list off the panel.
                WatchEventFactions(shell, eventPlaying ? dialog : null);
                // The event takes the middle of the screen, so the board it was opened from steps aside.
                if (playing && _intelOpen)
                {
                    resumeIntel = true;
                    SetIntel(false);
                }
                // A message read from the board returns to it.
                else if (!playing && resumeIntel)
                {
                    resumeIntel = false;
                    if (_homeView == HomeView.Home && _policyScreen != null && HomeScreens.Contains(_policyScreen))
                        SetIntel(true);
                }
            }
            DriveEventFactions();
            // Kalina's shop opens and shuts on the workshop screen without a screen change, and its
            // stations change what it is doing, with the camera going between them.
            if (_policyScreen == VanillaUi.Screens.Workshop && (_shellShop != ShopSystem.IsShopOpen || _workshopStation != WorkshopStation))
                ApplyScreenPolicy();
            // Arrived from another screen by a station's button: the Workshop turns to that station.
            if (_scene.ArriveAtStation is { } station)
            {
                if (UnityEngine.Time.unscaledTime > _scene.ArriveAtStationUntil)
                    _scene.ArriveAtStation = null;
                else if (_policyScreen == VanillaUi.Screens.Workshop && !ShopSystem.IsShopOpen
                    && UI.Find(_shellRoot, UiSelector.Name(WorkshopPanelsName))?.panel != null)
                {
                    if (WorkshopStation == station)
                        _scene.ArriveAtStation = null;
                    else
                        SetStation(station);
                }
            }
            // What it shows follows what is picked, looked at a few times a second.
            if (_policyScreen == VanillaUi.Screens.Workshop && _scene.Active == _scene.Weapon && !ShopSystem.IsShopOpen
                && UnityEngine.Time.frameCount % WorkshopLookFrames == 0)
            {
                ShowWorkedOnWeapon();
                ShowCalibrationDoll();
            }
            if (_intelOpen && _intelListsShown == _intelSeq && (restyle -= UnityEngine.Time.unscaledDeltaTime) <= 0f)
            {
                restyle = 0.3f;
                var root = _shellRoot;
                if (root != null)
                {
                    var messages = UI.Find(root, UiSelector.TypeName(VanillaUi.Elements.MessagesPanel));
                    var factions = UI.Find(root, UiSelector.TypeName(VanillaUi.Elements.StoryFactionList));
                    StyleLists(messages, factions);
                    // The lists as they really laid out, once they show.
                    var rows = messages != null ? UI.Find(messages, UiSelector.Name(VanillaUi.Elements.SlotsContainer)) : null;
                    var cards = factions != null ? UI.Find(factions, UiSelector.Name(VanillaUi.Elements.FactionsContainer)) : null;
                    var measured = Math.Max(rows != null ? rows.layout.height : 0f, cards != null ? cards.layout.height : 0f);
                    if (measured > 1f && Math.Abs(Math.Clamp(measured, BoardListsMin, BoardListsMax) - _boardLists) > 1f)
                    {
                        _boardMeasured = measured;
                        ApplyHome(_homeScreen, _homeRoomShown);
                    }
                }
            }
            if (visible && shell.panel != null)
            {
                // Over the Dinergate, centred on its eye.
                var top = camera.WorldToScreenPoint(_life.Dinergate.transform.position + UnityEngine.Vector3.up * DinergateTagHeight);
                var eye = camera.WorldToScreenPoint(DinergateEye);
                var point = RuntimePanelUtils.ScreenToPanel(shell.panel, new UnityEngine.Vector2(eye.x, UnityEngine.Screen.height - top.y));
                tag.style.left = point.x - tag.resolvedStyle.width / 2f;
                tag.style.top = point.y - tag.resolvedStyle.height;
            }
            yield return null;
        }

        static void PutAway(VisualElement list)
        {
            if (list != null && list.panel != null && list.style.display.value != DisplayStyle.None)
                list.style.display = DisplayStyle.None;
        }
    }

    // The shell's stylesheets, attached to the screen root so shell.uss can restyle the vanilla
    // elements beside the shell. A stylesheet is not loadable on its own, and the shell's template
    // carries them on its top element.
    private void ShareStyles(VisualElement root)
    {
        // Through the elements' own lists: styleSheets is a value type the interop boxes, which
        // is not safe to compare or pass about.
        var sheets = _shell.styleSheetList;
        if ((sheets == null || sheets.Count == 0) && _shell.childCount > 0)
            sheets = _shell.ElementAt(0).styleSheetList;
        if (sheets == null || sheets.Count == 0)
        {
            Context.Log.Warn("strategy UI: the shell carries no stylesheet, vanilla panels keep their own layout");
            return;
        }
        var target = root.styleSheetList;
        if (target == null)
        {
            target = new Il2CppSystem.Collections.Generic.List<StyleSheet>();
            root.styleSheetList = target;
        }
        foreach (var sheet in sheets)
            if (sheet != null && !target.Contains(sheet))
                target.Add(sheet);
        root.IncrementVersion(VersionChangeType.StyleSheet);
    }

    private void WireShell()
    {
        // On a home screen these switch its view. From another screen they go to the home screen,
        // through the vanilla tab bar, which then opens on that view.
        Click("wm-shell-operations", () =>
        {
            if (_policyScreen != null && HomeScreens.Contains(_policyScreen))
            {
                SetHomeView(HomeView.Operations);
                return;
            }
            _scene.ArriveOnOperations = true;
            GoTo(VanillaNavigation.Target.Bridge);
        });
        Click("wm-shell-back", () =>
        {
            if (_policyScreen != null && HomeScreens.Contains(_policyScreen))
                SetHomeView(HomeView.Home);
            else
                GoTo(VanillaNavigation.Target.Bridge);
        });
        Click("wm-act-primary", () =>
        {
            if (_actionThroughBars)
                Context.Coroutines.Start(LaunchMission(_shell));
            else
                ClickVanilla(_actionPrimary);
        });
        Click("wm-act-secondary", () => ClickVanilla(_actionSecondary));
        Click("wm-board-close", () => SetIntel(false));
        Click("wm-board-blocker", StepBackFromIntel);
        foreach (var destination in Destinations)
            Click(destination.Element, () => GoTo(destination));
    }

    private void Click(string name, Action onClick)
    {
        var item = UI.Find(_shell, UiSelector.Name(name));
        item?.RegisterCallback((EventCallback<ClickEvent>)(_ => onClick()));
    }

    private readonly List<Action> _shellUndo = new();

    private void RefreshShell(VisualElement document, string screenName, Il2CppMenace.UI.Strategy.StrategyNavigation bar)
    {
        var homeScreen = HomeScreens.Contains(screenName);
        var onOperations = homeScreen && _homeView == HomeView.Operations;
        Show("wm-shell-destinations", ShowsDestinations(screenName));
        // Home is the first of the destinations, lit on the Home view.
        var home = UI.Find(_shell, UiSelector.Name("wm-shell-back"));
        if (home != null)
        {
            var onHome = homeScreen && !onOperations;
            home.EnableInClassList("wui-nav-btn--here", onHome);
            home.pickingMode = onHome ? PickingMode.Ignore : PickingMode.Position;
        }

        var screen = LookFor(screenName);
        _shellShop = ShopSystem.IsShopOpen;
        var room = screen.Room.Resolve();
        var within = onOperations ? Locale.Text("WOMENACE::ui/shell/operations_title", "OPERATIONS")
            : screen.Screen.HasText ? screen.Screen.Resolve() : null;
        SetText("wm-shell-title", within != null ? room + "  //  " + within : room);
        RefreshActions(screenName, onOperations);

        // During an operation the button continues it, by the name mission select's header shows.
        if (screenName == VanillaUi.Screens.MissionSelect)
            _operationName = UI.Find(document, UiSelector.Name(VanillaUi.Elements.Headline1))?.TryCast<Label>()?.text;
        else if (screenName == VanillaUi.Screens.SystemMap)
            _operationName = null;
        SetText("wm-shell-operations-sub", string.IsNullOrEmpty(_operationName)
            ? Locale.Text("WOMENACE::ui/shell/select_operation", "SELECT AN OPERATION")
            : Locale.Format("WOMENACE::ui/shell/continue_operation", "CONTINUE {0}", _operationName));

        UI.Find(_shell, UiSelector.Name("wm-shell-operations"))?.EnableInClassList("wui-nav-btn--here", onOperations);
        // A destination that is not open (the Workshop's stations and Kalina's shop before the
        // Workshop unlocks, one the campaign has closed) shows dimmed.
        foreach (var destination in Destinations)
        {
            var item = UI.Find(_shell, UiSelector.Name(destination.Element));
            if (item == null)
                continue;
            var here = IsHere(destination, screenName);
            var available = here || VanillaNavigation.Available(destination.Target, bar);
            item.EnableInClassList("wui-nav-btn--off", !available);
            item.EnableInClassList("wui-nav-btn--here", here);
            item.pickingMode = available && !here ? PickingMode.Position : PickingMode.Ignore;
        }
        foreach (var (element, roomKey) in DestinationGroups)
        {
            UI.Find(_shell, UiSelector.Name(element))?.EnableInClassList("wui-nav-group--here", roomKey == screen.RoomKey);
        }
    }

    private void Show(string name, bool show)
    {
        var element = UI.Find(_shell, UiSelector.Name(name));
        if (element != null)
            element.style.display = show ? StyleKeyword.Null : DisplayStyle.None;
    }

    private void SetText(string name, string text)
    {
        var label = UI.Find(_shell, UiSelector.Name(name))?.TryCast<Label>();
        if (label != null)
            label.text = text;
    }

    private void RemoveShell()
    {
        foreach (var undo in _shellUndo)
        {
            try { undo(); }
            catch { }
        }
        _shellUndo.Clear();
        _eventFactions = new();
        _intelPlaced.Clear();
        _inlined.Clear();
        _inlinedStyles.Clear();
        try
        {
            if (_shellRoot != null)
            {
                _shellRoot.EnableInClassList(ShellOnClass, false);
                _shellRoot.EnableInClassList(HomeViewClass, false);
                _shellRoot.EnableInClassList(OperationsViewClass, false);
                CoverVanilla(_shellRoot, false);
                _shellRoot.EnableInClassList(BarsBareClass, false);
                foreach (var caption in UI.FindAll(_shellRoot, UiSelector.Class(CaptionClass)))
                    caption.RemoveFromHierarchy();
            }
            _shell?.RemoveFromHierarchy();
            RestoreOrder();
        }
        catch { }
        _shell = null;
        _shellRoot = null;
    }

    private void ClearHome()
    {
        SetHomeLayout(false, null);
        RemoveShell();
    }

    // The vanilla F7 bug report sends the developers a report of a heavily modded game. The button
    // is hidden and the request to open the dialog, which the key shares, is dropped.
    private void HookBugReport()
    {
        var target = VanillaUi.Targets.BugReportRequestOpen;
        Context.Patches.Prefix(target.Type, target.Method, info => info.Skip = true);
    }

    // Escape opens vanilla's menu from a home screen and steps back to the home screen from the
    // others. Where the view has a way back of its own (the Operations view, an operation's
    // briefing) Escape takes that, and the menu is left for the Home view, where there is nowhere
    // further back to go. Mission preparation opens the menu too: its way back leaves the squads
    // the player has just placed.
    private void HookEscape()
    {
        var target = VanillaUi.Targets.OpenScreen;
        Context.Patches.Prefix(target.Type, target.Method, info =>
        {
            var name = info.Args is { Count: > 0 } ? info.Args[0] as string : null;
            if (name != Il2CppMenace.UI.Menu.TitleUIScreen.PREFAB_NAME || !EscapeUsed() || !StepBackOnEscape())
                return;
            info.Skip = true;
        });
    }

    private static bool EscapeUsed()
    {
#if JIANGYU_DEV
        if (_devEscape)
            return true;
#endif
        var key = UnityEngine.InputSystem.Keyboard.current?.escapeKey;
        return key != null && (key.wasReleasedThisFrame || key.wasPressedThisFrame || key.isPressed);
    }

    private bool StepBackOnEscape()
    {
        if (!Enabled || _shell == null || _policyScreen == null)
            return false;
        // The Intel board steps back on Escape by its own watch.
        if (_intelOpen)
            return true;
        Action back = null;
        if (HomeScreens.Contains(_policyScreen))
        {
            if (_homeView == HomeView.Operations)
                back = () => SetHomeView(HomeView.Home);
        }
        // Where the way back cannot be taken (the report's first page), Escape opens the menu.
        else if (_policyScreen != VanillaUi.Screens.MissionPrep && ActionsFor(_policyScreen, false) is { SecondaryDanger: false } actions
            && VanillaUsable(actions.Secondary))
            back = () => ClickVanilla(actions.Secondary);
        if (back == null)
            return false;
        // Taken on the next frame: this is inside the UI manager's own handling of the key.
        Context.Coroutines.Start(NextFrame(back));
        return true;
    }

    private static System.Collections.IEnumerator NextFrame(Action action)
    {
        yield return null;
        action();
    }

    private static void HideBugReportButton()
    {
        var layers = UIManager.Get()?.GetPermanentLayersRoot();
        var button = layers != null ? UI.Find(layers, UiSelector.TypeName(VanillaUi.Elements.BugReportButton)) : null;
        if (button != null)
            button.style.display = DisplayStyle.None;
        // Vanilla's help overlay explains vanilla's layout of each screen, which is not this one.
        // A screen that has one makes its button in its own tree.
        var document = UIManager.Get()?.GetActiveScreen()?.m_Container?.rootVisualElement;
        var help = (layers != null ? UI.Find(layers, UiSelector.Name(VanillaUi.Elements.HelpButton)) : null)
            ?? (document != null ? UI.Find(document, UiSelector.Name(VanillaUi.Elements.HelpButton)) : null);
        // Vanilla shows it again by its display as each screen opens, so it is hidden by its
        // visibility, which vanilla leaves alone and which also takes it out of the pointer's way.
        if (help != null)
            help.style.visibility = Visibility.Hidden;
    }
}
