"""Migrate the verified 0.9.31 base and bake damage UI masks. Requires UnityPy 1.25.4 and Pillow."""
import hashlib
import json
import math
import struct
import sys
import zlib
from pathlib import Path
import UnityPy
from UnityPy.streams import EndianBinaryReader
from PIL import Image, ImageChops, ImageDraw

FLIP_NORMAL_NAMES = {
    'mat_Wyvern_ext1_Normal_flipY',
    'mat_Wyvern_ext2_Normal_flipY',
    'mat_Wyvern_ext3_Normal_flipY',
    'mat_Wyvern_Engine_Normal_flipY',
    'mat_Int1_Normal_flipY',
}
ALL_NORMAL_NAMES = FLIP_NORMAL_NAMES | {'InternalTrim_Normal', 'WyvernAc7Cockpit_N'}
_FMT_SIZES = {0: 4, 1: 2, 2: 1, 3: 1, 4: 1, 5: 1, 6: 2, 7: 2, 8: 4, 9: 4, 10: 4, 11: 4}


def _compute_mesh_streams(chans, vcount):
    streams = {}
    for ch in chans:
        if ch['dimension'] > 0:
            s = ch['stream']
            end = ch['offset'] + ch['dimension'] * _FMT_SIZES[ch['format']]
            streams[s] = max(streams.get(s, 0), end)
    stream_off = {}
    off = 0
    s_keys = sorted(streams)
    for idx, s in enumerate(s_keys):
        stream_off[s] = off
        off += streams[s] * vcount
        if idx < len(s_keys) - 1:
            off = (off + 15) & ~15
    return streams, stream_off


