"""Make review copies of the four support-team transitions from the checked-in takes.

    blender -b --factory-startup --python-exit-code 1 -P scripts/support_team/refine_transitions.py -- exported/support-team-review/takes

The timings below are for these 60 Hz bakes, not for donor clips. Work on the sampled
curves directly. Reimporting a meshless FBX as a rig makes the last pose its bind pose,
loses tiny hide scales and can discard translations on connected bones. Keep the original
hierarchy, key times, clip length and both seam poses. Unity derives the returns by reversal.
"""

import math
import sys
from itertools import pairwise
from pathlib import Path

import numpy as np
from io_scene_fbx import encode_bin, parse_fbx
from mathutils import Euler, Matrix, Quaternion, Vector

AUTHORED = Path(__file__).resolve().parents[2] / "unity/Assets/Authored"

# fmt: off
# (Review frame, source frame). Give the short kneels and changes of direction time to
# take the weight. The whole scene shares one clock so the hand-offs stay together.
BEATS = {
    'fabric_deploy': [(1, 1), (49, 56), (70, 73), (92, 93), (100, 107), (125, 124), (176, 171), (180, 180)],
    'fabric_man': [(1, 1), (29, 33), (86, 94), (106, 119), (139, 138), (150, 150)],
    'porcelain_deploy': [(1, 1), (79, 68), (146, 136), (216, 221), (275, 279), (370, 366),
                         (452, 431), (534, 529), (610, 594), (660, 660)],
    'porcelain_man': [(1, 1), (53, 41), (110, 100), (210, 212), (250, 265), (314, 309), (360, 360)],
}

# Acting beats in source frames: look across, look down, lean from the waist (degrees).
# The waiting crew follow the hand-off rather than holding the same stare until their turn.
ACTING = {
    'fabric_deploy': {
        'A': [(20, -9, 9, 4), (52, -4, 5, 1), (78, 2, 8, 2), (108, -8, -3, -3), (146, -16, 2, 1)],
        'B': [(14, -12, 6, 4), (45, 5, 0, 2), (73, 6, 11, 8), (94, 3, 4, 1),
              (110, -8, 3, 6), (131, -12, -4, 3), (161, 11, 4, -2)],
        'C': [(21, 15, 4, -4), (58, 24, 11, 3), (95, 7, 15, 5), (123, 5, 5, -2), (156, -11, 1, 3)],
    },
    'fabric_man': {
        'A': [(24, -11, -6, -2), (57, -5, 7, 4), (88, 4, 11, 5), (125, -7, -3, -2)],
        'B': [(18, -8, 2, 3), (53, 3, -4, 4), (85, 6, 3, 2), (118, -7, 10, 8), (138, 2, 6, 3)],
        'C': [(17, -17, -4, 4), (48, 5, 1, 5), (83, 17, 4, 2), (110, 8, 7, -3), (127, -6, -2, 1)],
    },
    'porcelain_deploy': {
        'A': [(19, 15, 7, 3), (77, -10, 3, -2), (133, -21, 11, 3), (179, -14, 7, 1),
              (234, -28, 15, 5), (285, -9, 5, 1), (323, 8, 4, -2), (375, 0, 10, 4),
              (423, 5, -3, 0), (467, -15, 2, -3), (534, -8, 12, 4), (590, 12, 4, 1), (621, 5, -2, -2)],
        'B': [(43, -18, 5, 2), (105, -9, 2, -1), (157, 4, 9, 3), (207, -12, 6, 1),
              (265, -8, 13, 5), (304, 2, 6, 3), (356, 6, 0, -2), (409, -7, 12, 4),
              (466, -19, -5, -3), (511, -14, -2, -1), (563, 5, 9, 3), (618, 10, 4, 1)],
        'C': [(29, 19, 4, -3), (84, 6, -4, 2), (126, 8, 5, 4), (171, -12, 9, 1),
              (230, 2, 12, 5), (284, 9, 0, 2), (332, 15, -2, -3), (385, -10, 4, 2),
              (441, -18, 9, -3), (484, 6, 13, 4), (533, 12, 2, 1), (584, 16, -3, 4), (627, -7, 4, -1)],
    },
    'porcelain_man': {
        'A': [(29, -18, 9, 4), (65, -6, 11, 6), (108, 6, 3, 2), (159, 13, 0, 3),
              (207, 5, 8, -2), (250, -3, -3, 1), (290, -9, 1, 2), (330, 2, 0, -1)],
        'B': [(30, 19, -4, -3), (63, 12, 7, 9), (100, -8, 0, 1), (138, 7, 2, 4),
              (187, 18, 7, 5), (231, 9, 0, 1), (266, 1, 12, 7), (306, -4, 6, 2), (332, 7, -1, -2)],
        'C': [(14, -19, 2, 5), (44, -5, 2, 2), (85, -6, 0, 1), (132, -10, 1, 2),
              (187, -6, 3, 4), (220, -2, 6, -2), (258, -17, 4, 2), (301, -10, 1, 1), (326, 9, -3, -1)],
    },
}
# fmt: on


