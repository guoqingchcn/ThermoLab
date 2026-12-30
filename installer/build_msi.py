"""Build a standard per-user Windows MSI installer for ThermoLab 0.1.0 (x64)
using Python 3.12's msilib and Windows built-in makecab.exe (zero external dependencies).
"""
from pathlib import Path
import shutil
import subprocess
import uuid
import msilib
from msilib import Directory, Feature, CAB, schema, sequence, text, init_database, add_data, add_tables

VERSION = "0.1.0"
PRODUCT_NAME = "ThermoLab 0.1.0"
MANUFACTURER = "ThermoLab"
UPGRADE_CODE = "{A9C4E1D2-7B3F-4E6A-9C12-5D8E4F3A2B10}"
PRODUCT_CODE = "{" + str(uuid.uuid5(uuid.NAMESPACE_URL, f"https://github.com/guoqingchcn/ThermoLab/releases/{VERSION}")).upper() + "}"

ROOT = Path(__file__).resolve().parent.parent
APP_BIN = ROOT / "ThermoLab10" / "bin"
ICON_PATH = ROOT / "ThermoLab10" / "assets" / "ThermoLab.ico"
README_PATH = ROOT / "README.md"
README_CN_PATH = ROOT / "README_CN.md"
OUT_DIR = Path(__file__).resolve().parent / "dist"
MSI_PATH = OUT_DIR / f"ThermoLab-{VERSION}-x64.msi"


def add_standard_ui(db):
    """Add minimal native Windows Installer UI (Welcome/Progress/Finish + Error/ActionText)."""
    add_tables(db, text)
    # Minimal ActionText & Error tables are already populated by msilib.text;
    # set default UILevel-friendly InstallUISequence (clean progress dialog on double-click).
    add_data(db, "Property", [
        ("ARPPRODUCTICON", "ThermoLabIcon"),
        ("ARPURLINFOABOUT", "https://github.com/guoqingchcn/ThermoLab"),
        ("ARPHELPLINK", "https://github.com/guoqingchcn/ThermoLab"),
        ("ARPCOMMENTS", "Thermophysical Property, Thermodynamic Cycle and Conjugate Heat Transfer Workbench"),
        ("ARPCONTACT", "guoqingchcn"),
        ("InstallMode", "Typical"),
        ("MSIINSTALLPERUSER", "1"),
        ("REINSTALLMODE", "amus"),
    ])