def _recalc_tangents_unity(mesh):
    vd = mesh['m_VertexData']
    vcount = vd['m_VertexCount']
    chans = vd['m_Channels']
    assert chans[0]['stream'] == 0 and chans[0]['offset'] == 0 and chans[0]['format'] == 0 and chans[0]['dimension'] == 3
    assert chans[1]['stream'] == 0 and chans[1]['offset'] == 12 and chans[1]['format'] == 0 and chans[1]['dimension'] == 3
    assert chans[2]['stream'] == 0 and chans[2]['offset'] == 24 and chans[2]['format'] == 0 and chans[2]['dimension'] == 4
    assert chans[4]['format'] == 0 and chans[4]['dimension'] == 2
    streams, stream_off = _compute_mesh_streams(chans, vcount)
    buf = bytearray(vd['m_DataSize'])
    s0_stride = streams[0]
    uv_ch = chans[4]
    uv_base = stream_off[uv_ch['stream']] + uv_ch['offset']
    uv_stride = streams[uv_ch['stream']]

    pos = [struct.unpack_from('<3f', buf, i * s0_stride) for i in range(vcount)]
    nrm = [struct.unpack_from('<3f', buf, i * s0_stride + 12) for i in range(vcount)]
    uv = [struct.unpack_from('<2f', buf, uv_base + i * uv_stride) for i in range(vcount)]

    tan1x = [0.0] * vcount
    tan1y = [0.0] * vcount
    tan1z = [0.0] * vcount
    tan2x = [0.0] * vcount
    tan2y = [0.0] * vcount
    tan2z = [0.0] * vcount

    ib = bytes(mesh['m_IndexBuffer'])
    step = 2 if mesh.get('m_IndexFormat', 0) == 0 else 4
    fmt3 = '<3H' if step == 2 else '<3I'
    for sm in mesh['m_SubMeshes']:
        if sm.get('topology', 0) != 0:
            continue
        start_b = sm['firstByte']
        end_b = start_b + sm['indexCount'] * step
        for boff in range(start_b, end_b - 2 * step + 1, 3 * step):
            i0, i1, i2 = struct.unpack_from(fmt3, ib, boff)
            p0, p1, p2 = pos[i0], pos[i1], pos[i2]
            w0, w1, w2 = uv[i0], uv[i1], uv[i2]
            x1, y1, z1 = p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2]
            x2, y2, z2 = p2[0] - p0[0], p2[1] - p0[1], p2[2] - p0[2]
            s1, t1 = w1[0] - w0[0], w1[1] - w0[1]
            s2, t2 = w2[0] - w0[0], w2[1] - w0[1]
            det = s1 * t2 - s2 * t1
            if abs(det) < 1e-12:
                continue
            sign = 1.0 if det > 0.0 else -1.0
            sdx, sdy, sdz = (t2 * x1 - t1 * x2) * sign, (t2 * y1 - t1 * y2) * sign, (t2 * z1 - t1 * z2) * sign
            tdx, tdy, tdz = (s1 * x2 - s2 * x1) * sign, (s1 * y2 - s2 * y1) * sign, (s1 * z2 - s2 * z1) * sign
            for idx in (i0, i1, i2):
                tan1x[idx] += sdx
                tan1y[idx] += sdy
                tan1z[idx] += sdz
                tan2x[idx] += tdx
                tan2y[idx] += tdy
                tan2z[idx] += tdz

    for i in range(vcount):
        nx, ny, nz = nrm[i]
        nl = math.sqrt(nx * nx + ny * ny + nz * nz)
        if nl > 1e-12:
            nx, ny, nz = nx / nl, ny / nl, nz / nl
        else:
            nx, ny, nz = 0.0, 1.0, 0.0
        tx, ty, tz = tan1x[i], tan1y[i], tan1z[i]
        ndott = nx * tx + ny * ty + nz * tz
        ox, oy, oz = tx - nx * ndott, ty - ny * ndott, tz - nz * ndott
        ol = math.sqrt(ox * ox + oy * oy + oz * oz)
        if ol > 1e-12:
            ox, oy, oz = ox / ol, oy / ol, oz / ol
            cx = ny * oz - nz * oy
            cy = nz * ox - nx * oz
            cz = nx * oy - ny * ox
            w = 1.0 if (cx * tan2x[i] + cy * tan2y[i] + cz * tan2z[i]) >= 0.0 else -1.0
        else:
            ax, ay, az = (1.0, 0.0, 0.0) if abs(nx) < 0.9 else (0.0, 1.0, 0.0)
            cx, cy, cz = ny * az - nz * ay, nz * ax - nx * az, nx * ay - ny * ax
            cl = math.sqrt(cx * cx + cy * cy + cz * cz)
            ox, oy, oz, w = cx / cl, cy / cl, cz / cl, -1.0
        struct.pack_into('<4f', buf, i * s0_stride + 24, ox, oy, oz, w)

    vd['m_DataSize'] = bytes(buf)


def _flip_dxt5nm_green_inplace(ress_buf, off, sz):
    assert sz % 16 == 0, f'Expected DXT5 block-aligned size, got {sz}'
    for pos in range(off, off + sz, 16):
        c0, c1, bits = struct.unpack_from('<HHI', ress_buf, pos + 8)
        assert (c0 >> 11) == 31 and (c1 >> 11) == 31 and c0 >= c1, (
            f'Unexpected DXT5nm block at offset {pos}: c0={c0:#x} c1={c1:#x}'
        )
        c0i = c0 ^ 0x07FF
        c1i = c1 ^ 0x07FF
        if c0i < c1i:
            c0i, c1i = c1i, c0i
            bits ^= 0x55555555
        struct.pack_into('<HHI', ress_buf, pos + 8, c0i, c1i, bits)


