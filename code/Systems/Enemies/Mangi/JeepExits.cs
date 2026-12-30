using System.Linq;
using Il2CppMenace.Tactical;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// Getting out of the Mangi jeep, and its doors when a squad gets in. The crew inside step out of the
// side doors and the riders in the bed hop over the rear wall. All four doors and both sides of the
// bed start together, and only soldiers who share one wait for each other, so a squad is out in about
// the time the game's own fifth of a second a soldier takes. The roof gunner is one of the crew
// inside from the moment the order is given.
//
// The game takes a squad out of its container and starts each soldier's path in the same call. The
// path is held back here while the soldier's exit plays, with its start moved to where that exit
// ends, and handed to the game after. Until then the soldier is put in place every LateUpdate,
// since the game moves the body to the vehicle's entrance on a delay of its own.
//
// Any humanoid body (the Mangi, the dolls and every vanilla soldier) plays the moves from a
// controller the jeep carries, put on the body for as long as it takes. A body that is not humanoid
// appears at the door and walks on.
//
// The game has no move for getting in: a squad walks to the one entrance nearest the tile it comes
// from, and all of it is put in its seats once nobody moves. A vehicle is boarded from the tiles
// behind it, so that entrance is the rear of the bed. Here each soldier walks to the door of the seat
// they will have instead, and a side door opens for them and shuts once they are seated.
internal sealed class JeepExits
{
    // The ways out, by their place in States.
    private const int StepLeft = 1, StepRight = 2, HopBack = 3, HopFront = 4;

    // Seconds into a clip at which the soldier has both feet on the ground and walks on. What is left
    // of the clip straightens up into the idle, which the walk replaces.
    private const float StepLength = 1.07f;
    private const float HopLength = 1.5f;

    // Seconds between two soldiers of one door or one side of the bed, the least that keeps them
    // apart, and how long a door opens ahead of a soldier and stays open after.
    private const float Spacing = 0.6f;
    private const float DoorLead = 0.2f;
    private const float DoorLag = 0.6f;

    // Metres from a door at which it opens for a squad getting in, how near a path has to end to a
    // door to be going there, how long the door stays open once they are seated, and how long it
    // waits for a squad that never gets in.
    private const float OpenAt = 2.5f;
    private const float AtDoor = 0.6f;
    private const float NearJeep = 6f;
    // Metres between two soldiers waiting at one door or one side of the bed.
    private const float Behind = 0.95f;
    private const float ShutAfter = 0.35f;
    private const float GiveUp = 8f;

    // A path starts in the call that takes the squad out. One that starts later is another order.
    private const float SameOrder = 0.5f;

    // The jeep's body with room for a soldier beside it, and the corners a path goes round, in
    // metres from its middle. The corners are clear of the open doors.
    private const float HalfWidth = 1.75f, Rear = -3.6f, Front = 3.1f;
    private const float CornerX = 2.75f, CornerRear = -3.95f, CornerFront = 3.5f;

    // How far out an open door reaches with room for a soldier, where the front and rear doors
    // stand when open, and the room before and behind them.
    private const float DoorReach = 2.6f, FrontDoor = 0.62f, RearDoor = -0.43f, DoorRoom = 0.35f;

    // Metres between the ground and the jeep's own level at a landing that are worth a line in the log.
    private const float Uneven = 0.25f;

    // The node of the jeep that carries the humanoid clips' controller, and its states by way out.
    private const string ControllerNode = "exit_controller";
    private static readonly string[] States = { "", "Exit_left", "Exit_right", "Exit_hop_back", "Exit_hop_front" };

    // Each seat's way out, spread so that four soldiers use the four doors.
    private static readonly Dictionary<string, (string Door, string Point, int Way)> Ways = new()
    {
        ["mount_gunner"] = ("DoorBL", "door04", StepLeft),
        ["mount_inside_1"] = ("DoorFL", "door02", StepLeft),
        ["mount_inside_2"] = ("DoorBR", "door05", StepRight),
        ["mount_inside_3"] = ("DoorBL", "door04", StepLeft),
        ["mount_inside_4"] = ("DoorFR", "door03", StepRight),
        ["mount_inside_5"] = ("DoorBL", "door04", StepLeft),
        ["mount_bed_1"] = (null, "door01", HopBack),
        ["mount_bed_2"] = (null, "door01", HopBack),
        ["mount_bed_3"] = (null, "door01", HopFront),
        ["mount_bed_4"] = (null, "door01", HopFront),
    };

