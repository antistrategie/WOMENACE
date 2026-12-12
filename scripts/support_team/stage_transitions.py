"""Stage a short, overlapping version of the four support-team transitions for review.

    blender -b --factory-startup --python-exit-code 1 -P scripts/support_team/stage_transitions.py -- exported/support-team-review/v2/takes

The inputs are the original FBXs in Authored, not the contents of a previous review.
The output directory is separate from Unity. The reverse takes use the same motion.
"""

import math
import sys
from pathlib import Path

import numpy as np
from io_scene_fbx import parse_fbx
from mathutils import Matrix, Quaternion, Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
import refine_transitions as rig

# fmt: off
# Each performer has a separate score. Rows are output frame, contact-solve frame,
# dip in cm, forward pitch, shoulder turn and bank in degrees. The endpoints come
# verbatim from the neighbouring states. Negative dips are small rebounds.
SCORES = {
    'fabric_deploy': (91, {
        'A': [(7, 6, 6, -7, 8, 4), (19, 35, 7, 10, -8, -6), (34, 63, 1, 3, -5, -3),
              (40, 75, 1, 6, -4, 0), (47, 83, 0, -4, 3, 1), (62, 108, 0, -7, 14, 3),
              (73, 128, 0, 10, 4, -5), (84, 157, 0, 2, -5, 1)],
        'B': [(7, 9, 8, 9, -17, -6), (17, 28, 12, 18, -24, -11), (29, 55, 11, 14, -12, -6),
              (39, 77, 6, 10, 3, -3), (49, 94, 0, 2, 0, 1), (55, 105, 0, 3, 0, 2),
              (66, 128, 12, 18, -14, 9), (77, 153, 6, 11, -16, 7), (85, 170, 6, 2, -4, -4)],
        'C': [(6, 10, 5, 8, 12, 5), (18, 38, 2, -6, -12, -6), (28, 61, 1, -4, -15, -5),
              (43, 97, 4, 3, 10, 4), (57, 123, 6, 11, 21, 7), (74, 154, 3, 8, 8, 1), (84, 174, 3, -5, -4, -4)],
    }),
    'fabric_man': (79, {
        'A': [(10, 26, 0, -6, -8, 5), (22, 55, 0, 12, 12, -7), (46, 91, 0, 18, 17, -10),
              (62, 129, 1, 5, 5, 1), (70, 139, 0, -4, -6, 4)],
        'B': [(8, 18, 7, 12, -18, -7), (21, 51, 5, 22, -5, -8), (36, 77, 6, 15, 18, 7),
              (48, 102, 11, 11, 12, 6), (61, 125, 7, 13, 3, 2), (70, 138, 0, 5, -5, -2)],
        'C': [(7, 10, 8, 12, -18, -7), (18, 36, 3, 23, -13, -9), (30, 57, 6, 21, 10, -3),
              (44, 82, 4, 17, 19, 10), (54, 95, 10, 9, 15, 8), (65, 113, 3, -7, 7, -4), (72, 136, 0, 2, -4, -2)],
    }),
    'porcelain_deploy': (127, {
        'A': [(7, 10, 10, 13, -15, -7), (21, 54, 6, 14, -12, -10), (29, 90, 7, 4, -3, 5),
              (40, 256, 9, 12, -5, 3), (47, 296, 11, 14, -7, -8), (68, 346, 7, 13, -10, -11),
              (80, 379, 6, 5, 2, -1), (90, 414, 1, 3, 1, 0), (99, 442, 2, -6, 4, 3),
              (112, 500, 4, -5, 20, 4), (120, 554, 1, 6, 7, -1)],
        'B': [(10, 39, 7, -8, 15, 6), (26, 113, 10, 8, -3, 4), (44, 187, 7, 11, -8, -5),
              (55, 263, 9, -2, -9, -4), (68, 292, 6, 10, -4, -1), (77, 313, 0, 5, 0, 0),
              (87, 372, 0, -6, 1, -4), (99, 423, 0, 9, 14, 3), (115, 559, 0, -3, -6, 1)],
        'C': [(9, 18, 5, -7, 13, 8), (20, 56, 6, 11, 17, -8), (32, 117, 9, 8, -5, -4),
              (41, 156, 6, 6, -7, 1), (52, 204, 7, 13, 2, 3), (63, 250, 1, 8, -3, 2),
              (68, 265, 1, 4, -2, 1), (76, 325, 5, -5, -4, -4), (88, 406, 7, -10, -16, -8),
              (100, 474, 4, 8, 17, 5), (109, 539, 5, 13, 10, 6), (118, 611, 4, -4, -5, -2)],
    }),
    'porcelain_man': (109, {
        'A': [(9, 35, 3, 11, -14, 3), (23, 76, 10, 19, -20, -10), (36, 112, 5, 10, -12, -5),
              (50, 161, 6, 3, 10, 3), (62, 186, 4, -7, 23, 7), (74, 205, 6, 7, -8, -5),
              (88, 236, 2, 7, -11, -4), (98, 267, 0, -4, 3, 2)],
        'B': [(10, 42, 0, 13, -13, -3), (24, 84, 5, 21, -23, -8), (37, 118, 9, 16, -5, -12),
              (54, 177, 6, 18, 17, -4), (70, 228, 7, 11, 23, 10), (81, 263, 9, 6, 7, 6),
              (94, 295, 3, 15, -7, 2), (101, 317, 0, 6, -4, -3)],
        'C': [(6, 12, 9, 19, -19, -9), (23, 47, 6, 12, -8, -12), (32, 69, 1, 5, 5, -4),
              (46, 102, 1, 4, -5, -2), (62, 140, 1, 5, 5, -6), (78, 177, 0, 3, -6, -7),
              (89, 204, 9, 12, -13, -8), (99, 229, 3, -6, 6, 4)],
    }),
}
# fmt: on


