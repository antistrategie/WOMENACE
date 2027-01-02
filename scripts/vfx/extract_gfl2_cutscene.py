#!/usr/bin/env python3
"""Extract a GFL2 cutscene from the CN client for Unity: its skeleton, the meshes on it, and the
animation clips that move them and the camera.

Reads a spec JSON naming the source archives and what to take from them:

    {
      "archives": [["<pack>.bundle", <offset>], ...],
      "root": "<source root GameObject>",
      "renderers": ["<node path>", ...],
      "clips": [{"clip": <path id>, "node": "<node path>"}, ...],
      "fieldOfView": <degrees>,
      "textures": ["<texture name>", ...]
    }

and writes `source.json` plus `textures/*.png` beside it. `Womenace.EditorTools.BuildGfl2Cutscene`
turns those into a prefab with one Animator. Paths are relative to the root.

`node` is where a clip's own paths start, which is the object GFL2's timeline plays it on. A clip on
"camera" moves the cutscene's camera, a node this adds under the root: GFL2's timeline plays the
camera's clip from the cutscene's root, whatever the camera's own parents are turned to.

A clip's keys come over as GFL2 has them. Unity stores each stretch between two keys as a cubic, from
which the slopes at both its ends follow exactly. Every clip starts at the cutscene's start, and only
the curves of transforms are read: anything else a clip moves is an error, so it is not lost unseen.

    uv run --python 3.12 --with UnityPy --with lz4 --with numpy --with pillow \\
      python scripts/vfx/extract_gfl2_cutscene.py \\
      --bundles "<GF2_Exilium_Data>/LocalCache/Data/AssetBundles_Windows" \\
      --spec unity/Assets/Authored/<name>/spec.json
"""

import argparse
import json
import struct
import sys
import zlib
from pathlib import Path

import numpy as np
from PIL import Image
from UnityPy.helpers.MeshHelper import MeshHandler

sys.path.insert(0, str(Path(__file__).resolve().parent))
from extract_gfl2_effects import Source  # noqa: E402

CAMERA = "camera"
TRANSFORM = 4
# The transform attributes a clip's binding names by number.
PROPERTIES = {1: ("m_LocalPosition", "xyz"), 2: ("m_LocalRotation", "xyzw"),
              3: ("m_LocalScale", "xyz"), 4: ("localEulerAnglesRaw", "xyz")}
# Of a value, between where one stretch ends and the next begins, beyond which it is a step.
STEP = 1e-3
STEP_SECONDS = 1e-4


def streamed(stream):
    """Each curve's stretches, as the time each starts at and its cubic."""
    raw = struct.pack(f"<{len(stream['data'])}I", *stream["data"])
    stretches = [[] for _ in range(stream["curveCount"])]
    at = 0
    while at < len(raw):
        time, count = struct.unpack_from("<fi", raw, at)
        at += 8
        for _ in range(count):
            index, *cubic = struct.unpack_from("<i4f", raw, at)
            at += 20
            stretches[index].append((time, cubic))
    return stretches


def keys_of(stretches, length):
    """Unity's keys for one curve's stretches. The first stretch stands for all time before the next,
    so a curve that starts late is held from the clip's start. Where a value jumps, a second key just
    before the jump ends the stretch, since a step is an infinite slope, which JSON cannot carry."""
    inside = [stretch for stretch in stretches if 0 <= stretch[0] <= length]
    if not inside or inside[0][0] > 0:
        inside.insert(0, (0.0, stretches[0][1]))
    keys = []
    arrives = None
    for i, (time, (a, b, c, d)) in enumerate(inside):
        slope = c
        if arrives:
            slope, value = arrives
            if abs(value - d) > STEP:
                before = max(time - STEP_SECONDS, (keys[-1]["time"] + time) / 2)
                keys.append({"time": before, "value": value, "inSlope": slope, "outSlope": 0.0})
                slope = 0.0
        keys.append({"time": time, "value": d, "inSlope": slope, "outSlope": c})
        if i + 1 < len(inside):
            x = inside[i + 1][0] - time
            arrives = ((3 * a * x + 2 * b) * x + c, ((a * x + b) * x + c) * x + d)
    return keys


