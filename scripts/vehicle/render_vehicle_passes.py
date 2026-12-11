"""Render a signature vehicle lit, with the passes paint_icon.py draws from, for its icons.

The model is the authored FBX the vehicle bakes from, held as the game holds it. A clip pose comes
from the FBX's own takes. A mesh whose skin collapsed in export is rebuilt the way the bake rebuilds
it: from its .skin sidecar where there is one, otherwise riding the first bone of its skin, as
Unity does with a skin that has no weights. Only meshes with textures are drawn.

The camera is one of three. `scale` draws the model side-on at a fixed number of pixels per metre,
standing on a margin above the frame's foot. `walker` fits a share of the model's height below a
margin from the frame's top, so the legs run off the foot. `persp` is a perspective three-quarter
view from in front and above, front to the right, fitted to the frame.

Run under Blender:
    blender --background --python scripts/vehicle/render_vehicle_passes.py -- --spec <spec.json>
        --out <file.exr> --width W --height H --view side|front|threequarter --frame scale|walker|persp
        [framing options]

The spec is the vehicle's entry in vehicle_icons.py's table, as JSON. The EXR's sidecar .json holds
the metres per render pixel at the model.
"""

import argparse
import json
import math
import struct
import sys
from pathlib import Path

import bpy  # type: ignore
from mathutils import Matrix, Vector  # type: ignore

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "weapon"))
import render_icon_passes as rip  # noqa: E402
import render_weapon as rw  # noqa: E402

KEY_ELEVATION = 45.0
KEY = 4.0
FILL = 0.6
SKY = 0.8
# Bevel radius as a share of the model's bounding diagonal.
BEVEL = 0.0015
# The perspective camera stands this many bounding diagonals from the model.
PERSP_DISTANCE = 2.2


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:]
    p = argparse.ArgumentParser()
    p.add_argument("--spec", type=Path, required=True)
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--width", type=int, required=True)
    p.add_argument("--height", type=int, required=True)
    p.add_argument("--view", choices=("side", "front", "threequarter"), required=True)
    p.add_argument("--frame", choices=("scale", "walker", "persp"), required=True)
    p.add_argument("--px-per-m", type=float, default=0.0, help="scale: render pixels per metre")
    p.add_argument("--centre", type=float, default=0.5, help="scale, walker: the model's middle, share of the width")
    p.add_argument("--foot", type=float, default=0.0, help="scale: render pixels under the model")
    p.add_argument("--head", type=float, default=0.0, help="walker: render pixels over the model")
    p.add_argument("--show", type=float, default=0.8, help="walker: share of the model's height in frame")
    p.add_argument("--zoom", type=float, default=1.0, help="persp: over 1 crops into the model")
    p.add_argument("--aim-across", type=float, default=0.5, help="persp: aim point, share of the model's width")
    p.add_argument("--azimuth", type=float, default=40.0, help="persp: degrees round from the front")
    p.add_argument("--elevation", type=float, default=30.0, help="persp: degrees above")
    p.add_argument("--samples", type=int, default=48)
    return p.parse_args(argv)


def textures(tex_dir: Path, name: str) -> dict:
    """A GFL2 texture set by its base name: colour (with alpha when _da), normal and mask."""
    out = {}
    for suffix, key in (("_d.png", "base"), ("_da.png", "base"), ("_n.png", "normal"), ("_rmo.png", "mask")):
        path = tex_dir / (name + suffix)
        if path.exists() and key not in out:
            out[key] = path
            if suffix == "_da.png":
                out["alpha"] = True
    return out


def material(name: str, tex: dict, bevel: float):
    mat = rip.build_material(name, tex, bevel)
    if tex.get("alpha"):
        nodes = mat.node_tree.nodes
        bsdf = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
        base = next(n for n in nodes if n.type == "TEX_IMAGE" and n.image.filepath == str(tex["base"]))
        mat.node_tree.links.new(base.outputs["Alpha"], bsdf.inputs["Alpha"])
    return mat


def transparent():
    mat = bpy.data.materials.new("transparent")
    mat.use_nodes = True
    nt = mat.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    nt.links.new(nt.nodes.new("ShaderNodeBsdfTransparent").outputs[0], out.inputs["Surface"])
    return mat


def rest_pose():
    for arm in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
        if arm.animation_data:
            arm.animation_data.action = None
            for track in arm.animation_data.nla_tracks:
                track.mute = True
        for pb in arm.pose.bones:
            pb.location = (0, 0, 0)
            pb.rotation_quaternion = (1, 0, 0, 0)
            pb.rotation_euler = (0, 0, 0)
            pb.scale = (1, 1, 1)
    bpy.context.view_layer.update()


