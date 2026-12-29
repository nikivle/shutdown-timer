"""Test a built zipapp. All power actions are replaced with a recorder."""
import os
import runpy
import sys
import tempfile
import time
import unittest
from datetime import datetime
from pathlib import Path
from unittest.mock import patch

package = Path(sys.argv.pop(1)).resolve()
sys.path.insert(0, str(package))
sys.argv[0] = str(package)
sandbox = tempfile.TemporaryDirectory()
os.environ["XDG_CONFIG_HOME"] = sandbox.name
ui = runpy.run_path(str(package))
import timer_core as core
from PyQt6.QtWidgets import QApplication
from PyQt6.QtGui import QIcon, QPixmap

app = QApplication([])
pixmap = QPixmap()
assert pixmap.loadFromData(ui["resource"]("mark.png"))
app.setWindowIcon(QIcon(pixmap))


class CoreTests(unittest.TestCase):
    def test_clock_rollover(self):
        now = datetime(2025, 1, 5, 23, 59, 50).timestamp()
        self.assertEqual(core.next_time(now, 0, 1), (now + 10, "2025-01-06"))
        self.assertEqual(core.next_time(now, 0, 1, "2025-01-06")[1], "2025-01-13")
        self.assertEqual(core.next_time(now + 10, 0)[1], "2025-01-07")
        with self.assertRaises(ValueError):
            core.next_time(now, 60, 0)

    def test_daylight_saving(self):
        try:
            with patch.dict(os.environ, TZ="Europe/Berlin"):
                time.tzset()
                spring = datetime(2026, 3, 29, 0).timestamp()
                self.assertEqual(core.next_time(spring, 150)[1], "2026-03-30")
                fall = datetime(2026, 10, 25, 0).timestamp()
                first, day = core.next_time(fall, 150)
                self.assertEqual(core.next_time(first, 150), (first + 3600, day))
                self.assertNotEqual(core.next_time(first, 150, skip=day)[1], day)
        finally:
            time.tzset()

    def test_consecutive_skips(self):
        now = datetime(2025, 1, 5, 23, 59).timestamp()
        skip = ""
        for day in (6, 13, 20, 27):
            _, skip = core.next_time(now, 0, 1, skip)
            self.assertEqual(skip, f"2025-01-{day:02}")

    def test_commands(self):
        self.assertEqual([core.command(a)[-1] for a in core.ACTIONS[:-1]],
                         ["poweroff", "reboot", "suspend", "hibernate"])
        self.assertEqual(core.command("Lock")[1:], ["lock-session", "auto"])
        for action in core.ACTIONS:
            cmd = core.command(action)
            self.assertEqual("-i" in cmd, action in ("Shutdown", "Restart"))
            self.assertNotIn("--force", cmd)

    def test_lead_and_delay(self):
        timer = core.Timer("Shutdown", 0, 610)
        self.assertEqual(timer.tick(10, False, 600), "wait")
        self.assertEqual(timer.tick(10, True, 600), "warn")
        self.assertEqual(timer.tick(11, True, 600), "wait")
        self.assertTrue(timer.extend(5, 590, 600))
        self.assertEqual(timer.tick(591, True, 600), "wait")
        self.assertEqual(timer.tick(850, True, 600), "warn")
        self.assertEqual(timer.tick(911, True, 600), "fire")
        self.assertEqual(timer.percent(1000), 100)
        self.assertFalse(timer.extend(30, 911, 600))
        timer.day = "2025-01-06"
        self.assertEqual(timer.tick(940, True, 600), "missed")

    def test_releases(self):
        base = "https://github.com/nikivle/shutdown-timer/releases/tag/v1.10.4"
        self.assertEqual(core.release_version(base), (1, 10, 4))
        for url in (base + "-beta", base.replace("nikivle", "unknown"), ""):
            with self.assertRaises(ValueError):
                core.release_version(url)

    def test_invalid_plan(self):
        core.save({"plan": {"minute": -1}})
        with self.assertRaises(ValueError):
            core.load()
        core.STATE.unlink()
        self.assertIn('"/tmp/a %% b"', core.desktop_entry("/tmp/a % b"))
        with self.assertRaises(ValueError):
            core.desktop_entry("a\nb")


