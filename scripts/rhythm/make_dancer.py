#!/usr/bin/env python3
# /// script
# requires-python = ">=3.12,<3.13"
# dependencies = ["UnityPy>=1.25", "lz4", "Pillow", "numpy"]
# ///
"""Bakes a doll's GFL2 chibi, dancing, for the stage behind the rhythm game.

    uv run scripts/rhythm/make_dancer.py <Rig> <doll> --bundles <AssetBundles_Windows>
        [--borrow <Rig>] [--hide <slot> ...]

GFL2's dance game (Audition in its files) gave some dolls' chibis eight dances of six seconds, an
idle and a fall. A doll without them borrows them from one who has them, as chibi_frames.py
explains. It writes two files:

    assets/textures/rhythm/dancer_<doll>.png      the rig's own sheet of pieces, or its sheets one
                                                  under another
    code/Systems/Rhythm/Dancers/<doll>.dance      where each piece is in every frame

The game puts the pieces together itself (RhythmDancer), so the dance is as smooth as the screen
and as sharp as the sheet, in a hundredth of the space its frames would take. The second file is
gzip over little-endian numbers:

    u16 bones, u16 slots, u16 pieces, u16 clips
    pieces, by slot: u8 slot, u16 vertices, u16 indices,
        vertices: f32 u, f32 v, u8 count, count x (u16 bone, f32 x, f32 y, f32 weight)
        indices: u16 each
    u8 orders, each slots x u8: the slots from the back to the front
    clips: u8 length and name, f32 seconds, u16 frames
        frames x u8: the order the slots are drawn in
        for each slot, frames x i8: which of the slot's pieces shows, counted from 0, or -1
        for each bone, for each of a b c d x y, frames x i16, each the change from the one before
"""

import argparse
import gzip
import json
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts/doll"))
import chibi_frames as chibi  # noqa: E402

CLIPS = ["activity_audition_idle", "activity_audition_fail"] + [f"activity_audition_round{i:02}" for i in range(1, 9)]
FPS = 30
# What a bone's turn and its place are multiplied by to be kept as whole numbers.
TURN, PLACE = 8192, 16

READ = """
const skeleton = new spine.Skeleton(data);
if (data.findSkin(job.skin)) skeleton.setSkinByName(job.skin);
const pieces = new Map(), clips = [], notes = new Set(), orders = [];
const slots = data.slots.map(s => s.name);
function piece(slot) {
  const shown = slot.getAttachment();
  if (!shown || job.hide.includes(slot.data.name)) return -1;
  if (!(shown instanceof spine.RegionAttachment || shown instanceof spine.MeshAttachment)) { notes.add(slot.data.name + " has a " + shown.constructor.name); return -1; }
  const list = pieces.get(slot.data.index) || [];
  pieces.set(slot.data.index, list);
  let at = list.findIndex(p => p.shown === shown);
  if (at >= 0) return at;
  const own = slot.bone.data.index, uvs = Array.from(shown.uvs), vertices = [];
  if (shown instanceof spine.RegionAttachment)
    for (let i = 0; i < 8; i += 2) vertices.push([[own, shown.offset[i], shown.offset[i + 1], 1]]);
  else if (!shown.bones)
    for (let i = 0; i < shown.vertices.length; i += 2) vertices.push([[own, shown.vertices[i], shown.vertices[i + 1], 1]]);
  else
    for (let b = 0, v = 0; b < shown.bones.length;) {
      const pulls = [];
      for (let n = shown.bones[b++]; n > 0; n--, v += 3) pulls.push([shown.bones[b++], shown.vertices[v], shown.vertices[v + 1], shown.vertices[v + 2]]);
      vertices.push(pulls);
    }
  list.push({ shown, page: shown.region.page.name, uvs, vertices, triangles: Array.from(shown.triangles || [0, 1, 2, 2, 3, 0]) });
  return list.length - 1;
}
for (const name of job.clips) {
  const animation = data.findAnimation(name);
  if (!animation) return { error: "no animation " + name };
  const count = Math.round(animation.duration * job.fps) + 1, frames = [];
  for (let f = 0; f < count; f++) {
    skeleton.setToSetupPose();
    animation.apply(skeleton, -1, Math.min(f / job.fps, animation.duration), false, [], 1, spine.MixBlend.setup, spine.MixDirection.mixIn);
    skeleton.updateWorldTransform();
    for (const s of skeleton.slots) if (piece(s) >= 0 && s.color.a < 0.99) notes.add(name + " fades " + s.data.name);
    const drawn = skeleton.drawOrder.map(s => s.data.index).join();
    if (!orders.includes(drawn)) orders.push(drawn);
    frames.push([orders.indexOf(drawn), skeleton.slots.map(piece), skeleton.bones.flatMap(b => [b.a, b.b, b.c, b.d, b.worldX, b.worldY])]);
  }
  clips.push({ name, duration: animation.duration, frames });
}
return { slots, bones: data.bones.length, clips, notes: [...notes], orders: orders.map(o => o.split(",").map(Number)),
  pieces: slots.map((_, i) => (pieces.get(i) || []).map(({ shown, ...rest }) => rest)) };
"""


