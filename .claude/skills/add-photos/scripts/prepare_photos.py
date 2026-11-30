#!/usr/bin/env python3
"""Prepare photos for the 5coy-archive gallery.

Reads originals from the ingest folder (default .photos-incoming: one sub-folder per album, named
after the album's Reference in data/photos.json, optionally with one sub-folder per photographer
named after their Reference in photographers.json), writes the three renditions the site serves from
/media/photos/<album>/ into a build folder ready for `make photos-upload`, and adds a stub
catalog entry for each new photo to the album's data file.

    python3 .claude/skills/add-photos/scripts/prepare_photos.py .photos-incoming web/wwwroot \
        [--out .photos-build] [--photographer REF] [--source TEXT] [--taken yyyy[-mm[-dd]]] \
        [--taken-from-exif] [--force]

Renditions (all without location or camera metadata):
  original/<slug>.<ext>  full resolution, downloadable. JPEGs are stripped losslessly
                         (EXIF/XMP/comments dropped, ICC colour profile kept) unless they need
                         rotating, in which case they're re-encoded at quality 95.
  web/<slug>.jpg         1600px on the long edge, for the photo page.
  thumb/<slug>.jpg       480px on the long edge, for grids.

Catalog: existing entries keep everything a person wrote; only File, Original, Width and Height
are refreshed. New entries get their photographer from the photographer sub-folder they're in
(.photos-incoming/<album>/<photographer-ref>/...), else --photographer; plus --source/--taken
if given, and empty
Title/Caption/Alt for you to fill in. The site hides any photo whose photographer has no
PermissionGranted date, so a stub without a photographer stays off the site.

Only Pillow is needed. Safe to re-run: unchanged photos are skipped unless --force.
"""
from __future__ import annotations

import argparse
import json
import re
import shutil
import sys
from pathlib import Path

try:
    from PIL import Image, ImageOps
except ImportError:  # pragma: no cover
    sys.exit("Pillow is needed: pip install Pillow")

WEB_EDGE = 1600
THUMB_EDGE = 480
IMAGE_EXTS = {".jpg", ".jpeg", ".png", ".tif", ".tiff", ".webp"}
SKIPPED_EXTS = {".heic", ".heif"}  # convert these to JPEG first
EXIF_ORIENTATION = 0x0112
EXIF_DATETIME_ORIGINAL = 0x9003
EXIF_DATETIME = 0x0132
TAKEN_RE = re.compile(r"^\d{4}(-\d{2}(-\d{2})?)?$")


def slugify(stem: str) -> str:
    slug = re.sub(r"[^a-z0-9]+", "-", stem.lower()).strip("-")
    return slug or "photo"


def original_ext(path: Path) -> str:
    ext = path.suffix.lower()
    return {".jpeg": ".jpg", ".tiff": ".tif"}.get(ext, ext)


def strip_jpeg_metadata(src: bytes) -> bytes:
    """Drop APP1 (EXIF/XMP), APP13 (IPTC) and COM segments without re-encoding."""
    if src[:2] != b"\xff\xd8":
        raise ValueError("not a JPEG")
    out = bytearray(b"\xff\xd8")
    i = 2
    while i < len(src):
        if src[i] != 0xFF:
            raise ValueError(f"bad marker at {i}")
        marker = src[i + 1]
        if marker == 0xFF:  # fill byte
            i += 1
            continue
        if marker == 0xDA:  # start of scan: the rest is image data
            out += src[i:]
            return bytes(out)
        if 0xD0 <= marker <= 0xD7 or marker == 0x01:  # no length
            out += src[i:i + 2]
            i += 2
            continue
        length = int.from_bytes(src[i + 2:i + 4], "big")
        segment = src[i:i + 2 + length]
        if marker not in (0xE1, 0xED, 0xFE):
            out += segment
        i += 2 + length
    raise ValueError("no image data")


