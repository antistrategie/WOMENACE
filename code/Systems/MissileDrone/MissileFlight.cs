using Il2CppInterop.Runtime;
using Il2CppMenace.Tactical;
using UnityEngine;
using NQuaternion = System.Numerics.Quaternion;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace WOMENACE.Code;

// The missile the player steers from its own camera. It always falls, so a flight ends by itself.
internal sealed class MissileFlight
{
    // How far from the point aimed at it starts, on the line the drone's camera looks along. The
    // drone itself is so far off that the flight would begin with the map a speck below.
    internal const float StartDistance = 200f;
    private const float LaunchSpeed = 30f;
    private const float CruiseSpeed = 55f;
    private const float BoostSpeed = 120f;
    private const float Acceleration = 45f;
    private const float TurnRate = 55f;
    private const float TurnResponse = 6f;
    private const float MinPitch = -85f;
    private const float MaxPitch = -12f;
    private const float ShakeSeconds = 0.6f;
    private const float ShakeDegrees = 1.3f;
    private const float ShakeMetres = 0.22f;
    // The jolt as the boost cuts in, and the tremble that stays for as long as it is held, each as
    // a part of the launch's shake.
    private const float BoostShakeSeconds = 0.4f;
    private const float BoostJolt = 0.6f;
    private const float BoostTremble = 0.1f;
    private const float ActorReach = 3f;
    private const int GroundSamples = 8;
    // Out past the battlefield it is held this high, so it comes down on the map.
    private const float OutsideHeight = 40f;
    private const float DegToRad = MathF.PI / 180f;

    private readonly Map _map;
    private readonly Rect _bounds;
    private readonly List<NVector3> _actors = new();
    private NVector3 _position;
    private float _yaw;
    private float _pitch;
    private float _yawRate;
    private float _pitchRate;
    private float _elapsed;
    private bool _boosting;
    private float _boostElapsed;
    private float _lens = 1f;

    internal MissileFlight(Map map, NVector3 from, NVector3 towards, IEnumerable<NVector3> actors)
    {
        _map = map;
        _bounds = map.PlayableAreaBounds;
        _actors.AddRange(actors);
        var way = NVector3.Normalize(towards - from);
        _position = towards - way * MathF.Min(StartDistance, NVector3.Distance(from, towards));
        _yaw = MathF.Atan2(way.X, way.Z) / DegToRad;
        _pitch = Math.Clamp(MathF.Asin(way.Y) / DegToRad, MinPitch, MaxPitch);
        Speed = LaunchSpeed;
    }

    internal float Speed { get; private set; }
    internal float Heading => (_yaw % 360f + 360f) % 360f;
    internal float Travelled { get; private set; }
    internal NVector3 Position => _position;
    internal float Altitude => _position.Y - Ground(_position);

    // True once it has hit something, at impact. steer is how far the player turns it this frame,
    // from -1 to 1 each way, right and up. lens is how wide the camera's view is against its widest,
    // so that steering and shaking move the picture alike through a long lens and a wide one.
    internal bool Step(float dt, NVector2 steer, bool boost, float lens, out NVector3 impact)
    {
        _elapsed += dt;
        _lens = lens;
        _boostElapsed = boost && _boosting ? _boostElapsed + dt : 0f;
        _boosting = boost;
        var wanted = boost ? BoostSpeed : CruiseSpeed;
        Speed += Math.Clamp(wanted - Speed, -Acceleration * dt, Acceleration * dt * (boost ? 2f : 1f));
        var ease = 1f - MathF.Exp(-TurnResponse * dt);
        _yawRate += (steer.X * TurnRate * lens - _yawRate) * ease;
        _pitchRate += (steer.Y * TurnRate * lens - _pitchRate) * ease;
        _yaw += _yawRate * dt;
        _pitch = Math.Clamp(_pitch + _pitchRate * dt, MinPitch, MaxPitch);

        var way = NVector3.Transform(NVector3.UnitZ, Rotation(_yaw, _pitch));
        var step = Speed * dt;
        if (HitsScenery(_position, way, step, out impact))
            return true;
        var from = _position;
        _position += way * step;
        Travelled += step;
        // It may start outside the battlefield and may not fly further from it. Once over the map,
        // the edge holds it in and it falls along it.
        _position.X = Math.Clamp(_position.X, MathF.Min(_bounds.xMin + 1f, from.X), MathF.Max(_bounds.xMax - 1f, from.X));
        _position.Z = Math.Clamp(_position.Z, MathF.Min(_bounds.yMin + 1f, from.Z), MathF.Max(_bounds.yMax - 1f, from.Z));
        var ground = Ground(_position);
        if (_position.X < _bounds.xMin || _position.X > _bounds.xMax || _position.Z < _bounds.yMin || _position.Z > _bounds.yMax)
            _position.Y = MathF.Max(_position.Y, ground + OutsideHeight);
        if (_position.Y <= ground + 0.3f)
        {
            _position.Y = ground;
            impact = _position;
            return true;
        }
        foreach (var actor in _actors)
        {
            var dx = actor.X - _position.X;
            var dz = actor.Z - _position.Z;
            if (_position.Y - actor.Y < ActorReach && dx * dx + dz * dz < ActorReach * ActorReach)
            {
                impact = actor;
                return true;
            }
        }
        return false;
    }

