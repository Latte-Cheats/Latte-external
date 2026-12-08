"""Download public Roblox catalogue reference assets for the offline avatar preview.
The runtime has no network dependency. Roblox retains ownership of these assets.
"""
from pathlib import Path
import urllib.request, gzip, struct, json, re
ROOT = Path(__file__).resolve().parents[1] / 'assets' / 'bacon'
ROOT.mkdir(parents=True, exist_ok=True)
def fetch(asset, name):
    target=ROOT/name
    if target.exists(): return target.read_bytes()
    data=urllib.request.urlopen(f'https://assetdelivery.roblox.com/v1/asset/?id={asset}').read()
    if data[:2]==b'\x1f\x8b': data=gzip.decompress(data)
    target.write_bytes(data)
    return data
def lz4(data):
    out=bytearray(); i=0
    while i<len(data):
        token=data[i]; i+=1; n=token>>4
        if n==15:
            while True:
                v=data[i];i+=1;n+=v
                if v!=255:break
        out+=data[i:i+n];i+=n
        if i>=len(data):break
        off=data[i]|data[i+1]<<8;i+=2;n=token&15
        if n==15:
            while True:
                v=data[i];i+=1;n+=v
                if v!=255:break
        for _ in range(n+4):out.append(out[-off])
    return bytes(out)
def props(data):
    pos=32; counts={}; output={}
    while pos<len(data):
        tag=data[pos:pos+4];compressed,size,_=struct.unpack_from('<III',data,pos+4);pos+=16
        chunk=data[pos:pos+(compressed or size)];pos+=compressed or size
        if compressed:chunk=lz4(chunk)
        if tag==b'INST':
            cid,n=struct.unpack_from('<II',chunk);counts[cid]=struct.unpack_from('<I',chunk,9+n)[0]
        if tag==b'PROP':
            cid,n=struct.unpack_from('<II',chunk);name=chunk[8:8+n].decode();typ=chunk[8+n];raw=chunk[9+n:]
            if typ==1:
                vals=[];p=0
                for _ in range(counts[cid]):
                    length=struct.unpack_from('<I',raw,p)[0];p+=4;vals.append(raw[p:p+length].decode());p+=length
                output[cid,name]=vals
    return output
manifest=[]
for asset,label in [(86500008,'torso'),(86500036,'rightarm'),(86500054,'leftarm'),(86500064,'leftleg'),(86500078,'rightleg')]:
    pr=props(fetch(asset,label+'.rbxm'))
    for (cid,key),names in pr.items():
        if key=='MeshId' and (cid,'Name') in pr:
            for name,url in zip(pr[cid,'Name'],names):
                if not url:continue
                mesh_id=int(re.search(r'\d+$',url).group());filename=name+'.mesh'
                if any(x['name']==name for x in manifest):continue
                d=fetch(mesh_id,filename);manifest.append({'name':name,'file':filename,'asset':mesh_id})
                print(name,mesh_id,len(d),repr(d[:28]))
fetch(83293901,'hair.mesh');fetch(6858317867,'hair.png')
fetch(144076357,'shirt.png');fetch(144076759,'pants.png')
(ROOT/'manifest.json').write_text(json.dumps(manifest,indent=2))