    // The entrances the game walks a squad to.
    private static readonly string[] Entrances = { "door01", "door02", "door03", "door04", "door05" };

    // A soldier on the way to a door to get in.
    private sealed class Arrival
    {
        public Element Element;
        public Transform Point;
        public Animator Doors;
        public string Door;
        public bool Open;
        public float ShutAt;
    }

    private sealed class Seat
    {
        public Transform Point;
        public Transform Rotator;
        public string Name;
        public float LeftAt;
    }

    private sealed class Exit
    {
        public Element Element;
        public Animator Body;
        // The controller to put on the body, null for one that is not humanoid.
        public RuntimeAnimatorController Clips;
        public BodyControllerSwap Swap;
        public float Scale;
        public Animator Doors;
        public string Door;
        // The door or side of the bed the soldier shares with others of the same jeep.
        public string Queue;
        public IntPtr Jeep;
        public int Way;
        public float Begin, Length;
        public Vector3 From, To;
        // Metres from the jeep's own level up to the ground where the soldier lands.
        public float Rise;
        public Quaternion FromFacing, ToFacing;
        public bool Playing, Out;
        public PathMover Mover;
        public Il2CppMenace.Tactical.Path Path;
        public MovementAction Action;
        public readonly List<Renderer> Hidden = new();
    }

    private readonly ModContext _context;
    private readonly Dictionary<IntPtr, Seat> _seated = new();
    private readonly Dictionary<IntPtr, Seat> _left = new();
    private readonly List<Exit> _exits = new();
    private readonly List<Arrival> _arrivals = new();
    private bool _releasing, _sending;

    public JeepExits(ModContext context) => _context = context;

    public void Clear()
    {
        _seated.Clear();
        _left.Clear();
        _exits.Clear();
        _arrivals.Clear();
    }

    // Drops the seats that were destroyed. Tick drops the exits and arrivals whose soldiers were.
    public void Forget()
    {
        foreach (var seats in new[] { _seated, _left })
            foreach (var element in seats.Where(seat => seat.Value.Point == null).Select(seat => seat.Key).ToArray())
                seats.Remove(element);
    }

    // Whether there is anything for Tick to do.
    public bool Busy => _exits.Count > 0 || _arrivals.Count > 0;

    public bool Board(Element element, Transform point)
    {
        // The rest of the squad is seated in the same call.
        foreach (var arrival in _arrivals)
            if (arrival.Element != null && arrival.Element.Pointer == element.Pointer)
                arrival.ShutAt = Time.time + ShutAfter;
        if (!Ways.ContainsKey(point.name))
            return false;
        for (var node = point.parent; node != null; node = node.parent)
        {
            if (node.Find("transforms") == null)
                continue;
            _seated[element.Pointer] = new Seat { Point = point, Rotator = node, Name = point.name };
            return true;
        }
        return false;
    }

    public void Leave(Element element)
    {
        if (!_seated.Remove(element.Pointer, out var seat))
            return;
        seat.LeftAt = Time.time;
        _left[element.Pointer] = seat;
    }