class InterfaceTests(unittest.TestCase):
    def setUp(self):
        for f in (core.STATE, core.AUTOSTART):
            f.unlink(missing_ok=True)
        self.calls = []
        self.w = ui["Window"](core.load(), self.calls.append)
        self.w.confirm = lambda _: True
        self.w.show()
        app.processEvents()

    def tearDown(self):
        self.w.cancel()
        self.w.close()
        self.w.deleteLater()
        app.processEvents()

    def test_languages(self):
        w = self.w
        self.assertEqual(w.languages.count(), 13)
        for i in range(13):
            w.languages.setCurrentIndex(i)
            self.assertEqual(len(w.t["Days"].split()), 7)
            for j in range(3):
                w.select(j)
                w.fill_menu()
                self.assertTrue(w.start.isEnabled())
            settings = ui["Settings"](w)
            settings.reset()
            settings.apply()
        self.assertEqual(core.load()["lang"], w.languages.currentData())

    def test_actions(self):
        w = self.w
        w.minutes.setValue(0)
        self.assertFalse(w.start.isEnabled())
        for i, action in enumerate(core.ACTIONS):
            w.action.setCurrentIndex(i)
            w.quick_start(0)
            self.assertAlmostEqual(w.timer.due - w.timer.start, 900)
            w.timer.due = time.time() - 1
            w.tick()
            w.tick()
            self.assertIsNone(w.timer)
        self.assertEqual(self.calls, list(core.ACTIONS))

    def test_warning(self):
        w = self.w
        w.select(1)
        w.preset(2)
        self.assertEqual(w.minute(), 0)
        w.begin()
        w.timer.due = time.time() + 25
        w.tick()
        self.assertTrue(w.alert.isVisible())
        old = w.timer.due
        w.alert.plus[1].click()
        self.assertIsNone(w.alert)
        self.assertEqual(w.timer.due, old + 900)
        w.timer.due = time.time() + 10
        w.warn.setChecked(False)
        w.tick()
        self.assertIsNone(w.alert)
        w.warn.setChecked(True)
        w.alert.stop.click()
        self.assertIsNone(w.timer)
        self.assertFalse(self.calls)

    def test_schedule(self):
        w = self.w
        w.select(2)
        for day in w.days:
            day.setChecked(False)
        w.refresh()
        self.assertFalse(w.start.isEnabled())
        w.days[0].click()
        w.begin()
        self.assertIn("--weekly", core.AUTOSTART.read_text())
        if Path("/usr/bin/sway").exists():
            self.assertTrue(core.SWAY_LINK.samefile(core.SWAY_PATH))
            self.assertIn("--weekly", core.SWAY_SERVICE.read_text())
        day = w.timer.day
        w.awake.click()
        w.warn.click()
        w.begin()
        self.assertNotEqual(day, w.timer.day)
        self.assertEqual(core.load()["plan"]["skip"], day)
        self.assertTrue(core.load()["plan"]["awake"])
        self.assertFalse(core.load()["plan"]["warn"])
        w.timer.due = time.time() - 31
        w.tick()
        self.assertFalse(self.calls)
        w.timer.due = time.time() - 1
        w.tick()
        self.assertEqual(len(self.calls), 1)
        w.cancel()
        self.assertFalse(core.AUTOSTART.exists())
        self.assertFalse(core.SWAY_LINK.is_symlink())
        self.assertFalse(core.SWAY_SERVICE.exists())
        self.assertFalse(core.SWAY_PATH.exists())
        self.assertFalse(core.load()["plan"])


if __name__ == "__main__":
    unittest.main()