def _verify_mesh_tangents(mesh):
    vd = mesh['m_VertexData']
    vcount = vd['m_VertexCount']
    chans = vd['m_Channels']
    streams, stream_off = _compute_mesh_streams(chans, vcount)
    data = bytes(vd['m_DataSize'])
    s0 = streams[0]
    uv_ch = chans[4]
    uv_base = stream_off[uv_ch['stream']] + uv_ch['offset']
    uv_stride = streams[uv_ch['stream']]
    ib = bytes(mesh['m_IndexBuffer'])
    step = 2 if mesh.get('m_IndexFormat', 0) == 0 else 4
    fmt3 = '<3H' if step == 2 else '<3I'
    nt_s = tu_s = bv_s = 0.0
    cnt = 0
    for ti in range(0, min(len(ib) // step, 900), 3):
        i0, i1, i2 = struct.unpack_from(fmt3, ib, ti * step)
        p0 = struct.unpack_from('<3f', data, i0 * s0)
        p1 = struct.unpack_from('<3f', data, i1 * s0)
        p2 = struct.unpack_from('<3f', data, i2 * s0)
        n = struct.unpack_from('<3f', data, i0 * s0 + 12)
        nl = math.sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2])
        if nl <= 1e-12:
            continue
        nx, ny, nz = n[0] / nl, n[1] / nl, n[2] / nl
        t0 = struct.unpack_from('<4f', data, i0 * s0 + 24)
        tl = math.sqrt(t0[0] * t0[0] + t0[1] * t0[1] + t0[2] * t0[2])
        if tl <= 1e-12:
            continue
        tx, ty, tz = t0[0] / tl, t0[1] / tl, t0[2] / tl
        uv0 = struct.unpack_from('<2f', data, uv_base + i0 * uv_stride)
        uv1 = struct.unpack_from('<2f', data, uv_base + i1 * uv_stride)
        uv2 = struct.unpack_from('<2f', data, uv_base + i2 * uv_stride)
        e1x, e1y, e1z = p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2]
        e2x, e2y, e2z = p2[0] - p0[0], p2[1] - p0[1], p2[2] - p0[2]
        du1, dv1 = uv1[0] - uv0[0], uv1[1] - uv0[1]
        du2, dv2 = uv2[0] - uv0[0], uv2[1] - uv0[1]
        det = du1 * dv2 - du2 * dv1
        if abs(det) < 1e-8:
            continue
        inv = 1.0 / det
        ux, uy, uz = (dv2 * e1x - dv1 * e2x) * inv, (dv2 * e1y - dv1 * e2y) * inv, (dv2 * e1z - dv1 * e2z) * inv
        ul = math.sqrt(ux * ux + uy * uy + uz * uz)
        vx, vy, vz = (-du2 * e1x + du1 * e2x) * inv, (-du2 * e1y + du1 * e2y) * inv, (-du2 * e1z + du1 * e2z) * inv
        vl = math.sqrt(vx * vx + vy * vy + vz * vz)
        if ul <= 1e-12 or vl <= 1e-12:
            continue
        ux, uy, uz = ux / ul, uy / ul, uz / ul
        vx, vy, vz = vx / vl, vy / vl, vz / vl
        bx = (ny * tz - nz * ty) * t0[3]
        by = (nz * tx - nx * tz) * t0[3]
        bz = (nx * ty - ny * tx) * t0[3]
        bl = math.sqrt(bx * bx + by * by + bz * bz)
        if bl <= 1e-12:
            continue
        bx, by, bz = bx / bl, by / bl, bz / bl
        nt_s += abs(nx * tx + ny * ty + nz * tz)
        tu_s += tx * ux + ty * uy + tz * uz
        bv_s += bx * vx + by * vy + bz * vz
        cnt += 1
    if cnt == 0:
        return (0, 0.0, 1.0, 1.0)
    return (cnt, nt_s / cnt, tu_s / cnt, bv_s / cnt)


def _normal_integrability(tex):
    img = tex.image
    w, h = img.size
    px = img.tobytes()
    sxy = sxx = syy = 0.0
    for y in range(1, h - 1, 4):
        row_u = (y - 1) * w * 4
        row_c = y * w * 4
        row_d = (y + 1) * w * 4
        for x in range(1, w - 1, 4):
            dnx_dy = px[row_d + x * 4 + 3] - px[row_u + x * 4 + 3]
            dny_dx = px[row_c + (x + 1) * 4 + 1] - px[row_c + (x - 1) * 4 + 1]
            sxy += dnx_dy * dny_dx
            sxx += dnx_dy * dnx_dy
            syy += dny_dx * dny_dx
    return sxy / math.sqrt(sxx * syy) if sxx > 0 and syy > 0 else 0.0