def child(node, kind):
    return next(item for item in node.elems if item.id == kind)


def tracks(tree):
    """Writable views into Blender's unsimplified XYZ curves, keyed by full rig path."""
    objects = {e.props[0]: e for e in child(tree, b"Objects").elems}
    parents, links, result = {}, {}, {}
    for rel in child(tree, b"Connections").elems:
        kind, src, dst, *field = rel.props
        if kind == b"OO" and objects[src].id == b"Model":
            parents[src] = dst
        elif kind == b"OP":
            links[src] = dst, field[0]
    for uid, curve in objects.items():
        if curve.id != b"AnimationCurve":
            continue
        node, axis = links[uid]
        target, channel = links[node]
        path = ()
        while target:
            path = (objects[target].props[1].split(b"\0")[0].decode(),) + path
            target = parents[target]
        key = channel.split()[-1].decode()[0]
        values = np.asarray(child(curve, b"KeyValueFloat").props[0])
        result.setdefault(path, {}).setdefault(key, {})[chr(axis[-1])] = values
    return result


def encode(node):
    # Blender's FBX reader returns typed values, its writer takes typed add_* calls.
    types = {
        "I": "int32",
        "L": "int64",
        "D": "float64",
        "F": "float32",
        "S": "string",
        "R": "bytes",
        "C": "char",
        "B": "bool",
        "Y": "int16",
        "Z": "int8",
    }
    out = encode_bin.FBXElem(node.id)
    for tag, value in zip(node.props_type, node.props):
        code = chr(tag)
        method = types[code.upper()] + ("_array" if code.islower() else "")
        getattr(out, "add_" + method)(value)
    out.elems.extend(encode(e) for e in node.elems)
    return out


def smooth(values, sigma):
    """Symmetric filter so neither a footfall nor a grab trails the action."""
    radius = math.ceil(3 * sigma)
    kernel = np.exp(-0.5 * (np.arange(-radius, radius + 1) / sigma) ** 2)
    padded = np.pad(values, ((radius, radius), (0, 0)), mode="edge")
    return sum(
        w * padded[j : j + len(values)] for j, w in enumerate(kernel / kernel.sum())
    )


def ease(x):
    t = max(0.0, min(1.0, x))
    return t * t * (3 - 2 * t)


def clock_for(beats):
    dst, src = np.array(beats).T
    frames = np.arange(dst[-1])
    t = np.interp(frames, dst - 1, src - 1)
    # Round the changes of pace without easing to a stop at each beat.
    weight = np.clip(np.minimum(frames, frames[::-1]) / 10, 0, 1)
    return t + (smooth(t[:, None], 4)[:, 0] - t) * weight


def retime(curves, clock):
    if not np.all(np.diff(clock) > 0):
        raise ValueError("Transition beats must advance through the take")
    left = clock[1:-1].astype(int)
    weight = clock[1:-1] - left
    nearest = np.rint(clock).astype(int)
    for group in curves.values():
        for channel, axes in group.items():
            for values in axes.values():
                if len(values) != len(clock):
                    raise ValueError("Expected one key per frame of the original take")
                if channel == "S":  # Visibility switches are cuts, not scale tweens.
                    values[:] = values[nearest]
                else:
                    # The exporter writes compatible Euler angles on consecutive frames.
                    values[1:-1] = (1 - weight) * values[left] + weight * values[
                        left + 1
                    ]


