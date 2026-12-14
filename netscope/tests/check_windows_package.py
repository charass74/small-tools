"""Check real PE resources, the embedded cabinet, both Windows shell links and source ZIP."""
import io
import json
import struct
import sys
import zipfile
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]


def embedded(exe):
    assert exe[:2]==b"MZ"
    pe=struct.unpack_from("<I",exe,60)[0]
    assert exe[pe:pe+4]==b"PE\0\0"
    _,sections,_,_,_,optional,_=struct.unpack_from("<HHIIIHH",exe,pe+4)
    opt=pe+24
    assert struct.unpack_from("<H",exe,opt+68)[0]==2, "Expected Windows GUI subsystem"
    directory=opt+(96 if struct.unpack_from("<H",exe,opt)[0]==0x10b else 112)
    def raw(rva,length):
        for i in range(sections):
            _,va,size,off=struct.unpack_from("<IIII",exe,opt+optional+40*i+8)
            if va<=rva and rva+length<=va+size:
                assert off+rva-va+length<=len(exe)
                return off+rva-va
        raise ValueError("Invalid PE section reference")
    clr,clrsize=struct.unpack_from("<II",exe,directory+14*8)
    c=raw(clr,clrsize)
    rva,size=struct.unpack_from("<II",exe,c+24)
    r=raw(rva,size)
    count=struct.unpack_from("<I",exe,r)[0]
    assert count>0 and count+4<=size
    return exe[r+4:r+4+count]


def resources(exe):
    """Return {(type, id): data} from the PE resource directory."""
    pe=struct.unpack_from("<I",exe,60)[0]
    _,sections,_,_,_,optional,_=struct.unpack_from("<HHIIIHH",exe,pe+4)
    opt=pe+24
    directory=opt+(96 if struct.unpack_from("<H",exe,opt)[0]==0x10b else 112)
    rva,_=struct.unpack_from("<II",exe,directory+2*8)
    spans=[struct.unpack_from("<IIII",exe,opt+optional+40*i+8) for i in range(sections)]
    def raw(r):
        return next(off+r-va for _,va,size,off in spans if va<=r<va+size)
    base,found=raw(rva),{}
    def walk(offset,path):
        named,ids=struct.unpack_from("<HH",exe,base+offset+12)
        for i in range(named+ids):
            ident,target=struct.unpack_from("<II",exe,base+offset+16+8*i)
            if target&0x80000000:
                walk(target&0x7FFFFFFF,path+(ident,))
            else:
                data,size,_,_=struct.unpack_from("<IIII",exe,base+target)
                found[path[:2]]=exe[raw(data):raw(data)+size]
    walk(0,())
    return found


def check_resources(exe,description):
    """Icon, version and manifest must be embedded; without the manifest Windows may elevate the setup."""
    found=resources(exe)
    # Mono and Microsoft csc assign different IDs to the group icon.
    groups = [raw for (kind, _), raw in found.items() if kind == 14]
    assert groups, "Missing icon group"
    for group in groups:
        reserved, kind, count = struct.unpack_from("<HHH", group)
        assert reserved == 0 and kind == 1 and count > 0 and len(group) >= 6 + 14 * count
        for index in range(count):
            size, image_id = struct.unpack_from("<IH", group, 6 + index * 14 + 8)
            assert size > 0 and len(found.get((3, image_id), b"")) == size, "Invalid icon image"
    manifest=found.get((24,1),b"")
    assert b'level="asInvoker"' in manifest and b'version="1.4.0.0"' in manifest, "Missing application manifest"
    version=found.get((16,1),b"")
    assert struct.unpack_from("<I",version,40)[0]==0xFEEF04BD and struct.unpack_from("<II",version,48)==(0x00010004,0)
    assert description.encode("utf-16-le") in version and "1.4.0.0".encode("utf-16-le") in version