    public void OnStartPath(PatchInfo info)
    {
        if (_sending || info.Instance is not PathMover mover)
            return;
        try
        {
            var element = mover.m_Element;
            if (element == null)
                return;
            if (_releasing || !_left.Remove(element.Pointer, out var seat))
            {
                var sent = Approach(element, info.Args[0] as Il2CppMenace.Tactical.Path);
                if (sent == null || info.Args[1] is not MovementAction move || info.Args[2] is not float delay)
                    return;
                _sending = true;
                try { mover.StartPath(sent, move, delay); }
                finally { _sending = false; }
                info.Skip = true;
                return;
            }
            if (Time.time - seat.LeftAt > SameOrder || seat.Point == null || seat.Rotator == null)
                return;
            if (info.Args[0] is not Il2CppMenace.Tactical.Path path || info.Args[1] is not MovementAction action)
                return;
            var exit = Plan(element, seat);
            if (exit == null)
                return;
            exit.Mover = mover;
            exit.Action = action;
            exit.Path = Reroute(path, exit.To, seat.Rotator, exit.Door != null);
            foreach (var other in _exits)
                if (other.Jeep == exit.Jeep && other.Queue == exit.Queue)
                    exit.Begin = Math.Max(exit.Begin, other.Begin + Spacing);
            if (exit.Door != null)
                GunnerMountSystem.Hide(element, exit.Hidden, "");
            if (Math.Abs(exit.Rise) > Uneven)
                _context.Log.Debug($"jeep exit: the ground at {seat.Name} is {exit.Rise:0.00} m from the jeep's level");
            _exits.Add(exit);
            info.Skip = true;
        }
        catch (Exception ex) { _context.Log.Warn($"jeep exit: {ex.Message}"); }
    }

    // The path to the door of the soldier's own seat, for one whose path ends at an entrance of a
    // jeep, and null for any other. A new path replaces an old one.
    private Il2CppMenace.Tactical.Path Approach(Element element, Il2CppMenace.Tactical.Path path)
    {
        for (var i = _arrivals.Count - 1; i >= 0; i--)
            if (_arrivals[i].Element == null || _arrivals[i].Element.Pointer == element.Pointer)
                Drop(i);
        var points = path?.GetPoints();
        if (points == null || points.Length == 0)
            return null;
        var end = points[points.Length - 1];
        var factions = TacticalManager.Get()?.GetFactions();
        if (factions == null)
            return null;
        for (var f = 0; f < factions.Count; f++)
        {
            var actors = factions[f]?.GetActors();
            for (var i = 0; actors != null && i < actors.Count; i++)
            {
                if (actors[i] == null || !actors[i].IsContainerForEntities())
                    continue;
                var elements = actors[i].GetElements();
                if (elements == null || elements.Count == 0 || elements[0] == null || elements[0].Pointer == element.Pointer
                    || Distance(elements[0].transform.position, end) > NearJeep)
                    continue;
                var jeep = JeepAt(elements[0].transform, end, out var seats);
                if (jeep != null)
                    return ToSeat(element, points, jeep, seats);
            }
        }
        return null;
    }

    // The jeep's turning node and its seats in the order they are given out, if a path to end goes to
    // one of its entrances.
    private static Transform JeepAt(Transform vehicle, Vector3 end, out List<Transform> seats)
    {
        seats = new List<Transform>();
        foreach (var node in vehicle.GetComponentsInChildren<Transform>())
            if (Ways.ContainsKey(node.name))
                seats.Add(node);
        if (seats.Count == 0)
            return null;
        seats.Sort((a, b) => string.CompareOrdinal(Order(a.name), Order(b.name)));
        var jeep = seats[0].parent;
        while (jeep != null && jeep.Find("transforms") == null)
            jeep = jeep.parent;
        if (jeep == null)
            return null;
        foreach (var name in Entrances)
        {
            var point = jeep.Find("transforms/" + name);
            if (point != null && Distance(point.position, end) < AtDoor)
                return jeep;
        }
        return null;
    }

    // As GunnerMountSystem gives the seats out: the gunner, the crew inside, then the bed.
    private static string Order(string seat) =>
        (seat.StartsWith("mount_g", StringComparison.Ordinal) ? "0" : seat.StartsWith("mount_i", StringComparison.Ordinal) ? "1" : "2") + seat;

