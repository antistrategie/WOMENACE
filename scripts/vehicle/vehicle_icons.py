"""Draw a signature vehicle's chassis icons from its model, laid out as the game lays out its own.

The game's wide chassis icons (equipment and skill bar) are lit renders without ink, edged in soft
dark. A wheeled vehicle stands side-on facing right, as long as the game draws its troop carrier,
since a car at the game's scale is a low sliver beside its taller chassis. A walker shows its front and its side, facing right, next to each other, fitted to
its height so the legs run off the foot. The square catalogue icon is painted: a perspective
three-quarter view from in front, front to the right, cropped close. A walker is framed on its body,
so held weapons run off the frame. A pale body is held under a brightness ceiling so it keeps its
shading. A disabled equipment icon is drawn where a template asks for one.

Run as:
    uv run --with openexr --with numpy --with opencv-python-headless \\
        python scripts/vehicle/vehicle_icons.py <vehicle>...

Each <vehicle> is a key of VEHICLES, and its icons are written to its sprite folder.
"""

import json
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts/weapon"))
import paint_icon  # noqa: E402

AUTHORED = ROOT / "unity/Assets/Authored"
VOY = "c_VoymastinaSSR01_"

VEHICLES = {
    "sinner": {
        "kind": "wheeled",
        "sprites": "sinner",
        "model": AUTHORED / "koleda_car/raw.fbx",
        "manifest": AUTHORED / "koleda_car/materials.json",
        # The bake's -targetLength (scripts/vehicle/build_koleda_car.py).
        "length": 5.0,
    },
    "sinbreaker": {
        "kind": "walker",
        "sprites": "voymastina/mech",
        # The suit FBX holds the takes and the logo's skin; its mech is the default's mech. The
        # pilot has no texture set here, so she is left out.
        "model": AUTHORED / "voymastina_mech/voymastina_erwin.fbx",
        # BuildVoymastinaMech's ModelScale.
        "scale": 125.0,
        "clip": "_slg_Idle|",
        "texture_dir": AUTHORED / "voymastina_mech/textures",
        # BuildVoymastinaMech.TextureSetsFor's mech and weapon sets, one per submesh in order.
        "texture_sets": [
            ["Mech_slg_lod0", [VOY + "Mech_slg_01", VOY + "Mech_slg_02"]],
            ["Mech_slg_logo", [VOY + "Mech_slg_logo"]],
            ["Mech_slg_G1", [VOY + "Mech_slg_01"]],
            ["Mech_slg_G2", [VOY + "Mech_slg_02"]],
            ["WL01", ["cw_VoymastinaSSR01_Mech_WL01_slg_01", "cw_VoymastinaSSR01_Mech_WL01_slg_02"]],
            ["WL02", ["cw_VoymastinaSSR01_Mech_WL02_slg_01", "cw_VoymastinaSSR01_Mech_WL02_slg_02"]],
        ],
        # The drill and the launcher.
        "unframed": ["_WL0"],
    },
}

# The icon is rendered at this multiple of its size and scaled down.
SUPERSAMPLE = 2
CEILING = 0.9
DISABLED_BRIGHTNESS = 0.55
# Icon: (width, height, [render options, one set per view laid over each other]). Pixel options
# are in icon pixels, and `span` is the pixels a vehicle's length spans. The game's troop carrier
# spans 636 pixels of the equipment icon and nearly all of the skill bar's, a little right of the
# middle. A car, lower than the carrier, stands with its middle at the carrier's on the equipment
# icon, clear of the bar the vehicle card lays over the icon's foot, and just above the foot on the
# skill bar. The game's walkers put the front at about three eighths of the width and the side at
# about three quarters.
LAYOUTS = {
    "wheeled": {
        "IconEquipment": (912, 318, [dict(view="side", frame="scale", span=636, centre=0.526, foot=54)]),
        "IconSkillBar": (261, 117, [dict(view="side", frame="scale", span=250, foot=5)]),
        "Icon": (144, 144, [dict(view="threequarter", frame="persp", zoom=1.1, aim_across=0.55,
                                 azimuth=40, elevation=30)]),
    },
    "walker": {
        "IconEquipment": (912, 318, [dict(view="front", frame="walker", show=0.82, head=12, centre=0.37),
                                     dict(view="side", frame="walker", show=0.82, head=12, centre=0.72)]),
        "IconSkillBar": (261, 117, [dict(view="front", frame="walker", show=0.82, head=4, centre=0.28),
                                    dict(view="side", frame="walker", show=0.82, head=4, centre=0.75)]),
        "Icon": (144, 144, [dict(view="threequarter", frame="persp", azimuth=25, elevation=12)]),
    },
}
PIXEL_OPTIONS = {"px_per_m", "foot", "head"}


