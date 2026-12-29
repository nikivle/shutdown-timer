"""Shutdown Timer for Linux. No service, root access or network access at startup."""
import configparser
import math
import os
import sys
import time
import zipfile
from datetime import datetime
from pathlib import Path

from timer_core import (ACTIONS, DEFAULTS, LEADS, LATEST, Timer, command, load,
                        next_time, release_version, save, set_plan)


def resource(name):
    if zipfile.is_zipfile(sys.argv[0]):
        with zipfile.ZipFile(sys.argv[0]) as archive:
            return archive.read(name)
    path = Path(__file__).resolve().parent
    if name in ("languages.txt", "mark.png"):
        path = path.parent / "src"
    return (path / name).read_bytes()


VERSION = resource("VERSION").decode().strip()
if __name__ == "__main__" and "--version" in sys.argv:
    print("Shutdown Timer", VERSION)
    raise SystemExit

from PyQt6.QtCore import (QLocale, QLockFile, QProcess, QSize,
                          QStandardPaths, Qt, QTimer, QUrl)
from PyQt6.QtGui import QDesktopServices, QIcon, QPixmap
from PyQt6.QtNetwork import (QLocalServer, QLocalSocket, QNetworkAccessManager,
                             QNetworkRequest)
from PyQt6.QtWidgets import (QApplication, QCheckBox, QComboBox, QDialog, QHBoxLayout,
                             QLabel, QMenu, QMessageBox, QProgressBar, QPushButton,
                             QSizePolicy, QSpinBox, QSystemTrayIcon, QTimeEdit,
                             QVBoxLayout, QWidget)

LANG = configparser.ConfigParser(interpolation=None)
LANG.read_string(resource("languages.txt").decode("utf-8-sig"))
for row in resource("messages.txt").decode().splitlines():
    code, *items = row.split("|")
    for key, value in zip(("Note", "Tray", "Minimize", "ConfirmStart", "WeeklyHint",
                           "Denied", "LocalNote", "Permissions", "Policy"), items, strict=True):
        LANG[code][key] = value

STYLE = """
QWidget {font-size: 10.5pt;}
QWidget#main,QDialog {background: @bg; color: @ink;}
QLabel {color: @ink; background: transparent;}
QCheckBox {spacing: 8px;}
QSpinBox, QTimeEdit, QComboBox {padding: 5px; min-height: 23px;}
QPushButton, QComboBox#action {
 color: @ink; background: @field; border: 1px solid @edge; border-radius: 6px;
 padding: 6px 8px; min-height: 19px;}
QPushButton:hover, QComboBox:hover {background: @tint; border-color: @accent;}
QPushButton:checked, QPushButton:focus {color: @accent; background: @tint; border-color: @accent;}
QPushButton#primary {color: white; border-color: #205bc1; background: #205bc1; font-weight: 600;}
QPushButton#primary:hover {background: #174b9f;}
QPushButton:disabled, QPushButton#primary:disabled {background: @field; color: @muted; border-color: @edge;}
QPushButton:checked:disabled {background: @tint; color: @accent;}
QComboBox#action {font-size: 14pt; font-weight: 600; border: 0; background: transparent;}
QComboBox#action:hover {background: @tint;}
QPushButton#gear {font-size: 16pt; border: 0;}
QLabel#preview {font-size: 14pt; font-weight: 600; color:@accent;}
QSpinBox#time, QTimeEdit {font-size: 14pt; font-weight: 600;}
QLabel#info {color: @muted; font-size: 10pt;}
QProgressBar {border: 0; background: @edge; max-height: 4px; min-height: 4px;}
QProgressBar::chunk {background: @accent;}
"""


def theme():
    night = QApplication.palette().window().color().lightness() < 128
    colors = ("#1b202b", "#eef3fc", "#2a3140", "#4d5b70", "#88bcff", "#253c5e", "#bac6db") if night else (
        "#ffffff", "#15253f", "#ffffff", "#cad5e5", "#1955bb", "#e8f1ff", "#4a5c75")
    result = STYLE
    for key, color in zip(("bg", "ink", "field", "edge", "accent", "tint", "muted"), colors):
        result = result.replace("@" + key, color)
    return result