    private Il2CppMenace.Tactical.Path ToSeat(Element element, Vector3[] old, Transform jeep, List<Transform> seats)
    {
        var index = element.GetElementIndex();
        if (index < 0 || index >= seats.Count)
            return null;
        var (door, pointName, _) = Ways[seats[index].name];
        var point = jeep.Find("transforms/" + pointName);
        if (point == null)
            return null;
        var side = jeep.InverseTransformPoint(seats[index].position).x;
        var ahead = 0;
        for (var i = 0; i < index; i++)
        {
            var other = Ways[seats[i].name];
            if (other.Point == pointName && (door != null || jeep.InverseTransformPoint(seats[i].position).x * side > 0f))
                ahead++;
        }

        var points = new List<Vector3>();
        for (var i = 0; i < old.Length - 1; i++)
            points.Add(old[i]);
        if (points.Count == 0)
            points.Add(element.transform.position);
        var a = jeep.InverseTransformPoint(points[points.Count - 1]);
        var stand = jeep.InverseTransformPoint(point.position);
        stand.y = a.y;
        // A door is walked up to straight, between the open doors beside it.
        var before = stand;
        if (door == null)
            before = stand = new Vector3(side, a.y, stand.z - ahead * Behind);
        else
        {
            var way = stand.x < 0f ? -1f : 1f;
            stand.x += way * ahead * Behind;
            before = new Vector3(way * Math.Max(CornerX, Math.Abs(stand.x)), a.y, stand.z);
        }
        if (Blocked(a, before))
            foreach (var corner in Way(a, before))
                points.Add(jeep.TransformPoint(corner));
        points.Add(jeep.TransformPoint(before));
        if (door != null)
        {
            points.Add(jeep.TransformPoint(stand));
            var doors = jeep.Find("mesh")?.GetComponent<Animator>();
            if (doors != null)
                _arrivals.Add(new Arrival { Element = element, Point = point, Doors = doors, Door = door });
        }
        return new Il2CppMenace.Tactical.Path(points.ToArray());
    }

    // Over the ground, since a path's height is the map's.
    private static float Distance(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x, z = a.z - b.z;
        return (float)Math.Sqrt(x * x + z * z);
    }

    private static Exit Plan(Element element, Seat seat)
    {
        var (door, pointName, way) = Ways[seat.Name];
        var point = seat.Rotator.Find("transforms/" + pointName);
        if (point == null)
            return null;
        var mesh = seat.Rotator.Find("mesh");
        var body = element.GetComponentInChildren<Animator>();
        var clips = body != null && body.isHuman
            ? seat.Rotator.Find(ControllerNode)?.GetComponent<Animator>()?.runtimeAnimatorController : null;
        var to = point.position;
        // The riders keep to their own side of the bed.
        var side = seat.Rotator.InverseTransformPoint(seat.Point.position).x;
        if (door == null)
            to += seat.Rotator.right * side;
        // The point is level with the jeep's wheels, and the ground beside it need not be. A soldier
        // who walks is put on the map's height, so one who lands is too.
        var map = TacticalManager.Get()?.GetMap();
        var rise = map != null ? map.GetElevation(to, true) - to.y : 0f;
        return new Exit
        {
            Element = element,
            Body = clips != null ? body : null,
            Clips = clips,
            Scale = clips != null ? body.humanScale * body.transform.lossyScale.y : 0f,
            Doors = mesh != null ? mesh.GetComponent<Animator>() : null,
            Door = door,
            Queue = door ?? (side < 0f ? "bed left" : "bed right"),
            Jeep = seat.Rotator.Pointer,
            Way = way,
            Begin = Time.time + DoorLead,
            Length = clips == null ? 0f : door != null ? StepLength : HopLength,
            From = seat.Point.position,
            FromFacing = seat.Point.rotation,
            To = to,
            Rise = rise,
            ToFacing = Upright(point.forward),
        };
    }

    private static Quaternion Upright(Vector3 forward) =>
        Quaternion.Euler(0f, (float)(Math.Atan2(forward.x, forward.z) * 180 / Math.PI), 0f);

