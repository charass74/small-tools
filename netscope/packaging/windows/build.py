"""Build NetScope for Windows and package the complete editable project."""
import argparse
import hashlib
import json
import math
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile
import uuid
import zipfile

ROOT = Path(__file__).resolve().parents[2]
OUTPUT = ROOT / "release"
VERSION = "1.4.0"
PRODUCT = "{AE5F979A-0CBF-4C21-9E05-F1643B5247AB}"
UPGRADE = "{40619D12-1FAD-48E5-B8D3-F960F76ABFA8}"


def catalog():
    sys.path[:0] = [str(ROOT / "src"), str(ROOT / "mac")]
    import probes
    import latency
    from native_engine import CLIENT_IP
    sites = []
    for key, group, name, path, url in probes.SITES:
        if key in probes.BROWSER_PLATFORMS:
            continue  # Both platform checks would use the same Windows HTTPS stack.
        target = (CLIENT_IP.get(key) or probes.APP_IP_URLS.get(key)
                  or probes.TCP_HOSTS.get(key) or probes.UDP_HOSTS.get(key)
                  or (probes.PLATFORMS[key][0] if key in probes.PLATFORMS else ""))
        if key in CLIENT_IP or key in probes.APP_IP_URLS or key in probes.PLATFORMS:
            path = "Windows HTTPS"
        if key == "dns-browser":
            name, path = "bash.ws · 客户端", "客户端域名解析"
        sites.append(dict(key=key, group=group, name=name, path=path, source=url, target=target))
    return dict(sites=sites, cities=[dict(key=k, **v) for k,v in latency.CITIES.items()])