def score(length, source, beats):
    keys = np.array([(1, 1, 0, 0, 0, 0), *beats, (length, source, 0, 0, 0, 0)])
    t = np.arange(1, length + 1)
    raw = np.stack([np.interp(t, keys[:, 0], col) for col in keys.T[1:]], axis=1)
    path = rig.smooth(raw, 2.25)
    # Ease out of a held pose in both directions, including the reversed take.
    for f in range(6):
        for i, edge in ((f, 0), (-1 - f, -1)):
            path[i] = raw[edge] + (path[i] - raw[edge]) * rig.ease(f / 6)
    path[:, 0] -= 1
    return path


def sample(frames, t):
    i = int(t)
    if t == i:
        return frames[i].copy()
    a, b = frames[i], frames[i + 1]
    return Matrix.LocRotScale(
        a.translation.lerp(b.translation, t - i),
        a.to_quaternion().slerp(b.to_quaternion(), t - i),
        None,
    )


def resample(nodes, clock):
    # The solve supplies continuous, unwrapped Euler curves. Hide scales are discrete.
    for track in nodes.values():
        for channel, xyz in track.items():
            for data in xyz.values():
                if channel == "S":
                    data[: len(clock)] = data[np.rint(clock).astype(int)]
                else:
                    data[: len(clock)] = np.interp(clock, np.arange(len(data)), data)


def signal(take, nodes, length):
    """Layer the team's own GFL2 call over the travelling body. Only the free arm
    borrows the pose. The other hand stays with its carry."""
    if take == "fabric_deploy":
        beats = [
            (1, 1, 0),
            (8, 12, 0.3),
            (18, 23, 0.95),
            (27, 34, 1),
            (38, 53, 1),
            (48, 62, 0.8),
            (60, 72, 0.08),
            (68, 73, 0),
        ]
    else:
        beats = [
            (1, 1, 0),
            (28, 31, 0),
            (44, 41, 0.62),
            (55, 51, 0.99),
            (64, 63, 1),
            (74, 73, 0.95),
            (83, 78, 0.56),
            (98, 79, 0),
        ]
    team = take.split("_")[0]
    native = rig.tracks(
        parse_fbx.parse(str(rig.AUTHORED / team / "default" / f"{team}_aimin.fbx"))[0]
    )
    dt, src, gain = np.array(beats).T
    for path, track in nodes.items():
        if "Scapula_R" not in path:
            continue
        ref = [rig.placement(native[path], k) for k in range(int(src[-1]))]
        for f in range(1, length - 1):
            w = np.interp(f + 1, dt, gain)
            if not w:
                continue
            a = rig.placement(track, f).to_quaternion()
            b = sample(ref, np.interp(f + 1, dt, src) - 1).to_quaternion()
            rig.put(track, f, a.slerp(b, w).to_matrix())