def exif_taken(img: Image.Image) -> str | None:
    exif = img.getexif()
    raw = exif.get_ifd(0x8769).get(EXIF_DATETIME_ORIGINAL) or exif.get(EXIF_DATETIME)
    if not raw:
        return None
    m = re.match(r"(\d{4}):(\d{2}):(\d{2})", str(raw))
    return f"{m[1]}-{m[2]}-{m[3]}" if m else None


def save_rendition(img: Image.Image, edge: int, dest: Path, quality: int) -> tuple[int, int]:
    copy = img.copy()
    copy.thumbnail((edge, edge), Image.LANCZOS)
    dest.parent.mkdir(parents=True, exist_ok=True)
    copy.save(dest, "JPEG", quality=quality, optimize=True, progressive=True)
    return copy.size


def save_original(src: Path, img: Image.Image, dest: Path) -> None:
    dest.parent.mkdir(parents=True, exist_ok=True)
    ext = dest.suffix
    orientation = img.getexif().get(EXIF_ORIENTATION, 1)
    if ext == ".jpg":
        if orientation in (None, 1):
            dest.write_bytes(strip_jpeg_metadata(src.read_bytes()))
        else:
            fixed = ImageOps.exif_transpose(img).convert("RGB")
            fixed.save(dest, "JPEG", quality=95, optimize=True,
                       icc_profile=img.info.get("icc_profile"))
        return
    fixed = ImageOps.exif_transpose(img)
    kwargs = {"icc_profile": img.info.get("icc_profile")} if img.info.get("icc_profile") else {}
    if ext == ".png":
        fixed.save(dest, "PNG", optimize=True, **kwargs)
    elif ext == ".tif":
        fixed.save(dest, "TIFF", compression="tiff_lzw", **kwargs)
    elif ext == ".webp":
        fixed.save(dest, "WEBP", lossless=True, **kwargs)
    else:  # pragma: no cover
        shutil.copyfile(src, dest)


def up_to_date(src: Path, outputs: list[Path]) -> bool:
    return all(o.exists() and o.stat().st_mtime >= src.stat().st_mtime for o in outputs)


def load_json(path: Path):
    return json.loads(path.read_text(encoding="utf-8"))


