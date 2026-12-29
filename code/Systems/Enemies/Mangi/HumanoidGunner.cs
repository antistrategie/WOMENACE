using UnityEngine;
using Quat = System.Numerics.Quaternion;
using Vec = System.Numerics.Vector3;

namespace WOMENACE.Code;

// A doll or vanilla soldier on the jeep's roof gun. The body plays the Captain's gunner clips, made
// humanoid, from a controller the jeep carries. Bodies differ in height and in length of arm, so
// each is stood where its shoulders have the Captain's place at the gun, drawn in to its own
// reach, and after the clip has posed it each arm is bent again to bring the hand to its handle.
internal sealed class HumanoidGunner
{
    // The upright handles at the back of the gun, from the root of the gun, and the Captain's
    // wrists from them. The figures are the right side's.
    private static readonly Vec Handle = new(0.08f, 0.755f, -0.635f);
    private static readonly Vec Wrist = new(0.046f, -0.004f, -0.091f);

    // The gun's tilt axis from its root, and the root's distance from the slot.
    private static readonly Vec Tilt = new(0f, 0.563f, -0.085f);

    // Between the handles, and between the Captain's shoulders, from the gunner's seat.
    private static readonly Vec Grips = new(0f, 1.664f, 0.545f);
    private static readonly Vec Shoulders = new(0f, 1.767f, 0.04f);

    // The Captain's arm from shoulder to wrist, and the Animator.humanScale of the size it stands at.
    private const float Arm = 0.601f;
    private const float Scale = 1.273f;

    // An arm is never pulled quite straight.
    private const float Reach = 0.985f;

    private sealed class Limb
    {
        public Transform Upper, Lower, Hand;
        public float Side;
    }

    private readonly Transform _root, _seat;
    private readonly Vector3 _was;
    private readonly BodyControllerSwap _swap;
    private readonly Limb[] _arms;
    private readonly Vector3 _place;
    private readonly float _size;

    public HumanoidGunner(Animator body, Transform root, RuntimeAnimatorController clips)
    {
        _root = root;
        _seat = root.parent;
        _was = root.localPosition;
        _swap = new BodyControllerSwap(body);
        _swap.Play(clips, "Gunner_Idle", root.position, root.rotation);
        _arms = new[] { Find(body, true), Find(body, false) };
        _size = body.humanScale * body.transform.lossyScale.y / Scale;

        var arm = 0f;
        var shoulders = Vector3.zero;
        foreach (var limb in _arms)
        {
            arm += ((limb.Lower.position - limb.Upper.position).magnitude + (limb.Hand.position - limb.Lower.position).magnitude) / 2f;
            shoulders += limb.Upper.position / 2f;
        }
        var want = Grips + (Shoulders - Grips) * (arm / Arm);
        var have = _seat.InverseTransformPoint(shoulders) - _was;
        // Side to side the body stays on the seat, since the clip sways.
        _place = new Vector3(_was.x, want.Y - have.y, want.Z - have.z);
        _root.localPosition = _place;
    }

    private static Limb Find(Animator body, bool left) => new()
    {
        Upper = body.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm),
        Lower = body.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm),
        Hand = body.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand),
        Side = left ? -1f : 1f,
    };

    // Runs after the Animator has written the frame's pose. The slot stands at the hatch centre, and
    // the gun stands orbit metres from it on the side it faces. Angles are in radians.
    public void Hold(Transform slot, float orbit, float yaw, float up)
    {
        if (_root == null || _root.parent != _seat)
            return;
        _root.localPosition = _place;
        var turn = Of(slot.rotation) * Quat.CreateFromAxisAngle(Vec.UnitY, yaw);
        var tilt = Quat.CreateFromAxisAngle(Vec.UnitX, -up);
        var centre = Of(slot.position);
        foreach (var limb in _arms)
        {
            var side = new Vec(limb.Side, 1f, 1f);
            var wrist = (Handle + Wrist * _size) * side;
            var at = Tilt + Vec.Transform(wrist - Tilt, tilt) + new Vec(0f, 0f, orbit);
            Bend(limb, centre + Vec.Transform(at, turn));
        }
    }

    // Two bones and a target. The elbow stays on the side the clip has it, and the hand keeps the
    // clip's facing.
    private static void Bend(Limb limb, Vec target)
    {
        var a = Of(limb.Upper.position);
        var e = Of(limb.Lower.position);
        var h = Of(limb.Hand.position);
        var hand = limb.Hand.rotation;
        var upper = (e - a).Length();
        var lower = (h - e).Length();
        var line = target - a;
        var length = Math.Clamp(line.Length(), Math.Abs(upper - lower) + 0.01f, (upper + lower) * Reach);
        line = Vec.Normalize(line);
        var along = (upper * upper - lower * lower + length * length) / (2f * length);
        var rise = (float)Math.Sqrt(Math.Max(0f, upper * upper - along * along));
        var pole = e - a;
        pole = Vec.Normalize(pole - line * Vec.Dot(pole, line));
        var elbow = a + line * along + pole * rise;
        var wrist = a + line * length;
        var upperTurn = Between(e - a, elbow - a) * Of(limb.Upper.rotation);
        var lowerTurn = Between(h - e, wrist - elbow) * Of(limb.Lower.rotation);
        limb.Upper.rotation = To(upperTurn);
        limb.Lower.rotation = To(lowerTurn);
        limb.Hand.rotation = hand;
    }

    private static Quat Between(Vec from, Vec to)
    {
        from = Vec.Normalize(from);
        to = Vec.Normalize(to);
        var axis = Vec.Cross(from, to);
        return Quat.Normalize(new Quat(axis, 1f + Vec.Dot(from, to)));
    }

    // The body goes back to its own controller, and to its seat if it is still on it.
    public void Release()
    {
        if (_root == null)
            return;
        _swap.Restore();
        if (_root.parent == _seat)
            _root.localPosition = _was;
    }

    private static Vec Of(Vector3 v) => new(v.x, v.y, v.z);
    private static Quat Of(Quaternion q) => new(q.x, q.y, q.z, q.w);
    private static Quaternion To(Quat q) => new(q.X, q.Y, q.Z, q.W);
}