def curves_of(tree, names):
    muscle = tree["m_MuscleClip"]
    data = muscle["m_Clip"]
    data = data.get("data", data)
    length = muscle["m_StopTime"]
    stream, dense, constants = streamed(data["m_StreamedClip"]), data["m_DenseClip"], data["m_ConstantClip"]["data"]

    def keys(index):
        if index < len(stream):
            return keys_of(stream[index], length)
        index -= len(stream)
        if index < dense["m_CurveCount"]:
            values = dense["m_SampleArray"][index::dense["m_CurveCount"]]
            slopes = [(after - value) * dense["m_SampleRate"] for value, after in zip(values, values[1:])]
            return [{"time": dense["m_BeginTime"] + i / dense["m_SampleRate"], "value": value,
                     "inSlope": slopes[max(i - 1, 0)], "outSlope": slopes[min(i, len(slopes) - 1)]}
                    for i, value in enumerate(values)]
        return [{"time": 0.0, "value": constants[index - dense["m_CurveCount"]], "inSlope": 0.0, "outSlope": 0.0}]

    curves, index = [], 0
    for binding in tree["m_ClipBindingConstant"]["genericBindings"]:
        if binding["typeID"] != TRANSFORM or binding["attribute"] not in PROPERTIES:
            raise ValueError(f"{tree['m_Name']} moves attribute {binding['attribute']} of type {binding['typeID']}, "
                             "which is not read")
        if binding["path"] not in names:
            raise ValueError(f"{tree['m_Name']} moves a node (hash {binding['path']}) that is not under its own")
        name, axes = PROPERTIES[binding["attribute"]]
        for axis in axes:
            curves.append({"path": names[binding["path"]], "property": f"{name}.{axis}", "keys": keys(index)})
            index += 1
    return curves, length


def unpacked_normal(image):
    """A normal map as Unity's importer reads one. GFL2 packs X in alpha and Y in green, with red full, and
    read as it is that tips every surface over on its side."""
    packed = np.asarray(image.convert("RGBA")).astype(float)
    if np.median(packed[..., 0]) < 250:
        return image
    x, y = packed[..., 3] / 127.5 - 1, packed[..., 1] / 127.5 - 1
    z = np.sqrt(np.clip(1 - x * x - y * y, 0, 1))
    return Image.fromarray(((np.stack([x, y, z], -1) + 1) * 127.5).round().astype(np.uint8))


