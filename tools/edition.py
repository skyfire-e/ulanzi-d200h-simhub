"""Verify the shipped preset and reject cross-edition binaries before packaging."""
import json
from pathlib import Path, PureWindowsPath
import re

ROOT = Path(__file__).resolve().parents[1]
PROGRAMS = ("iRacingUI.exe", "irSidekickLivery.exe", "garage61-launcher.exe",
            "PimaxClient.exe", "sc-tuner.exe", "SimHubWPF.exe")


def require(ok, message):
    if not ok:
        raise ValueError(message)


def verify_layout(edition, raw):
    require(edition in ("Personal", "Public"), "Unknown build edition")
    preset = json.loads(raw)
    steps = [step for page in preset["pages"] for key in page["keys"]
             for step in key.get("steps", [])]
    apps = [s for s in steps if s["kind"] == "app"]
    require(len(apps) == len(PROGRAMS), "Unexpected number of built-in applications")
    require(preset["format"] == 3 and preset.get("racingKeysMigrated") is True,
            "Check racing shortcut format")
    first = preset["pages"][0]
    require(first["id"] == "9NGutX_tJGkwURnK" and first["profile"] == "Vovania", "Check racing page")
    timings = {4: ("Alt+Ctrl+U", "holdWhilePressed", True), 12: ("Ctrl+Alt+M", "pressMs", 20)}
    for index, (chord, field, value) in timings.items():
        key = first["keys"][index]
        require(key["steps"] == [{"kind": "keys", "value": chord, field: value}]
                and type(key["steps"][0][field]) is type(value) and not key.get("confirm"),
                "Check racing shortcut timing")
    for step in steps:
        fields = {"kind", "value", "badge"}
        if step["kind"] == "app" and edition == "Public":
            fields.add("suggestedExe")
        for index, (_, field, _) in timings.items():
            if step is first["keys"][index]["steps"][0]:
                fields.add(field)
        require(step["kind"] in {"keys", "app", "wait", "page"} and set(step) <= fields,
                "Check bundled actions and arguments")
    if edition == "Public":
        require(all(s["value"] == "" for s in apps), "Public launch steps must have empty paths")
        require(tuple(s.get("suggestedExe") for s in apps) == PROGRAMS,
                "Public hints must match the expected filenames only")

        def walk(data):
            if isinstance(data, dict):
                for key, value in data.items():
                    if key not in {"icon", "badge"}:
                        walk(value)
            elif isinstance(data, list):
                for value in data:
                    walk(value)
            elif isinstance(data, str):
                require(not re.search(r"[a-zA-Z]:[\\/]|%[^%]+%|\\\\|://|/Users/|/home/", data),
                        "Private path or link in public preset")
        walk(preset)
    else:
        require(tuple(PureWindowsPath(s["value"]).name for s in apps) == PROGRAMS,
                "Unexpected launch order")
        require(all(PureWindowsPath(s["value"]).is_absolute() or
                    s["value"].startswith("%APPDATA%/") for s in apps),
                "Personal build requires configured application paths")


def verify_image(raw, dll, exe=None):
    require(dll.count(raw) == 1, "Rebuild the DLL with this edition's preset")
    if exe is not None:
        require(exe.count(raw) == 2 and exe.count(dll) == 1,
                "Rebuild Setup with this edition's DLL and preset")


def verify(stage="source"):
    marker = re.findall(r'const string Edition = "(Public|Personal)";',
                        (ROOT / "core/Model.cs").read_text(encoding="utf-8"))
    require(len(marker) == 1, "Missing or ambiguous edition marker")
    raw = (ROOT / "assets/Vovania.json").read_bytes()
    verify_layout(marker[0], raw)
    if stage in ("setup", "package"):
        dll = (ROOT / "build/Vovania.D200H.dll").read_bytes()
        exe = (ROOT / "build/D200H-SimHub-Setup.exe").read_bytes() if stage == "package" else None
        verify_image(raw, dll, exe)
    return marker[0]


if __name__ == "__main__":
    print(verify("package"), "layout and both embedded presets verified.")