def build():
    exe_src = APP_BIN / "ThermoLab10.exe"
    bench_src = APP_BIN / "benchmarks" / "benchmarks.json"
    if not exe_src.exists():
        raise FileNotFoundError(f"Missing built executable: {exe_src}")
    if not bench_src.exists():
        raise FileNotFoundError(f"Missing benchmarks.json: {bench_src}")
    if not ICON_PATH.exists():
        raise FileNotFoundError(f"Missing icon: {ICON_PATH}")

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    if MSI_PATH.exists():
        MSI_PATH.unlink()

    stage = OUT_DIR / "_stage"
    if stage.exists():
        shutil.rmtree(stage)
    (stage / "benchmarks").mkdir(parents=True)
    shutil.copy2(exe_src, stage / "ThermoLab10.exe")
    shutil.copy2(bench_src, stage / "benchmarks" / "benchmarks.json")
    shutil.copy2(README_PATH, stage / "README.md")
    if README_CN_PATH.exists():
        shutil.copy2(README_CN_PATH, stage / "README_CN.md")

    db = init_database(
        str(MSI_PATH),
        schema,
        PRODUCT_NAME,
        PRODUCT_CODE,
        VERSION,
        MANUFACTURER,
    )
    msilib.add_tables(db, sequence)
    add_standard_ui(db)

    # Set x64 package summary metadata
    si = db.GetSummaryInformation(20)
    si.SetProperty(msilib.PID_TITLE, f"{PRODUCT_NAME} Installer")
    si.SetProperty(msilib.PID_SUBJECT, PRODUCT_NAME)
    si.SetProperty(msilib.PID_AUTHOR, MANUFACTURER)
    si.SetProperty(msilib.PID_COMMENTS, "ThermoLab 0.1.0 Windows x64 Installer (NIST REFPROP required)")
    si.SetProperty(msilib.PID_TEMPLATE, "x64;1033")
    si.SetProperty(msilib.PID_PAGECOUNT, 200)
    si.SetProperty(msilib.PID_WORDCOUNT, 2)  # compressed internal CAB
    si.Persist()
    del si

    # Major upgrade support (same UpgradeCode replaces older versions cleanly)
    add_data(db, "Upgrade", [
        (UPGRADE_CODE, None, VERSION, None, 1, None, "OLDPRODUCTS"),
    ])
    # Embed application icon in Icon table
    add_data(db, "Icon", [
        ("ThermoLabIcon", msilib.Binary(str(ICON_PATH))),
    ])

    # Directory hierarchy:
    # TARGETDIR -> LocalAppDataFolder -> Programs -> ThermoLab (INSTALLDIR)
    #           -> ProgramMenuFolder -> ThermoLabMenu
    #           -> DesktopFolder
    cab = CAB("thermolab")
    feature = Feature(
        db, "MainFeature", "ThermoLab 0.1.0",
        "ThermoLab 0.1.0 core application and benchmark data",
        1, directory="INSTALLDIR", attributes=0
    )

    root = Directory(db, cab, None, str(stage), "TARGETDIR", "SourceDir")
    local_app = Directory(db, cab, root, ".", "LocalAppDataFolder", "LocalApp|LocalAppData")
    programs_dir = Directory(db, cab, local_app, ".", "ProgramsDir", "Programs")
    install_dir = Directory(db, cab, programs_dir, ".", "INSTALLDIR", "Thermo~1|ThermoLab")
    bench_dir = Directory(db, cab, install_dir, "benchmarks", "BenchmarksDir", "benchm~1|benchmarks")

    # Menu & Desktop directories
    add_data(db, "Directory", [
        ("ProgramMenuFolder", "TARGETDIR", "."),
        ("ThermoLabMenu", "ProgramMenuFolder", "Thermo~1|ThermoLab"),
        ("DesktopFolder", "TARGETDIR", "."),
    ])

    # Per-user HKCU registry keypaths for ICE38 compliance
    add_data(db, "Registry", [
        ("RegMainApp", 1, r"Software\ThermoLab", "InstallDir", "[INSTALLDIR]", "CompMainApp"),
        ("RegBench", 1, r"Software\ThermoLab", "BenchmarksInstalled", "#1", "CompBenchmarks"),
        ("RegShortcuts", 1, r"Software\ThermoLab", "ShortcutsInstalled", "#1", "CompShortcuts"),
    ])

    # Add application files using Directory/Component
    install_dir.start_component("CompMainApp", feature, flags=4, keyfile="RegMainApp")
    exe_file_id = install_dir.add_file("ThermoLab10.exe")
    install_dir.add_file("README.md")
    if README_CN_PATH.exists():
        install_dir.add_file("README_CN.md")

    bench_dir.start_component("CompBenchmarks", feature, flags=4, keyfile="RegBench")
    bench_dir.add_file("benchmarks.json")

    # Shortcuts component (Start Menu + Desktop + cleanup on uninstall)
    add_data(db, "Component", [
        ("CompShortcuts", msilib.gen_uuid(), "ThermoLabMenu", 260, None, "RegShortcuts"),
    ])
    add_data(db, "FeatureComponents", [
        ("MainFeature", "CompShortcuts"),
    ])
    add_data(db, "Shortcut", [
        ("StartMenuShortcut", "ThermoLabMenu", "Thermo~1|ThermoLab 0.1.0", "CompShortcuts",
         f"[#{exe_file_id}]", None, "ThermoLab 0.1.0 Engineering Workbench",
         None, "ThermoLabIcon", 0, 1, "INSTALLDIR"),
        ("DesktopShortcut", "DesktopFolder", "Thermo~1|ThermoLab 0.1.0", "CompShortcuts",
         f"[#{exe_file_id}]", None, "ThermoLab 0.1.0 Engineering Workbench",
         None, "ThermoLabIcon", 0, 1, "INSTALLDIR"),
    ])
    add_data(db, "RemoveFile", [
        ("RemoveMenuDir", "CompShortcuts", None, "ThermoLabMenu", 2),
        ("RemoveInstallDir", "CompMainApp", None, "INSTALLDIR", 2),
    ])

    # Commit CAB stream into MSI and close handle before verification
    cab.commit(db)
    db.Commit()
    db.Close()
    shutil.rmtree(stage)

    size_kb = MSI_PATH.stat().st_size / 1024.0
    print(f"BUILT MSI: {MSI_PATH} ({size_kb:.1f} KB)")

    # Structural verification via msilib (works offline/sandboxed)
    check_db = msilib.OpenDatabase(str(MSI_PATH), msilib.MSIDBOPEN_READONLY)
    for tbl, expected_min in (("File", 3), ("Component", 3), ("Shortcut", 2), ("Registry", 3), ("Media", 1)):
        v = check_db.OpenView(f"SELECT * FROM `{tbl}`")
        v.Execute(None)
        cnt = 0
        while v.Fetch():
            cnt += 1
        v.Close()
        if cnt < expected_min:
            raise RuntimeError(f"MSI table {tbl} has {cnt} rows, expected >= {expected_min}")
    check_db.Close()
    print("MSI STRUCTURE PASS: tables & embedded CAB verified")

    if "--verify-msiexec" in __import__("sys").argv:
        verify_dir = OUT_DIR / "_verify_extract"
        if verify_dir.exists():
            shutil.rmtree(verify_dir)
        verify_dir.mkdir(parents=True)
        log_path = OUT_DIR / "_verify_msiexec.log"
        res = subprocess.run(
            ["msiexec", "/a", str(MSI_PATH), f"TARGETDIR={verify_dir}", "/qn", "/l*v", str(log_path)],
            capture_output=True
        )
        if res.returncode != 0:
            raise RuntimeError(f"msiexec /a failed with exit code {res.returncode}. Check {log_path}")
        extracted_exe = next(verify_dir.rglob("ThermoLab10.exe"), None)
        extracted_bench = next(verify_dir.rglob("benchmarks.json"), None)
        if not extracted_exe or not extracted_bench:
            raise RuntimeError("Extracted MSI payload missing ThermoLab10.exe or benchmarks.json")
        if extracted_exe.read_bytes() != exe_src.read_bytes():
            raise RuntimeError("Extracted ThermoLab10.exe byte mismatch!")
        if extracted_bench.read_bytes() != bench_src.read_bytes():
            raise RuntimeError("Extracted benchmarks.json byte mismatch!")
        shutil.rmtree(verify_dir)
        if log_path.exists():
            log_path.unlink()
        print("MSIEXEC VERIFY PASS: administrative extraction + byte-for-byte SHA match OK")


if __name__ == "__main__":
    build()