    // The same path from where the soldier gets out, round the jeep and its open doors where it would
    // cross them.
    private static Il2CppMenace.Tactical.Path Reroute(Il2CppMenace.Tactical.Path path, Vector3 start, Transform jeep, bool beside)
    {
        var old = path.GetPoints();
        var points = new List<Vector3> { start };
        if (old != null && old.Length > 1)
        {
            var a = jeep.InverseTransformPoint(start);
            var b = jeep.InverseTransformPoint(old[1]);
            // One who stands between two open doors walks straight out from them first.
            if (beside && Blocked(a, b))
            {
                a = new Vector3(a.x < 0f ? -CornerX : CornerX, a.y, a.z);
                points.Add(jeep.TransformPoint(a));
            }
            if (Blocked(a, b))
                foreach (var corner in Way(a, b))
                    points.Add(jeep.TransformPoint(corner));
            for (var i = 1; i < old.Length; i++)
                points.Add(old[i]);
        }
        return new Il2CppMenace.Tactical.Path(points.ToArray());
    }

    // The one or two corners of the shortest way round the jeep and its open doors from a to b. The
    // nearest corner alone where nothing is clear, as for one who stands against the bumper.
    private static List<Vector3> Way(Vector3 a, Vector3 b)
    {
        var corners = new Vector3[]
        {
            new(-CornerX, a.y, CornerRear), new(CornerX, a.y, CornerRear), new(-CornerX, a.y, CornerFront), new(CornerX, a.y, CornerFront),
        };
        var best = new List<Vector3> { corners.OrderBy(c => Distance(a, c)).First() };
        var shortest = float.MaxValue;
        foreach (var first in corners)
        {
            if (Blocked(a, first))
                continue;
            foreach (var second in corners)
            {
                // The same corner twice is one corner.
                var length = Distance(a, first) + Distance(first, second) + Distance(second, b);
                if (length >= shortest || Blocked(first, second) || Blocked(second, b))
                    continue;
                shortest = length;
                best = first == second ? new List<Vector3> { first } : new List<Vector3> { first, second };
            }
        }
        return best;
    }

    private static bool Blocked(Vector3 a, Vector3 b) => Crosses(a.x, a.z, b.x, b.z) || PassesDoor(a, b);

    // Whether the line from a to b passes over the jeep, seen from above.
    private static bool Crosses(float ax, float az, float bx, float bz)
    {
        float enter = 0f, leave = 1f;
        return Clip(ax, bx - ax, -HalfWidth, HalfWidth, ref enter, ref leave)
            && Clip(az, bz - az, Rear, Front, ref enter, ref leave) && enter < leave;
    }

    // Whether the line from a to b passes over the place of an open side door.
    private static bool PassesDoor(Vector3 a, Vector3 b) => Passes(a, b, FrontDoor) || Passes(a, b, RearDoor);

    private static bool Passes(Vector3 a, Vector3 b, float door)
    {
        float enter = 0f, leave = 1f;
        return Clip(a.x, b.x - a.x, -DoorReach, DoorReach, ref enter, ref leave)
            && Clip(a.z, b.z - a.z, door - DoorRoom, door + DoorRoom, ref enter, ref leave) && enter < leave;
    }

    private static bool Clip(float from, float along, float low, float high, ref float enter, ref float leave)
    {
        if (Math.Abs(along) < 1e-5f)
            return from > low && from < high;
        float s = (low - from) / along, t = (high - from) / along;
        enter = Math.Max(enter, Math.Min(s, t));
        leave = Math.Min(leave, Math.Max(s, t));
        return enter < leave;
    }

    public void Tick()
    {
        for (var i = _exits.Count - 1; i >= 0; i--)
        {
            var exit = _exits[i];
            try
            {
                if (Step(exit))
                    continue;
            }
            catch (Exception ex)
            {
                _context.Log.Warn($"jeep exit: stopped: {ex.Message}");
                Release(exit);
            }
            _exits.RemoveAt(i);
            Shut(exit.Doors, exit.Door);
        }
        for (var i = _arrivals.Count - 1; i >= 0; i--)
        {
            try
            {
                if (!Arrive(_arrivals[i]))
                    Drop(i);
            }
            catch (Exception ex)
            {
                _context.Log.Warn($"jeep doors: {ex.Message}");
                _arrivals.RemoveAt(i);
            }
        }
    }

