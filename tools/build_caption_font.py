#!/usr/bin/env python3
"""Build XRT Crayon from the reviewed glyph list, or audit the shipped textures.

Use --sources DIR [--fetch] for a rebuild. Downloads are opt-in and pinned.
Original font files stay outside the Unity packages.
"""
from __future__ import annotations
import argparse
import csv
import hashlib
import io
import json
from pathlib import Path
from collections import defaultdict

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "presentation/unity/Runtime/Caption"
REFERENCES = ROOT / "presentation/caption-font"
CELL, GRID, SCALE, SPREAD = 32, 128, 5, 4
# Reserve the last 128 x 128 texels for seamless wax grain.
TILE = 128
SIZE = CELL * GRID
FIRST_GRAIN_CELL = (GRID - TILE // CELL) * GRID + GRID - TILE // CELL
# EM in cell pixels, baseline measured from the top. Keep source dots on
# the baseline instead of stretching every ink box to fill its cell.
METRICS = {
    "xiaolai": (26.0, 25.0),
    "yozai": (27.8, 24.8),
    "playpensans": (23.6, 24.4),
    "gamjaflower": (27.6, 24.8),
}


def sha(data):
    return hashlib.sha256(data).hexdigest()


def read_catalog():
    sources = json.loads((REFERENCES / "sources.json").read_text(encoding="utf8"))
    catalog = {}
    with (REFERENCES / "glyphs.tsv").open(encoding="utf8", newline="") as stream:
        for row in csv.DictReader(stream, delimiter="\t"):
            cp = int(row["unicode"], 16)
            key = row["source"]
            gid = int(row["glyphID"])
            alternates = tuple(int(g) for g in row["alternateIDs"].split(",") if g)
            if cp in catalog or not 0 <= cp <= 65535 or len(alternates) not in (0, 3, 6):
                raise ValueError(f"Invalid reference at U+{cp:04X}")
            if key == "space":
                if cp not in {*range(33), 127, 160, 0x3000} or gid or alternates:
                    raise ValueError(f"Unexpected blank U+{cp:04X}")
            elif key not in sources or row["character"] != chr(cp) or not gid:
                raise ValueError(f"No source for U+{cp:04X}")
            catalog[cp] = (key, gid, alternates)
    return sources, catalog


def source_files(folder, sources, fetch):
    from urllib.request import urlopen
    for key, spec in sources.items():
        for filename, url, digest in [
            (spec["file"], spec["url"], spec["sha256"]),
            ("OFL.txt", spec["licenseUrl"], spec["licenseSha256"]),
        ]:
            path = folder / key / filename
            if fetch and not path.exists():
                with urlopen(url, timeout=120) as response:
                    data = response.read()
                if sha(data) != digest:
                    raise ValueError(f"Unexpected download: {url}")
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(data)
            if not path.is_file() or sha(path.read_bytes()) != digest:
                raise ValueError(f"Missing or changed font input: {path}")


def notices(folder, sources):
    lines = ["XRT Crayon 1.0 — caption distance-field atlas", "",
             "Derived from the following fonts under the SIL Open Font License 1.1.",
             "The source hashes and reference links are recorded in XrtCaptionFont.json.", ""]
    for key, spec in sources.items():
        text = (folder / key / "OFL.txt").read_text(encoding="utf-8-sig")
        header, sep, _ = text.partition("This Font Software")
        if not sep or "SIL OPEN FONT LICENSE Version 1.1" not in text:
            raise ValueError(f"Review license for {key}")
        lines += [spec["font"], header.strip(), ""]
    # Each input has the same OFL 1.1 terms. Retain every copyright and
    # reserved-name notice, with the full terms once for the collection.
    text = (folder / "playpensans/OFL.txt").read_text(encoding="utf-8-sig")
    lines.append(text[text.index("This Font Software"):])
    return "\n".join(line.rstrip() for line in "\n".join(lines).splitlines()) + "\n"


def font_for_render(path, key, spec, records):
    """Validate real glyph IDs. Expose actual contextual forms to FreeType in memory."""
    from fontTools.ttLib import TTFont
    font = TTFont(path, recalcTimestamp=False)
    cmap = font.getBestCmap()
    substitutions = defaultdict(set)
    if key == "playpensans":
        # Contextual substitutions in the pinned Playpen Sans v2.000 GSUB.
        for index in (*range(44, 54), *range(61, 67), *range(74, 80)):
            for table in font["GSUB"].table.LookupList.Lookup[index].SubTable:
                table = getattr(table, "ExtSubTable", table)
                for base, alt in getattr(table, "mapping", {}).items():
                    substitutions[base].add(font.getGlyphID(alt))
    private = {}
    for cp, gid, alternates in records:
        glyph = cmap.get(cp)
        if not glyph or font.getGlyphID(glyph) != gid or gid == 0:
            raise ValueError(f"{key}: unmatched outline U+{cp:04X}")
        for alt in alternates:
            if alt not in substitutions[glyph] or alt == gid:
                raise ValueError(f"{key}: unrelated alternate U+{cp:04X} gid {alt}")
            private[alt] = 0xE000 + len(private)
    if not private:
        return path, private
    for table in font["cmap"].tables:
        if table.isUnicode() and table.format in (4, 12):
            for gid, cp in private.items():
                table.cmap[cp] = font.getGlyphName(gid)
    data = io.BytesIO()
    font.save(data)
    return data.getvalue(), private


def render_family(task):
    import numpy as np
    from PIL import ImageFont
    from scipy.ndimage import distance_transform_edt

    folder, key, spec, records = task
    source, private = font_for_render(folder / key / spec["file"], key, spec, records)
    em, baseline = METRICS.get(key, (24, 24.8))
    fonts = {}
    side = CELL * SCALE

    def raster(cp, char):
        size = round(em * SCALE)
        while size > SCALE:
            if size not in fonts:
                file = io.BytesIO(source) if isinstance(source, bytes) else str(source)
                face = ImageFont.truetype(file, size, layout_engine=ImageFont.Layout.BASIC)
                if "weight" in spec:
                    face.set_variation_by_axes([spec["weight"]])
                fonts[size] = face
            face = fonts[size]
            bitmap, (_, top) = face.getmask2(char, mode="L", anchor="ls")
            bbox = bitmap.getbbox()
            if not bbox:
                raise ValueError(f"{key}: blank outline U+{cp:04X}")
            x0, y0, x1, y1 = bbox
            w, h = x1 - x0, y1 - y0
            if max(w, h) <= side - 3 * SCALE:
                break
            size -= 2
        else:
            raise ValueError(f"{key}: cannot fit U+{cp:04X}")

        x = (side - w) // 2
        y = min(max(round(baseline * SCALE) + top + y0, SCALE), side - SCALE - h)
        mask = np.zeros((side, side), dtype=bool)
        ink = np.asarray(bitmap, dtype=np.uint8).reshape(bitmap.size[1], bitmap.size[0])
        mask[y:y+h, x:x+w] = ink[y0:y1, x0:x1] >= 128
        if not mask.any():
            raise ValueError(f"{key}: no ink U+{cp:04X}")
        distance = distance_transform_edt(mask) - distance_transform_edt(~mask)
        distance -= np.sign(distance) * .5
        # Mix the central sample and area mean to keep fine pen lines without
        # filling the counters of small characters and ideographic periods.
        blocks = distance.reshape(CELL, SCALE, CELL, SCALE)
        signed = (.42 * blocks[:, SCALE//2, :, SCALE//2] + .58 * blocks.mean(axis=(1, 3))) / SCALE
        # Give dense ideographs less extra weight so their small counters
        # remain open. A line, dot or diacritic still gets the full boost.
        signed += .13 - min(.17, max(0., (mask.mean() - .17) * 1.5))
        cell = np.clip(127.5 + signed * (127.5 / SPREAD), 0, 255).round().astype("uint8")
        if cell.max() < 128:
            raise ValueError(f"{key}: invisible stroke U+{cp:04X}")
        advance = max(face.getlength(char) / SCALE + .75, w / SCALE + 1.8)
        if cp in (0x3001, 0x3002, 0xFF0C, 0xFF0E, 0xFF01, 0xFF1F, 0xFF1A, 0xFF1B):
            advance = max(advance * .6, w / SCALE + 3)
        return cell, min(255, round(advance * 255 / CELL))

    result = {}
    for cp, _, alternates in records:
        shapes = [raster(cp, chr(cp))]
        shapes.extend(raster(cp, chr(private[gid])) for gid in alternates)
        # Use a single stable advance for all contextual forms.
        result[cp] = ([s[0] for s in shapes], max(s[1] for s in shapes))
    return result


def build_bindings(output: Path):
    """Keep fixed Animator property names outside the hand-written rendering code."""
    def select(first, end, indent="    "):
        if end - first == 1:
            return f"{indent}return float2(_Byte{first * 2}, _Byte{first * 2 + 1});"
        middle = (first + end) // 2
        return (f"{indent}[branch] if (index < {middle})\n{indent}{{\n"
                + select(first, middle, indent + "    ") + f"\n{indent}}}\n{indent}else\n{indent}{{\n"
                + select(middle, end, indent + "    ") + f"\n{indent}}}")
    lines = ["// Generated by tools/build_caption_font.py --bindings.\n", "#ifndef XRT_CAPTION_BYTES_INCLUDED", "#define XRT_CAPTION_BYTES_INCLUDED", ""]
    for start in range(0, 256, 8):
        lines.append("float " + ", ".join(f"_Byte{i}" for i in range(start, start + 8)) + ";")
    lines += ["", "float2 XrtReadCell(int index)", "{", select(0, 128), "}", "", "float XrtByteTotal()", "{"]
    lines.append("    return " + " +\n           ".join(" + ".join(f"_Byte{i}" for i in range(start, start + 8)) for start in range(0, 256, 8)) + ";")
    lines += ["}", "", "#endif", ""]
    output.mkdir(parents=True, exist_ok=True)
    (output / "XrtCaptionBytes.hlsl").write_text("\n".join(lines))
    shader = output / "XrtAvatarCaption.shader"
    if shader.exists():
        source = shader.read_text(encoding="utf8")
        begin, end = "        // bytes:start", "        // bytes:end"
        before, remainder = source.split(begin, 1)
        _, after = remainder.split(end, 1)
        properties = "\n".join(f'        [HideInInspector] _Byte{i} ("Byte {i}", Float) = 0' for i in range(256))
        shader.write_text(before + begin + "\n" + properties + "\n" + end + after, encoding="utf8")


def render_preview(output: Path, destination: Path):
    import numpy as np
    from PIL import Image, ImageDraw
    manifest = json.loads((output / "XrtCaptionFont.json").read_text(encoding="utf8"))
    atlas = Image.open(output / "XrtCaptionSdf.png")
    lookup = Image.open(output / "XrtCaptionMap.png")
    mapping = manifest["codepoints"]
    lines = ["The entrance is on the right.", "入口在右边，我们在楼梯旁等你。", "入口は右です。階段のそばで待ちます。", "Привет! Рады вас видеть.", "안녕하세요! 만나서 반가워요.", "Καλημέρα! Χαίρω πολύ."]
    image = Image.new("RGB", (1540, 662), "#edf0f2")
    draw = ImageDraw.Draw(image)
    draw.rounded_rectangle((32, 28, 1508, 634), radius=26, fill="#fafbfc")
    size = 44
    for row, line in enumerate(lines):
        offset = 0.0
        for slot, char in enumerate(line):
            index = mapping.get(f"{ord(char):04X}", 1)
            r, _, width = lookup.getpixel((ord(char) & 255, ord(char) >> 8))
            index += (index + slot) % (1 + 3 * (r >> 6))
            x, y = index % GRID * CELL, index // GRID * CELL
            sdf = atlas.crop((x, y, x + CELL, y + CELL)).resize((size, size), Image.Resampling.BILINEAR)
            distance = (np.asarray(sdf, dtype=np.float32) / 255 - .5) * (2 * SPREAD) * size / CELL
            coverage = np.clip(distance + .5, 0, 1)
            mask = Image.fromarray((coverage * 255).astype("uint8"))
            advance = width / 255
            image.paste("#35424d", (round(58 + (offset + advance * .5 - .5) * size), 64 + row * 92), mask)
            offset += advance
    destination.parent.mkdir(parents=True, exist_ok=True)
    image.save(destination)

def grain():
    """A seamless pressure field with paper tooth and short dragged streaks."""
    import numpy as np
    from scipy.ndimage import gaussian_filter
    rng = np.random.default_rng(7378)

    # Smooth circular flecks, with two pore radii and broad wax pressure.
    # Wrap the filters in both axes so there is no stroke-direction seam.
    def field(radius, density=1):
        values = rng.standard_normal((TILE - 2, TILE - 2))
        if density < 1:
            values = -np.abs(values) * (rng.random(values.shape) < density)
        cloud = gaussian_filter(values, radius, mode="wrap")
        return (cloud - cloud.mean()) / cloud.std()

    wax = .52 * field(.78) + .33 * field(1.9) + .49 * field(1.02, .047) + .25 * field(.72, .095)
    # Wrapped gutters prevent the last bilinear tap leaking into adjacent cells.
    return np.pad(np.clip(128 + wax * 52, 0, 255).round().astype("uint8"), 1, mode="wrap")


def build(folder, output, fetch, jobs):
    from concurrent.futures import ProcessPoolExecutor
    import numpy as np
    from PIL import Image
    sources, catalog = read_catalog()
    source_files(folder, sources, fetch)
    license_text = notices(folder, sources)
    families = defaultdict(list)
    for cp, (key, gid, alts) in catalog.items():
        if key != "space":
            families[key].append((cp, gid, alts))
    tasks = [(folder, key, sources[key], records[i:i+1800])
             for key, records in families.items() for i in range(0, len(records), 1800)]
    shapes = {}
    with ProcessPoolExecutor(max_workers=jobs) as pool:
        for batch in pool.map(render_family, tasks):
            shapes.update(batch)

    atlas = np.zeros((SIZE, SIZE), dtype="uint8")
    atlas[-TILE:, -TILE:] = grain()
    lookup = np.zeros((256, 256, 3), dtype="uint8")
    lookup[:] = (0, 1, 199)
    address = 1
    mapping = {}
    for cp in [0xFFFD, *sorted(catalog.keys() - {0xFFFD})]:
        point = f"{cp:04X}"
        if catalog[cp][0] == "space":
            mapping[point] = 0
            lookup[cp >> 8, cp & 255] = (0, 0, 199 if cp == 0x3000 else 64)
            continue
        cells, advance = shapes[cp]
        mapping[point] = address
        flags = ((len(cells) - 1) // 3) << 6
        lookup[cp >> 8, cp & 255] = (flags | (address >> 8), address & 255, advance)
        for cell in cells:
            if address >= FIRST_GRAIN_CELL:
                raise ValueError("Glyphs overlap the grain tile")
            x, y = address % GRID * CELL, address // GRID * CELL
            atlas[y:y+CELL, x:x+CELL] = cell
            address += 1
    manifest = {
        "format": 2, "font": "XRT Crayon", "fontVersion": "1.0",
        "license": "OFL-1.1", "licenseFile": "OFL.txt",
        "sources": sources, "catalog": "presentation/caption-font/glyphs.tsv",
        "catalogSha256": sha((REFERENCES / "glyphs.tsv").read_bytes().replace(b"\r\n", b"\n")),
        "atlas": "XrtCaptionSdf.png", "lookup": "XrtCaptionMap.png",
        "atlasSize": [SIZE, SIZE], "cellSize": CELL, "sdfSpread": SPREAD,
        "grainTile": [SIZE-TILE, SIZE-TILE, TILE, TILE],
        "replacementSourceCodepoint": "FFFD",
        "lookupChannels": {"R": "bits 0-5: cell high byte, bits 6-7: groups of 3 alternates",
                           "G": "cell low byte", "B": "cell advance / 255"},
        "glyphCount": address, "alternateCount": sum(len(t[2]) for t in catalog.values()),
        "gpuBytes": SIZE * SIZE + 256 * 256 * 4, "codepoints": mapping,
    }
    output.mkdir(parents=True, exist_ok=True)
    Image.fromarray(atlas).save(output / manifest["atlas"], optimize=True)
    Image.fromarray(lookup).save(output / manifest["lookup"], optimize=True)
    (output / "OFL.txt").write_text(license_text, encoding="utf8", newline="\n")
    (output / "XrtCaptionFont.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
                                                encoding="utf8", newline="\n")
    audit(output)


def audit(output):
    import numpy as np
    from PIL import Image
    sources, catalog = read_catalog()
    meta = json.loads((output / "XrtCaptionFont.json").read_text(encoding="utf8"))
    atlas = np.asarray(Image.open(output / meta["atlas"]))
    table = np.asarray(Image.open(output / meta["lookup"]))
    if (atlas.shape != (SIZE, SIZE) or table.shape != (256, 256, 3) or
            meta["sources"] != sources or len(catalog) != len(meta["codepoints"]) or
            meta["catalogSha256"] != sha((REFERENCES / "glyphs.tsv").read_bytes().replace(b"\r\n", b"\n"))):
        raise ValueError("Atlas, table or reference list mismatch")
    if atlas[:CELL, :CELL].any() or not atlas[-TILE:, -TILE:].std():
        raise ValueError("Invalid blank cell or missing grain")
    if meta["alternateCount"] != sum(len(entry[2]) for entry in catalog.values()):
        raise ValueError("Unexpected alternate count")
    seen = {0}
    for cp, (key, _, alts) in catalog.items():
        r, g, advance = map(int, table[cp >> 8, cp & 255])
        base = ((r & 63) << 8) | g
        if (base != meta["codepoints"][f"{cp:04X}"] or len(alts) != (r >> 6) * 3
                or not advance or (base == 0) != (key == "space")):
            raise ValueError(f"Invalid mapping U+{cp:04X}")
        if not base:
            continue
        forms = set()
        for cell in range(base, base + len(alts) + 1):
            x, y = cell % GRID * CELL, cell // GRID * CELL
            ink = atlas[y:y+CELL, x:x+CELL]
            if cell in seen or cell >= FIRST_GRAIN_CELL or ink.max() < 128:
                raise ValueError(f"Missing or shared outline U+{cp:04X}, cell {cell}")
            if ink[[0, -1], :].max() >= 128 or ink[:, [0, -1]].max() >= 128:
                raise ValueError(f"Clipped outline U+{cp:04X}, cell {cell}")
            if ink.tobytes() in forms:
                raise ValueError(f"Indistinguishable alternate U+{cp:04X}, cell {cell}")
            forms.add(ink.tobytes())
            seen.add(cell)
    if seen != set(range(meta["glyphCount"])) or meta["codepoints"]["FFFD"] != 1:
        raise ValueError("Non-contiguous atlas or broken replacement cell")
    print(f"XRT Crayon: {len(catalog)} codepoints, {len(seen)} cells, {meta['alternateCount']} alternates")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sources", type=Path, help="Pinned font files, one subdirectory per source")
    parser.add_argument("--fetch", action="store_true", help="Fetch missing files from the locked source URLs")
    parser.add_argument("--jobs", type=int, default=6)
    parser.add_argument("--output", type=Path, default=OUTPUT)
    parser.add_argument("--preview", type=Path)
    parser.add_argument("--bindings", action="store_true", help="Regenerate the fixed shader byte bindings")
    parser.add_argument("--check", action="store_true", help="Validate the published textures against every reference")
    args = parser.parse_args()
    if args.fetch and not args.sources:
        parser.error("--fetch requires --sources")
    if not (args.bindings or args.sources or args.check or args.preview):
        parser.error("choose --sources, --check, --bindings or --preview")
    if args.bindings:
        build_bindings(args.output)
    if args.sources:
        build(args.sources, args.output, args.fetch, args.jobs)
    elif args.check:
        audit(args.output)
    if args.preview:
        render_preview(args.output, args.preview)


if __name__ == "__main__":
    main()