def lunge(poses, f, side):
    """Fabric B pushes off into one low lateral bound each way, instead of turning
    and shuffling in both directions. The outside foot leads the landing."""
    leave, land, lift, stop = (16, 40, 56, 78) if side == "L" else (6, 30, 62, 86)
    u = rig.ease((f - leave) / (land - leave)) - rig.ease((f - lift) / (stop - lift))
    foot = poses["Ankle_" + side]
    pos = foot[0].translation.lerp(foot[50].translation, u)
    pos.z += 0.11 * 4 * u * (1 - u)
    rot = foot[0].to_quaternion().slerp(foot[50].to_quaternion(), u)
    return pos, rot


def round_pose(nodes, length):
    # A two-frame correction on a long take can become a single-frame pop in
    # the short cut. Round the turns on the new clock and keep the key poses.
    for p, track in nodes.items():
        name = p[-1].split("_")[0]
        if (
            name
            not in {
                "Root",
                "Head",
                "Chest",
                "Neck",
                "Spine1",
                "Spine2",
                "Scapula",
                "Shoulder",
                "ShoulderPart1",
                "Elbow",
                "ElbowPart1",
                "Wrist",
                "Hip",
                "HipPart1",
                "Knee",
                "KneePart1",
                "Ankle",
                "Toes",
                "Cloth",
                "Bag",
                "foot",
                "hand",
            }
            and "Finger" not in name
        ):
            continue
        frames = [rig.placement(track, f) for f in range(length)]
        if name == "Root":
            # The donor run switches origins at the splice. Its two root tracks
            # compensate one another, so only their product is safe to filter.
            parts = rig.worlds({p[:k]: nodes[p[:k]] for k in range(2, len(p))}, length)
            parents = parts[p[:-1]]
            frames = [a @ b for a, b in zip(parents, frames)]
        qs = [m.to_quaternion() for m in frames]
        for i in range(1, length):
            qs[i].make_compatible(qs[i - 1])
        width = (
            1.6
            if name in ("Hip", "HipPart1", "Knee", "KneePart1", "Ankle", "Toes")
            else 1.35
        )
        samples = rig.smooth(np.array(qs), width)
        positions = rig.smooth(np.array([m.translation for m in frames]), width)
        for f in range(1, length - 1):
            blend = rig.ease(min(f, length - 1 - f) / 4)
            q = qs[f].slerp(Quaternion(samples[f]).normalized(), blend)
            pos = frames[f].translation.lerp(Vector(positions[f]), blend)
            local = Matrix.LocRotScale(pos, q, None)
            if name == "Root":
                local = parents[f].inverted() @ local
            rig.put(track, f, local, move=True)