def extract(bundles, spec_path):
    spec = json.loads(spec_path.read_text())
    output = spec_path.parent
    source = Source(bundles, spec["archives"])
    nodes, paths, owners = {}, {}, {}

    def walk(transform, path):
        tree = transform.read_typetree()
        nodes[path] = {"path": path, "position": tree["m_LocalPosition"], "rotation": tree["m_LocalRotation"],
                       "scale": tree["m_LocalScale"]}
        paths[(transform.assets_file.name, transform.path_id)] = path
        owners[path] = source.resolve(transform, tree["m_GameObject"])
        for child in tree["m_Children"]:
            child = source.resolve(transform, child)
            name = source.resolve(child, child.read_typetree()["m_GameObject"]).read_typetree()["m_Name"]
            walk(child, f"{path}/{name}" if path else name)

    root = source.find_root(spec["root"])
    walk(next(t for t in (source.resolve(root, c["component"]) for c in root.read_typetree()["m_Component"])
              if t.type.name == "Transform"), "")
    nodes[CAMERA] = {"path": CAMERA, "position": dict.fromkeys("xyz", 0.0),
                     "rotation": {"x": 0.0, "y": 0.0, "z": 0.0, "w": 1.0}, "scale": dict.fromkeys("xyz", 1.0)}

    wanted = {CAMERA}
    renderers, meshes = [], {}
    for path in spec["renderers"]:
        owner = owners[path]
        renderer = next(obj for obj in (source.resolve(owner, c["component"]) for c in owner.read_typetree()["m_Component"])
                        if obj.type.name == "SkinnedMeshRenderer")
        tree = renderer.read_typetree()

        def path_of(reference, owner=renderer):
            transform = source.resolve(owner, reference)
            return paths[(transform.assets_file.name, transform.path_id)]

        bones = [path_of(bone) for bone in tree["m_Bones"]]
        mesh = source.resolve(renderer, tree["m_Mesh"]).read()
        handler = MeshHandler(mesh)
        handler.process()
        count = len(handler.m_Vertices)
        indices = np.array(handler.m_BoneIndices).reshape(count, -1).astype(int)
        weights = np.ones(indices.shape) if handler.m_BoneWeights is None or not len(handler.m_BoneWeights) \
            else np.array(handler.m_BoneWeights, dtype=float).reshape(count, -1)
        spare = ((0, 0), (0, 4 - indices.shape[1]))
        meshes[mesh.m_Name] = {
            "name": mesh.m_Name,
            "vertices": [dict(zip("xyz", v)) for v in np.array(handler.m_Vertices)[:, :3].round(5).tolist()],
            "normals": [dict(zip("xyz", v)) for v in np.array(handler.m_Normals)[:, :3].round(4).tolist()],
            "uv": [dict(zip("xy", v)) for v in np.array(handler.m_UV0)[:, :2].round(5).tolist()],
            "boneIndices": np.pad(indices, spare).reshape(-1).tolist(),
            "boneWeights": np.pad(weights, spare).round(5).reshape(-1).tolist(),
            # Row by row.
            "bindPoses": [{"values": [getattr(bind, f"e{row}{column}") for row in range(4) for column in range(4)]}
                          for bind in mesh.m_BindPose],
            "submeshes": [{"triangles": np.array(sub).reshape(-1).tolist()} for sub in handler.get_triangles()],
        }
        renderers.append({"path": path, "mesh": mesh.m_Name, "bones": bones,
                          "rootBone": path_of(tree["m_RootBone"]) if tree["m_RootBone"]["m_PathID"] else path})
        wanted.update([path, *bones, renderers[-1]["rootBone"]])
        print(f"{path}: {count} vertices, {sum(len(s['triangles']) for s in meshes[mesh.m_Name]['submeshes']) // 3} "
              f"triangles, {len(bones)} bones")

    curves, length = [], 0.0
    for entry in spec["clips"]:
        node = entry["node"]
        clip = next(obj for (_, path_id), obj in source.objects.items()
                    if path_id == entry["clip"] and obj.type.name == "AnimationClip")
        names = {zlib.crc32(path[len(node):].lstrip("/").encode()): path
                 for path in nodes if path == node or not node or path.startswith(node + "/")}
        taken, lasts = curves_of(clip.read_typetree(), names)
        curves += taken
        length = max(length, lasts)
        wanted.update(curve["path"] for curve in taken)
        print(f"{node}: {len(taken)} curves, {sum(len(curve['keys']) for curve in taken)} keys, {lasts:g} s")

    # A node moves everything below it, so what is wanted brings its parents, which come first.
    for path in list(wanted):
        while "/" in path:
            path = path.rsplit("/", 1)[0]
            wanted.add(path)
    result = {"length": length, "fieldOfView": spec["fieldOfView"],
              "nodes": [nodes[path] for path in sorted(wanted, key=lambda p: (p.count("/"), p))],
              "renderers": renderers, "meshes": list(meshes.values()), "curves": curves}
    (output / "source.json").write_text(json.dumps(result, separators=(",", ":"), allow_nan=False) + "\n", newline="\n")

    (output / "textures").mkdir(parents=True, exist_ok=True)
    missing = set(spec["textures"])
    for obj in source.objects.values():
        if obj.type.name == "Texture2D" and obj.peek_name() in missing:
            texture = obj.read()
            name, image = texture.m_Name, texture.image
            missing.discard(name)
            if name.endswith("_smoe"):
                # Smoothness, metal and occlusion, without the glow mask the Doll shader has no use for.
                name, image = name.removesuffix("e"), image.convert("RGB")
            elif name.endswith("_n"):
                image = unpacked_normal(image)
            image.save(output / "textures" / f"{name}.png")
            print(name, image.size)
    if missing:
        raise KeyError(f"no texture {sorted(missing)}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--bundles", type=Path, required=True, help="GFL2 CN AssetBundles_Windows directory")
    parser.add_argument("--spec", type=Path, required=True)
    arguments = parser.parse_args()
    extract(arguments.bundles, arguments.spec)
