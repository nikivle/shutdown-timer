"""Build a zipapp and distro packages from a clean checkout with Python 3.10+."""
import argparse
import hashlib
import io
import posixpath
import tarfile
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
VERSION = (HERE / "VERSION").read_text().strip()
NAME = "shutdown-timer"
URL = "https://github.com/nikivle/" + NAME
SUMMARY = "Desktop power timer with weekly scheduling and a warning countdown"
DESKTOP = """[Desktop Entry]
Type=Application
Name=Shutdown Timer
Name[ru]=Таймер выключения
Comment=Schedule shutdown, restart, sleep, hibernation or screen lock
Comment[ru]=Выключение, перезагрузка, сон, гибернация или блокировка по таймеру
Exec=/usr/bin/shutdown-timer
Icon=shutdown-timer
Terminal=false
Categories=Utility;
StartupNotify=false
"""


def executable():
    target = io.BytesIO()
    target.write(b"#!/usr/bin/python3\n")
    with zipfile.ZipFile(target, "w") as app:
        for path in (HERE / "__main__.py", HERE / "timer_core.py", HERE / "VERSION",
                     HERE / "messages.txt", ROOT / "src/languages.txt",
                     ROOT / "src/mark.png", ROOT / "LICENSE"):
            src = path.read_bytes()
            if path.suffix != ".png":
                src = src.replace(b"\r\n", b"\n")
            if path.suffix == ".py":
                compile(src, path.name, "exec")
            entry = zipfile.ZipInfo(path.name)
            entry.create_system = 3
            app.writestr(entry, src, zipfile.ZIP_DEFLATED)
    return target.getvalue()


def tar(files):
    buf = io.BytesIO()
    with tarfile.open(fileobj=buf, mode="w:xz", format=tarfile.GNU_FORMAT) as output:
        directories = set()
        for name, data in files.items():
            parent = posixpath.dirname(name)
            parents = []
            while parent and parent != "." and parent not in directories:
                parents.append(parent)
                parent = posixpath.dirname(parent)
            for folder in reversed(parents):
                directories.add(folder)
                info = tarfile.TarInfo(folder + "/")
                info.type = tarfile.DIRTYPE
                info.mode = 0o755
                info.uname = info.gname = "root"
                output.addfile(info)
            info = tarfile.TarInfo(name)
            info.mode = 0o755 if name.endswith(("/bin/" + NAME, "/shutdown-timer/inhibitors")) else 0o644
            info.uname = info.gname = "root"
            info.size = len(data)
            output.addfile(info, io.BytesIO(data))
    return buf.getvalue()


def deb(control, files):
    result = bytearray(b"!<arch>\n")
    for name, buf in [("debian-binary", b"2.0\n"), ("control.tar.xz", tar({"./control": control})),
                      ("data.tar.xz", tar({"./" + name: src for name, src in files.items()}))]:
        result.extend(f"{name:<16}{0:<12}{0:<6}{0:<6}{'100644':<8}{len(buf):<10}\x60\n".encode())
        result.extend(buf)
        if len(buf) % 2:
            result.extend(b"\n")
    return bytes(result)


def build(folder):
    folder.mkdir(parents=True, exist_ok=True)
    app = executable()
    files = {
        "usr/bin/" + NAME: app,
        "usr/share/shutdown-timer/inhibitors": (HERE / "inhibitors").read_bytes().replace(b"\r\n", b"\n"),
        "usr/share/applications/shutdown-timer.desktop": DESKTOP.encode(),
        "usr/share/pixmaps/shutdown-timer.png": (ROOT / "src/mark.png").read_bytes(),
        "usr/share/licenses/shutdown-timer/LICENSE": (ROOT / "LICENSE").read_bytes().replace(b"\r\n", b"\n"),
    }
    size = sum(map(len, files.values()))
    control = f"""Package: {NAME}
Version: {VERSION}
Architecture: all
Section: utils
Priority: optional
Maintainer: nikivle <nikivle@users.noreply.github.com>
Installed-Size: {(size + 1023) // 1024}
Depends: python3 (>= 3.10), python3-pyqt6, systemd, polkitd
Recommends: qt6-wayland
Homepage: {URL}
Description: {SUMMARY}
"""
    pkginfo = f"""pkgname = {NAME}
pkgbase = {NAME}
pkgver = {VERSION}-1
pkgdesc = {SUMMARY}
url = {URL}
packager = nikivle
size = {size}
arch = any
license = MIT
depend = python>=3.10
depend = python-pyqt6
depend = polkit
depend = systemd
"""
    deb_files = dict(files)
    deb_files["usr/share/doc/shutdown-timer/copyright"] = deb_files.pop(
        "usr/share/licenses/shutdown-timer/LICENSE")
    bundles = {NAME: app, f"{NAME}_{VERSION}_all.deb": deb(control.encode(), deb_files),
               f"{NAME}-{VERSION}-1-any.pkg.tar.xz": tar({".PKGINFO": pkginfo.encode(), **files})}
    hashes = []
    for name, data in bundles.items():
        path = folder / name
        path.write_bytes(data)
        if name == NAME:
            path.chmod(0o755)
        print(path, len(data))
        hashes.append(hashlib.sha256(data).hexdigest() + "  " + name + "\n")
    (folder / "SHA256SUMS").write_bytes("".join(hashes).encode())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, default=ROOT / "bin/linux")
    build(parser.parse_args().out)