def stage_member(take, member, nodes, path):
    n = len(path)
    resample(nodes, path[:, 0])
    names = {p[-1]: p for p in nodes}
    original = rig.worlds(nodes, n)
    poses = {k: original[p] for k, p in names.items()}
    if (take, member) in [("fabric_deploy", "C"), ("porcelain_man", "A")]:
        signal(take, nodes, n)
    bounding = (take, member) == ("fabric_deploy", "B")
    signalling = (take, member) == ("fabric_deploy", "C")
    up = Vector((0, 0, 1))
    targets = {
        k: rig.smooth(np.array([m.translation for m in poses[k]]), 1.35)
        for k in ("Root_M", "Ankle_L", "Ankle_R", "Knee_L", "Knee_R")
    }
    for f in range(1, n - 1):
        _, dip, pitch, twist, bank = path[f]
        pose = {k: v[f] for k, v in poses.items()}
        hips = pose["Root_M"].translation
        side = pose["Hip_L"].translation - pose["Hip_R"].translation
        side.z = 0
        side.normalize()
        push = side.cross(up)
        fade = rig.ease(min(f, n - 1 - f) / 5)
        correction = (Vector(targets["Root_M"][f]) - hips) * fade
        if signalling:
            # Leave a lane for B on the way back. C steps wide, then closes last.
            correction.x -= 0.23 * (rig.ease((f - 3) / 17) - rig.ease((f - 74) / 16))
        move = Matrix.Translation(
            correction
            + push * (0.002 * pitch)
            + side * (0.003 * bank)
            - up * (0.01 * dip)
        )
        if bounding:
            # Keep facing the landing through the return rather than spinning on the spot.
            yaw = math.degrees(math.atan2(side.y, side.x))
            face = 12 + 21 * (rig.ease(f / 38) - rig.ease((f - 54) / 36))
            by = (face - yaw) * rig.ease(min(f, n - 1 - f) / 8)
            move @= rig.turn_about(hips, "Z", by)
        pivot = move @ pose["Spine1_M"].translation
        lean = rig.turn_about(pivot, side, pitch) @ rig.turn_about(pivot, push, bank)
        chest = rig.turn_about(pivot, "Z", twist) @ lean @ move
        head = chest @ pose["Head_M"].translation
        # The look leads on the way in, the chin recovers after the torso stops.
        ahead = path[min(f + 4, n - 1), 3]
        lag = path[max(0, f - 3), 2]
        gaze = rig.turn_about(
            head, "Z", 0.7 * ahead * fade - 0.45 * twist
        ) @ rig.turn_about(head, side, 0.45 * lag * fade - 0.9 * pitch)
        edits = {
            "Root_M": move,
            "Spine1_M": move.inverted() @ chest,
            "Head_M": chest.inverted() @ gaze @ chest,
        }
        for s in "LR":
            chain = ["Hip_" + s, "Knee_" + s, "Ankle_" + s]
            hip, knee, ankle = chain
            goal = pose[ankle].translation.lerp(Vector(targets[ankle][f]), fade)
            pole = pose[knee].translation.lerp(Vector(targets[knee][f]), fade)
            if signalling:
                step, close = (12, 69) if s == "L" else (3, 75)
                goal.x -= 0.23 * (
                    rig.ease((f - step) / 10) - rig.ease((f - close) / 13)
                )
                goal.z += 0.055 * math.sin(math.pi * rig.ease((f - close) / 13))
                pole += correction
            # A nearly straight leg has no reliable bend plane in the sample.
            direct = pose[ankle].translation - pose[hip].translation
            shin = pose[knee].translation - pose[hip].translation
            bend = (shin - shin.project(direct)).length
            pole = pole.lerp(
                move @ pose[hip].translation + push * 0.48,
                fade * rig.ease((0.12 - bend) / 0.10),
            )
            if bounding:
                goal, foot_turn = lunge(poses, f, s)
                # Aim both knees into the step, keeping the landing knee clear of the other leg.
                direction = Vector((0.40 if s == "L" else 0.12, -0.65, 0))
                pole = pole.lerp(
                    (move @ pose[hip].translation) + direction,
                    rig.ease(min(f, n - 1 - f) / 12),
                )
            edits.update(rig.limb(pose, chain, move, pole, goal))
            if bounding:
                foot_delta = foot_turn @ pose[ankle].to_quaternion().inverted()
                edits[ankle] @= foot_delta.to_matrix().to_4x4()
        for name, change in edits.items():
            p = names[name]
            local = original[p[:-1]][f].inverted() @ change @ pose[name]
            rig.put(nodes[p], f, local, move=name == "Root_M")
    round_pose(nodes, n)
    updated = rig.worlds(nodes, n)
    return {
        name: [a @ b.inverted() for a, b in zip(updated[names[name]], poses[name])]
        for name in ("Chest_M", "Wrist_R", "Wrist_L")
    }


# The shared prop rig contains pieces with different parents in the choreography.
# Give a world-space track its carrier's clock and release smoothly at the landing.
RIDES = {
    "fabric_deploy": {
        "Mortar01_M": ("B", 38, 48),
        "Mortar02_M": ("A", 24, 39),
        "Baseplate": ("A", 7, 21),
    },
    "fabric_man": {"Missile_Bnd04": ("B", 64, 75)},
    "porcelain_deploy": {
        "GrenadeLauncher_Bnd": ("C", 48, 63),
        "GrenadeLauncher_MUP01": ("B", 53, 77),
        "Drum": ("A", 67, 90),
        "Optic": ("A", 0, 1),
    },
    "porcelain_man": {},
}