source, output = map(Path, sys.argv[1:])
env = UnityPy.load(str(source))
masks, angles = {}, {}
recalc_mesh_digests = {}
recalc_mesh_lens = {}
flip_normal_ranges = []
for obj in env.objects:
    if obj.type.name == 'Mesh':
        name = obj.peek_name()
        if name == 'WyvernRadarScope':
            radar_id = obj.path_id
            mesh = obj.read_typetree()
            vertices = mesh['m_VertexData']
            assert vertices['m_VertexCount'] == 64 and vertices['m_Channels'][4]['offset'] == 40
            buf = bytearray(vertices['m_DataSize'])
            u, v = zip(*(struct.unpack_from('<ff', buf, offset) for offset in range(40, 64*48, 48)))
            bounds = (min(u), max(u), min(v), max(v))
            if bounds == (114/1024, 462/1024, 136/512, 484/512):
                for offset in range(40, 64*48, 48):
                    uu, vv = struct.unpack_from('<ff', buf, offset)
                    struct.pack_into('<ff', buf, offset, uu + 48/1024, vv + 8/512)
                vertices['m_DataSize'] = bytes(buf)
                obj.save_typetree(mesh)
            else:
                assert bounds == (162/1024, 510/1024, 144/512, 492/512), f'Unexpected WyvernRadarScope UVs: {bounds}'
        elif name == 'WyvernMeshes' or name.startswith('WyvernPart_'):
            mesh = obj.read_typetree()
            _recalc_tangents_unity(mesh)
            obj.save_typetree(mesh)
            recalc_mesh_digests[obj.path_id] = hashlib.sha256(bytes(mesh['m_VertexData']['m_DataSize'])).digest()
            recalc_mesh_lens[obj.path_id] = len(obj.get_raw_data())
    elif obj.type.name == 'Texture2D':
        name = obj.peek_name()
        if name in FLIP_NORMAL_NAMES:
            tt = obj.read_typetree()
            assert tt['m_TextureFormat'] == 12, f'Expected DXT5nm for {name}, got {tt["m_TextureFormat"]}'
            sd = tt['m_StreamData']
            flip_normal_ranges.append((name, sd['offset'], sd['size']))
        elif name.startswith('dmg_') and (name.endswith(('_folded', '_spread')) or name.startswith('dmg_engine_') or name == 'dmg_bg_body'):
            tex = obj.read()
            masks[tex.m_Name] = tex.image.getchannel('A')
    elif obj.type.name == 'Material' and obj.read().m_Name == 'WyvernTargetCamMat':
        material = obj.read_typetree()
        emission, = [slot for key,slot in material['m_SavedProperties']['m_TexEnvs'] if key == '_EmissionMap']
        emission['m_Texture'] = {'m_FileID':0, 'm_PathID':0}
        obj.save_typetree(material)
        material_id = obj.path_id
    elif obj.type.name == 'AnimationClip':
        clip = obj.read_typetree()
        if clip['m_Name'].startswith('WyvernWingtips'):
            curve, = [c for c in clip['m_RotationCurves'] if 'Wingtip_' in c['path']]
            keys = curve['curve']['m_Curve']
            angles[clip['m_Name'][-1]] = [round(math.degrees(2 * math.acos(min(1,abs(k['value']['w'])))),2) for k in keys]
    elif obj.type.name == 'TextAsset' and obj.read().m_Name == 'patch_manifest':
        asset = obj.read()
        manifest = json.loads(asset.m_Script)
        assert manifest['gameVersion'] == '0.34.6' and manifest['schemaVersion'] == 3
        manifest.update(gameVersion='0.35.4', modVersion='0.9.48')
        # Older C11 exports predate the Annex deck tests.
        op, = [op for op in manifest['Ops'] if op['opId'] == 'OpAddAircraftToHangars']
        payload = json.loads(op['payloadJson'])
        assert payload['aircraftJsonKey'] == 'X02S_Strike_Wyvern'
        annex = {'hangarUnitJsonKey': 'AssaultCarrier1', 'hangarNames': ['hangar_R3']}
        if not any(h['hangarUnitJsonKey'] == 'AssaultCarrier1' for h in payload['hangars']):
            payload['hangars'].append(annex)
            op['payloadJson'] = json.dumps(payload, separators=(',', ':'))
        # This private material is embedded as a dependency, not an addressable root.
        # The runtime assigns the live camera feed to the renderer property block.
        for patch in manifest['Patches']:
            patch['PatchLocations'] = [q for q in patch['PatchLocations']
                if not (q['asset']['name'] == 'WyvernTargetCamMat'
                        and q['memberPath'] == 'materialTexture::_EmissionMap')]
        manifest['Patches'] = [p for p in manifest['Patches'] if p['PatchLocations']]
        # RemoveStockVisuals clears the donor meshes. Avoid resolving the
        # ambiguous stock LOD material only for these empty renderer slots.
        lods = [p for p in manifest['Patches'] if
                p['GameAsset']['id'] == 'LOD|UnityEngine.Material, UnityEngine.CoreModule']
        if lods:
            lod, = lods
            from collections import Counter
            empty = Counter()
            for item in env.objects:
                if item.type.name == 'MeshFilter':
                    filt = item.read()
                    name = filt.m_GameObject.read().m_Name
                    if name.endswith('_LOD1') and not filt.m_Mesh.path_id:
                        empty[name] += 1
            slots = lod['PatchLocations']
            assert all(q['asset']['name'] == 'X02S_Strike_Wyvern' and
                       q['componentType'].startswith('UnityEngine.MeshRenderer,') and
                       q['memberPath'] == 'sharedMaterials[0]' for q in slots)
            assert Counter(q['hierarchyPath'].split('/')[-1] for q in slots) == empty
            assert not any(q['hierarchyPath'].endswith('_LOD1') and q['memberPath'] == 'sharedMesh'
                           for p in manifest['Patches'] for q in p['PatchLocations'])
            manifest['Patches'].remove(lod)
        replacements = {
            "railgunHit_dusty": "railgunHit_dirt",
            "bulletImpact1": "bulletImpact_armour1",
            "Multirole1_canopy_int": "multirole1_canopy",
            "compass_turbine": "Jet_Common_Turbine",
            "afterburner": "Jet_Common_Afterburner",
        }
        for patch in manifest['Patches']:
            ref = patch['GameAsset']
            name = ref['asset']['name']
            if name in replacements:
                new = replacements[name]
                assert ref['asset']['locator'] == name
                ref['asset'].update(name=new,locator=new)
                ref['id'] = new + '|' + ref['asset']['type']
        # Unity 6 exposes the old spelling as an obsolete compatibility subclass.
        asset.m_Script = json.dumps(manifest).replace('UnityEngine.PhysicMaterial,', 'UnityEngine.PhysicsMaterial,')
        asset.save()
        manifest_id = obj.path_id