    // Whether it comes down within this time if the player holds it as it is.
    internal bool LandsWithin(float seconds)
    {
        var wanted = _boosting ? BoostSpeed : CruiseSpeed;
        var gain = wanted < Speed ? -Acceleration : Acceleration * (_boosting ? 2f : 1f);
        var gaining = MathF.Min(seconds, (wanted - Speed) / gain);
        var reach = (Speed + 0.5f * gain * gaining) * gaining + wanted * (seconds - gaining);
        var way = NVector3.Transform(NVector3.UnitZ, Rotation(_yaw, _pitch));
        for (var part = 1; part <= GroundSamples; part++)
        {
            var at = _position + way * (reach * part / GroundSamples);
            if (at.Y <= Ground(at))
                return true;
        }
        return HitsScenery(_position, way, reach, out _);
    }

    // The missile's camera, shaken for a moment as the motor lights and again as the boost cuts in.
    // The tactical camera is off while a view holds the screen, and the game's own camera shake
    // with it.
    internal void Place(Transform camera)
    {
        var strength = Fading(_elapsed / ShakeSeconds);
        if (_boosting)
            strength = MathF.Max(strength, MathF.Max(BoostTremble, BoostJolt * Fading(_boostElapsed / BoostShakeSeconds)));
        strength *= _lens;
        var yaw = _yaw + strength * ShakeDegrees * MathF.Sin(_elapsed * 71f);
        var pitch = _pitch + strength * ShakeDegrees * MathF.Sin(_elapsed * 93f + 1f);
        var rotation = Rotation(yaw, pitch);
        var offset = NVector3.Transform(new NVector3(MathF.Sin(_elapsed * 83f), MathF.Sin(_elapsed * 61f + 2f), 0f), rotation)
            * (strength * ShakeMetres);
        camera.SetPositionAndRotation(new Vector3(_position.X + offset.X, _position.Y + offset.Y, _position.Z + offset.Z),
            new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W));
    }

    private static float Fading(float time)
    {
        var left = Math.Clamp(1f - time, 0f, 1f);
        return left * left;
    }

    internal static NQuaternion Rotation(float yaw, float pitch)
        => NQuaternion.CreateFromAxisAngle(NVector3.UnitY, yaw * DegToRad)
            * NQuaternion.CreateFromAxisAngle(NVector3.UnitX, -pitch * DegToRad);

    // Past the battlefield's edge, that of the edge.
    private float Ground(NVector3 at) => _map.GetElevation(new Vector3(
        Math.Clamp(at.X, _bounds.xMin + 1f, _bounds.xMax - 1f), at.Y, Math.Clamp(at.Z, _bounds.yMin + 1f, _bounds.yMax - 1f)), false);

    // Solid scenery: buildings, walls and rocks. Triggers, the units' click boxes and invisible
    // blockers are passed through as the Falconer's drone passes them, and the ray is cast again
    // from beyond each, since a raycast reports only the first collider it meets.
    private static bool HitsScenery(NVector3 from, NVector3 way, float distance, out NVector3 hit)
    {
        hit = from;
        var origin = new Vector3(from.X, from.Y, from.Z);
        var direction = new Vector3(way.X, way.Y, way.Z);
        for (var pass = 0; pass < 4 && distance > 0f; pass++)
        {
            if (!Physics.Raycast(new Ray(origin, direction), out var struck, distance))
                return false;
            var point = struck.point;
            var collider = struck.collider;
            if (collider != null && !collider.isTrigger && collider.GetComponentInParent(Il2CppType.Of<Element>()) == null
                && collider.GetComponentInChildren(Il2CppType.Of<MeshRenderer>(), false) != null)
            {
                // Half a metre on, so a wall counts as the tile of the building it belongs to.
                hit = new NVector3(point.x, point.y, point.z) + way * 0.5f;
                return true;
            }
            distance -= struck.distance + 0.01f;
            origin = new Vector3(point.x + way.X * 0.01f, point.y + way.Y * 0.01f, point.z + way.Z * 0.01f);
        }
        return false;
    }
}