def fbx_clusters(fbx: Path) -> dict:
    """Bone names per geometry in skin-cluster order, the order a .skin sidecar's indices count in."""
    import addon_utils  # type: ignore
    for mod in addon_utils.modules():
        if mod.__name__.endswith("io_scene_fbx"):
            sys.path.insert(0, str(Path(mod.__file__).parent.parent))
    from io_scene_fbx import parse_fbx  # type: ignore

    root, _ = parse_fbx.parse(str(fbx))
    objs, conns = {}, []
    for e in root.elems:
        if e.id == b"Objects":
            for o in e.elems:
                objs[o.props[0]] = (o.id.decode(), o.props[1].split(b"\x00")[0].decode())
        elif e.id == b"Connections":
            conns.extend((c.props[1], c.props[2]) for c in e.elems)

    def children(parent, kind):
        return [c for c, p in conns if p == parent and objs.get(c, ("",))[0] == kind]

    out = {}
    for gid, (kind, name) in objs.items():
        if kind != "Geometry":
            continue
        for skin in children(gid, "Deformer"):
            bones = [next((objs[m][1] for m in children(c, "Model")), None) for c in children(skin, "Deformer")]
            if bones:
                out[name] = bones
    return out


def repair_skins(model: Path):
    """Weights for the meshes whose skin collapsed in export."""
    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if arm is None:
        return
    collapsed = [o for o in bpy.data.objects if o.type == "MESH" and not o.vertex_groups
                 and any(m.type == "ARMATURE" for m in o.modifiers)]
    if not collapsed:
        return
    clusters = fbx_clusters(model)
    sidecars = {p.stem: p for p in model.parent.glob("*.skin")}
    for o in collapsed:
        name = rip.suffixless(o.name)
        bones = clusters.get(name) or clusters.get(o.data.name)
        if not bones or None in bones:
            continue
        sidecar = sidecars.get(name)
        if sidecar is not None:
            data = sidecar.read_bytes()
            count = struct.unpack_from("<i", data, 0)[0]
            if count != len(o.data.vertices):
                raise SystemExit(f"{sidecar.name}: {count} vertices, the mesh has {len(o.data.vertices)}")
            groups = [o.vertex_groups.new(name=b) for b in bones]
            for i, b in enumerate(data[4:4 + count]):
                groups[b].add([i], 1.0, "REPLACE")
            print(f"[info] {name} skinned from its sidecar")
        else:
            o.vertex_groups.new(name=bones[0]).add(list(range(len(o.data.vertices))), 1.0, "REPLACE")
            print(f"[info] {name} rides {bones[0]}")
        for m in o.modifiers:
            if m.type == "ARMATURE":
                m.object = arm
    bpy.context.view_layer.update()


def pose(clip: str):
    """Hold the armature in the first frame of its take whose name holds `clip`."""
    arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    action = next(a for a in bpy.data.actions if a.name.startswith(arm.name + "|") and clip in a.name)
    ad = arm.animation_data or arm.animation_data_create()
    for track in ad.nla_tracks:
        track.mute = True
    ad.action = action
    if getattr(action, "slots", None):
        ad.action_slot = action.slots[0]
    bpy.context.scene.frame_set(int(action.frame_range[0]))
    bpy.context.view_layer.update()
    print(f"[info] posed in {action.name}")


def points(meshes):
    dg = bpy.context.evaluated_depsgraph_get()
    out = []
    for o in meshes:
        ev = o.evaluated_get(dg)
        out.extend(ev.matrix_world @ v.co for v in ev.data.vertices)
    return out


def bounds(pts):
    return (Vector([min(p[i] for p in pts) for i in range(3)]),
            Vector([max(p[i] for p in pts) for i in range(3)]))


def dress(spec: dict, meshes, bevel: float):
    """Textures by material name (a manifest) or by mesh name (texture sets); the rest is removed."""
    cache = {}
    clear = transparent()
    drawn = []
    for o in meshes:
        if "materials" in spec:
            wanted = False
            for slot in o.material_slots:
                name = rip.suffixless(slot.material.name) if slot.material else None
                tex = spec["materials"].get(name)
                if tex is None:
                    slot.material = clear
                    continue
                if name not in cache:
                    cache[name] = material(name, {k: (Path(v) if k != "alpha" else v) for k, v in tex.items()}, bevel)
                slot.material = cache[name]
                wanted = True
        else:
            sets = next((s for part, s in spec["texture_sets"] if part in o.name), None)
            wanted = sets is not None
            if wanted:
                if not o.material_slots:
                    o.data.materials.append(None)
                for i, slot in enumerate(o.material_slots):
                    s = sets[min(i, len(sets) - 1)]
                    if s not in cache:
                        cache[s] = material(s, textures(Path(spec["texture_dir"]), s), bevel)
                    slot.material = cache[s]
        if wanted:
            drawn.append(o)
        else:
            bpy.data.objects.remove(o, do_unlink=True)
    return drawn


