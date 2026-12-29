"""Scheduling and user settings for the Linux desktop client."""
import json
import os
import re
import sys
import tempfile
from dataclasses import dataclass
from datetime import date, datetime, timedelta
from pathlib import Path

ACTIONS = ("Shutdown", "Restart", "Sleep", "Hibernate", "Lock")
LEADS = (30, 60, 300, 600)
DEFAULTS = (15, 30, 60, 120)
CONFIG = Path(os.environ.get("XDG_CONFIG_HOME") or Path.home() / ".config")
STATE = CONFIG / "shutdown-timer" / "settings.json"
AUTOSTART = CONFIG / "autostart" / "shutdown-timer.desktop"
LATEST = "https://github.com/nikivle/shutdown-timer/releases/latest"


def release_version(url):
    m = re.fullmatch(re.escape(LATEST[:-6]) + r"tag/v(\d+)\.(\d+)\.(\d+)", url)
    if not m:
        raise ValueError("Unexpected release URL")
    return tuple(map(int, m.groups()))


def command(action):
    if action == "Lock":
        return ["/usr/bin/loginctl", "lock-session", "auto"]
    verb = {"Shutdown": "poweroff", "Restart": "reboot", "Sleep": "suspend",
            "Hibernate": "hibernate"}[action]
    # Let logind handle authorization and orderly shutdown. Never use --force.
    return ["/usr/bin/systemctl", "--no-ask-password"] + (
        ["-i"] if action in ("Shutdown", "Restart") else []) + [verb]


def next_time(now, minute, days=127, skip=""):
    """Return a Unix timestamp and its original local date, including DST folds."""
    if not (0 <= minute < 1440 and 0 < days <= 127):
        raise ValueError("Invalid days or time")
    today = datetime.fromtimestamp(now).date()
    for i in range(22):
        day = today + timedelta(days=i)
        if not (days & (1 << day.weekday())) or day.isoformat() == skip:
            continue
        wall = datetime.combine(day, datetime.min.time()) + timedelta(minutes=minute)
        for stamp in sorted({wall.replace(fold=fold).timestamp() for fold in (0, 1)}):
            if stamp > now and datetime.fromtimestamp(stamp) == wall:
                return stamp, day.isoformat()
    raise ValueError("No valid local time")


@dataclass
class Timer:
    action: str
    start: float
    due: float
    day: str = ""
    warned: bool = False
    shorter: bool = False

    def extend(self, minutes, now, lead):
        if now >= self.due or minutes not in (5, 15, 30):
            return False
        self.due += 60 * minutes
        self.warned = False
        self.shorter = self.due - now <= lead
        return True

    def tick(self, now, warn, lead):
        remaining = self.due - now
        if remaining <= 0:
            return "missed" if self.day and remaining <= -30 else "fire"
        if warn and not self.warned and remaining <= (60 if self.shorter else lead):
            self.warned = True
            return "warn"
        return "wait"

    def percent(self, now):
        return min(100, max(0, int(100 * (now - self.start) / max(1, self.due - self.start))))


def load():
    try:
        data = json.loads(STATE.read_text(encoding="utf-8"))
    except FileNotFoundError:
        data = {}
    if not isinstance(data, dict):
        raise ValueError(str(STATE))
    presets = data.get("presets")
    if not (isinstance(presets, list) and len(presets) == 4 and
            all(type(n) is int and 1 <= n <= 1440 for n in presets)):
        data["presets"] = list(DEFAULTS)
    if data.get("lead") not in LEADS:
        data["lead"] = 60
    plan = data.get("plan")
    if plan is not None:
        if not (isinstance(plan, dict) and plan.get("action") in ACTIONS and
                type(plan.get("minute")) is int and 0 <= plan["minute"] < 1440 and
                type(plan.get("days")) is int and 1 <= plan["days"] <= 127 and
                type(plan.get("awake")) is bool and type(plan.get("warn")) is bool):
            raise ValueError(str(STATE))
        if plan.get("skip"):
            date.fromisoformat(plan["skip"])
    return data


def atomic_write(path, text):
    path.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    with tempfile.NamedTemporaryFile(dir=path.parent, mode="w", encoding="utf-8", delete=False) as f:
        try:
            f.write(text)
            f.flush()
            os.replace(f.name, path)
        finally:
            Path(f.name).unlink(missing_ok=True)


def desktop_entry(path):
    # The desktop entry parser unescapes backslashes before parsing Exec.
    if "\n" in path or "\r" in path:
        raise ValueError("Invalid executable path")
    escaped = "".join(("\\" + c if c in '"\x60$\\' else c) for c in path)
    escaped = escaped.replace("\\", "\\\\").replace("%", "%%")
    return ("[Desktop Entry]\nType=Application\nName=Shutdown Timer\n"
            'Exec=/usr/bin/python3 "' + escaped + '" --weekly\nTerminal=false\n')


def save(data):
    atomic_write(STATE, json.dumps(data, indent=2, ensure_ascii=False) + "\n")


def set_plan(data, plan):
    updated = dict(data, plan=plan)
    if plan:
        atomic_write(AUTOSTART, desktop_entry(str(Path(sys.argv[0]).resolve())))
        save(updated)
    else:
        save(updated)
        AUTOSTART.unlink(missing_ok=True)
    data.update(updated)
