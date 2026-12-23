"""Release check for the installer and the settings/data changes.

Run with a normal Python 3 interpreter after scripts/make-installer.ps1.
All installations use LIANGYILIANG_INSTALL_TEST_ROOT under .testdata.
"""
import json
import os
import pathlib
import shutil
import subprocess
import sys
import time

sys.stdout.reconfigure(encoding="utf-8")
root = pathlib.Path(__file__).resolve().parent.parent
base = root / ".testdata" / "feature-e2e"
setup = root / "artifacts" / "LiangYiLiang-Setup-0.4.2.exe"
if base.exists():
    shutil.rmtree(base)
testroot = base / "root"
testroot.mkdir(parents=True)
env = os.environ.copy()
env["LIANGYILIANG_INSTALL_TEST_ROOT"] = str(testroot)
for name in ("DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_CLI_HOME", "NUGET_PACKAGES", "LIANGYILIANG_DATA_DIR"):
    env.pop(name, None)
all_ok = True


def check(name, condition):
    global all_ok
    print(("PASS " if condition else "FAIL ") + name)
    all_ok = all_ok and bool(condition)
    return bool(condition)


def run_setup(arguments, log_name):
    log = base / log_name
    result = subprocess.run(
        [str(setup)] + arguments + ["/LOG=" + str(log)],
        cwd=str(base), env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=120,
    )
    return result.returncode, log.read_text(encoding="utf-8") if log.exists() else ""


def wait_for(predicate, seconds):
    for _ in range(int(seconds * 4)):
        if predicate():
            return True
        time.sleep(0.25)
    return False


# 1. C: is allowed now (only the default prefers a non-C drive). Use a per-user temp path.
c_target = pathlib.Path(os.environ["LOCALAPPDATA"]) / "Temp" / "LiangYiLiang-C-e2e"
if c_target.exists():
    shutil.rmtree(c_target)
code, log = run_setup(["/S", "/D=" + str(c_target)], "c-allow.log")
check("C: install accepted", code == 0 and (c_target / "LiangYiLiang.exe").exists())
if (c_target / "LiangYiLiang.exe").exists():
    c_uninstall = subprocess.run([str(c_target / "LiangYiLiang.exe"), "--uninstall", "/S", "/REMOVEDATA"],
                                 cwd=str(c_target), env=env, timeout=90)
    check("C: remove-data uninstall succeeds", c_uninstall.returncode == 0)
else:
    check("C: remove-data uninstall succeeds", False)
check("C: installer no longer rejects C:", "不能安装到 C 盘" not in log)

# 2. Custom install path, ASCII shortcuts and display name.
install_dir = testroot / "My Programs" / "LiangYiLiang Feature Test"
code, log = run_setup(["/S", "/D=" + str(install_dir)], "install1.log")
check("silent install to custom path", code == 0 and (install_dir / "LiangYiLiang.exe").exists())
desk = testroot / "Desktop" / "LiangYiLiang.lnk"
sm = testroot / "StartMenu" / "Programs" / "LiangYiLiang"
regpath = testroot / "registry.json"
reg = json.loads(regpath.read_text(encoding="utf-8")) if regpath.exists() else {}
check("ASCII shortcuts and registry display name",
      desk.exists() and (sm / "LiangYiLiang.lnk").exists()
      and (sm / "Uninstall LiangYiLiang.lnk").exists()
      and (reg.get("Uninstall") or {}).get("DisplayName") == "LiangYiLiang")