    // False once the door has no more need to be open for the soldier.
    private static bool Arrive(Arrival arrival)
    {
        if (arrival.Element == null || !arrival.Element.IsAlive() || arrival.Doors == null || arrival.Point == null)
            return false;
        if (!arrival.Open)
        {
            // A squad can be seated before this soldier came near.
            if (arrival.ShutAt > 0f)
                return false;
            if (Distance(arrival.Element.transform.position, arrival.Point.position) > OpenAt)
                return true;
            arrival.Open = true;
            arrival.ShutAt = Time.time + GiveUp;
            arrival.Doors.SetBool(arrival.Door, true);
        }
        return Time.time < arrival.ShutAt;
    }

    private void Drop(int index)
    {
        var arrival = _arrivals[index];
        _arrivals.RemoveAt(index);
        if (arrival.Open)
            Shut(arrival.Doors, arrival.Door);
    }

    // False once there is nothing left to do for the soldier or the door.
    private bool Step(Exit exit)
    {
        var time = Time.time - exit.Begin;
        // A dead soldier's body is the ragdoll's, so it keeps the controller it has.
        if (!exit.Out && (exit.Element == null || !exit.Element.IsAlive()))
        {
            GunnerMountSystem.Show(exit.Hidden);
            return false;
        }
        if (time >= -DoorLead && exit.Door != null && exit.Doors != null)
            exit.Doors.SetBool(exit.Door, true);
        if (exit.Out)
        {
            var fading = exit.Swap != null && exit.Element != null && exit.Element.IsAlive() && exit.Swap.Fade();
            return fading || exit.Door != null && time < exit.Length + DoorLag;
        }

        // The clip stands the body at its seat from a root at the landing, so the root moves there in
        // the frame the clip starts.
        var body = exit.Element.transform;
        if (!exit.Playing)
        {
            body.SetPositionAndRotation(exit.From, exit.FromFacing);
            if (time < 0f)
                return true;
            exit.Playing = true;
            if (exit.Clips != null)
            {
                exit.Swap = new BodyControllerSwap(exit.Body);
                exit.Swap.Play(exit.Clips, States[exit.Way], Place(exit, 0f), exit.ToFacing);
            }
        }
        body.SetPositionAndRotation(Place(exit, time), exit.ToFacing);
        // Nobody saw the crew inside, so there is no pose of theirs to fade from.
        if (exit.Door == null)
            exit.Swap?.Fade();
        GunnerMountSystem.Show(exit.Hidden);
        if (time >= exit.Length)
            Release(exit);
        return true;
    }

    // Where the body's root stands while its clip plays.
    private static Vector3 Place(Exit exit, float time)
    {
        // The jeep's level holds for as long as the soldier stands on the jeep.
        var ground = exit.Rise * (exit.Body == null ? 1f : JeepExitFooting.Landed(exit.Way, time));
        if (exit.Swap == null)
            return exit.To + Vector3.up * ground;
        var (back, up) = JeepExitFooting.Shift(exit.Way, time, exit.Scale);
        return exit.To + exit.ToFacing * new Vector3(0f, up + ground, -back);
    }

    private void Release(Exit exit)
    {
        if (exit.Out)
            return;
        exit.Out = true;
        GunnerMountSystem.Show(exit.Hidden);
        exit.Swap?.Restore();
        if (exit.Mover == null)
            return;
        _releasing = true;
        // A delay of 0 is a random one to the game.
        try { exit.Mover.StartPath(exit.Path, exit.Action, 0.01f); }
        catch (Exception ex) { _context.Log.Warn($"jeep exit: path not started: {ex.Message}"); }
        finally { _releasing = false; }
    }

    // A door stays open for the next soldier who needs it.
    private void Shut(Animator doors, string door)
    {
        if (door == null || doors == null)
            return;
        foreach (var exit in _exits)
            if (exit.Door == door && exit.Doors == doors)
                return;
        foreach (var arrival in _arrivals)
            if (arrival.Open && arrival.Door == door && arrival.Doors == doors)
                return;
        doors.SetBool(door, false);
    }
}