def unpack_cab(cab):
    sig,_,size,_,offset,_,minor,major,folders,files,flags,_,_=struct.unpack_from("<4sIIIIIBBHHHHH",cab)
    assert (sig,size,major,minor,folders,files,flags)==(b"MSCF",len(cab),1,3,1,1,0)
    blocks,n,compression=struct.unpack_from("<IHH",cab,36)
    assert compression==0
    file_size,foff,folder,_,_,_=struct.unpack_from("<IIHHHH",cab,offset)
    assert (foff,folder)==(0,0)
    name=cab[offset+16:cab.index(b"\0",offset+16)].decode("ascii")
    data=bytearray()
    for _ in range(n):
        checksum,packed,unpacked=struct.unpack_from("<IHH",cab,blocks)
        assert checksum==0 and packed==unpacked and packed<=32768
        data.extend(cab[blocks+8:blocks+8+packed])
        blocks+=8+packed
    assert blocks==len(cab) and len(data)==file_size
    return name,bytes(data)


def table(z,name):
    data=z.read(name+".idt").decode("ascii").splitlines()
    cols=data[0].split("\t")
    assert len(data[1].split("\t"))==len(cols) and data[2].split("\t")[0]==name
    rows=[r.split("\t") for r in data[3:]]
    assert all(len(r)==len(cols) for r in rows)
    return [dict(zip(cols,r)) for r in rows]


def verify(folder):
    installer=folder/"NetScope-1.4.0-Windows-Setup.exe"
    source=folder/"NetScope-1.4.0-Source.zip"
    check_resources(installer.read_bytes(),"NetScope Setup")
    with zipfile.ZipFile(io.BytesIO(embedded(installer.read_bytes()))) as z:
        assert z.testzip() is None
        file_id,app=unpack_cab(z.read("payload.cab"))
        check_resources(app,"NetScope Network Diagnostics")
        catalog=json.loads(embedded(app))
        assert len(catalog["cities"])==5 and sum(s["group"]=="ip" for s in catalog["sites"])==8
        listing=table(z,"File")
        assert len(listing)==1 and listing[0]["FileName"]=="NetScope.exe" and file_id==listing[0]["File"]
        assert int(listing[0]["FileSize"])==len(app)
        dirs={r["Directory"]:r["Directory_Parent"] for r in table(z,"Directory")}
        assert dirs["INSTALLDIR"]=="LocalPrograms" and dirs["LocalPrograms"]=="LocalAppDataFolder"
        links=table(z,"Shortcut")
        assert {(r["Directory_"],r["Name"]) for r in links}=={("DesktopFolder","NetScope"),("ProgramMenuFolder","NetScope")}
        components={r["Component"]:r for r in table(z,"Component")}
        registry={r["Registry"]:r for r in table(z,"Registry")}
        features={r["Component_"] for r in table(z,"FeatureComponents")}
        for link in links:
            assert link["Target"]=="[#"+file_id+"]" and link["WkDir"]=="INSTALLDIR"
            comp=components[link["Component_"]]
            assert comp["Component"] in features and registry[comp["KeyPath"]]["Root"]=="1"
        assert table(z,"Media")[0]["Cabinet"]=="#payload.cab"
        order={r["Action"]:int(r["Sequence"]) for r in table(z,"InstallExecuteSequence")}
        assert order["InstallInitialize"]<order["InstallFiles"]<order["CreateShortcuts"]<order["InstallFinalize"]
        assert order["RemoveShortcuts"]<order["RemoveFiles"]<order["InstallFinalize"]
        properties={r["Property"]:r["Value"] for r in table(z,"Property")}
        assert not properties.get("ALLUSERS") and properties["ProductVersion"]=="1.4.0"
    with zipfile.ZipFile(source) as z:
        assert z.testzip() is None
        names=set(z.namelist())
        assert all(n.startswith("NetScope/") and "/release/" not in n and "/__pycache__/" not in n for n in names)
        for path in ["windows/Desktop.cs","windows/Network.cs","mac/NetScope.swift","src/netcheck.py","src/ui/index.html",
                     "packaging/build.py","packaging/windows/Setup.cs","packaging/windows/build.py","README.md","tests/Check-WindowsInstall.ps1"]:
            assert "NetScope/"+path in names,path
        for name in names:
            assert (ROOT/Path(name).relative_to("NetScope")).read_bytes()==z.read(name),name
    print("Verified Windows installer, native client, embedded CAB, manifests, desktop/start shortcuts, per-user installation and",len(names),"source files.")


if __name__=="__main__":
    verify(Path(sys.argv[1]) if len(sys.argv)>1 else ROOT/"release")
