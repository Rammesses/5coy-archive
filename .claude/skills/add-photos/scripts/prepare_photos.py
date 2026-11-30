#!/usr/bin/env python3
"""Ingest photos into the 5coy-archive gallery.

Takes new photos from the ingest folder, writes the three renditions the site serves into the
local mirror of the media bucket, adds a catalog entry for each to the album's data file, and
then removes the processed photos from the ingest folder.

    python3 .claude/skills/add-photos/scripts/prepare_photos.py \
        [--ingest ../5coy-media/Photos/ingest] [--out ../5coy-media/Photos] [--wwwroot web/wwwroot] \
        [--photographer REF] [--source TEXT] [--taken yyyy[-mm[-dd]]] [--taken-from-exif] [--keep]

Defaults are relative to the repo root (wherever the script is run from):
  --ingest   ../5coy-media/Photos/ingest   new photos, as <album>/<photographer-ref>/<file>
  --out      ../5coy-media/Photos          renditions, as <album>/{original,web,thumb}/<slug>.<ext>;
                                           this is media/Photos in s3://5coy-cmc, served at /media/Photos
  --wwwroot  web/wwwroot                   the site, for data/photos.json and the album catalogs

<album> is an album Reference in data/photos.json; <photographer-ref> a Reference in
data/photos/photographers.json (it must have a PermissionGranted date for the photos to show).
Photos straight in <album>/ use --photographer; with neither, a photo is left in the ingest folder.

Renditions (all without location or camera metadata):
  original/<slug>.<ext>  full resolution, downloadable. JPEGs are stripped losslessly
                         (EXIF/XMP/comments dropped, ICC colour profile kept) unless they need
                         rotating, in which case they're re-encoded at quality 95.
  web/<slug>.jpg         1600px on the long edge, for the photo page.
  thumb/<slug>.jpg       480px on the long edge, for grids.

Catalog: a new photo gets an entry with its photographer, --source/--taken if given, and empty
Title/Caption/Alt/MissionRef to fill in. A photo whose slug is already in the album replaces its
renditions and keeps everything a person wrote in the entry; a slug already in another album is
an error (move the entry first). Every processed photo is deleted from the ingest folder once its
album's catalog is saved (--keep to leave them), and emptied photographer folders are removed, so
whatever is left in the ingest folder afterwards needs attention. Only Pillow is needed.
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
JUNK_FILES = {".ds_store", "thumbs.db", "desktop.ini"}  # removed quietly
REPO_ROOT = Path(__file__).resolve().parents[4]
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


def load_json(path: Path):
    return json.loads(path.read_text(encoding="utf-8"))


def write_json(path: Path, value) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--ingest", type=Path, default=REPO_ROOT.parent / "5coy-media" / "Photos" / "ingest",
                    help="new photos as <album>/<photographer-ref>/<file> (default ../5coy-media/Photos/ingest)")
    ap.add_argument("--out", type=Path, default=REPO_ROOT.parent / "5coy-media" / "Photos",
                    help="where renditions go, as <album>/{original,web,thumb}/ (default ../5coy-media/Photos)")
    ap.add_argument("--wwwroot", type=Path, default=REPO_ROOT / "web" / "wwwroot",
                    help="the site's web/wwwroot (default web/wwwroot)")
    ap.add_argument("--photographer", help="PhotographerRef for photos straight in <album>/ (must be in photographers.json)")
    ap.add_argument("--source", help='Source for new entries, e.g. "Joel\'s collection" or "Facebook group"')
    ap.add_argument("--taken", help="Taken for new entries (yyyy, yyyy-mm or yyyy-mm-dd)")
    ap.add_argument("--taken-from-exif", action="store_true",
                    help="use the camera's date for new entries (wrong for scans, which carry the scan date)")
    ap.add_argument("--keep", action="store_true", help="leave processed photos in the ingest folder")
    args = ap.parse_args()

    if args.taken and not TAKEN_RE.match(args.taken):
        ap.error("--taken must be yyyy, yyyy-mm or yyyy-mm-dd")
    if not args.ingest.is_dir():
        ap.error(f"ingest folder {args.ingest} doesn't exist (create it, or pass --ingest)")
    if args.ingest.resolve() == args.out.resolve() or args.out.resolve() in args.ingest.resolve().parents and \
            args.ingest.resolve().relative_to(args.out.resolve()).parts[0] in {"original", "web", "thumb"}:
        ap.error("--ingest can't be one of the rendition folders")

    albums = load_json(args.wwwroot / "data/photos.json")
    photographers = {p["Reference"] for p in load_json(args.wwwroot / "data/photos/photographers.json")}
    if args.photographer and args.photographer not in photographers:
        ap.error(f"photographer '{args.photographer}' isn't in data/photos/photographers.json - add them first")
    if args.ingest.name in {a["Reference"] for a in albums}:
        ap.error(f"--ingest {args.ingest} is named like an album: point it at the folder holding the album folders")

    catalogs = {}
    for album in albums:
        if album.get("Data"):
            path = args.wwwroot / album["Data"].lstrip("/")
            catalogs[album["Reference"]] = (path, load_json(path) if path.exists() else [])
    album_of = {e.get("Reference"): ref for ref, (_, cat) in catalogs.items() for e in cat}

    for item in sorted(args.ingest.iterdir()):
        if item.is_dir() and item.name not in catalogs:
            print(f"WARN  {item}: not an album with a Data file in data/photos.json - left as is")
        elif item.is_file() and item.name.lower() in JUNK_FILES:
            if not args.keep:
                item.unlink()
        elif item.is_file():
            print(f"WARN  {item}: photos go in <album>/<photographer-ref>/ - left as is")

    built = added = replaced = problems = 0
    for ref, (data_path, catalog) in catalogs.items():
        folder = args.ingest / ref
        if not folder.is_dir():
            continue
        by_ref = {e.get("Reference"): e for e in catalog}
        seen_slugs: dict[str, Path] = {}
        done: list[Path] = []

        for src in sorted(p for p in folder.rglob("*") if p.is_file()):
            ext = src.suffix.lower()
            if src.name.lower() in JUNK_FILES:
                done.append(src)
                continue
            if ext in SKIPPED_EXTS:
                print(f"ERROR {src}: HEIC isn't supported - export it as JPEG and re-ingest")
                problems += 1
                continue
            if ext not in IMAGE_EXTS:
                print(f"ERROR {src}: not a photo this script reads ({', '.join(sorted(IMAGE_EXTS))})")
                problems += 1
                continue

            rel = src.relative_to(folder).parts
            if len(rel) > 1:
                photographer = rel[0] if rel[0] in photographers else None
                if photographer is None:
                    print(f"ERROR {src}: '{rel[0]}' isn't a photographer in photographers.json - add them, then re-run")
                    problems += 1
                    continue
            else:
                photographer = args.photographer
                if photographer is None:
                    print(f"ERROR {src}: no photographer - put it in {ref}/<photographer-ref>/ or pass --photographer")
                    problems += 1
                    continue

            slug = slugify(src.stem)
            if slug in seen_slugs:
                print(f"ERROR {src}: same name as {seen_slugs[slug]} once slugged ('{slug}') - rename one")
                problems += 1
                continue
            if album_of.get(slug, ref) != ref:
                print(f"ERROR {src}: '{slug}' is already in the '{album_of[slug]}' album - rename it, or move that entry first")
                problems += 1
                continue
            seen_slugs[slug] = src

            file_name = f"{slug}.jpg"
            orig_name = f"{slug}{original_ext(src)}"
            base = args.out / ref
            try:
                with Image.open(src) as img:
                    img.load()
                    rgb = ImageOps.exif_transpose(img).convert("RGB")
                    entry = by_ref.get(slug)
                    if entry and entry.get("Original") and entry["Original"] != orig_name:
                        stale = base / "original" / entry["Original"]
                        if stale.exists():
                            stale.unlink()  # replaced by a different format
                    save_original(src, img, base / "original" / orig_name)
                    width, height = save_rendition(rgb, WEB_EDGE, base / "web" / file_name, 82)
                    save_rendition(rgb, THUMB_EDGE, base / "thumb" / file_name, 75)
                    taken = exif_taken(img) if args.taken_from_exif else None
            except Exception as ex:  # a bad file shouldn't stop the batch; it stays in the ingest folder
                print(f"ERROR {src}: {ex}")
                problems += 1
                continue
            built += 1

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
                album_of[slug] = ref
                added += 1
            else:
                entry.update({"File": file_name, "Original": orig_name, "Width": width, "Height": height})
                if not entry.get("PhotographerRef"):
                    entry["PhotographerRef"] = photographer
                replaced += 1
            done.append(src)

        write_json(data_path, catalog)

        # Only now the catalog is saved: clear what was processed out of the ingest folder.
        if not args.keep:
            for src in done:
                src.unlink()
            for d in sorted((p for p in folder.rglob("*") if p.is_dir()), key=lambda p: len(p.parts), reverse=True):
                if not any(d.iterdir()):
                    d.rmdir()

    no_rendition, no_photographer = [], []
    for ref, (_, catalog) in catalogs.items():
        for e in catalog:
            if e.get("File") and not (args.out / ref / "web" / e["File"]).exists():
                no_rendition.append(f"{ref}/{e.get('Reference')}")
            if not e.get("PhotographerRef") or e.get("PhotographerRef") not in photographers:
                no_photographer.append(f"{ref}/{e.get('Reference')}")
    if no_rendition:
        print(f"WARN  {len(no_rendition)} catalog entr{'y has' if len(no_rendition) == 1 else 'ies have'} no web rendition in {args.out}, e.g. {', '.join(no_rendition[:3])}")
    if no_photographer:
        print(f"WARN  {len(no_photographer)} photo(s) have no known photographer, so won't show on the site, e.g. {', '.join(no_photographer[:3])}")

    print(f"{built} photo(s) processed ({added} new, {replaced} replaced) -> {args.out}")
    if added:
        print("Fill in Title, Caption (character names only), Alt and MissionRef for the new entries.")
    if problems:
        print(f"{problems} photo(s) couldn't be processed and are still in {args.ingest}")
    elif not args.keep:
        print(f"{args.ingest} is clear.")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