# 3. Settings-driven screenshot hotkey and screenshot-to-clipboard on a real process.
settings = {
    "ClipboardWatchEnabled": False, "OpensFromTopEdge": True, "PeeksAtNew": True,
    "Size": "small", "KeepOnLine": 0, "Welcomed": True, "SoundEnabled": False,
    "ScreenshotHotkey": "Ctrl+Shift+F10",
}
(install_dir / "settings.json").write_text(json.dumps(settings, ensure_ascii=False), encoding="utf-8")
legacy_real = pathlib.Path(os.environ["LOCALAPPDATA"]) / "LiangYiLiang"
before_mtime = (legacy_real / "settings.json").stat().st_mtime_ns if (legacy_real / "settings.json").exists() else None
appenv = env.copy()
appenv["LIANGYILIANG_DISABLE_LEGACY_MIGRATION"] = "1"
process = None
try:
    process = subprocess.Popen(
        [str(install_dir / "LiangYiLiang.exe"), "--capture-region", "200,200,640,400", "--no-welcome"],
        cwd=str(install_dir), env=appenv, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
    )
    line_file = install_dir / "line.json"
    wait_for(lambda: line_file.exists() and "Screenshot" in line_file.read_text(encoding="utf-8")
             and len(list((install_dir / "Images").glob("*.png"))) >= 1, 15)
    time.sleep(2.0)
    line_text = line_file.read_text(encoding="utf-8") if line_file.exists() else ""
    check("normal app created data files inside install folder",
          (install_dir / "settings.json").exists() and line_file.exists()
          and len(list((install_dir / "Images").glob("*.png"))) >= 1
          and (install_dir / "Logs" / "app.log").exists())
    check("screenshot hung from --capture-region", "Screenshot" in line_text)
    check("no data in test LocalAppData", not (testroot / "LocalAppData" / "LiangYiLiang").exists())
    after_mtime = (legacy_real / "settings.json").stat().st_mtime_ns if (legacy_real / "settings.json").exists() else None
    check("real C: legacy data not touched while migration disabled", before_mtime == after_mtime)
    logtext = (install_dir / "Logs" / "app.log").read_text(encoding="utf-8", errors="replace")
    check("custom screenshot hotkey registered from settings",
          "Hotkey Ctrl+Shift+F10 registered for Screenshot." in logtext)
    check("screenshot copy logged", "Screenshot copied to clipboard." in logtext)
    ps = ("Add-Type -AssemblyName System.Windows.Forms; $i=[System.Windows.Forms.Clipboard]::GetImage(); "
          "if($null -eq $i){'NO_IMAGE'} else {'IMAGE '+$i.Width+'x'+$i.Height}")
    clip = subprocess.run(["powershell.exe", "-NoProfile", "-STA", "-Command", ps],
                          capture_output=True, text=True, timeout=30).stdout.strip()
    print("clipboard:", clip)
    check("captured screenshot is on clipboard automatically", clip.startswith("IMAGE "))
    saved_settings = json.loads((install_dir / "settings.json").read_text(encoding="utf-8"))
    check("settings file kept custom screenshot hotkey", saved_settings.get("ScreenshotHotkey") == "Ctrl+Shift+F10")
finally:
    if process is not None:
        try:
            process.terminate()
            process.wait(timeout=8)
        except Exception:
            try:
                process.kill()
            except Exception:
                pass

# 4. Keeping data while it lives inside the install folder: remove program files only.
process = subprocess.Popen(
    [str(install_dir / "LiangYiLiang.exe"), "--uninstall", "/S"], cwd=str(install_dir), env=appenv,
    stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
)
try:
    code = process.wait(timeout=20)
except subprocess.TimeoutExpired:
    process.kill()
    code = "timeout"
check("keep-data uninstall exited 0", code == 0)
allowed_data = {"settings.json", "line.json", "Images", "Logs", "DragCache"}
wait_for(lambda: install_dir.exists()
         and {item.name for item in install_dir.iterdir()} <= allowed_data, 30)
remaining = sorted(x.name for x in install_dir.iterdir()) if install_dir.exists() else []
print("after keep-data uninstall:", len(remaining), "items; non-data:",
      [name for name in remaining if name not in {"settings.json", "line.json", "Images", "Logs", "DragCache"}][:10])
check("program files removed while folder + data kept",
      install_dir.exists() and (install_dir / "settings.json").exists() and line_file.exists()
      and "LiangYiLiang.exe" not in remaining and "install.json" not in remaining)
check("only known data items remain in install folder", set(remaining) <= allowed_data)
reg = json.loads(regpath.read_text(encoding="utf-8")) if regpath.exists() else {}
check("shortcuts and registry cleared",
      not desk.exists() and not sm.exists() and not (reg.get("Uninstall") or {}).get("InstallLocation"))
after_keep_mtime = (legacy_real / "settings.json").stat().st_mtime_ns if (legacy_real / "settings.json").exists() else None
check("C: data still untouched after keep-data uninstall", before_mtime == after_keep_mtime)

# 5. Default test-root install, then remove-data uninstall removes everything.
code, log = run_setup(["/S"], "default-install.log")
default_dir = testroot / "LocalAppData" / "Programs" / "LiangYiLiang"
check("isolated default install path used by Setup", code == 0 and (default_dir / "LiangYiLiang.exe").exists())
(default_dir / "settings.json").write_text('{"Welcomed":true}', encoding="utf-8")
(default_dir / "Images").mkdir(exist_ok=True)
(default_dir / "Images" / "keep-test.png").write_bytes(b"x")
process = subprocess.Popen(
    [str(default_dir / "LiangYiLiang.exe"), "--uninstall", "/S", "/REMOVEDATA"],
    cwd=str(default_dir), env=appenv, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
)
try:
    code2 = process.wait(timeout=20)
except subprocess.TimeoutExpired:
    process.kill()
    code2 = "timeout"
removed = wait_for(lambda: not default_dir.exists(), 30)
check("remove-data uninstall deleted whole install folder", code2 == 0 and removed)