def join(folder: Path, names: list[str]) -> tuple[Image.Image, dict]:
    """The rig's sheets one under another, and where each is: the share of the height it starts at,
    and the shares of the width and the height it has."""
    pages = {name: Image.open(folder / name).convert("RGBA") for name in names}
    width, height = max(p.width for p in pages.values()), sum(p.height for p in pages.values())
    sheet, places, top = Image.new("RGBA", (width, height)), {}, 0
    for name, page in pages.items():
        sheet.paste(page, (0, top))
        places[name] = (top / height, page.width / width, page.height / height)
        top += page.height
    return sheet, places


def pack(rig: dict, places: dict) -> bytes:
    pieces = [(slot, p) for slot, owned in enumerate(rig["pieces"]) for p in owned]
    # Only the bones that hold a piece are kept. The rest have done their work by moving those.
    used = sorted({pull[0] for _, p in pieces for pulls in p["vertices"] for pull in pulls})
    kept = {bone: i for i, bone in enumerate(used)}
    out = [struct.pack("<4H", len(used), len(rig["slots"]), len(pieces), len(rig["clips"]))]
    for slot, p in pieces:
        out.append(struct.pack("<BHH", slot, len(p["vertices"]), len(p["triangles"])))
        top, wide, tall = places[p["page"]]
        for i, pulls in enumerate(p["vertices"]):
            out.append(struct.pack("<ffB", p["uvs"][i * 2] * wide, 1 - (top + p["uvs"][i * 2 + 1] * tall), len(pulls)))
            out += [struct.pack("<Hfff", kept[pull[0]], *pull[1:]) for pull in pulls]
        out.append(np.array(p["triangles"], "<u2").tobytes())
    if len(rig["orders"]) > 255 or len(rig["slots"]) > 255:
        raise SystemExit("too many slots, or orders to draw them in, for a byte")
    out.append(struct.pack("<B", len(rig["orders"])) + np.array(rig["orders"], "u1").tobytes())
    for clip in rig["clips"]:
        name = clip["name"].removeprefix("activity_audition_").encode()
        out.append(struct.pack("<B", len(name)) + name + struct.pack("<fH", clip["duration"], len(clip["frames"])))
        out.append(bytes(frame[0] for frame in clip["frames"]))
        out.append(np.array([frame[1] for frame in clip["frames"]], "i1").T.tobytes())
        bones = np.array([frame[2] for frame in clip["frames"]]).reshape(len(clip["frames"]), -1, 6)[:, used] * ([TURN] * 4 + [PLACE] * 2)
        if np.abs(bones).max() > 32767:
            raise SystemExit(f"{clip['name']}: a bone is too far or too large to be kept")
        whole = np.rint(bones).astype(np.int32).transpose(1, 2, 0)
        out.append(np.diff(whole, axis=2, prepend=0).astype("<i2").tobytes())
    return gzip.compress(b"".join(out), 9, mtime=0)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("rig", help="the rig's name in the client")
    parser.add_argument("doll", help="the name of the files")
    parser.add_argument("--bundles", type=Path, required=True, help="the client's AssetBundles_Windows folder")
    parser.add_argument("--work", type=Path, default=chibi.WORK)
    parser.add_argument("--borrow", metavar="RIG", help="the rig to take the dances from")
    parser.add_argument("--under", default="wait", help="the rig's own animation that moves the hair and clothes a borrowed one does not")
    parser.add_argument("--hide", nargs="*", default=[], help="slots to leave out")
    parser.add_argument("--slots", action="store_true", help="print the slots that show anything and stop")
    args = parser.parse_args()
    folders = []
    for name in filter(None, (args.rig, args.borrow)):
        folders.append(args.work / "spine" / name)
        if not (folders[-1] / "rig.json").is_file():
            chibi.extract(name, args.bundles, args.work)
    prelude = f"job.clips = {CLIPS!r}; job.fps = {FPS};\n"
    rig = chibi.render_many(folders[0], args.work, [], skin=args.rig, hide=args.hide, under=args.under,
                            donor=folders[1] if args.borrow else None, read=prelude + READ)
    if args.slots:
        print(f"{args.rig}: " + ", ".join(name for name, owned in zip(rig["slots"], rig["pieces"]) if owned))
        return
    for note in rig["notes"]:
        print(f"note: {note}")
    sheet, places = join(folders[0], json.loads((folders[0] / "rig.json").read_text())["pages"])
    data = pack(rig, places)
    target = ROOT / f"code/Systems/Rhythm/Dancers/{args.doll}.dance"
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(data)
    # The edges of a piece fade into the colour of its outline, not into whatever the clear parts hold.
    pixels = np.asarray(sheet).copy()
    pixels[pixels[..., 3] == 0, :3] = (28, 22, 22)
    Image.fromarray(pixels, "RGBA").save(ROOT / f"assets/textures/rhythm/dancer_{args.doll}.png", optimize=True)
    count = sum(len(p["vertices"]) for owned in rig["pieces"] for p in owned)
    print(f"{args.doll}: {len(data) // 1024} KB, {rig['bones']} bones, {sum(map(len, rig['pieces']))} pieces, {count} vertices, {len(rig['orders'])} orders, "
          f"{sum(len(c['frames']) for c in rig['clips'])} frames, sheet {sheet.width} x {sheet.height}")


if __name__ == "__main__":
    main()
