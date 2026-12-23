"""What each spot of AvatarLab's people is (skin, cloth, leather, hair, hard), as small grey masks for Shaders/People (D164).

AvatarLab doesn't export this, so a work copy (a git archive, never the project itself) gets two changes in src/view/atlas.ts:
  look(p) also returns cls: klass(p), and atlas() draws the base colour (pass 0) with alpha cls/255 instead of l.opacity;
  klass: 50 skin (kind 'skin' or material group 'Skin'), 100 'Fabric', 150 'Leather', 200 hair, 'hairsolid' and 'fur', 250 the rest and 'eye'.
Then export as usual (export_avatarlab.cjs) to data/work/smooth_people and run this from the project's folder. It says whether the
texture layout is still the one in Assets/People/AvatarLab: if not, the characters must be replaced together with the masks.
"""
import json,struct,io,glob,os,numpy as np
from PIL import Image
def load(p):
    b=open(p,'rb').read(); n=struct.unpack('<I',b[12:16])[0]; j=json.loads(b[20:20+n]); B=b[28+n:]
    def im(i): v=j['bufferViews'][j['images'][i]['bufferView']]; o=v.get('byteOffset',0); return Image.open(io.BytesIO(B[o:o+v['byteLength']]))
    pr=j['meshes'][0]['primitives'][0]['attributes']
    def acc(k): a=j['accessors'][pr[k]]; v=j['bufferViews'][a['bufferView']]; o=v.get('byteOffset',0)+a.get('byteOffset',0); return a['count'],B[o:o+a['count']*8]
    return np.array(im(0)),acc('TEXCOORD_0')
out='Assets/People/AvatarLab/masks'; os.makedirs(out,exist_ok=True)
for p in sorted(glob.glob('data/work/smooth_people/*.glb')):
    n=os.path.basename(p); A,ua=load(p); O,uo=load('Assets/People/AvatarLab/'+n)
    same=ua==uo and A.shape[:2]==O.shape[:2] and np.abs(A[...,:3].astype(int)-O[...,:3]).max()
    a=A[...,3]; v,c=np.unique(a,return_counts=True); m=v[c>40]
    snap=np.array([0,50,100,150,200,250]); a=snap[np.abs(a[...,None].astype(int)-snap).argmin(-1)]; a[A[...,3]==255]=0
    Image.fromarray(a.astype('uint8'),'L').save(f'{out}/{n[:-4]}.png',optimize=True)
    print(n,'uv same',ua==uo,'max colour diff',same,dict(zip(v[c>40].tolist(),c[c>40].tolist())),os.path.getsize(f'{out}/{n[:-4]}.png'))