def spec_json(vehicle: dict) -> dict:
    spec = {k: (str(v) if isinstance(v, Path) else v) for k, v in vehicle.items() if k != "manifest"}
    if "manifest" in vehicle:
        unity = ROOT / "unity"
        spec["materials"] = {}
        for m in json.loads(vehicle["manifest"].read_text())["materials"]:
            tex = {k: str(unity / m[k]) for k in ("base", "normal", "mask") if m.get(k)}
            if m.get("shader", "").endswith("Trans"):
                tex["alpha"] = True
            spec["materials"][m["name"]] = tex
    return spec


def render(spec_path: Path, out: Path, width: int, height: int, options: dict) -> Path:
    s = SUPERSAMPLE
    cmd = ["blender", "--background", "--python", str(ROOT / "scripts/vehicle/render_vehicle_passes.py"), "--",
           "--spec", str(spec_path), "--out", str(out), "--width", str(width * s), "--height", str(height * s)]
    for key, value in options.items():
        cmd += ["--" + key.replace("_", "-"), str(value * s if key in PIXEL_OPTIONS else value)]
    result = subprocess.run(cmd, capture_output=True, text=True)
    if result.returncode != 0 or not out.exists():
        sys.stderr.write(result.stdout[-4000:] + result.stderr[-4000:])
        raise SystemExit(f"render failed: {out.name}")
    for line in result.stdout.splitlines():
        if line.startswith("[info]"):
            print("   ", line)
    return out


def wants_disabled(sprites: str) -> bool:
    needle = f'"{sprites}/IconEquipmentDisabled"'
    return any(needle in t.read_text() for t in (ROOT / "templates").rglob("*.kdl"))


def icons(name: str, tmp: Path):
    vehicle = VEHICLES[name]
    spec_path = tmp / f"{name}.spec.json"
    spec_path.write_text(json.dumps(spec_json(vehicle)))
    folder = ROOT / "assets/sprites" / vehicle["sprites"]
    for icon, (width, height, views) in LAYOUTS[vehicle["kind"]].items():
        layers = []
        for i, options in enumerate(views):
            if "span" in options:
                options = {k: v for k, v in options.items() if k != "span"} | {"px_per_m": options["span"] / vehicle["length"]}
            exr = render(spec_path, tmp / f"{name}_{icon}_{i}.exr", width, height, options)
            if icon == "Icon":
                m_per_px = json.loads(exr.with_suffix(".json").read_text())["m_per_px"]
                img = paint_icon.paint(exr, m_per_px, SUPERSAMPLE, CEILING)
            else:
                img = paint_icon.plain(exr, SUPERSAMPLE, CEILING)
            layers.append(paint_icon.fit(img, width, height))
        img = layers[0]
        for layer in layers[1:]:
            img = paint_icon.over(img, layer)
        paint_icon.save(img, folder / f"{icon}.png")
        if icon == "IconEquipment" and wants_disabled(vehicle["sprites"]):
            paint_icon.save(paint_icon.disabled(img, DISABLED_BRIGHTNESS), folder / "IconEquipmentDisabled.png")
    print(f"[done] {name} -> {folder.relative_to(ROOT)}")


def main():
    names = sys.argv[1:]
    unknown = [n for n in names if n not in VEHICLES]
    if not names or unknown:
        raise SystemExit(f"usage: vehicle_icons.py <{'|'.join(VEHICLES)}>...")
    with tempfile.TemporaryDirectory() as tmp:
        for name in names:
            icons(name, Path(tmp))


main()