def placement(track, f):
    p = Vector([track["T"][a][f] for a in "XYZ"])
    q = Euler([math.radians(track["R"][a][f]) for a in "XYZ"])
    return Matrix.LocRotScale(p, q, None)


def put(track, f, pose, move=False):
    prev = Euler([math.radians(track["R"][a][f - 1]) for a in "XYZ"])
    angles = pose.to_euler("XYZ", prev)
    for j, a in enumerate("XYZ"):
        track["R"][a][f] = math.degrees(angles[j])
        if move:
            track["T"][a][f] = pose.translation[j]


def worlds(nodes, length):
    # Omit the FBX file's axis and unit conversion. The team underneath is Z-up in metres.
    # Only rigid placements are used for IK. Scales for hidden parts stay on their own curves.
    result = {}
    for path in sorted(nodes, key=len):
        local = [placement(nodes[path], f) for f in range(length)]
        parent = result.get(path[:-1])
        result[path] = [p @ m for p, m in zip(parent, local)] if parent else local
    return result


def turn_about(pivot, axis, degrees):
    rot = Matrix.Rotation(math.radians(degrees), 4, axis)
    rot.translation = pivot - rot.to_3x3() @ pivot
    return rot


def aim(start, old, new):
    rot = (old - start).rotation_difference(new - start).to_matrix().to_4x4()
    rot.translation = start - rot.to_3x3() @ start
    return rot


def limb(pose, chain, motion, pole, goal, swing_pole=False):
    """Apply the body shift, then bend back towards a filtered knee or elbow. Keep the
    original twist bones, segment lengths and world orientation at the contact."""
    upper, middle, end = chain
    a, b, c = (pose[n].translation for n in chain)
    start = motion @ a
    line = goal - start
    axis = line.normalized()
    u, v = (b - a).length, (c - b).length
    d = min(u + v, max(abs(u - v) + 1e-5, line.length))
    along = (u * u - v * v + d * d) / (2 * d)
    # A large reach can sweep the arm straight through its old elbow pole. Carry
    # the bend plane round with the reach rather than flipping it at the crossing.
    bend = (c - a).rotation_difference(axis) @ (b - a) if swing_pole else pole - start
    bend -= axis * bend.dot(axis)
    joint = (
        start
        + axis * along
        + bend.normalized() * math.sqrt(max(0.0, u * u - along * along))
    )
    swing = aim(start, motion @ b, joint) @ motion
    fold = aim(joint, swing @ c, start + axis * d) @ swing
    return {
        upper: motion.inverted() @ swing,
        middle: swing.inverted() @ fold,
        end: fold.inverted(),
    }


def acting(keys, t):
    left, right = next((a, b) for a, b in pairwise(keys) if a[0] <= t <= b[0])
    w = ease((t - left[0]) / (right[0] - left[0]))
    return [a + w * (b - a) for a, b in zip(left[1:], right[1:])]


