"""Render a weapon lit for its painted icons, with the passes paint_icon.py draws from.

The weapon wears its own d, n and rmo textures from materials.json. A high key light leaves its
flat sides dark and rounded edges catch it as highlights, under a studio sky that is bright above
and dark below. The render is a multilayer EXR: the lit colour, depth, the shading normal and the
smooth geometric normal (an AOV), beside a JSON of the camera's metres per pixel.

The weapon is seen from the side, muzzle to the right:

* Only meshes wearing one of the manifest's materials are drawn, which leaves out a bare helper
  mesh a GLB can carry.
* A weapon whose controller.json has a Fire state is drawn in the first frame of the clip of the
  state that fires, as it stands when it shoots.
* A weapon modelled standing up (its longest extent not along its forward axis) is laid along its
  length in its own mesh's frame and seen from whichever side puts its `muzzle` to the right.

An Armed Echelon's weapon (`--team`) is the team.json `weapon_render` `prop` in the team's default
state, alone, textured from the team's installed textures by its materials' names. A weapon the team
sets up on a mount stands as in the team's deployed idle, and any other is at rest. It is drawn as
`weapon_render` says, as the team's states part it: its loose pieces left out by `hide_groups`, and
laid along its length and seen from `axis`, or folded for carrying by `fold`.

The weapon is drawn at `--px-per-m` so weapons keep their sizes against each other, no shorter than
`--min-px` and no larger than the frame with `--padding` around it. With `--foot-off` it is fitted
by its length alone and kept to the frame's top, so a mount too tall for the frame runs off its foot.

Run as:
    blender --background --python render_icon_passes.py -- \\
        (--weapon <unity/Assets/Authored/weapon/name> | --team <team>) --out <file.exr> \\
        --width W --height H [--padding 0.014] [--px-per-m 0] [--min-px 0] [--foot-off] [--samples 48]
"""

import argparse
import json
import math
import re
import sys
from pathlib import Path

try:
    import bpy  # type: ignore
    from mathutils import Matrix, Vector  # type: ignore
except ImportError as exc:  # pragma: no cover - Blender-only entry point
    raise SystemExit("This script must be run inside Blender.") from exc

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(Path(__file__).resolve().parent))
import render_weapon as rw  # noqa: E402

# The key light's height above the picture plane, in degrees, and the lights' and sky's strengths.
KEY_ELEVATION = 60.0
KEY = 5.0
FILL = 0.25
SKY = 0.5
# Hard edges are rounded in the shading by this share of the weapon's size, so they catch the key.
BEVEL = 0.007


def suffixless(name: str) -> str:
    return re.sub(r"\.\d+$", "", name)


def textures_for(weapon: Path) -> dict:
    """Each manifest material's textures, keyed by its name without Blender's .NNN suffix."""
    manifest = json.loads((weapon / "materials.json").read_text())
    return {suffixless(m["name"]): {k: ROOT / "unity" / m[k] for k in ("base", "normal", "mask") if m.get(k)}
            for m in manifest["materials"]}


def team_weapon(team: str):
    """A team's weapon alone and at rest, drawn as its weapon_render says. Returns its textures by
    material name and the camera basis."""
    spec = ROOT / "scripts/support_team/teams" / team
    render = json.loads((spec / "team.json").read_text())["weapon_render"]
    prop = render["prop"]
    source = ROOT / "unity/Assets/Authored" / team / "default"
    rw.import_model(source / f"{team}_default.fbx")

    def is_prop(o):
        name = suffixless(o.name)
        return o.type == "ARMATURE" and (name == prop or name.endswith("_" + prop))

    arm = next(o for o in bpy.data.objects if is_prop(o))
    for o in list(bpy.data.objects):
        if o is not arm and o.parent is not arm:
            bpy.data.objects.remove(o, do_unlink=True)
    ad = arm.animation_data or arm.animation_data_create()
    ad.action = None
    for pb in arm.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    # A weapon set up on a mount stands as it does in the team's deployed idle. The state FBXs past
    # the default carry their takes alone, so the take drives the default's meshes.
    deployed = source / f"{team}_idledeployed.fbx"
    if deployed.exists():
        before = set(bpy.data.objects)
        rw.import_model(deployed)
        action = next(o for o in set(bpy.data.objects) - before if is_prop(o)).animation_data.action
        action.use_fake_user = True
        for o in set(bpy.data.objects) - before:
            bpy.data.objects.remove(o, do_unlink=True)
        ad.action = action
        if getattr(action, "slots", None):
            ad.action_slot = action.slots[0]
        bpy.context.scene.frame_set(int(action.frame_range[0]))
        print(f"[info] stood as in {deployed.name}")
    bpy.context.view_layer.update()
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if render.get("hide_groups"):
        rw.hide_groups(meshes, set(render["hide_groups"]))
    if "fold" in render:
        split = json.loads((spec / "states.json").read_text())["split"]
        rw.fold(meshes, {"fold": render["fold"], "split": split})
        basis = rw._axis_basis("plus_z")
    else:
        rw.lay_along_x(list(bpy.data.objects))
        basis = rw._axis_basis(render["axis"])
    tex = {}
    for o in meshes:
        for slot in o.material_slots:
            name = suffixless(slot.material.name)
            stem = re.sub(r"_?uber$", "", name)
            found = {k: source / "textures" / f"{stem}_{suffix}.png" for k, suffix in
                     (("base", "d"), ("normal", "n"), ("mask", "rmo"))}
            tex[name] = {k: v for k, v in found.items() if v.exists()}
    return tex, basis


