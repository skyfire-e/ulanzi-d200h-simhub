"""Standard-library release checks. No devices, Windows programs or network."""
import json
from pathlib import PureWindowsPath
import unittest

from edition import ROOT, verify, verify_image, verify_layout


class EditionTests(unittest.TestCase):
    def setUp(self):
        self.preset = json.loads((ROOT / "assets/Vovania.json").read_bytes())
        self.apps = [s for page in self.preset["pages"] for key in page["keys"]
                     for s in key.get("steps", []) if s["kind"] == "app"]
        for app in self.apps:
            if app["value"]:
                app["suggestedExe"] = PureWindowsPath(app["value"]).name
                app["value"] = ""

    def raw(self):
        return json.dumps(self.preset).encode()

    def test_actual_build(self):
        self.assertIn(verify("package"), ("Public", "Personal"))
        verify_layout("Public", self.raw())

    def test_each_launch_must_be_path_free(self):
        self.assertEqual(len(self.apps), 6)
        for index, app in enumerate(self.apps):
            name = app["suggestedExe"]
            for prefix in ("D:/Library/", "%LOCALAPPDATA%/", "\\\\example\\share\\", "../"):
                with self.subTest(step=index, prefix=prefix):
                    app["value"] = prefix + name
                    with self.assertRaisesRegex(ValueError, "empty paths"):
                        verify_layout("Public", self.raw())
                    app["value"] = ""
                    app["suggestedExe"] = prefix + name
                    with self.assertRaisesRegex(ValueError, "filenames only"):
                        verify_layout("Public", self.raw())
                    app["suggestedExe"] = name

    def test_arguments_and_other_fields(self):
        self.apps[2]["args"] = "--profile=local"
        with self.assertRaisesRegex(ValueError, "arguments"):
            verify_layout("Public", self.raw())
        del self.apps[2]["args"]
        self.preset["pages"][2]["name"] = "D:/Library/local"
        with self.assertRaisesRegex(ValueError, "Private path"):
            verify_layout("Public", self.raw())

    def test_shortcut_modes(self):
        for slot, field, value in [(4, "holdWhilePressed", False), (4, "holdWhilePressed", 1),
                                    (4, "pressMs", 70), (12, "pressMs", 70), (12, "value", "X")]:
            step = self.preset["pages"][0]["keys"][slot]["steps"][0]
            before = step.copy()
            with self.subTest(slot=slot, field=field):
                step[field] = value
                with self.assertRaisesRegex(ValueError, "timing"):
                    verify_layout("Public", self.raw())
                step.clear()
                step.update(before)
        self.apps[0]["pressMs"] = 20
        with self.assertRaisesRegex(ValueError, "actions"):
            verify_layout("Public", self.raw())

    def test_all_ordinary_shortcuts_use_fast_taps(self):
        count = 0
        for page in self.preset["pages"]:
            for index, key in enumerate(page["keys"]):
                for step in key.get("steps", []):
                    if step["kind"] != "keys" or step.get("holdWhilePressed"):
                        continue
                    count += 1
                    with self.subTest(page=page["name"], button=index + 1):
                        self.assertEqual(step.pop("pressMs"), 20)
                        with self.assertRaisesRegex(ValueError, "timing"):
                            verify_layout("Public", self.raw())
                        step["pressMs"] = 70
                        with self.assertRaisesRegex(ValueError, "timing"):
                            verify_layout("Public", self.raw())
                        step["pressMs"] = 20
        self.assertEqual(count, 31)

    def test_mixed_installers(self):
        a, b = b"preset-a", b"preset-b"
        dll = b"dll" + a
        verify_image(a, dll, b"exe" + a + dll)
        with self.assertRaisesRegex(ValueError, "Rebuild the DLL"):
            verify_image(b, dll)
        with self.assertRaisesRegex(ValueError, "Rebuild Setup"):
            verify_image(a, dll, b"exe" + b + dll)
        with self.assertRaisesRegex(ValueError, "Rebuild Setup"):
            verify_image(a, dll, b"exe" + a + b"other-plugin" + a)


if __name__ == "__main__":
    unittest.main(verbosity=2)