assert angles['L'] == angles['R'] and angles['L'][0] == 90 and angles['L'][-1] < .1
assert all(a >= b for a,b in zip(angles['L'],angles['L'][1:]))
print('Wing clips verified:',len(angles['L']),'keys each')
output.mkdir(exist_ok=True)
size = 192
def union(*layers):
    result = layers[0]
    for layer in layers[1:]:
        result = ImageChops.lighter(result,layer)
    return result

def bake(side):
    def mask(part,state):
        img = masks[f'dmg_{part}_{side}_{state}']
        return img if side=='L' else img.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
    sheets = [Image.new('L',(8*size,8*size)) for _ in range(7)]
    px, py = 131.0, 376.0
    max_deg = 95.0
    occ = Image.new('L',(512,512),0)
    ImageDraw.Draw(occ).polygon([(256,180),(197,264),(151,324),(122,378),(157,416),(256,480)],fill=255)
    keep_outside = ImageChops.invert(occ)
    pocket_lid = Image.new('L',(512,512),0)
    ImageDraw.Draw(pocket_lid).line([(151,324),(123,378)],fill=255,width=3)
    root = mask('wingRoot','spread')
    inner = mask('wing1','spread')
    elev_sp = mask('elevator','spread')
    w2_sp = mask('wing2','spread')
    wt_sp = mask('wingtip','spread')
    prev_min_x = 0
    for i in range(64):
        fold = i/63
        if i == 0:
            elev = elev_sp
        else:
            rx = 204.0
            es = 1.0 + fold * (59.0 / 42.0 - 1.0)
            elev = elev_sp.transform((512,512),Image.Transform.AFFINE,
                (1.0/es,0,rx-rx/es,0,1.0,0),Image.Resampling.BICUBIC)
        theta = math.radians(fold * max_deg)
        c, s = math.cos(theta), math.sin(theta)
        a, b = c, s
        tx = px - (c*px + s*py)
        d, e = -s, c
        ty = py - (-s*px + c*py)
        outer_vis = 1.0 if fold <= 0.90 else max(0.0, (1.0 - fold) / 0.10)
        def rot_outer(img):
            if i == 0:
                return img, img
            raw = img.transform((512,512),Image.Transform.AFFINE,(a,b,tx,d,e,ty),Image.Resampling.BICUBIC)
            clipped = ImageChops.darker(raw, keep_outside)
            if outer_vis < 1.0:
                clipped = clipped.point(lambda v: int(v * outer_vis))
            return clipped, raw
        w2_vis, w2_raw = rot_outer(w2_sp)
        wt_vis, wt_raw = rot_outer(wt_sp)
        lid = pocket_lid.point(lambda v: int(v * min(1.0, fold * 2.5)))
        base = union(root, inner, elev, lid)
        full = union(base, w2_vis, wt_vis)
        fixed = union(base, w2_vis)
        tuck_dmg = max(0.0, (fold - 0.65) / 0.35)
        w2_dmg = ImageChops.lighter(w2_vis, w2_raw.point(lambda v: int(v * tuck_dmg)))
        wt_dmg = ImageChops.lighter(wt_vis, wt_raw.point(lambda v: int(v * tuck_dmg)))
        min_x = full.getbbox()[0]
        assert min_x >= 47 and min_x >= prev_min_x - 1, f'Outward excursion on {side} frame {i}: {min_x} < {prev_min_x}'
        prev_min_x = min_x
        frames = [full, fixed, root, inner, elev, w2_dmg, wt_dmg]
        if i in (0,16,32,47,63):
            print(side,i,'full_min_x=',min_x,'wt_dmg=',wt_dmg.getbbox())
        for sheet,frame in zip(sheets,frames):
            if side=='R':
                frame = frame.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
            frame = frame.resize((size,size),Image.Resampling.LANCZOS).transpose(Image.Transpose.FLIP_TOP_BOTTOM)
            sheet.paste(frame,((i%8)*size,(i//8)*size))
    return sheets

with (output/'wing.frames').open('wb') as stream:
    pack = zlib.compressobj(9,wbits=-15)
    for side in ('L','R'):
        for sheet in bake(side):
            stream.write(pack.compress(sheet.tobytes()))
    for side in ('L','R'):
        engine = masks['dmg_engine_'+side].transpose(Image.Transpose.FLIP_TOP_BOTTOM)
        assert engine.size == (512,512)
        stream.write(pack.compress(engine.tobytes()))
    stream.write(pack.compress(masks['dmg_bg_body'].transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes()))
    stream.write(pack.flush())
assert len(recalc_mesh_digests) == 334, f'Expected 334 GLB meshes, got {len(recalc_mesh_digests)}'
assert len(flip_normal_ranges) == 5, f'Expected 5 _flipY normal maps, got {len(flip_normal_ranges)}'
ress_keys = [k for k in env.file.files if k.endswith('.resS')]
assert len(ress_keys) == 1, f'Expected 1 .resS stream, got {ress_keys}'
ress_key = ress_keys[0]
old_rf = env.file.files[ress_key]
ress_buf = bytearray(old_rf.bytes)
for name, off, sz in flip_normal_ranges:
    _flip_dxt5nm_green_inplace(ress_buf, off, sz)
ress_bytes = bytes(ress_buf)
new_rf = EndianBinaryReader(ress_bytes)
new_rf.flags = old_rf.flags
env.file.files[ress_key] = new_rf

data = env.file.save(packer='lz4')
check = UnityPy.load(data)
original = {o.path_id:o for o in env.objects}
assert len(check.objects)==len(original)
checked_meshes = 0
checked_normals = set()
check_ress_bytes = check.file.files[ress_key].bytes
for name, off, sz in flip_normal_ranges:
    assert check_ress_bytes[off:off + sz] == ress_bytes[off:off + sz], f'Flipped .resS mismatch for {name}'
for o in check.objects:
    if o.path_id == radar_id:
        raw = o.read_typetree()['m_VertexData']['m_DataSize']
        u,v = zip(*(struct.unpack_from('<ff', raw, i*48+40) for i in range(64)))
        assert (min(u),max(u),min(v),max(v)) == (162/1024,510/1024,144/512,492/512)
    elif o.path_id == material_id:
        assert o.read_typetree() == material
    elif o.path_id == manifest_id:
        parsed = json.loads(o.read().m_Script)
        saved, = [op for op in parsed['Ops'] if op['opId'] == 'OpAddAircraftToHangars']
        bays = json.loads(saved['payloadJson'])['hangars']
        assert [h for h in bays if h['hangarUnitJsonKey'] == 'AssaultCarrier1'] == [annex]
        assert not any(p['GameAsset']['asset']['locator'] == 'LOD' for p in parsed['Patches'])
        assert parsed['gameVersion']=='0.35.4' and len(parsed['Patches'])==len(manifest['Patches'])
    elif o.path_id in recalc_mesh_digests:
        assert len(o.get_raw_data()) == recalc_mesh_lens[o.path_id]
        reloaded_mesh = o.read_typetree()
        assert hashlib.sha256(bytes(reloaded_mesh['m_VertexData']['m_DataSize'])).digest() == recalc_mesh_digests[o.path_id]
        cnt, avg_nt, avg_tu, avg_bv = _verify_mesh_tangents(reloaded_mesh)
        if cnt > 0:
            assert avg_nt <= 0.01 and avg_tu >= 0.7 and avg_bv >= 0.7, (
                f'Bad tangents on {o.peek_name()}: |N.T|={avg_nt:.4f} T.dPdu={avg_tu:.4f} B.dPdv={avg_bv:.4f}'
            )
            checked_meshes += 1
    else:
        assert o.get_raw_data()==original[o.path_id].get_raw_data()
    if o.type.name == 'Texture2D' and o.peek_name() in ALL_NORMAL_NAMES:
        tname = o.peek_name()
        corr = _normal_integrability(o.read())
        print(f'  Normal {tname:32s} corr={corr:+.4f}')
        assert corr < -0.25, f'Normal map {tname} is not OpenGL Y+: corr={corr:+.4f}'
        checked_normals.add(tname)
assert checked_normals == ALL_NORMAL_NAMES, f'Missing normal maps: {ALL_NORMAL_NAMES - checked_normals}'
(output/source.name).write_bytes(data)
print(f'Verified {len(original)} objects, {len(manifest["Patches"])} patch groups, {checked_meshes}/{len(recalc_mesh_digests)} recalculated meshes, and {len(flip_normal_ranges)}/{len(checked_normals)} normal maps flipped (all OpenGL OK)')