# 6. Legacy data migration from a fake old LocalAppData location into the install folder.
mig_dir = testroot / "Migrate App"
code, log = run_setup(["/S", "/D=" + str(mig_dir), "/NODESKTOP", "/NOAUTOSTART"], "install-migrate.log")
fake_legacy = base / "fake-old-LocalAppData" / "LiangYiLiang"
(fake_legacy / "Images").mkdir(parents=True)
(fake_legacy / "settings.json").write_text('{"ClipboardWatchEnabled":false,"Size":"large","Welcomed":true}', encoding="utf-8")
(fake_legacy / "Images" / "old-pic.png").write_bytes(b"old-png")
genv = env.copy()
genv["LIANGYILIANG_LEGACY_DATA_DIR"] = str(fake_legacy)
genv.pop("LIANGYILIANG_DISABLE_LEGACY_MIGRATION", None)
process = subprocess.Popen(
    [str(mig_dir / "LiangYiLiang.exe"), "--autostart"], cwd=str(mig_dir), env=genv,
    stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
)
try:
    wait_for(lambda: (mig_dir / "settings.json").exists() and not fake_legacy.exists(), 10)
    check("old LocalAppData data migrated into install folder",
          (mig_dir / "settings.json").exists() and (mig_dir / "Images" / "old-pic.png").exists())
    check("old C: data folder removed after migration", not fake_legacy.exists())
    check("migrated settings content retained",
          json.loads((mig_dir / "settings.json").read_text(encoding="utf-8")).get("Size") == "large")
    time.sleep(1.0)
finally:
    try:
        process.terminate()
        process.wait(timeout=8)
    except Exception:
        try:
            process.kill()
        except Exception:
            pass

# 7. A custom screenshot folder chosen in settings receives new screenshots.
custom_shots = base / "custom-shots"
settings_file = mig_dir / "settings.json"
saved = json.loads(settings_file.read_text(encoding="utf-8"))
saved["ScreenshotFolder"] = str(custom_shots)
saved["Welcomed"] = True
settings_file.write_text(json.dumps(saved, ensure_ascii=False), encoding="utf-8")
shot_env = env.copy()
shot_env["LIANGYILIANG_DISABLE_LEGACY_MIGRATION"] = "1"
process = subprocess.Popen(
    [str(mig_dir / "LiangYiLiang.exe"), "--capture-region", "120,120,360,240", "--no-welcome"],
    cwd=str(mig_dir), env=shot_env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
)
try:
    wait_for(lambda: custom_shots.exists() and len(list(custom_shots.glob("capture-*.png"))) >= 1, 15)
    time.sleep(1.0)
    check("new screenshot written into user-chosen screenshot folder",
          len(list(custom_shots.glob("capture-*.png"))) >= 1)
    check("custom screenshot is not written into the default Images folder",
          len(list((mig_dir / "Images").glob("capture-*.png"))) == 0)
    line_text = (mig_dir / "line.json").read_text(encoding="utf-8") if (mig_dir / "line.json").exists() else ""
    check("line record points at the custom screenshot folder",
          "custom-shots" in line_text and "capture-" in line_text)
    persisted = json.loads(settings_file.read_text(encoding="utf-8"))
    check("custom screenshot folder persisted in settings",
          pathlib.Path(persisted.get("ScreenshotFolder", "")).resolve() == custom_shots.resolve())
finally:
    try:
        process.terminate()
        process.wait(timeout=8)
    except Exception:
        try:
            process.kill()
        except Exception:
            pass

# 8. With the line revealed, a screenshot keeps it revealed and a second
# screenshot can be added without retracting it.
display_log = mig_dir / "Logs" / "app.log"
process = subprocess.Popen(
    [str(mig_dir / "LiangYiLiang.exe"), "--show", "--capture-region", "160,40,480,200", "--no-welcome"],
    cwd=str(mig_dir), env=shot_env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
)
try:
    wait_for(lambda: display_log.exists()
             and "Screenshot hold ended: line kept revealed." in display_log.read_text(encoding="utf-8", errors="replace"), 15)
    time.sleep(1.5)
    log_text = display_log.read_text(encoding="utf-8", errors="replace") if display_log.exists() else ""
    check("screenshot starts while line is revealed", "Screenshot hold begin: wasRevealed=True." in log_text)
    check("line stays revealed after screenshot", "Screenshot hold ended: line kept revealed." in log_text)
    tail = log_text.rsplit("Screenshot hold ended: line kept revealed.", 1)[-1]
    check("line does not tuck away after that screenshot", "Line tucking away." not in tail)
    check("screenshot still running and able to take another", process.poll() is None)
    shot_count = (mig_dir / "line.json").read_text(encoding="utf-8").count("Screenshot")
    check("second screenshot was hung while line stayed open", shot_count >= 2)
finally:
    try:
        process.terminate()
        process.wait(timeout=8)
    except Exception:
        try:
            process.kill()
        except Exception:
            pass

print("OVERALL FEATURE E2E", "PASS" if all_ok else "FAIL")
sys.exit(0 if all_ok else 1)
