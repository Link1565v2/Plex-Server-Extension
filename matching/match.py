"""Reads playlist files and finds their songs in Plex's library, for Plex Server Extension, with StormAmp's own code: parsers.py and
matcher.py beside this file are StormAmp's, unchanged (publish.ps1 puts them here). Nothing here talks to Plex.

    python match.py    a JSON request on stdin, the answer as JSON on stdout (UTF-8)
    {"do": "read",  "files": [path]}                    -> [{"file", "title", "type", "items"} or {"file", "error"}]
    {"do": "match", "files": [{"file", "type"}], "library": {"audio": [track], "video": [...], "photo": [...]}}
                                                        -> [{"file", "entries": [{"display", "path", "status", "method", "key", "candidates"}]}]
"""
import csv
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import parsers                          # noqa: E402
from matcher import Library             # noqa: E402

TYPES = {"movie": "video", "episode": "video", "clip": "video", "photo": "photo"}


def load(path):
    with open(path, "rb") as f:
        data = f.read()
    _, entries = parsers.parse_file(os.path.basename(path), data)
    kind = "audio"
    if not path.lower().endswith((".m3u", ".m3u8")):
        # (parsers.py leaves out what kind of thing each is, as StormAmp only has music)
        rows = csv.DictReader(parsers.decode(data).splitlines())
        first = next(rows, None) or {}
        kind = TYPES.get((first.get("metadata_type") or "").strip().lower(), "audio")
    return entries, kind


def read(files):
    out = []
    for p in files:
        try:
            entries, kind = load(p)
            out.append({"file": p, "title": parsers.parse_backup_filename(p)[1], "type": kind, "items": len(entries)})
        except Exception as e:          # noqa: BLE001  (one that can't be read doesn't stop the others)
            out.append({"file": p, "error": str(e) or repr(e)})
    return out


def match(files, library):
    libs, out = {}, []
    for f in files:
        kind = f["type"]
        if kind not in libs:
            libs[kind] = Library(library.get(kind) or [])
        entries = []
        for e in load(f["file"])[0]:
            r = libs[kind].match(e)
            status = r["status"]
            # (the likenesses are tuned for songs: for films and episodes only the same file is sure)
            if kind != "audio" and status == "high":
                status = "review"
            entries.append({"display": e["display"], "path": e["file"], "status": status, "method": r["method"], "key": r["ratingKey"],
                            "candidates": [c["ratingKey"] for c in r["candidates"]] or ([r["ratingKey"]] if r["ratingKey"] else [])})
        out.append({"file": f["file"], "entries": entries})
    return out


if __name__ == "__main__":
    ask = json.loads(sys.stdin.buffer.read().decode("utf-8"))
    answer = read(ask["files"]) if ask["do"] == "read" else match(ask["files"], ask["library"])
    sys.stdout.buffer.write(json.dumps(answer).encode("utf-8"))