def ag_packed(img) -> bool:
    """Whether a normal map is GFL2's AG packing (X in alpha, Y in green, red solid) rather than an
    ordinary one (X in red, alpha solid), told by which of red and alpha varies."""
    import numpy as np
    px = np.empty(len(img.pixels), np.float32)
    img.pixels.foreach_get(px)
    px = px.reshape(-1, 4)[::61]
    return float(px[:, 3].std()) > float(px[:, 0].std())


def build_material(name: str, tex: dict, bevel_radius: float) -> bpy.types.Material:
    mat = bpy.data.materials.new(f"icon_{name}")
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    for n in list(nodes):
        nodes.remove(n)
    out = nodes.new("ShaderNodeOutputMaterial")
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    def image(path, non_color):
        t = nodes.new("ShaderNodeTexImage")
        t.image = bpy.data.images.load(str(path))
        if non_color:
            t.image.colorspace_settings.name = "Non-Color"
        return t

    col = image(tex["base"], False).outputs["Color"]
    if "mask" in tex:
        # R roughness, G metallic, B occlusion, as DollToon reads them.
        sep = nodes.new("ShaderNodeSeparateColor")
        links.new(image(tex["mask"], True).outputs["Color"], sep.inputs["Color"])
        # The baked occlusion darkens the albedo, as a painter shades recesses.
        ao = nodes.new("ShaderNodeMix")
        ao.data_type = "RGBA"
        ao.blend_type = "MULTIPLY"
        ao.inputs["Factor"].default_value = 0.9
        links.new(col, ao.inputs["A"])
        links.new(sep.outputs[2], ao.inputs["B"])
        col = ao.outputs["Result"]
        # Roughness held off the mirror end, and metal at most 0.6, so metal parts do not go
        # black against a plain studio.
        rough = nodes.new("ShaderNodeMapRange")
        rough.inputs["To Min"].default_value = 0.35
        rough.inputs["To Max"].default_value = 0.9
        links.new(sep.outputs[0], rough.inputs["Value"])
        links.new(rough.outputs["Result"], bsdf.inputs["Roughness"])
        metal = nodes.new("ShaderNodeMath")
        metal.operation = "MULTIPLY"
        metal.inputs[1].default_value = 0.6
        links.new(sep.outputs[1], metal.inputs[0])
        links.new(metal.outputs["Value"], bsdf.inputs["Metallic"])
    links.new(col, bsdf.inputs["Base Color"])

    bevel = nodes.new("ShaderNodeBevel")
    bevel.samples = 8
    bevel.inputs["Radius"].default_value = bevel_radius
    if "normal" in tex:
        n = image(tex["normal"], True)
        normal = n.outputs["Color"]
        if ag_packed(n.image):
            # AG packing: X in alpha, Y in green.
            sep = nodes.new("ShaderNodeSeparateColor")
            links.new(n.outputs["Color"], sep.inputs["Color"])
            comb = nodes.new("ShaderNodeCombineColor")
            links.new(n.outputs["Alpha"], comb.inputs[0])
            links.new(sep.outputs[1], comb.inputs[1])
            comb.inputs[2].default_value = 1.0
            normal = comb.outputs["Color"]
        nm = nodes.new("ShaderNodeNormalMap")
        links.new(normal, nm.inputs["Color"])
        links.new(nm.outputs["Normal"], bevel.inputs["Normal"])
    links.new(bevel.outputs["Normal"], bsdf.inputs["Normal"])

    # The smooth geometric normal, free of normal-map detail, for the ink lines.
    aov = nodes.new("ShaderNodeOutputAOV")
    aov.aov_name = "geo_normal"
    links.new(nodes.new("ShaderNodeNewGeometry").outputs["Normal"], aov.inputs["Color"])
    return mat


