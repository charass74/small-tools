"""Pack only the standalone CPython interpreter and its standard library."""
import os
import shutil
import subprocess
import zipfile
from pathlib import Path


def bundle_runtime(contents, notices):
    configured = os.environ.get("NETSCOPE_PYTHON_ROOT")
    base = Path(configured) if configured else Path.home()/".cache/codex-runtimes/codex-primary-runtime/dependencies/python"
    exe = base/"bin/python3.12"
    std = base/"lib/python3.12"
    deps = subprocess.check_output(["otool", "-L", str(exe)], text=True).splitlines()[1:]
    if not deps or not all(line.strip().startswith(("/usr/lib/", "/System/Library/")) for line in deps):
        raise ValueError("NETSCOPE_PYTHON_ROOT must contain a standalone interpreter with only system dylib dependencies")
    if "arm64" not in subprocess.check_output(["lipo", "-archs", str(exe)], text=True).split():
        raise ValueError("The bundled interpreter must support Apple Silicon")
    target = contents/"MacOS/NetScopeEngine-arm64"
    shutil.copy2(exe, target)
    subprocess.run(["codesign","--force","--sign","-","--identifier","local.netscope.engine",str(target)], check=True)
    runtime = contents/"Resources/runtime"
    lib = runtime/"lib"
    (lib/"python3.12/lib-dynload").mkdir(parents=True)
    packages = {"asyncio", "collections", "concurrent", "ctypes", "email", "encodings", "html", "http", "importlib",
                "json", "logging", "re", "sqlite3", "urllib", "xml", "zipfile"}
    ignored = {"__hello__.py", "antigravity.py", "webbrowser.py", "turtle.py", "this.py"}
    with zipfile.ZipFile(lib/"python312.zip", "w", compression=zipfile.ZIP_DEFLATED, compresslevel=8) as archive:
        for path in sorted(std.glob("*.py")):
            if path.name not in ignored:
                archive.write(path, path.name)
        for key in sorted(packages):
            for path in sorted((std/key).rglob("*.py")):
                entry = path.relative_to(std)
                if "test" not in entry.parts and entry.as_posix() != "http/server.py":
                    archive.write(path, entry.as_posix())
    notices.mkdir(parents=True)
    shutil.copyfile(std/"LICENSE.txt", notices/"CPython.txt")
    shutil.copyfile(Path(__file__).with_name("Runtime-notices.txt"), notices/"Runtime-notices.txt")
    for name, source in (("OpenSSL.txt", "/opt/homebrew/opt/openssl@3/LICENSE.txt"),
                         ("mpdecimal.txt", "/opt/homebrew/opt/mpdecimal/COPYRIGHT.txt"),
                         ("XZ-libLZMA.txt", "/opt/homebrew/opt/xz/COPYING.0BSD")):
        shutil.copyfile(source, notices/name)
    env = {k:v for k,v in os.environ.items() if not k.startswith("PYTHON")}
    env["PYTHONHOME"] = str(runtime)
    check = ("import ctypes,ipaddress,json,sqlite3,ssl,sys,_scproxy,zlib; "
             "assert sys.version_info[:2] == (3,12); assert all(x.startswith(sys.prefix) for x in sys.path if x)")
    subprocess.run([str(target), "-s", "-S", "-B", "-P", "-c", check], cwd=runtime, env=env, check=True)
