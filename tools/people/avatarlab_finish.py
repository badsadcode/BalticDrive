"""Last step for AvatarLab's people (D165): python tools/people/avatarlab_finish.py EXPORTED_DIR
Writes each spot's place on the body at rest into the GLBs as TEXCOORD_2 (x, y) and TEXCOORD_3 (z, 0), which Godot's importer
hands to shaders as CUSTOM0 (Shaders/People: patterns stay on the cloth when it bends), and puts them in Assets/People/AvatarLab.
A character whose texture layout differs from the one there is refused: its mask must be made again first (avatarlab_masks.py)."""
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
    name = os.path.basename(p); j, B = read(p); old = colours(*read(OUT + name)); new = colours(j, B)
    off = np.abs(old - new).max(-1) > 8 if old.shape == new.shape else np.ones(1)
    if off.mean() > 0.001: print(name, 'REFUSED: texture layout changed', round(off.mean() * 100, 2), '%'); continue
    B = bytearray(B); done = {}; tris = verts = 0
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