def release(delta, w):
    return Matrix.LocRotScale(
        delta.translation * w, Quaternion().slerp(delta.to_quaternion(), w), None
    )


def stage_props(take, nodes, paths, deltas, source_length):
    rig_name = next(iter(nodes))[1]
    n = len(paths["A"])
    if rig_name.endswith(("_Binocle", "_Flag")) or "Clukay" in rig_name:
        who = "A" if rig_name == "porcelain_Binocle" else "C"
        bone = "Wrist_L" if rig_name.endswith("_Binocle") else "Wrist_R"
        if "Clukay" in rig_name and take.endswith("deploy"):
            bone = "Chest_M"
        resample(nodes, paths[who][:, 0])
        root = nodes[(take.split("_")[0], rig_name)]
        for f in range(1, n - 1):
            rig.put(root, f, deltas[who][bone][f] @ rig.placement(root, f), move=True)
        return
    rides = RIDES[take]
    original = rig.worlds(nodes, source_length)
    for p, track in nodes.items():
        who = next((rides[k][0] for k in reversed(p) if k in rides), "B")
        resample({p: track}, paths[who][:, 0])
    for f in range(1, n - 1):
        parents = {next(iter(nodes))[:1]: Matrix.Identity(4)}
        for p in sorted(nodes, key=len):
            parent = parents[p[:-1]]
            if p[-1] in rides:
                who, start, stop = rides[p[-1]]
                t = paths[who][f, 0]
                delta = deltas[who]["Chest_M"][f]
                if p[-1] == "GrenadeLauncher_Bnd":
                    # A presents her back to C before C takes the weight.
                    u = rig.ease((f - 24) / 8)
                    t = (1 - u) * paths["A"][f, 0] + u * t
                    delta = deltas["A"]["Chest_M"][f].lerp(delta, u)
                world = release(
                    delta, 1 - rig.ease((f - start) / (stop - start))
                ) @ sample(original[p], t)
                rig.put(nodes[p], f, parent.inverted() @ world, move=True)
                parents[p] = world
            else:
                parents[p] = parent @ rig.placement(nodes[p], f)


def shorten(tree, length):
    """Trim the actual take, not just its playback range. Unity reads the stack,
    Blender reads the keys and both need the same end time."""
    objects = rig.child(tree, b"Objects")
    for curve in objects.elems:
        if curve.id != b"AnimationCurve":
            continue
        count = rig.child(curve, b"KeyAttrRefCount").props[0]
        if len(count) != 1 or count[0] < length:
            raise ValueError(
                "Expected a single interpolation mode on a longer source take"
            )
        count[0] = length
        for field in (b"KeyTime", b"KeyValueFloat"):
            keys = rig.child(curve, field)
            keys.props[0] = keys.props[0][:length]
    end = rig.child(rig.child(objects, b"AnimationCurve"), b"KeyTime").props[0][-1]
    stack = rig.child(objects, b"AnimationStack")
    for prop in rig.child(stack, b"Properties70").elems:
        if prop.props[0] in (b"LocalStop", b"ReferenceStop"):
            prop.props[-1] = end
    take = rig.child(rig.child(tree, b"Takes"), b"Take")
    for field in (b"LocalTime", b"ReferenceTime"):
        rig.child(take, field).props[1] = end


def stage(take, tree, curves):
    length, beats = SCORES[take]
    source = rig.BEATS[take][-1][0]
    paths = {m: score(length, source, keys) for m, keys in beats.items()}
    actors = {}
    for p, track in curves.items():
        if len(p) > 1:
            actors.setdefault(p[1], {})[p] = track
    deltas = {}
    for name, nodes in actors.items():
        if "_Member" in name:
            m = name[-1]
            deltas[m] = stage_member(take, m, nodes, paths[m])
    for name, nodes in actors.items():
        if "_Member" not in name and name != "motion":
            stage_props(take, nodes, paths, deltas, source)
    # Preserve even constant and hidden tracks at both seams.
    for track in curves.values():
        for xyz in track.values():
            for data in xyz.values():
                data[length - 1] = data[-1]
    shorten(tree, length)


if __name__ == "__main__":
    output = Path(sys.argv[sys.argv.index("--") + 1])
    output.mkdir(parents=True, exist_ok=True)
    for name in SCORES:
        rig.bake(name, output, stage)