def row(layout, *controls):
    line = QHBoxLayout()
    layout.addLayout(line)
    for w in controls:
        line.addWidget(w)
    return line


def button(fn, text=""):
    b = QPushButton(text)
    b.clicked.connect(lambda: fn())
    b.setSizePolicy(QSizePolicy.Policy.Expanding, QSizePolicy.Policy.Fixed)
    return b


def spin(lo, hi, value):
    field = QSpinBox()
    field.setRange(lo, hi)
    field.setValue(value)
    field.setAlignment(Qt.AlignmentFlag.AlignCenter)
    return field


def info():
    label = QLabel()
    label.setWordWrap(True)
    label.setObjectName("info")
    label.setTextFormat(Qt.TextFormat.PlainText)
    label.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Preferred)
    return label


def pads(box):
    box.setContentsMargins(22, 16, 22, 18)
    box.setSpacing(10)


class Settings(QDialog):
    def __init__(self, parent):
        super().__init__(parent)
        self.owner = parent
        t = parent.t
        self.setWindowTitle(t["Settings"])
        box = QVBoxLayout(self)
        pads(box)
        box.addWidget(QLabel(t["Lead"]))
        self.lead = QComboBox()
        self.lead.addItems([parent.lead_text(n) for n in LEADS])
        box.addWidget(self.lead)
        box.addWidget(QLabel(t["Presets"]))
        self.fields = [spin(1, 1440, n) for n in parent.data["presets"]]
        row(box, *self.fields)
        self.lead.setCurrentIndex(LEADS.index(parent.data["lead"]))
        self.check = button(self.lookup, t["Check"])
        self.result = QLabel("GitHub  ·  v" + VERSION)
        self.result.setWordWrap(True)
        self.result.setAlignment(Qt.AlignmentFlag.AlignCenter)
        self.result.linkActivated.connect(lambda: QDesktopServices.openUrl(QUrl(LATEST)))
        box.addWidget(self.check)
        box.addWidget(self.result)
        if Path("/usr/share/shutdown-timer/inhibitors").is_file():
            box.addWidget(button(self.permissions, t["Permissions"]))
        apply = button(self.apply, t["Save"])
        apply.setObjectName("primary")
        row(box, button(self.reset, t["Reset"]), apply)
        self.resize(425, self.sizeHint().height())

    def permissions(self):
        t = self.owner.t
        box = QMessageBox(self)
        box.setWindowTitle(t["Permissions"])
        box.setTextFormat(Qt.TextFormat.PlainText)
        box.setText(t["Policy"])
        cmd = 'sudo /usr/share/shutdown-timer/inhibitors '
        box.setInformativeText(cmd + 'enable "$USER"\n\n' + cmd + 'disable "$USER"')
        box.setTextInteractionFlags(Qt.TextInteractionFlag.TextSelectableByMouse |
                                    Qt.TextInteractionFlag.TextSelectableByKeyboard)
        box.exec()

    def reset(self):
        for f, n in zip(self.fields, DEFAULTS):
            f.setValue(n)
        self.lead.setCurrentIndex(1)

    def apply(self):
        lead = LEADS[self.lead.currentIndex()]
        changed = lead != self.owner.data["lead"]
        if self.owner.store(presets=[f.value() for f in self.fields], lead=lead):
            if changed and self.owner.timer:
                self.owner.close_alert()
                self.owner.timer.warned = self.owner.timer.shorter = False
            self.accept()
            self.owner.refresh()
            self.owner.tick()

    def lookup(self):
        self.check.setEnabled(False)
        self.result.setText("…")
        self.network = QNetworkAccessManager(self)
        req = QNetworkRequest(QUrl(LATEST))
        req.setTransferTimeout(9000)
        req.setAttribute(QNetworkRequest.Attribute.RedirectPolicyAttribute,
                         QNetworkRequest.RedirectPolicy.ManualRedirectPolicy)
        reply = self.network.head(req)
        reply.finished.connect(self.checked)

    def checked(self):
        t = self.owner.t
        reply = self.sender()
        self.check.setEnabled(True)
        try:
            target = reply.attribute(QNetworkRequest.Attribute.RedirectionTargetAttribute)
            version = release_version(target.toString() if target else "")
            if version > tuple(map(int, VERSION.split("."))):
                self.result.setText('<a href="latest">' + t["New"] + " · v" +
                                    ".".join(map(str, version)) + "</a>")
            else:
                self.result.setText(t["Current"])
        except (TypeError, ValueError):
            self.result.setText(t["Offline"])
        reply.deleteLater()