def studio_sky() -> None:
    world = bpy.data.worlds.new("icon_sky")
    bpy.context.scene.world = world
    world.use_nodes = True
    nt = world.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(nt.nodes.new("ShaderNodeTexCoord").outputs["Generated"], sep.inputs["Vector"])
    height = nt.nodes.new("ShaderNodeMapRange")
    height.inputs["From Min"].default_value = -1.0
    nt.links.new(sep.outputs["Z"], height.inputs["Value"])
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    nt.links.new(height.outputs["Result"], ramp.inputs["Fac"])
    stops = ramp.color_ramp.elements
    stops[0].color = (0.015, 0.016, 0.02, 1)
    stops[1].color = (0.9, 0.9, 0.88, 1)
    stops.new(0.5).color = (0.12, 0.125, 0.13, 1)
    bg = nt.nodes.new("ShaderNodeBackground")
    bg.inputs["Strength"].default_value = SKY
    nt.links.new(ramp.outputs["Color"], bg.inputs["Color"])
    nt.links.new(bg.outputs["Background"], nt.nodes.new("ShaderNodeOutputWorld").inputs["Surface"])


def sun(name: str, towards: Vector, strength: float, angle_deg: float) -> None:
    """A sun shining from the direction `towards` points to."""
    data = bpy.data.lights.new(name, "SUN")
    data.energy = strength
    data.angle = math.radians(angle_deg)
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    obj.rotation_euler = towards.normalized().to_track_quat("Z", "Y").to_euler()


def firing_clip(weapon: Path) -> str | None:
    """The clip of the state a weapon's controller fires from, if it has a Fire state."""
    path = weapon / "controller.json"
    if not path.exists():
        return None
    controller = json.loads(path.read_text())
    clips = {s["name"]: s["clip"] for s in controller["states"]}
    return next((clips[t["from"]] for t in controller["transitions"] if t["to"] == "Fire"), None)


def pose_clip(name: str) -> None:
    """Hold every armature in the first frame of the named clip."""
    action = bpy.data.actions[name]
    for arm in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
        ad = arm.animation_data or arm.animation_data_create()
        for track in ad.nla_tracks:
            track.mute = True
        ad.action = action
        if getattr(action, "slots", None) and hasattr(ad, "action_slot"):
            ad.action_slot = action.slots[0]
    bpy.context.scene.frame_set(int(round(action.frame_range[0])))
    bpy.context.view_layer.update()
    print(f"[info] posed in {name}")


def standing(objects) -> bool:
    lo, hi = rw._mesh_bounds_world(objects)
    size = hi - lo
    return max(range(3), key=lambda i: size[i]) != 1


def unpose(mesh) -> None:
    """Move the whole model so the mesh's own frame is the world's, undoing a hold pose."""
    pivot = bpy.data.objects.new("unpose", None)
    bpy.context.scene.collection.objects.link(pivot)
    for o in [o for o in bpy.data.objects if o.parent is None and o is not pivot]:
        o.parent = pivot
    pivot.matrix_world = mesh.matrix_world.inverted()
    bpy.context.view_layer.update()


def muzzle_left(objects, basis) -> bool:
    muzzle = next((o for o in bpy.data.objects if o.name.startswith("muzzle")), None)
    if muzzle is None:
        print("[warn] no muzzle to orient by")
        return False
    lo, hi = rw._mesh_bounds_world(objects)
    return (muzzle.matrix_world.translation - (lo + hi) * 0.5).dot(basis[1].col[0]) < 0


def weapon(path: Path):
    """A Doll weapon from its GLB, posed and turned as the header says."""
    rw.import_model(path / "raw.glb")
    tex = textures_for(path)
    for o in [o for o in bpy.data.objects if o.type == "MESH"]:
        if not {suffixless(s.material.name) for s in o.material_slots if s.material} & set(tex):
            print(f"[info] left out {o.name}")
            bpy.data.objects.remove(o, do_unlink=True)
    objects = list(bpy.data.objects)
    meshes = [o for o in objects if o.type == "MESH"]

    clip = firing_clip(path)
    if clip:
        pose_clip(clip)
    if standing(objects):
        unpose(max(meshes, key=lambda o: len(o.data.vertices)))
        rw.lay_along_x(objects)
        objects = list(bpy.data.objects)
        basis = rw._axis_basis("minus_y")
        if muzzle_left(objects, basis):
            # The weapon's other face, a mirror image.
            basis = rw._axis_basis("plus_y")
    else:
        basis = rw._view_basis("side")
    return objects, meshes, basis, tex