def perform(take, member, nodes, clock, carry):
    length = len(clock)
    paths = {p[-1]: p for p in nodes}
    world = worlds(nodes, length)
    poses = {n: world[p] for n, p in paths.items()}
    keys = [(1, 0, 0, 0), *ACTING[take][member], (length, 0, 0, 0)]
    targets = {}
    for name, frames in poses.items():
        joint = name.split("_")[0]
        sigma = {
            "Knee": 2.6,
            "Ankle": 1.35,
            "Wrist": 1.05,
            "Elbow": 2.4,
            "Root": 2.2,
        }.get(joint)
        if sigma:
            targets[name] = smooth(np.array([m.translation for m in frames]), sigma)

    # Transfer weight a little before each lift, only while a foot is travelling.
    def step(side):
        feet = targets["Ankle_" + side]
        return np.minimum(
            1.0, np.linalg.norm(np.gradient(feet, axis=0), axis=1) / 0.022
        )

    balance = smooth((step("R") - step("L"))[:, None], 4)[:, 0]
    for f in range(1, length - 1):
        t = clock[f] + 1
        fade = ease(min(f, length - 1 - f) / 9)
        yaw, _, lean = acting(keys, t)
        # The eyes and head find the next mark before the shoulders turn to it.
        look, nod, _ = acting(keys, min(length, t + 6 * fade))
        pose = {n: frames[f] for n, frames in poses.items()}
        hips = pose["Root_M"].translation
        across = (pose["Hip_L"].translation - pose["Hip_R"].translation).normalized()
        across.z = 0
        across.normalize()
        load = balance[min(f + 3, length - 1)] * fade
        shift = (Vector(targets["Root_M"][f]) - hips) * fade + across * (0.016 * load)
        move = Matrix.Translation(shift)
        pivot = pose["Spine2_M"].translation + shift
        sway = turn_about(pivot, across, lean) @ turn_about(pivot, "Z", 0.24 * yaw)
        torso = sway @ move
        head = torso @ pose["Head_M"].translation
        glance = turn_about(head, "Z", look) @ turn_about(
            head, across, nod - 0.5 * lean
        )
        edits = {
            "Root_M": move,
            "Spine2_M": move.inverted() @ torso,
            "Head_M": torso.inverted() @ glance @ torso,
        }
        for side in "LR":
            for names, delta in [
                (("Hip", "Knee", "Ankle"), move),
                (("Shoulder", "Elbow", "Wrist"), torso),
            ]:
                chain = [n + "_" + side for n in names]
                _, mid, end = chain
                pole = pose[mid].translation.lerp(Vector(targets[mid][f]), fade)
                goal = pose[end].translation.lerp(Vector(targets[end][f]), fade)
                if (
                    take == "porcelain_man"
                    and member in "AB"
                    and names[0] == "Shoulder"
                ):
                    # Counter-swing the unoccupied arms during the shuffle, not the holds.
                    start, stop = (56, 195) if member == "A" else (91, 266)
                    weight = ease(min(t - start, stop - t) / 24)
                    stride = Vector(targets["Ankle_L"][f] - targets["Ankle_R"][f])
                    angle = 27 * weight * stride.dot(across.cross(Vector((0, 0, 1))))
                    arc = turn_about(
                        pose[chain[0]].translation,
                        across,
                        angle if side == "L" else -angle,
                    )
                    pole, goal = arc @ pole, arc @ goal
                reaching = end == "Wrist_R" and f in carry
                if reaching:
                    hand, weight = carry[f]
                    goal = goal.lerp(hand.translation, weight)
                edits.update(limb(pose, chain, delta, pole, goal, reaching))
                if reaching and take == "porcelain_deploy":
                    # Turn the palm with the grip while the hand still bears the load.
                    wrist = pose[end].to_quaternion()
                    turn = wrist.slerp(hand.to_quaternion(), weight) @ wrist.inverted()
                    edits[end] @= turn.to_matrix().to_4x4()
        for name, delta in edits.items():
            p = paths[name]
            local = world[p[:-1]][f].inverted() @ delta @ pose[name]
            put(nodes[p], f, local, move=name == "Root_M")


def approach(take, curves, length):
    # The first change of carry is a cut in these takes. Work about the grip, not the
    # exported origin (which can be a metre away). Rebase independently moving children.
    if take == "fabric_deploy":
        rig = "MTR01_WL"
        carrier, held = "MTR01_MemberB", "Mortar01_M"
        arcs = {held: (27, (-0.31, 0.01, 0.10)), "Baseplate": (41, (0.17, -0.13, 0.10))}
        independent = {"Mortar02_M"}
    elif take == "porcelain_deploy":
        rig = "porcelain_ClukaySR01_WL"
        carrier, held = "AGL01_MemberC", "ClukaySR01_WL"
        arcs = {held: (38, (-0.16, -0.04, 0.11))}
        independent = set()
    else:
        return None, {}
    nodes = {p: v for p, v in curves.items() if len(p) > 1 and p[1] == rig}
    world = worlds(nodes, length)
    duration = arcs[held][0]
    body = worlds(
        {p: v for p, v in curves.items() if len(p) > 1 and p[1] == carrier},
        duration + 1,
    )
    chest = next(v for p, v in body.items() if p[-1] == "Chest_M")
    wrist = next(v for p, v in body.items() if p[-1] == "Wrist_R")
    prop = next(v for p, v in world.items() if p[-1] == held)
    anchor = 0 if take == "porcelain_deploy" else duration
    grip = prop[anchor].inverted() @ wrist[anchor]
    carry = {}
    for f in range(1, max(n for n, _ in arcs.values())):
        changed = {}
        for p in sorted(nodes, key=len):
            if p[-1] in arcs and f < arcs[p[-1]][0]:
                frames, arc = arcs[p[-1]]
                u = ease(f / frames)
                first, current = world[p][0], world[p][f]
                if p[-1] == held:
                    first = chest[f] @ chest[0].inverted() @ first @ grip
                    current = current @ grip
                pos = first.translation.lerp(current.translation, u) + Vector(arc) * (
                    4 * u * (1 - u)
                )
                rot = first.to_quaternion().slerp(current.to_quaternion(), u)
                changed[p] = Matrix.LocRotScale(pos, rot, None)
                if p[-1] == held:
                    weight = ease((frames - f) / 19) if anchor == 0 else ease(f / 17)
                    carry[f] = changed[p], weight
                    changed[p] = changed[p] @ grip.inverted()
            elif p[-1] in independent and p[:-1] in changed:
                changed[p] = world[p][f]
            else:
                continue
            parent = changed.get(p[:-1], world[p[:-1]][f])
            put(nodes[p], f, parent.inverted() @ changed[p], move=True)
    return carrier[-1], carry


