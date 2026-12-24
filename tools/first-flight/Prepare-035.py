"""Migrate the verified 0.9.31 base and bake damage UI masks. Requires UnityPy 1.25.4 and Pillow."""
import json
import math
import struct
import sys
import zlib
from pathlib import Path
import UnityPy
from PIL import Image, ImageChops, ImageDraw

source, output = map(Path, sys.argv[1:])
env = UnityPy.load(str(source))
masks, angles = {}, {}
for obj in env.objects:
    if obj.type.name == 'Mesh' and obj.peek_name() == 'WyvernRadarScope':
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
    elif obj.type.name == 'Texture2D':
        tex = obj.read()
        if tex.m_Name.startswith('dmg_') and (tex.m_Name.endswith(('_folded', '_spread')) or tex.m_Name.startswith('dmg_engine_') or tex.m_Name == 'dmg_bg_body'):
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
        manifest.update(gameVersion='0.35.4', modVersion='0.9.45')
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
data = env.file.save(packer='lz4')
check = UnityPy.load(data)
original = {o.path_id:o for o in env.objects}
assert len(check.objects)==len(original)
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
    else:
        assert o.get_raw_data()==original[o.path_id].get_raw_data()
(output/source.name).write_bytes(data)
print('Verified',len(original),'objects and',len(manifest['Patches']),'patch groups')
