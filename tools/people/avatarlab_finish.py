"""Last step for AvatarLab's people (D165): python tools/people/avatarlab_finish.py EXPORTED_DIR
Writes each spot's place on the body at rest into the GLBs as TEXCOORD_2 (x, y) and TEXCOORD_3 (z, 0), which Godot's importer
hands to shaders as CUSTOM0 (Shaders/People: patterns stay on the cloth when it bends), and puts them in Assets/People/AvatarLab.
A character whose texture layout differs from the one there is refused: its mask must be made again first (avatarlab_masks.py).
The camps' people (D166, export_camp.cjs) bring their masks along (name_Kind.png), and their clips in files of their own."""
import glob, io, json, os, shutil, struct, sys
import numpy as np
from PIL import Image

OUT = 'Assets/People/AvatarLab/'

def read(p):
    b = open(p, 'rb').read(); n = struct.unpack('<I', b[12:16])[0]
    return json.loads(b[20:20 + n]), b[28 + n:]

def colours(j, B):
    v = j['bufferViews'][j['images'][0]['bufferView']]; o = v.get('byteOffset', 0)
    return np.array(Image.open(io.BytesIO(B[o:o + v['byteLength']])).convert('RGB')).astype(int)

for p in sorted(glob.glob(sys.argv[1] + '/*.glb')):
    name = os.path.basename(p); kind = p[:-4] + '_Kind.png'
    if name.startswith('Animations_people_'): shutil.copy(p, OUT + 'camp_clips_' + name[-5:]); print(name, 'copied'); continue
    j, B = read(p)
    if os.path.exists(kind):
        a = np.array(Image.open(kind).convert('L')).astype(int); snap = np.array([0, 50, 100, 150, 200, 250])
        Image.fromarray(snap[np.abs(a[..., None] - snap).argmin(-1)].astype('uint8'), 'L').save(OUT + 'masks/' + name[:-4] + '.png', optimize=True)
        print(name, 'mask', dict(zip(*[x.tolist() for x in np.unique(a, return_counts=True)])), end=' ')
    else:
        old = colours(*read(OUT + name)); new = colours(j, B)
        off = np.abs(old - new).max(-1) > 8 if old.shape == new.shape else np.ones(1)
        if off.mean() > 0.001: print(name, 'REFUSED: texture layout changed', round(off.mean() * 100, 2), '%'); continue
    B = bytearray(B); done = {}; tris = verts = 0
    if os.path.exists(kind):      # skin below the ribs is under the clothes, and came through the trousers when a leg bent; legs under a skirt stay
        mask = np.array(Image.open(OUT + 'masks/' + name[:-4] + '.png')); gone = 0; lowest = 0.75 if name[5:-4] in ('danuta', 'f3', 'fo1') else 0
        def acc(i, t, k):
            a = j['accessors'][i]; v = j['bufferViews'][a['bufferView']]; o = v.get('byteOffset', 0) + a.get('byteOffset', 0)
            assert v.get('byteStride', 0) in (0, np.dtype(t).itemsize * k); return o, np.frombuffer(bytes(B[o:o + a['count'] * np.dtype(t).itemsize * k]), t).reshape(-1, k)
        for m in j['meshes']:
            for q in m['primitives']:
                t = {5123: '<u2', 5125: '<u4'}[j['accessors'][q['indices']]['componentType']]; o, ix = acc(q['indices'], t, 1); ix = ix.reshape(-1, 3)
                at = acc(q['attributes']['POSITION'], '<f4', 3)[1][ix]; uv = acc(q['attributes']['TEXCOORD_0'], '<f4', 2)[1][ix].mean(1)
                px = np.clip((uv * mask.shape[0]).astype(int), 0, mask.shape[0] - 1); skin = mask[px[:, 1], px[:, 0]] == 50
                hide = skin & (at[..., 1].max(1) < 1.12) & (at[..., 1].min(1) > lowest) & (np.abs(at[..., 0]).max(1) < 0.35); keep = ix[~hide]
                gone += int(hide.sum()); B[o:o + keep.size * keep.itemsize] = keep.tobytes(); j['accessors'][q['indices']]['count'] = int(keep.size)
        print(gone, 'hidden triangles out', end=' ')
    for m in j['meshes']:
        for q in m['primitives']:
            i = q['attributes']['POSITION']; a = j['accessors'][i]; v = j['bufferViews'][a['bufferView']]
            tris += j['accessors'][q['indices']]['count'] // 3; verts += a['count']
            if i not in done:
                o = v.get('byteOffset', 0) + a.get('byteOffset', 0); s = v.get('byteStride', 12)
                at = np.array([struct.unpack_from('<3f', B, o + k * s) for k in range(a['count'])], '<f4'); ids = []
                for d in (at[:, :2], np.stack([at[:, 2], 0 * at[:, 2]], 1)):
                    B += b'\0' * (-len(B) % 4); raw = d.astype('<f4').tobytes()
                    j['bufferViews'].append({'buffer': 0, 'byteOffset': len(B), 'byteLength': len(raw), 'target': 34962}); B += raw
                    j['accessors'].append({'bufferView': len(j['bufferViews']) - 1, 'componentType': 5126, 'count': a['count'], 'type': 'VEC2'}); ids.append(len(j['accessors']) - 1)
                done[i] = ids
            q['attributes']['TEXCOORD_1'] = q['attributes']['TEXCOORD_0']      # Godot reads the sets in order and stops at a gap
            q['attributes']['TEXCOORD_2'], q['attributes']['TEXCOORD_3'] = done[i]
    B += b'\0' * (-len(B) % 4); j['buffers'][0]['byteLength'] = len(B)
    J = json.dumps(j, separators=(',', ':')).encode(); J += b' ' * (-len(J) % 4)
    open(OUT + name, 'wb').write(struct.pack('<4sII', b'glTF', 2, 28 + len(J) + len(B)) + struct.pack('<I4s', len(J), b'JSON') + J + struct.pack('<I4s', len(B), b'BIN\0') + bytes(B))
    print(name, 'ok', verts, 'vertices', tris, 'triangles')
for p in glob.glob(sys.argv[1] + '/*_Grips.json'): shutil.copy(p, OUT)