class Alert(QDialog):
    def __init__(self, parent):
        # A top-level warning must also be visible when the main window is hidden.
        super().__init__()
        self.setStyleSheet(parent.styleSheet())
        self.setWindowFlag(Qt.WindowType.WindowStaysOnTopHint)
        self.setWindowIcon(parent.windowIcon())
        box = QVBoxLayout(self)
        pads(box)
        self.title = QLabel()
        self.title.setObjectName("preview")
        self.note = info()
        for label in (self.title, self.note):
            label.setAlignment(Qt.AlignmentFlag.AlignCenter)
            box.addWidget(label)
        self.plus = [button(lambda n=n: parent.extend(n)) for n in (5, 15, 30)]
        row(box, *self.plus)
        self.stop = button(parent.cancel_or_skip)
        self.stop.setObjectName("primary")
        box.addWidget(self.stop)
        self.localize(parent)
        self.resize(440, self.sizeHint().height() + 16)

    def localize(self, parent):
        t = parent.t
        self.setWindowTitle(t["App"])
        self.note.setText(parent.note.text())
        self.stop.setText(t["Skip" if parent.plan else "Cancel"])
        for b, n in zip(self.plus, (5, 15, 30)):
            b.setText("+" + parent.interval(n))


class Window(QWidget):
    def __init__(self, data, runner=None):
        super().__init__()
        self.data = data
        self.runner = runner
        self.timer = self.alert = self.inhibitor = self.job = self.tray = None
        self.busy = self.loading = False
        self.mode = 0
        self.preview = None
        self.unavailable = set()
        self.last_minute = None
        self.setObjectName("main")
        self.setStyleSheet(theme())
        self.setWindowIcon(QApplication.windowIcon())
        box = QVBoxLayout(self)
        pads(box)
        logo = QLabel()
        logo.setPixmap(self.windowIcon().pixmap(QSize(35, 35), self.devicePixelRatioF()))
        self.action = QComboBox()
        self.action.setObjectName("action")
        self.gear = button(self.preferences, "⚙")
        self.gear.setFixedWidth(44)
        row(box, logo, self.action, self.gear).setStretch(1, 1)
        self.modes = [button(lambda i=i: self.select(i)) for i in range(3)]
        for item in self.modes:
            item.setCheckable(True)
        row(box, *self.modes)
        self.hours, self.minutes = spin(0, 999, 0), spin(0, 59, 30)
        self.h, self.m = QLabel(), QLabel()
        for f in (self.hours, self.minutes):
            f.setObjectName("time")
            f.valueChanged.connect(self.refresh)
        self.clock = QTimeEdit()
        self.clock.setDisplayFormat("HH:mm")
        self.clock.setTime(self.clock.time().fromString("23:00", "HH:mm"))
        self.clock.timeChanged.connect(self.refresh)
        self.local = QLabel()
        self.fields = [self.hours, self.h, self.minutes, self.m, self.clock, self.local]
        line = row(box, *self.fields)
        for i in (0, 2, 4):
            line.setStretch(i, 2)
        line.addStretch(1)
        self.quick = [button(lambda i=i: self.preset(i)) for i in range(4)]
        self.days = [QPushButton() for _ in range(7)]
        for i, b in enumerate(self.days):
            b.setCheckable(True)
            b.setChecked(i < 5)
            b.clicked.connect(self.refresh)
            b.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Fixed)
        line = row(box, *self.quick, *self.days)
        line.setSpacing(5)
        self.when = QLabel()
        self.when.setObjectName("preview")
        self.progress = QProgressBar()
        self.progress.setTextVisible(False)
        self.progress.hide()
        self.warn, self.awake = QCheckBox(), QCheckBox()
        self.warn.setChecked(True)
        self.note, self.status = info(), info()
        for w in (self.note, self.status):
            w.setMinimumHeight(42)
        for w in (self.when, self.progress, self.warn, self.awake, self.note):
            box.addWidget(w)
        self.start = button(self.begin)
        self.start.setObjectName("primary")
        self.stop = button(self.cancel)
        self.start.setMinimumHeight(30)
        self.stop.setMinimumHeight(30)
        row(box, self.start, self.stop)
        box.addWidget(self.status)
        box.addStretch()
        self.languages = QComboBox()
        for code in LANG.sections():
            self.languages.addItem(LANG[code]["Name"], code)
        loc = data.get("lang") or QLocale.system().name().split("_")[0]
        self.languages.setCurrentIndex(max(0, self.languages.findData(loc)))
        profile = QLabel('v' + VERSION + '  ·  <a href="https://github.com/nikivle">@nikivle</a>')
        profile.setOpenExternalLinks(True)
        row(box, self.languages, profile).insertStretch(1)
        self.translate()
        self.languages.currentIndexChanged.connect(self.change_language)
        self.action.currentIndexChanged.connect(self.refresh)
        self.warn.toggled.connect(self.options)
        self.awake.toggled.connect(self.options)
        self.watch = QTimer(self)
        self.watch.setInterval(500)
        self.watch.timeout.connect(self.tick)
        self.watch.start()
        self.setup_tray()
        if self.runner is None:
            QTimer.singleShot(0, self.check_sleep_modes)
        if self.plan:
            self.resume()
        else:
            self.refresh()
        self.resize(max(472, self.minimumSizeHint().width()), self.sizeHint().height())
        QApplication.instance().aboutToQuit.connect(self.release_inhibitor)

    @property
    def plan(self):
        return self.data.get("plan")

    def check_sleep_modes(self):
        # Ask logind asynchronously. A missing busctl must not disable a working mode.
        for action, method in (("Sleep", "CanSuspend"), ("Hibernate", "CanHibernate")):
            proc = QProcess(self)
            proc.finished.connect(lambda code, _, p=proc, a=action: self.capability(p, a, code))
            proc.start("/usr/bin/busctl", ["--timeout=3", "call", "org.freedesktop.login1",
                       "/org/freedesktop/login1", "org.freedesktop.login1.Manager", method])

    def capability(self, proc, action, code):
        result = bytes(proc.readAllStandardOutput()).strip()
        proc.deleteLater()
        if not code and result in (b's "na"', b's "no"'):
            self.unavailable.add(action)
            self.action.model().item(ACTIONS.index(action)).setEnabled(False)
            if ACTIONS[self.action.currentIndex()] == action:
                self.refresh()

    def translate(self):
        code = self.languages.currentData()
        QApplication.setLayoutDirection(Qt.LayoutDirection.RightToLeft if code in ("ar", "ur")
                                        else Qt.LayoutDirection.LeftToRight)
        self.t = t = LANG[code]
        self.setWindowTitle(t["App"])
        self.gear.setToolTip(t["Settings"])
        self.gear.setAccessibleName(t["Settings"])
        self.languages.setAccessibleName(t["Language"])
        self.action.setAccessibleName(t["Action"])
        old = self.action.currentIndex()
        self.action.blockSignals(True)
        self.action.clear()
        self.action.addItems([t[a] for a in ACTIONS])
        for action in self.unavailable:
            self.action.model().item(ACTIONS.index(action)).setEnabled(False)
        self.action.setCurrentIndex(max(old, 0))
        self.action.blockSignals(False)
        for w, key in zip(self.modes, ("Delay", "Exact", "Weekly")):
            w.setText(t[key])
        self.h.setText(t["H"])
        self.m.setText(t["M"])
        self.local.setText(t["Local"])
        self.hours.setAccessibleName(t["Hours"])
        self.minutes.setAccessibleName(t["Minutes"])
        for w, text in zip(self.days, t["Days"].split()):
            w.setText(text)
        self.refresh()
        if self.alert:
            self.alert.localize(self)
        if self.tray:
            self.tray.setToolTip(t["App"])
        self.tick()

    def change_language(self):
        self.translate()
        self.store(lang=self.languages.currentData())

    def store(self, **changes):
        updated = dict(self.data, **changes)
        try:
            save(updated)
        except OSError as err:
            self.error(str(err))
            return False
        self.data = updated
        return True

    def preferences(self):
        dialog = Settings(self)
        dialog.exec()
        dialog.deleteLater()

    def interval(self, n):
        return f'{n // 60} {self.t["H"]}' if n % 60 == 0 else f'{n} {self.t["M"]}'

    def lead_text(self, n):
        return self.t["HalfMinute"] if n == 30 else self.interval(n // 60)

    def select(self, mode):
        self.mode = mode
        self.refresh()

    def preset(self, i):
        if self.mode == 0:
            h, m = divmod(self.data["presets"][i], 60)
            self.hours.setValue(h)
            self.minutes.setValue(m)
        else:
            self.clock.setTime(self.clock.time().fromString(("22", "23", "00", "01")[i] + ":00", "HH:mm"))

    def mask(self):
        return sum(1 << i for i, b in enumerate(self.days) if b.isChecked())

    def minute(self):
        value = self.clock.time()
        return value.hour() * 60 + value.minute()

    def target(self, now):
        if not self.mode:
            n = self.hours.value() * 60 + self.minutes.value()
            return now + n * 60 if n else None
        days = self.mask() if self.mode == 2 else 127
        return next_time(now, self.minute(), days)[0] if days else None

    def date_text(self, stamp):
        dt = datetime.fromtimestamp(stamp)
        delta = (dt.date() - datetime.now().date()).days
        day = self.t["Today"] if delta == 0 else self.t["Tomorrow"] if delta == 1 else dt.strftime("%d.%m.%Y")
        return f"{day}  ·  {dt:%H:%M}"

    def refresh(self):
        if self.loading:
            return
        t = self.t
        editing = not (self.timer or self.busy)
        weekly = self.mode == 2
        for i, b in enumerate(self.modes):
            b.setChecked(i == self.mode)
        for i, w in enumerate(self.fields):
            w.setVisible((i < 4) == (self.mode == 0))
        for w in self.days:
            w.setVisible(weekly)
        for i, w in enumerate(self.quick):
            w.setVisible(not weekly)
            w.setText(self.interval(self.data["presets"][i]) if not self.mode else
                      ("22:00", "23:00", "00:00", "01:00")[i])
        for w in self.modes + self.days + self.quick + self.fields + [self.action]:
            w.setEnabled(editing)
        self.warn.setText(t["Warn"].format(self.lead_text(self.data["lead"])))
        self.awake.setEnabled(not self.busy)
        self.warn.setEnabled(not self.busy)
        self.awake.setText(t["Keep" if weekly else "Awake"])
        self.note.setText(t["Note" if self.action.currentIndex() < 2 else "LocalNote"])
        self.start.setText(t[("Skip" if self.plan else "Enable") if weekly else
                             ("Running" if self.timer else "Start")])
        self.stop.setText(t["Disable" if weekly else "Cancel"])
        self.stop.setEnabled(bool(self.timer) and not self.busy)
        self.progress.setVisible(bool(self.timer))
        now = time.time()
        self.last_minute = int(now / 60)
        self.preview = self.timer.due if self.timer else self.target(now)
        self.start.setEnabled(bool(self.preview) and not self.busy and (not self.timer or weekly))
        if not self.timer and ACTIONS[self.action.currentIndex()] in self.unavailable:
            self.start.setEnabled(False)
            self.note.setText(t["Denied"])
        if self.preview:
            self.when.setText(self.date_text(self.preview))
        else:
            self.when.setText(t["Choose" if weekly else "Minimum"])
        if self.timer:
            self.status.setText((t["Active"] if self.plan else self.date_text(self.timer.due)) +
                                "  ·  " + t["Tray" if self.has_tray() else "Minimize"])
        else:
            self.status.setText(t["WeeklyHint" if weekly else "Tray" if self.has_tray() else "Minimize"])

    def error(self, message):
        self.restore()
        self.status.setText(self.t["Error"] + " · " + message)
        self.status.setToolTip(message)

    def confirm(self, text):
        yes, no = QMessageBox.StandardButton.Yes, QMessageBox.StandardButton.No
        return QMessageBox.question(self, self.t["App"], text, yes | no, no) == yes

    def begin(self):
        if self.busy:
            return
        if self.timer:
            if self.plan:
                current = self.timer
                if self.confirm(self.t["ConfirmSkip"]) and current is self.timer:
                    self.skip()
            return
        now = time.time()
        due = self.target(now)
        if not due or (self.mode and due != self.preview):
            self.refresh()
            self.status.setText(self.t["Changed"])
            return
        action = ACTIONS[self.action.currentIndex()]
        if action in self.unavailable:
            self.error(self.t["Denied"])
            return
        if self.mode == 2:
            if not self.confirm(self.t[action] + " · " + self.date_text(due) + "\n\n" +
                                self.t["ConfirmStart"] + "\n\n" + self.note.text()):
                return
            if due <= time.time():
                self.refresh()
                self.status.setText(self.t["Changed"])
                return
            plan = dict(days=self.mask(), minute=self.minute(), warn=self.warn.isChecked(),
                        awake=self.awake.isChecked(), action=action)
            try:
                set_plan(self.data, plan)
            except OSError as err:
                self.error(str(err))
                return
            self.resume()
        else:
            self.timer = Timer(action, now, due)
            self.armed()

    def resume(self):
        p = self.plan
        self.loading = True
        self.mode = 2
        self.action.setCurrentIndex(ACTIONS.index(p["action"]))
        for i, w in enumerate(self.days):
            w.setChecked(bool(p["days"] & (1 << i)))
        hour, minute = divmod(p["minute"], 60)
        self.clock.setTime(self.clock.time().fromString(f"{hour:02}:{minute:02}", "HH:mm"))
        self.warn.setChecked(p["warn"])
        self.awake.setChecked(p["awake"])
        self.loading = False
        now = time.time()
        due, day = next_time(now, p["minute"], p["days"], p.get("skip", ""))
        self.timer = Timer(p["action"], now, due, day)
        self.armed()

    def armed(self):
        self.refresh()
        self.manage_inhibitor()
        self.tick()

    def skip(self):
        if not self.timer or not self.plan or self.busy:
            return
        if self.store(plan=dict(self.plan, skip=self.timer.day)):
            self.close_alert()
            self.resume()
            self.status.setText(self.t["Skipped"])

    def cancel_or_skip(self):
        if self.plan:
            self.skip()
        else:
            self.cancel()

    def cancel(self):
        if self.busy or not self.timer:
            return
        if self.plan:
            if not self.confirm(self.t["ConfirmOff"]):
                return
            try:
                set_plan(self.data, None)
            except OSError as err:
                self.error(str(err))
                return
        self.close_alert()
        self.timer = None
        self.release_inhibitor()
        self.refresh()
        self.status.setText(self.t["Off" if self.mode == 2 else "Cancelled"])
        if not self.isVisible() and not self.has_tray():
            self.restore()

    def extend(self, minutes):
        if self.timer and not self.busy and self.timer.extend(minutes, time.time(), self.data["lead"]):
            self.close_alert()
            self.refresh()
            self.tick()

    def options(self):
        if self.loading:
            return
        if self.plan:
            if not self.store(plan=dict(self.plan, warn=self.warn.isChecked(), awake=self.awake.isChecked())):
                self.loading = True
                self.warn.setChecked(self.plan["warn"])
                self.awake.setChecked(self.plan["awake"])
                self.loading = False
                return
        if not self.warn.isChecked():
            self.close_alert()
            if self.timer:
                self.timer.warned = False
        self.manage_inhibitor()
        self.tick()

    def manage_inhibitor(self):
        if not self.timer or not self.awake.isChecked():
            self.release_inhibitor()
        elif not self.inhibitor and self.runner is None:
            # cat exits on EOF even if the GUI is killed, releasing the logind lock.
            p = self.inhibitor = QProcess(self)
            p.finished.connect(lambda *_: self.inhibit_failed(p))
            p.errorOccurred.connect(lambda *_: self.inhibit_failed(p))
            p.start("/usr/bin/systemd-inhibit", ["--what=idle:sleep", "--who=Shutdown Timer",
                    "--why=Timer", "--mode=block", "/usr/bin/cat"])

    def inhibit_failed(self, p):
        if p is self.inhibitor:
            self.inhibitor = None
            self.awake.setChecked(False)
            self.error(self.t["SleepError"])
        elif self.busy and p.error() == QProcess.ProcessError.FailedToStart and not self.job:
            self.launch()
        p.deleteLater()

    def release_inhibitor(self):
        if self.inhibitor:
            p, self.inhibitor = self.inhibitor, None
            p.closeWriteChannel()

    def close_alert(self):
        if self.alert:
            self.alert.close()
            self.alert = None

    def tick(self):
        if self.busy:
            return
        now = time.time()
        if self.last_minute != int(now / 60):
            self.refresh()
        if not self.timer:
            return
        state = self.timer.tick(now, self.warn.isChecked(), self.data["lead"])
        if state in ("fire", "missed"):
            self.close_alert()
            if state == "missed":
                self.resume()
                return
            self.fire()
            return
        seconds = math.ceil(self.timer.due - now)
        label = f"{seconds // 60 % 60:02}:{seconds % 60:02}"
        if not self.plan:
            self.when.setText(f'{self.t["Remaining"]}  {seconds // 3600:02}:{label}')
        self.progress.setValue(self.timer.percent(now))
        if state == "warn":
            self.alert = Alert(self)
            self.alert.setAttribute(Qt.WidgetAttribute.WA_DeleteOnClose)
            self.alert.finished.connect(self.dismissed)
            self.alert.show()
            self.alert.raise_()
        if self.alert:
            self.alert.title.setText(self.t[self.timer.action] + "  ·  " + label)

    def dismissed(self):
        self.alert = None

    def fire(self):
        self.busy = True
        self.refresh()
        inhibitor = self.inhibitor
        self.release_inhibitor()
        if self.runner:
            self.complete(self.runner(self.timer.action))
            return
        if inhibitor and inhibitor.state() != QProcess.ProcessState.NotRunning:
            inhibitor.finished.connect(self.launch)
        else:
            self.launch()

    def launch(self):
        self.job = QProcess(self)
        self.job.finished.connect(self.executed)
        self.job.errorOccurred.connect(self.process_error)
        cmd = command(self.timer.action)
        self.job.start(cmd[0], cmd[1:])

    def executed(self, result):
        if result or self.timer.action != "Lock":
            self.complete(result)
            return
        # A successful D-Bus call only means logind sent the lock request.
        self.job.deleteLater()
        self.job = None
        QTimer.singleShot(1500, self.check_lock)

    def check_lock(self):
        self.job = QProcess(self)
        self.job.finished.connect(self.lock_checked)
        self.job.errorOccurred.connect(self.process_error)
        self.job.start("/usr/bin/loginctl", ["show-session", "auto", "-p", "LockedHint"])

    def lock_checked(self, result):
        locked = bytes(self.job.readAllStandardOutput()).strip() == b"LockedHint=yes"
        self.complete(result or int(not locked))

    def process_error(self, err):
        if err == QProcess.ProcessError.FailedToStart:
            self.complete(1)

    def complete(self, result):
        details = ""
        if self.job:
            details = bytes(self.job.readAllStandardError()).decode(errors="replace").strip()
            self.job.deleteLater()
            self.job = None
        self.busy = False
        if self.plan:
            if not self.store(plan=dict(self.plan, skip=self.timer.day)):
                self.data["plan"]["skip"] = self.timer.day
            self.resume()
        else:
            self.timer = None
            self.refresh()
            self.status.setText(self.t["Expired"])
        if result:
            self.error(self.t["Denied"] + (" · " + details if details else ""))

    def has_tray(self):
        return self.tray is not None and QSystemTrayIcon.isSystemTrayAvailable()

    def setup_tray(self):
        self.tray = QSystemTrayIcon(self.windowIcon(), self)
        self.tray.setToolTip(self.t["App"])
        self.tray.activated.connect(self.activate_tray)
        self.menu = QMenu(self)
        self.menu.aboutToShow.connect(self.fill_menu)
        self.tray.setContextMenu(self.menu)
        self.tray.show()

    def activate_tray(self, reason):
        if reason == QSystemTrayIcon.ActivationReason.Trigger:
            self.restore()

    def fill_menu(self):
        menu, t, current = self.menu, self.t, self.timer
        menu.clear()
        menu.addAction(t["Open"], self.restore)
        menu.addSeparator()
        menu.addAction(self.action.currentText()).setEnabled(False)
        if self.busy:
            return
        if current:
            for n in (5, 15, 30):
                menu.addAction("+" + self.interval(n), lambda checked=False, n=n:
                               self.extend(n) if current is self.timer else None)
            if self.plan:
                menu.addAction(t["Skip"], self.begin)
            menu.addAction(t["Disable" if self.plan else "Cancel"], self.cancel)
        else:
            for i, n in enumerate(self.data["presets"]):
                menu.addAction(t["Start"] + " · " + self.interval(n),
                               lambda checked=False, i=i: self.quick_start(i))
            menu.addAction(t["Exit"], self.close)

    def quick_start(self, i):
        if not self.timer and not self.busy:
            self.select(0)
            self.preset(i)
            self.begin()

    def restore(self):
        self.showNormal()
        self.raise_()
        self.activateWindow()

    def closeEvent(self, event):
        if self.timer or self.busy:
            event.ignore()
            if self.has_tray():
                self.hide()
            else:
                self.showMinimized()
        else:
            self.tray.hide()
            event.accept()
            QApplication.quit()


def main():
    if os.environ.get("WAYLAND_DISPLAY"):
        os.environ.setdefault("QT_QPA_PLATFORM", "wayland;xcb")
    app = QApplication(sys.argv)
    app.setApplicationName("Shutdown Timer")
    app.setDesktopFileName("shutdown-timer")
    app.setQuitOnLastWindowClosed(False)
    icon = QPixmap()
    icon.loadFromData(resource("mark.png"))
    app.setWindowIcon(QIcon(icon))
    login = "--weekly" in sys.argv
    runtime = Path(QStandardPaths.writableLocation(QStandardPaths.StandardLocation.RuntimeLocation))
    endpoint = str(runtime / "nikivle-shutdown-timer")
    lock = QLockFile(endpoint + ".lock")
    lock.setStaleLockTime(0)
    if not lock.tryLock(0):
        if not login:
            client = QLocalSocket()
            client.connectToServer(endpoint)
            client.waitForConnected(500)
            client.disconnectFromServer()
        return 0
    server = QLocalServer()
    server.removeServer(endpoint)
    server.setSocketOptions(QLocalServer.SocketOption.UserAccessOption)
    if not server.listen(endpoint):
        QMessageBox.critical(None, "Shutdown Timer", server.errorString())
        return 1
    try:
        data = load()
    except (OSError, ValueError, TypeError) as err:
        QMessageBox.critical(None, "Shutdown Timer", str(err))
        return 1
    if login and not data.get("plan"):
        return 0
    window = Window(data)

    def activate():
        socket = server.nextPendingConnection()
        if socket:
            socket.close()
            socket.deleteLater()
        window.restore()

    server.newConnection.connect(activate)
    if not login or not window.has_tray():
        window.show()
    result = app.exec()
    server.close()
    lock.unlock()
    return result


if __name__ == "__main__":
    raise SystemExit(main())