def keep_top(cam, objects, basis, width: int, height: int, padding: float) -> None:
    """Fit the length alone and, if the weapon is then taller than the frame, hold its top under
    the padding so the rest runs off the foot."""
    lo, hi = rw._mesh_bounds_world(objects)
    right, up = basis[1].col[0], basis[1].col[1]
    corners = [Vector((x, y, z)) for x in (lo.x, hi.x) for y in (lo.y, hi.y) for z in (lo.z, hi.z)]
    across = [c.dot(right) for c in corners]
    tall = [c.dot(up) for c in corners]
    cam.data.ortho_scale = (max(across) - min(across)) * (1 + 2 * padding)
    frame = cam.data.ortho_scale * height / width
    if max(tall) - min(tall) > frame * (1 - 2 * padding):
        now = cam.matrix_world.translation.dot(up)
        aim = max(tall) + cam.data.ortho_scale * padding - frame / 2
        cam.matrix_world.translation += up * (aim - now)


def drawn_length(objects, basis) -> float:
    lo, hi = rw._mesh_bounds_world(objects)
    right = basis[1].col[0]
    along = [Vector((x, y, z)).dot(right) for x in (lo.x, hi.x) for y in (lo.y, hi.y) for z in (lo.z, hi.z)]
    return max(along) - min(along)


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser(description=__doc__)
    source = p.add_mutually_exclusive_group(required=True)
    source.add_argument("--weapon", type=Path)
    source.add_argument("--team")
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--width", type=int, required=True)
    p.add_argument("--height", type=int, required=True)
    p.add_argument("--padding", type=float, default=0.014)
    p.add_argument("--px-per-m", type=float, default=0.0, help="Render pixels per metre. 0 fits the frame.")
    p.add_argument("--min-px", type=float, default=0.0, help="Least length the weapon is drawn, in render pixels.")
    p.add_argument("--foot-off", action="store_true", help="Fit the length alone, keeping the top in frame.")
    p.add_argument("--samples", type=int, default=48)
    return p.parse_args(argv)


def main() -> None:
    a = parse_args()
    rw.reset_scene()
    if a.team:
        tex, basis = team_weapon(a.team)
        objects = list(bpy.data.objects)
        meshes = [o for o in objects if o.type == "MESH"]
    else:
        objects, meshes, basis, tex = weapon(a.weapon)

    lo, hi = rw._mesh_bounds_world(objects)
    cache = {}
    for o in meshes:
        for i, slot in enumerate(o.material_slots):
            name = suffixless(slot.material.name) if slot.material else None
            key = name if name in tex else next(iter(tex))
            if key not in cache:
                cache[key] = build_material(key, tex[key], (hi - lo).length * BEVEL)
            slot.material = cache[key]

    cam = rw.add_orthographic_camera(objects, basis, a.width, a.height, a.padding)
    fitted = cam.data.ortho_scale
    if a.foot_off:
        keep_top(cam, objects, basis, a.width, a.height, a.padding)
    elif a.px_per_m:
        scale = a.width / a.px_per_m
        if a.min_px:
            scale = min(scale, drawn_length(objects, basis) * a.width / a.min_px)
        cam.data.ortho_scale = max(fitted, scale)

    view, up, right = basis[0], basis[2], basis[1].col[0]
    e = math.radians(KEY_ELEVATION)
    # The key from above, leaning toward the viewer, and a touch from the muzzle's side.
    sun("key", up * math.sin(e) + view * math.cos(e) + right * 0.15, KEY, 20)
    sun("fill", view - up * 0.3, FILL, 40)
    studio_sky()

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = a.samples
    scene.cycles.use_denoising = True
    scene.render.film_transparent = True
    scene.render.resolution_x = a.width
    scene.render.resolution_y = a.height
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
    a.out.with_suffix(".json").write_text(json.dumps({"m_per_px": cam.data.ortho_scale / a.width}))
    print(f"[done] {a.out}")


if __name__ == "__main__":
    main()