def lift_stride(curves, clock):
    # The donor run puts C's boot tips below the floor. Lift the stride and its carry
    # together, leaving the airborne arcs and the held poses at either end alone.
    nodes = {p: v for p, v in curves.items() if len(p) > 1 and p[1] == "AGL01_MemberC"}
    world = worlds(nodes, len(clock))
    toes = np.array(
        [
            [m.translation.z for m in v]
            for p, v in world.items()
            if p[-1] in ("Toes_L", "Toes_R")
        ]
    )
    lift = smooth(np.maximum(0.025 - toes.min(axis=0), 0)[:, None], 2.3)[:, 0]
    lift *= [ease(min(t - 37, 208 - t) / 10) for t in clock]
    curves["porcelain", "AGL01_MemberC"]["T"]["Z"] += lift
    curves["porcelain", "porcelain_ClukaySR01_WL"]["T"]["Z"] += lift


def soften(nodes, length):
    """Remove single-frame IK chatter in joint space. Never average Euler angles
    across a wrap or filter translations of the root and props."""
    for path, track in nodes.items():
        joint = path[-1].split("_")[0]
        if joint not in ("Shoulder", "Elbow", "Wrist", "Hip", "Knee", "Ankle", "Toes"):
            continue
        qs = [placement(track, f).to_quaternion() for f in range(length)]
        for prev, q in pairwise(qs):
            q.make_compatible(prev)
        filtered = smooth(np.array(qs), 1.15)
        for f in range(1, length - 1):
            weight = ease(min(f, length - 1 - f) / 5)
            rot = qs[f].slerp(Quaternion(filtered[f]).normalized(), weight)
            put(track, f, rot.to_matrix())


def refine(take, curves):
    """Solve the full-length contacts in place before any change of choreography."""
    clock = clock_for(BEATS[take])
    retime(curves, clock)
    carrier, carry = approach(take, curves, len(clock))
    for member in "ABC":
        nodes = {
            p: v
            for p, v in curves.items()
            if len(p) > 1 and p[1].endswith("_Member" + member)
        }
        perform(take, member, nodes, clock, carry if carrier == member else {})
        soften(nodes, len(clock))
    if take == "porcelain_man":
        lift_stride(curves, clock)


def bake(take, dest, stage=None):
    team = take.split("_")[0]
    source = AUTHORED / team / "default" / (take + ".fbx")
    if source.resolve() == (dest / source.name).resolve():
        raise ValueError("Choose a separate review directory")
    tree, version = parse_fbx.parse(str(source))
    curves = tracks(tree)
    refine(take, curves)
    if stage:
        stage(take, tree, curves)
    with encode_bin.FBXElem.enable_multithreading_cm():
        output = encode(tree)
    encode_bin.write(str(dest / source.name), output, version)
    length = len(
        child(child(child(tree, b"Objects"), b"AnimationCurve"), b"KeyTime").props[0]
    )
    print(f"{take}: {length} frames")


if __name__ == "__main__":
    output_dir = Path(sys.argv[sys.argv.index("--") + 1])
    output_dir.mkdir(parents=True, exist_ok=True)
    for name in BEATS:
        bake(name, output_dir)