def make_icon(path):
    lines=[(.17,.51),(.33,.51),(.42,.29),(.54,.72),(.64,.49),(.83,.49)]
    def pixel(x, y):
        if math.hypot(max(abs(x-.5)-.315,0), max(abs(y-.5)-.315,0))>.155:
            return (0,0,0,0)
        for (a,b),(c,d) in zip(lines,lines[1:]):
            dx,dy=c-a,d-b
            t=max(0,min(1,((x-a)*dx+(y-b)*dy)/(dx*dx+dy*dy)))
            if math.hypot(x-a-t*dx,y-b-t*dy)<.034:
                return (169,244,195,255)
        return (71,79,23,255)
    frames=[]
    for n in (16,32,48,64):
        bitmap=bytearray()
        for y in reversed(range(n)):
            for x in range(n):
                samples=[pixel((x+i)/n,(y+j)/n) for i in (.25,.75) for j in (.25,.75)]
                alpha=sum(p[3] for p in samples)
                bitmap.extend([round(sum(p[k]*p[3] for p in samples)/alpha) if alpha else 0 for k in range(3)]+[alpha//4])
        dib=struct.pack("<IiiHHIIiiII",40,n,n*2,1,32,0,len(bitmap),0,0,0,0)
        frames.append((n,dib+bitmap+bytes(((n+31)//32)*4*n)))
    offset=6+16*len(frames)
    head=bytearray(struct.pack("<HHH",0,1,len(frames)))
    for n,b in frames:
        head.extend(struct.pack("<BBBBHHII",n,n,0,0,1,32,len(b),offset))
        offset+=len(b)
    path.write_bytes(head+b"".join(b for _,b in frames))


def win32_resources(path, description, filename, icon):
    """Write a .res file with the icon, version information and the application manifest.

    Mono's compiler accepts -win32manifest without embedding it. Without the manifest, Windows
    treats a 32-bit program named "...Setup.exe" as a legacy installer and asks for elevation,
    so builds made with Mono embed these resources from one file instead (it cannot be combined
    with -win32icon)."""
    def pad(data):
        return data+b"\0"*(-len(data)%4)
    def node(key, value=b"", text=True, children=()):
        body=pad(b"\0"*6+(key+"\0").encode("utf-16-le"))+value
        for child in children:
            body=pad(body)+child
        body=bytearray(body)
        struct.pack_into("<HHH",body,0,len(body),len(value)//2 if text else len(value),1 if text else 0)
        return bytes(body)
    def entry(kind, ident, data, language=0x0409):
        return struct.pack("<IIHHHHIHHII",len(data),32,0xFFFF,kind,0xFFFF,ident,0,0x1030,language,0,0)+pad(data)
    major,minor,patch=(int(x) for x in VERSION.split("."))
    high,low=(major<<16)|minor,patch<<16
    fixed=struct.pack("<13I",0xFEEF04BD,0x00010000,high,low,high,low,0x3F,0,0x00040004,1,0,0,0)
    strings=[("CompanyName","NetScope"),("FileDescription",description),("FileVersion",VERSION+".0"),
             ("InternalName",filename.rsplit(".",1)[0]),("OriginalFilename",filename),("ProductName","NetScope"),
             ("ProductVersion",VERSION)]
    table=node("040904b0",children=[node(k,(v+"\0").encode("utf-16-le")) for k,v in strings])
    info=node("VS_VERSION_INFO",fixed,text=False,children=[
        node("StringFileInfo",children=[table]),
        node("VarFileInfo",children=[node("Translation",struct.pack("<HH",0x0409,1200),text=False)])])
    manifest=(ROOT/"packaging/windows/app.manifest").read_bytes()
    ico=Path(icon).read_bytes()
    count=struct.unpack_from("<H",ico,4)[0]
    images,group=b"",struct.pack("<HHH",0,1,count)
    for i in range(count):
        w,h,colors,_,planes,bits,size,offset=struct.unpack_from("<BBBBHHII",ico,6+16*i)
        images+=entry(3,i+1,ico[offset:offset+size])
        group+=struct.pack("<BBBBHHIH",w,h,colors,0,planes,bits,size,i+1)
    empty=struct.pack("<IIHHHHIHHII",0,32,0xFFFF,0,0xFFFF,0,0,0,0,0,0)
    path.write_bytes(empty+images+entry(14,1,group)+entry(16,1,info)+entry(24,1,manifest))


def compile_csharp(sources, output, icon, resource, resource_name, description="NetScope"):
    compiler=os.getenv("NETSCOPE_CSC") or shutil.which("csc") or shutil.which("mono-csc") or shutil.which("mcs")
    if not compiler and os.name=="nt":
        for arch in ("Framework64","Framework"):
            path=Path(os.environ["WINDIR"])/"Microsoft.NET"/arch/"v4.0.30319/csc.exe"
            if path.is_file():
                compiler=str(path)
                break
    if not compiler:
        raise RuntimeError("Set NETSCOPE_CSC to a .NET Framework C# compiler or compiler wrapper")
    refs_dir=os.getenv("NETSCOPE_FRAMEWORK_REFS")
    refs=("mscorlib","System","System.Core","System.Drawing","System.Windows.Forms","System.Xml","System.Xml.Linq","System.Runtime.Serialization","System.IO.Compression")
    args=["-nologo","-optimize+","-langversion:5","-platform:anycpu","-target:winexe","-codepage:65001"]
    if refs_dir:
        args+=["-noconfig","-nostdlib+"]
    for r in refs:
        args.append("-r:"+str(Path(refs_dir)/(r+".dll") if refs_dir else r+".dll"))
    args.extend(["-out:"+str(output),"-resource:"+str(resource)+","+resource_name])
    if Path(compiler).stem.lower() in ("mcs","mono-csc"):
        res=Path(output).with_suffix(".res")
        win32_resources(res,description,Path(output).name,icon)
        args.append("-win32res:"+str(res))
    else:
        args.extend(["-win32icon:"+str(icon),"-win32manifest:"+str(ROOT/"packaging/windows/app.manifest")])
    subprocess.run([compiler,*args,*map(str,sources)],check=True)


def guid(name):
    return "{"+str(uuid.uuid5(uuid.UUID(UPGRADE.strip("{}")),name)).upper()+"}"


def cabinet(app):
    data=app.read_bytes()
    blocks=[data[i:i+32768] for i in range(0,len(data),32768)]
    file_record=struct.pack("<IIHHHH",len(data),0,0,33,0,32)+b"NetScopeExe\0"
    start=44+len(file_record)
    size=start+sum(8+len(b) for b in blocks)
    head=struct.pack("<4sIIIIIBBHHHHH",b"MSCF",0,size,0,44,0,3,1,1,1,0,1,0)
    return head+struct.pack("<IHH",start,len(blocks),0)+file_record+b"".join(struct.pack("<IHH",0,len(b),len(b))+b for b in blocks)


def install_tables(folder, app):
    def table(name, cols, types, keys, rows):
        lines=[cols.split(),types.split(),[name]+keys.split()]
        for row in rows:
            if len(row)!=len(lines[0]):
                raise ValueError("Wrong column count in "+name)
            lines.append(["" if x is None else str(x) for x in row])
        (folder/(name+".idt")).write_bytes(("\r\n".join("\t".join(row) for row in lines)+"\r\n").encode("ascii"))
    table("Property","Property Value","s72 l0","Property",[
        ("ProductCode",PRODUCT),("UpgradeCode",UPGRADE),("ProductLanguage","1033"),("ProductName","NetScope"),
        ("Manufacturer","NetScope"),("ProductVersion",VERSION),("ARPNOMODIFY","1"),("INSTALLLEVEL","1")])
    table("Directory","Directory Directory_Parent DefaultDir","s72 S72 l255","Directory",[
        ("TARGETDIR",None,"SourceDir"),("LocalAppDataFolder","TARGETDIR","."),("LocalPrograms","LocalAppDataFolder","Programs"),
        ("INSTALLDIR","LocalPrograms","NetScope"),("DesktopFolder","TARGETDIR","."),("ProgramMenuFolder","TARGETDIR",".")])
    components=[("AppFiles","INSTALLDIR"),("DesktopLink","DesktopFolder"),("StartLink","ProgramMenuFolder")]
    table("Component","Component ComponentId Directory_ Attributes Condition KeyPath","s72 S38 s72 i2 S255 S72","Component",
          [(c,guid(c),d,4,None,c+"Reg") for c,d in components])
    table("Registry","Registry Root Key Name Value Component_","s72 i2 l255 L255 L0 s72","Registry",
          [(c+"Reg",1,r"Software\NetScope\Installer",c,"[ProductVersion]",c) for c,_ in components])
    table("File","File Component_ FileName FileSize Version Language Attributes Sequence","s72 s72 l255 i4 S72 S20 I2 i4","File",
          [("NetScopeExe","AppFiles","NetScope.exe",app.stat().st_size,VERSION+".0",None,512,1)])
    table("Feature","Feature Feature_Parent Title Description Display Level Directory_ Attributes","s38 S38 L64 L255 I2 i2 S72 i2","Feature",
          [("Client",None,"NetScope","Windows desktop client",1,1,"INSTALLDIR",0)])
    table("FeatureComponents","Feature_ Component_","s38 s72","Feature_ Component_",[("Client",c) for c,_ in components])
    table("Shortcut","Shortcut Directory_ Name Component_ Target Arguments Description Hotkey Icon_ IconIndex ShowCmd WkDir",
          "s72 s72 l128 s72 s72 S255 L255 I2 S72 I2 I2 S72","Shortcut",
          [(c,d,"NetScope",c,"[#NetScopeExe]",None,"NetScope Network Diagnostics",None,None,None,1,"INSTALLDIR") for c,d in components[1:]])
    table("Media","DiskId LastSequence DiskPrompt Cabinet VolumeLabel Source","i2 i4 L64 S255 S32 S72","DiskId",
          [(1,1,None,"#payload.cab",None,None)])
    actions=[("CostInitialize",800),("FileCost",900),("CostFinalize",1000),("InstallValidate",1400),("InstallInitialize",1500),
             ("ProcessComponents",1600),("UnpublishFeatures",1800),("RemoveRegistryValues",2600),("RemoveShortcuts",3200),
             ("RemoveFiles",3500),("RemoveFolders",3600),("CreateFolders",3700),("InstallFiles",4000),("CreateShortcuts",4500),
             ("WriteRegistryValues",5000),("RegisterUser",6000),("RegisterProduct",6100),("PublishFeatures",6300),
             ("PublishProduct",6400),("InstallFinalize",6600)]
    table("InstallExecuteSequence","Action Condition Sequence","s72 S255 I2","Action",[(a,None,n) for a,n in actions])
    (folder/"payload.cab").write_bytes(cabinet(app))
    digest=hashlib.sha256()
    for f in sorted(folder.iterdir()):
        digest.update(f.name.encode())
        digest.update(f.read_bytes())
    (folder/"package-code.txt").write_text(guid(digest.hexdigest()),encoding="ascii")


def zip_source(path):
    with zipfile.ZipFile(path,"w",compression=zipfile.ZIP_DEFLATED,compresslevel=9) as z:
        z.write(ROOT/"README.md","NetScope/README.md")
        for base in ("windows","src","mac","packaging","tests"):
            for file in sorted((ROOT/base).rglob("*")):
                name=file.relative_to(ROOT)
                if file.is_file() and not any(x.startswith(".") or x=="__pycache__" for x in name.parts) and file.suffix not in (".pyc",".pyo"):
                    z.write(file,"NetScope/"+name.as_posix())
    with zipfile.ZipFile(path) as z:
        if z.testzip() is not None:
            raise IOError("Source archive failed CRC validation")


def build(stage):
    def metadata(title, name):
        f=stage/name
        f.write_text('using System.Reflection;\n[assembly:AssemblyTitle("'+title+'")]\n[assembly:AssemblyProduct("NetScope")]\n'
                     '[assembly:AssemblyCompany("NetScope")]\n[assembly:AssemblyVersion("'+VERSION+'.0")]\n'
                     '[assembly:AssemblyFileVersion("'+VERSION+'.0")]\n',encoding="utf-8")
        return f
    ico=stage/"NetScope.ico"
    make_icon(ico)
    spec=stage/"catalog.json"
    spec.write_text(json.dumps(catalog(),ensure_ascii=False,separators=(",",":")),encoding="utf-8")
    app=stage/"NetScope.exe"
    compile_csharp([metadata("NetScope Network Diagnostics","AppVersion.cs"),*sorted((ROOT/"windows").glob("*.cs"))],app,ico,spec,"catalog.json",
                   "NetScope Network Diagnostics")
    tables=stage/"tables"
    tables.mkdir()
    install_tables(tables,app)
    payload=stage/"installer.zip"
    with zipfile.ZipFile(payload,"w",compression=zipfile.ZIP_DEFLATED,compresslevel=9) as z:
        for f in sorted(tables.iterdir()):
            z.write(f,f.name)
    installer=stage/("NetScope-"+VERSION+"-Windows-Setup.exe")
    compile_csharp([metadata("NetScope Setup","SetupVersion.cs"),ROOT/"packaging/windows/Setup.cs"],installer,ico,payload,"installer.zip",
                   "NetScope Setup")
    source=stage/("NetScope-"+VERSION+"-Source.zip")
    zip_source(source)
    return installer,source


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--stage",type=Path,help="Keep intermediates in a new or empty directory")
    options=parser.parse_args()
    OUTPUT.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as temp:
        stage=(options.stage or Path(temp)).resolve()
        stage.mkdir(parents=True,exist_ok=True)
        if any(stage.iterdir()):
            raise ValueError("Build stage must be empty")
        for src in build(stage):
            fd,partial=tempfile.mkstemp(dir=OUTPUT,suffix=".partial")
            os.close(fd)
            try:
                shutil.copyfile(src,partial)
                os.chmod(partial,0o644)
                os.replace(partial,OUTPUT/src.name)
            finally:
                if os.path.exists(partial):
                    os.unlink(partial)
            print(OUTPUT/src.name,flush=True)


if __name__=="__main__":
    main()
