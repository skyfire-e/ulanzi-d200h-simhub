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
    require(preset["format"] == 3 and preset.get("racingKeysMigrated") is True
            and preset.get("fastTapsMigrated") is True,
            "Check racing shortcut format")
    first = preset["pages"][0]
    require(first["id"] == "9NGutX_tJGkwURnK" and first["profile"] == "Vovania", "Check racing page")
    exit_key = first["keys"][4]
    require(exit_key["steps"] == [{"kind": "keys", "value": "Alt+Ctrl+U", "holdWhilePressed": True}]
            and exit_key["steps"][0]["holdWhilePressed"] is True and not exit_key.get("confirm"),
            "Check exit timing")
    require(first["keys"][12]["steps"] == [{"kind": "keys", "value": "Ctrl+Alt+M", "pressMs": 20}],
            "Check Sorry timing")
    for page, count in zip(preset["pages"], (9, 12, 10), strict=True):
        taps = [key for key in page["keys"] if key is not exit_key
                and any(s["kind"] == "keys" for s in key.get("steps", []))]
        require(len(taps) == count, "Check shortcut count")
        for key in taps:
            step = key["steps"][0]
            require(len(key["steps"]) == 1 and not key.get("confirm")
                    and set(step) == {"kind", "value", "pressMs"}
                    and type(step["pressMs"]) is int and step["pressMs"] == 20,
                    "Check fast tap timing")
    for step in steps:
        fields = {"kind", "value", "badge"}
        if step["kind"] == "app" and edition == "Public":
            fields.add("suggestedExe")
        if step["kind"] == "keys":
            fields.add("holdWhilePressed" if step is exit_key["steps"][0] else "pressMs")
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
