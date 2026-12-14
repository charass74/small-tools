"""Build the native Mac installer and optionally the portable browser edition."""
import argparse
import shutil
import subprocess
import tempfile
import zipfile
from pathlib import Path
from PIL import Image, ImageDraw
from native_runtime import bundle_runtime

ROOT = Path(__file__).resolve().parents[1]
PACK = ROOT / "packaging"
OUT = ROOT / "release"
VERSION = "1.4.0"
PORTABLE_VERSION = "1.4.0"
ENGINE_FILES = ("engine.py","probes.py","ipintel.py","latency.py")


def app_icon(target):
    source = Image.new("RGBA", (1024, 1024), (0, 0, 0, 0))
    draw = ImageDraw.Draw(source)
    draw.rounded_rectangle((74, 76, 950, 952), radius=196, fill="#174f47")
    points = [(223,520),(357,520),(432,303),(555,729),(639,495),(801,495)]
    draw.line(points,fill="#c3f4a9",width=57,joint="curve")
    for x,y in points:
        draw.ellipse((x-28,y-28,x+28,y+28),fill="#c3f4a9")
    source.save(target, format="ICNS")


def copy_app_files(dest):
    dest.mkdir(parents=True,exist_ok=True)
    for name in ("netcheck.py", *ENGINE_FILES):
        shutil.copyfile(ROOT/"src"/name,dest/name)
    shutil.copytree(ROOT/"src"/"ui",dest/"ui")


def archive(zip_path, files):
    with zipfile.ZipFile(zip_path,"w",compression=zipfile.ZIP_DEFLATED,compresslevel=9) as zf:
        for source, entry in files:
            zf.write(source,entry)


def disk_image(build, app, guide):
    folder = build/"installer"
    folder.mkdir()
    shutil.copytree(app, folder/app.name)
    shutil.copyfile(guide, folder/"使用说明.txt")
    (folder/"Applications").symlink_to("/Applications", target_is_directory=True)
    raw = build/"installer-raw.dmg"
    dmg = build/("NetScope-%s-macOS.dmg" % VERSION)
    # Apple's filesystem builder does not need a mounted virtual device.
    subprocess.run(["hdiutil","makehybrid","-hfs","-hfs-volume-name","NetScope " + VERSION,
                    "-o",str(raw),str(folder)], check=True)
    subprocess.run(["hdiutil","convert",str(raw),"-format","UDZO","-o",str(dmg)], check=True)
    subprocess.run(["hdiutil","verify",str(dmg)], check=True)
    shutil.copyfile(dmg, OUT/dmg.name)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--mac-only", action="store_true", help="Build the native .app and DMG only")
    opts = parser.parse_args()
    OUT.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        build = Path(tmp)
        app = build/"NetScope.app"
        contents = app/"Contents"
        executables = contents/"MacOS"
        resources = contents/"Resources"
        executables.mkdir(parents=True)
        engine = resources/"engine"
        engine.mkdir(parents=True)
        mac = ROOT/"mac"
        for name in ENGINE_FILES:
            shutil.copyfile(ROOT/"src"/name,engine/name)
        shutil.copyfile(mac/"native_engine.py",engine/"native_engine.py")
        shutil.copyfile(PACK/"Info.plist",contents/"Info.plist")
        app_icon(resources/"NetScope.icns")
        frameworks = contents/"Frameworks"
        frameworks.mkdir()
        http = frameworks/"NetScopeHTTP.dylib"
        subprocess.run(["xcrun","clang","-Os","-fobjc-arc","-mmacosx-version-min=11.0","-arch","arm64","-arch","x86_64",
                        "-dynamiclib","-install_name","@rpath/NetScopeHTTP.dylib","-framework","Foundation",
                        str(mac/"NativeHTTP.m"),"-o",str(http)],check=True)
        subprocess.run(["codesign","--force","--sign","-","--identifier","local.netscope.https",str(http)],check=True)
        binaries = []
        for arch, minimum in (("arm64","11.0"),("x86_64","14.0")):
            binary = build/("NetScope-"+arch)
            subprocess.run(["xcrun","swiftc","-swift-version","5","-O","-target",arch+"-apple-macos"+minimum,
                            "-module-cache-path", str(Path(tempfile.gettempdir())/"netscope-native-swift-cache"),
                            *[str(path) for path in sorted(mac.glob("*.swift"))],"-o",str(binary)],check=True)
            binaries.append(str(binary))
        subprocess.run(["lipo","-create",*binaries,"-output",str(executables/"NetScope")],check=True)
        bundle_runtime(contents, resources/"Licenses")
        subprocess.run(["codesign","--force","--sign","-","--identifier","local.netscope.networkcheck",str(app)],check=True)
        subprocess.run(["codesign","--verify","--deep","--strict",str(app)],check=True)
        local_app = OUT/app.name
        if local_app.exists():
            # Only replace the build artifact owned by this project.
            shutil.rmtree(local_app)
        shutil.copytree(app,local_app)
        guide = PACK/"Guide-macOS.txt"
        disk_image(build, app, guide)
        if opts.mac_only:
            return
        mac_files = [(p,str(p.relative_to(build))) for p in sorted(app.rglob("*")) if p.is_file()]
        archive(OUT/("NetScope-%s-macOS.zip" % VERSION),mac_files+[(guide,"使用说明.txt")])
        portable = build/"portable"
        copy_app_files(portable/"app")
        for name in ("Start-NetScope.cmd","Start-NetScope.command"):
            shutil.copy2(PACK/name,portable/name)
        portable_files = [(p,str(p.relative_to(portable))) for p in sorted(portable.rglob("*")) if p.is_file()]
        archive(OUT/("NetScope-%s-Portable.zip" % PORTABLE_VERSION),portable_files+[(PACK/"Guide.txt","使用说明.txt")])
        for name in ("NetScope-%s-macOS.zip" % VERSION,"NetScope-%s-Portable.zip" % PORTABLE_VERSION):
            with zipfile.ZipFile(OUT/name) as zf:
                assert zf.testzip() is None
                print(name, (OUT/name).stat().st_size,"bytes,",len(zf.namelist()),"entries")


if __name__=="__main__":
    main()