def write_json(path: Path, value) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("media", type=Path, help="ingest folder of originals: <album>/[<photographer-ref>/]<file>")
    ap.add_argument("wwwroot", type=Path, help="the site's web/wwwroot")
    ap.add_argument("--out", type=Path, default=Path(".photos-build"), help="build folder (default .photos-build)")
    ap.add_argument("--photographer", help="PhotographerRef for new entries (must be in photographers.json)")
    ap.add_argument("--source", help='Source for new entries, e.g. "Joel\'s collection" or "Facebook group"')
    ap.add_argument("--taken", help="Taken for new entries (yyyy, yyyy-mm or yyyy-mm-dd)")
    ap.add_argument("--taken-from-exif", action="store_true",
                    help="use the camera's date for new entries (wrong for scans, which carry the scan date)")
    ap.add_argument("--force", action="store_true", help="rebuild renditions even when up to date")
    args = ap.parse_args()

    if args.taken and not TAKEN_RE.match(args.taken):
        ap.error("--taken must be yyyy, yyyy-mm or yyyy-mm-dd")
    if not args.media.is_dir():
        ap.error(f"{args.media} isn't a folder")

    albums = load_json(args.wwwroot / "data/photos.json")
    photographers = {p["Reference"] for p in load_json(args.wwwroot / "data/photos/photographers.json")}
    if args.photographer and args.photographer not in photographers:
        ap.error(f"photographer '{args.photographer}' isn't in data/photos/photographers.json - add them first")

    known_albums = {a["Reference"]: a for a in albums}
    for folder in sorted(p for p in args.media.iterdir() if p.is_dir()):
        if folder.name not in known_albums:
            print(f"WARN  {folder}: not an album in data/photos.json - skipped")

    built = skipped = added = credited = 0
    for album in albums:
        ref = album["Reference"]
        folder = args.media / ref
        if not folder.is_dir():
            continue
        if not album.get("Data"):
            print(f"WARN  album '{ref}' has no Data file - can't catalog its photos")
            continue
        data_path = args.wwwroot / album["Data"].lstrip("/")
        catalog = load_json(data_path) if data_path.exists() else []
        by_ref = {e.get("Reference"): e for e in catalog}
        seen_slugs: dict[str, Path] = {}

        for src in sorted(p for p in folder.rglob("*") if p.is_file()):
            ext = src.suffix.lower()
            if ext in SKIPPED_EXTS:
                print(f"WARN  {src}: HEIC isn't supported - export it as JPEG first")
                continue
            if ext not in IMAGE_EXTS:
                continue

            slug = slugify(src.stem)
            if slug in seen_slugs:
                print(f"ERROR {src}: same name as {seen_slugs[slug]} once slugged ('{slug}') - rename one")
                continue
            seen_slugs[slug] = src

            file_name = f"{slug}.jpg"
            orig_name = f"{slug}{original_ext(src)}"
            base = args.out / ref
            outputs = [base / "original" / orig_name, base / "web" / file_name, base / "thumb" / file_name]

            with Image.open(src) as img:
                img.load()
                upright = ImageOps.exif_transpose(img)
                rgb = upright.convert("RGB")
                if args.force or not up_to_date(src, outputs):
                    save_original(src, img, outputs[0])
                    width, height = save_rendition(rgb, WEB_EDGE, outputs[1], 82)
                    save_rendition(rgb, THUMB_EDGE, outputs[2], 75)
                    built += 1
                else:
                    with Image.open(outputs[1]) as web:
                        width, height = web.size
                    skipped += 1
                taken = exif_taken(img) if args.taken_from_exif else None

            rel = src.relative_to(folder).parts
            photographer = rel[0] if len(rel) > 1 and rel[0] in photographers else args.photographer
            if len(rel) > 1 and rel[0] not in photographers:
                print(f"WARN  {src}: sub-folder '{rel[0]}' isn't a photographer in photographers.json")

            entry = by_ref.get(slug)
            if entry is None:
                entry = {
                    "Reference": slug,
                    "Title": "",
                    "Caption": "",
                    "Alt": "",
                    "Taken": args.taken or taken or "",
                    "File": file_name,
                    "Original": orig_name,
                    "Width": width,
                    "Height": height,
                    "PhotographerRef": photographer,
                    "Source": args.source,
                    "MissionRef": None,
                    "Related": [],
                }
                catalog.append(entry)
                by_ref[slug] = entry
                added += 1
            else:
                entry.update({"File": file_name, "Original": orig_name, "Width": width, "Height": height})
                # Fill in a missing photographer (e.g. the register entry was added after the first
                # run), but never overwrite one a person has set.
                if not entry.get("PhotographerRef") and photographer:
                    entry["PhotographerRef"] = photographer
                    credited += 1

        for e in catalog:
            if e.get("Reference") not in seen_slugs:
                print(f"WARN  {ref}/{e.get('Reference')}: in the catalog but no original in {folder}")
        write_json(data_path, catalog)

    print(f"{built} built, {skipped} up to date, {added} new catalog entries, {credited} photographers filled in -> {args.out}")
    if added:
        print("Fill in Title, Caption (character names only), Alt and MissionRef for the new entries.")
    uncredited = [f"{a['Reference']}/{e.get('Reference')}" for a in albums if a.get("Data")
                  for e in (load_json(args.wwwroot / a["Data"].lstrip("/")) if (args.wwwroot / a["Data"].lstrip("/")).exists() else [])
                  if not e.get("PhotographerRef") or e.get("PhotographerRef") not in photographers]
    if uncredited:
        print(f"WARN  {len(uncredited)} photo(s) have no known photographer and won't show on the site, e.g. {', '.join(uncredited[:3])}")
        print("      Put them in .photos-incoming/<album>/<photographer-ref>/ (with that photographer in photographers.json) and re-run.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
