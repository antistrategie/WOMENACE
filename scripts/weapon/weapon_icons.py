"""Paint a weapon's icon set from its model, in the manner of the game's own icons.

Each wide icon is a lit side render from render_icon_passes.py, painted by paint_icon.py. Weapons
are drawn at one scale, so a pistol is smaller than a rifle as the game draws its own: an assault
rifle is about as long as the game's assault rifles. A weapon too long for the frame is fitted to
it, and a pistol is drawn no shorter than a floor. The square catalogue icon is a close crop of the
equipment icon's render. A disabled icon is its enabled one in grey at the brightness the game's own
disabled icons have.

Run as:
    uv run --with openexr --with numpy --with opencv-python-headless \\
        python scripts/weapon/weapon_icons.py [--blender <blender executable>] <name>...

Each <name> is a folder under unity/Assets/Authored/weapon/ with a raw.glb and materials.json, or
an Armed Echelon's team under scripts/support_team/teams/. The icons are written to
assets/sprites/weapon/<name>/. A team's weapon is a heavy weapon, too long for the frame at the
common scale, and is fitted to the frame by its length: a mount taller than the frame runs off its
foot, as the game draws its tripod weapons, and its catalogue icon shows a wider stretch of it.

A team's team.json `weapon_render` can change that. `foot_off` false fits the whole weapon in the
frame, for one that has no mount to run off. `square_span_m` sets the catalogue icon's span in
metres, or "fit" for a square round the whole silhouette, `square_center` centres the square on
the silhouette rather than on its busiest stretch (as "fit" always does), and `square_turn` turns
it by that many degrees in place of the rifle's muzzle-up turn.
"""

import argparse
import json
import subprocess
import tempfile
from pathlib import Path

import paint_icon

ROOT = Path(__file__).resolve().parents[2]
TEAMS = ROOT / "scripts/support_team/teams"
# The icon is rendered at this multiple of its size and scaled down.
SUPERSAMPLE = 2
# name: (width, height, pixels per metre, least length in pixels, padding)
ICONS = {
    "IconEquipment": (912, 318, 1000.0, 400.0, 0.014),
    "IconSkillBar": (465, 111, 440.0, 176.0, 0.01),
}
DISABLED_BRIGHTNESS = 0.55


def team_weapon_render(name: str) -> dict:
    spec = TEAMS / name / "team.json"
    if not spec.is_file():
        return {}
    return json.loads(spec.read_text()).get("weapon_render", {})


def render(name: str, tmp: Path, width: int, height: int, px_per_m: float, min_px: float, padding: float,
           blender: str, foot_off: bool = True):
    exr = tmp / f"{name}_{width}x{height}.exr"
    s = SUPERSAMPLE
    if (TEAMS / name).is_dir():
        source = ["--team", name] + (["--foot-off"] if foot_off else [])
    else:
        source = ["--weapon", str(ROOT / "unity/Assets/Authored/weapon" / name),
                  "--px-per-m", str(px_per_m * s), "--min-px", str(min_px * s)]
    cmd = [blender, "--background", "--python", str(ROOT / "scripts/weapon/render_icon_passes.py"), "--",
           *source, "--out", str(exr), "--width", str(width * s), "--height", str(height * s),
           "--padding", str(padding)]
    run = subprocess.run(cmd, capture_output=True, text=True)
    if run.returncode or not exr.exists():
        raise SystemExit(f"{name} {width}x{height} did not render:\n{run.stdout[-3000:]}\n{run.stderr[-3000:]}")
    m_per_px = json.loads(exr.with_suffix(".json").read_text())["m_per_px"]
    return paint_icon.paint(exr, m_per_px, s), m_per_px


def main(names: list[str], blender: str) -> None:
    with tempfile.TemporaryDirectory() as tmp:
        for name in names:
            dest = ROOT / "assets/sprites/weapon" / name
            is_team = (TEAMS / name).is_dir()
            team_render = team_weapon_render(name) if is_team else {}
            foot_off = bool(team_render.get("foot_off", True))
            for icon, (w, h, px_per_m, min_px, padding) in ICONS.items():
                painted, m_per_px = render(name, Path(tmp), w, h, px_per_m, min_px, padding, blender, foot_off)
                image = paint_icon.fit(painted, w, h)
                paint_icon.save(image, dest / f"{icon}.png")
                paint_icon.save(paint_icon.disabled(image, DISABLED_BRIGHTNESS), dest / f"{icon}Disabled.png")
                if icon == "IconEquipment":
                    span_val = team_render.get("square_span_m", paint_icon.HEAVY_SQUARE_SPAN_M) if is_team else paint_icon.SQUARE_SPAN_M
                    span = None if span_val == "fit" else float(span_val)
                    centre = bool(team_render.get("square_center", False)) if is_team else False
                    turn_deg = float(team_render.get("square_turn", paint_icon.SQUARE_TURN)) if is_team else paint_icon.SQUARE_TURN
                    paint_icon.save(paint_icon.catalogue_square(painted, m_per_px, span, centre=centre, turn_deg=turn_deg),
                                    dest / "Icon.png")
            print(dest.relative_to(ROOT))


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("names", nargs="+", help="weapon folders or team names")
    ap.add_argument("--blender", default="blender", help="Blender's executable")
    args = ap.parse_args()
    main(args.names, args.blender)