def main():
    a = parse_args()
    spec = json.loads(a.spec.read_text())
    model = Path(spec["model"])
    rw.reset_scene()
    bpy.ops.import_scene.fbx(filepath=str(model))
    rest_pose()
    repair_skins(model)
    if spec.get("clip"):
        pose(spec["clip"])

    # Sized as in game under one pivot. Forward is -Y.
    pivot = bpy.data.objects.new("pivot", None)
    bpy.context.scene.collection.objects.link(pivot)
    for o in [o for o in bpy.data.objects if o.parent is None and o is not pivot]:
        o.parent = pivot
    bpy.context.view_layer.update()
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    lo, hi = bounds(points(meshes))
    pivot.scale = (spec["length"] / max(hi - lo) if "length" in spec else spec["scale"],) * 3
    bpy.context.view_layer.update()
    lo, hi = bounds(points(meshes))
    meshes = dress(spec, meshes, (hi - lo).length * BEVEL)
    framed = [o for o in meshes if not any(part in o.name for part in spec.get("unframed", []))]
    pts = points(framed)
    lo, hi = bounds(pts)
    print(f"[info] framed size {tuple(round(x, 3) for x in hi - lo)} m")

    if a.view == "threequarter":
        az, el = math.radians(a.azimuth), math.radians(a.elevation)
        # Round from the front toward the vehicle's right (-X), then up, so the front faces right.
        view = Vector((-math.sin(az) * math.cos(el), -math.cos(az) * math.cos(el), math.sin(el)))
    else:
        # Side-on from the vehicle's right, so it faces right, or from in front.
        view = Vector((-1, 0, 0)) if a.view == "side" else Vector((0, -1, 0))
    view.normalize()
    rot = (-view).to_track_quat("-Z", "Y").to_matrix()
    right, up = rot.col[0], rot.col[1]
    W, H = a.width, a.height
    reach = (hi - lo).length

    cam_data = bpy.data.cameras.new("cam")
    cam_data.clip_start = 0.01
    cam_data.clip_end = reach * 20
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam
    if a.frame == "persp":
        if W != H:
            raise SystemExit("the perspective frame is square")
        distance = reach * PERSP_DISTANCE
        pos = (hi + lo) / 2 + view * distance
        cam_data.type = "PERSP"
        cam_data.sensor_fit = "HORIZONTAL"
        cam.matrix_world = Matrix.Translation(pos) @ rot.to_4x4()
        # Each point's tangent across and up from the axis; the lens fits their spread.
        us, vs = [], []
        for p in pts:
            d = p - pos
            z = d.dot(-view)
            us.append(d.dot(right) / z)
            vs.append(d.dot(up) / z)
        span = max(max(us) - min(us), max(vs) - min(vs)) / a.zoom
        cam_data.lens = cam_data.sensor_width / span
        cam_data.shift_x = (min(us) + (max(us) - min(us)) * a.aim_across) / span
        cam_data.shift_y = (min(vs) + max(vs)) / 2 / span
        m_per_px = distance * span / W
    else:
        xs = [p.dot(right) for p in pts]
        ys = [p.dot(up) for p in pts]
        if a.frame == "walker":
            m_per_px = (max(ys) - min(ys)) * a.show / (H - a.head)
            cy = max(ys) + (a.head - H / 2) * m_per_px
        else:
            m_per_px = 1 / a.px_per_m
            cy = min(ys) + (H / 2 - a.foot) * m_per_px
        cx = (max(xs) + min(xs)) / 2 + (0.5 - a.centre) * W * m_per_px
        depth = max(p.dot(view) for p in pts)
        cam_data.type = "ORTHO"
        cam_data.ortho_scale = m_per_px * max(W, H)
        cam.matrix_world = Matrix.Translation(right * cx + up * cy + view * (depth + reach)) @ rot.to_4x4()

    e = math.radians(KEY_ELEVATION)
    world_up = Vector((0, 0, 1))
    rip.sun("key", world_up * math.sin(e) + view * math.cos(e) + right * 0.3, KEY, 20)
    rip.sun("fill", view - world_up * 0.3, FILL, 40)
    rip.SKY = SKY
    rip.studio_sky()

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = a.samples
    scene.cycles.use_denoising = True
    scene.render.film_transparent = True
    scene.render.resolution_x = W
    scene.render.resolution_y = H
    scene.render.resolution_percentage = 100
    scene.view_settings.view_transform = "Standard"
    layer = scene.view_layers[0]
    layer.use_pass_z = True
    layer.use_pass_normal = True
    aov = layer.aovs.add()
    aov.name = "geo_normal"
    aov.type = "COLOR"
    scene.render.image_settings.media_type = "MULTI_LAYER_IMAGE"
    scene.render.image_settings.file_format = "OPEN_EXR_MULTILAYER"
    scene.render.image_settings.color_depth = "32"
    scene.render.filepath = str(a.out)
    bpy.ops.render.render(write_still=True)
    a.out.with_suffix(".json").write_text(json.dumps({"m_per_px": m_per_px}))
    print(f"[done] {a.out}")


main()
