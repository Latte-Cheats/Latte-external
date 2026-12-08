"""Bake the user-supplied GLB's scene and skin pose for WPF's static 3D renderer.
Keeps the original geometry, UVs, textures, and attribution; scales the whole
character uniformly to the preview coordinate system. Requires Python + numpy.
"""
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parent/'python-deps'))
import json, struct, numpy as np
root=Path(__file__).resolve().parents[1]/'assets'/'preview'
data=(root/'roblox-bacon-hair.glb').read_bytes()
assert data[:4]==b'glTF' and struct.unpack_from('<I',data,4)[0]==2
pos=12;doc=None;binary=None
while pos<len(data):
    length,kind=struct.unpack_from('<II',data,pos);pos+=8;chunk=data[pos:pos+length];pos+=length
    if kind==0x4e4f534a:doc=json.loads(chunk)
    if kind==0x004e4942:binary=chunk
def accessor(index):
    a=doc['accessors'][index];view=doc['bufferViews'][a['bufferView']]
    types={5120:'i1',5121:'u1',5122:'<i2',5123:'<u2',5125:'<u4',5126:'<f4'}
    sizes={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}
    dtype=np.dtype(types[a['componentType']]);n=sizes[a['type']]
    out=np.ndarray((a['count'],n),dtype=dtype,buffer=binary,offset=view.get('byteOffset',0)+a.get('byteOffset',0),strides=(view.get('byteStride',dtype.itemsize*n),dtype.itemsize)).copy()
    if a.get('normalized') and dtype.kind in 'iu':out=out.astype(float)/np.iinfo(dtype).max
    return out
def local(node):
    if 'matrix' in node:return np.array(node['matrix']).reshape(4,4,order='F')
    x,y,z,w=node.get('rotation',[0,0,0,1]);m=np.eye(4)
    m[:3,:3]=[[1-2*y*y-2*z*z,2*x*y-2*z*w,2*x*z+2*y*w],[2*x*y+2*z*w,1-2*x*x-2*z*z,2*y*z-2*x*w],[2*x*z-2*y*w,2*y*z+2*x*w,1-2*x*x-2*y*y]]
    m[:3,:3]=m[:3,:3]@np.diag(node.get('scale',[1,1,1]));m[:3,3]=node.get('translation',[0,0,0]);return m
world={}
def walk(i,parent):
    world[i]=parent@local(doc['nodes'][i])
    for child in doc['nodes'][i].get('children',[]):walk(child,world[i])
for i in doc['scenes'][doc.get('scene',0)]['nodes']:walk(i,np.eye(4))
meshes=[]
for node_id,node in enumerate(doc['nodes']):
    if node_id not in world or 'mesh' not in node:continue
    skin=doc['skins'][node['skin']] if 'skin' in node else None
    if skin:
        inv=accessor(skin['inverseBindMatrices']).reshape(-1,4,4).transpose(0,2,1)
        joints=np.array([world[j]@inv[k] for k,j in enumerate(skin['joints'])])
    for primitive in doc['meshes'][node['mesh']]['primitives']:
        assert primitive.get('mode',4)==4
        attr=primitive['attributes'];p=accessor(attr['POSITION']);n=accessor(attr['NORMAL']);uv=accessor(attr['TEXCOORD_0'])
        if skin:
            weights=accessor(attr['WEIGHTS_0']);ids=accessor(attr['JOINTS_0']).astype(int)
            matrices=(joints[ids]*weights[:,:,None,None]).sum(axis=1)
        else:matrices=np.broadcast_to(world[node_id],(len(p),4,4))
        points=np.einsum('nij,nj->ni',matrices,np.c_[p,np.ones(len(p))])[:,:3]
        normals=np.einsum('nij,nj->ni',np.linalg.inv(matrices[:,:3,:3]).transpose(0,2,1),n)
        normals/=np.maximum(np.linalg.norm(normals,axis=1)[:,None],1e-10)
        indices=accessor(primitive['indices']).astype(int).ravel()
        meshes.append({'positions':points,'normals':normals,'uv':uv,'indices':indices})
allpoints=np.concatenate([m['positions'] for m in meshes]);lo=allpoints.min(axis=0);hi=allpoints.max(axis=0)
scale=5.7/(hi[1]-lo[1]);origin=np.array([(lo[0]+hi[0])/2,lo[1],(lo[2]+hi[2])/2])
for mesh in meshes:
    mesh['positions']=(mesh['positions']-origin)*scale
    for k,v in mesh.items():mesh[k]=np.round(v,7).ravel().tolist() if k!='indices' else v.tolist()
output={'meshes':meshes,'attribution':doc['asset'].get('extras',{}),'source':'roblox-bacon-hair.glb','bounds':{'min':((lo-origin)*scale).tolist(),'max':((hi-origin)*scale).tolist()}}
(root/'model.json').write_text(json.dumps(output,separators=(',',':')))
material=doc['materials'][0]
texture=material.get('extensions',{}).get('KHR_materials_pbrSpecularGlossiness',{}).get('diffuseTexture',material.get('pbrMetallicRoughness',{}).get('baseColorTexture'))
image=doc['images'][doc['textures'][texture['index']]['source']];v=doc['bufferViews'][image['bufferView']];start=v.get('byteOffset',0)
(root/'diffuse.png').write_bytes(binary[start:start+v['byteLength']])
(root/'ATTRIBUTION.json').write_text(json.dumps(output['attribution'],indent=2))
print(json.dumps({'meshes':len(meshes),'vertices':sum(len(m['positions'])//3 for m in meshes),'triangles':sum(len(m['indices'])//3 for m in meshes),'bounds':output['bounds']}))
