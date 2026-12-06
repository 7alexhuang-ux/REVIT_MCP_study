import json, struct, sys, zlib
p = sys.argv[1]
d = open(p,'rb').read()
magic, ver, length = struct.unpack('<III', d[:12])
print('magic', hex(magic), 'ver', ver, 'length', length, 'filesize', len(d))
off = 12
j = None; binchunk=None
while off < len(d):
    cl, ct = struct.unpack('<II', d[off:off+8]); off += 8
    chunk = d[off:off+cl]; off += cl
    if ct == 0x4E4F534A: j = json.loads(chunk.decode('utf8'))
    elif ct == 0x004E4942: binchunk = chunk
print('materials:', len(j['materials']))
for i,m in enumerate(j['materials']):
    pbr = m.get('pbrMetallicRoughness',{})
    print(i, m['name'], 'alphaMode=',m.get('alphaMode'), 'cutoff=',m.get('alphaCutoff'), 'tex=',pbr.get('baseColorTexture'), 'bcf=',pbr.get('baseColorFactor'), 'extras=',m.get('extras'))
print('images:', j.get('images'))
print('textures:', j.get('textures'))
print('samplers:', j.get('samplers'))
# which primitives use which materials
use = {}
for mesh in j['meshes']:
    for pr in mesh['primitives']:
        use[pr.get('material')] = use.get(pr.get('material'),0)+1
print('primitive usage by material idx:', use)
# decode image alpha
for im in j.get('images',[]):
    bv = j['bufferViews'][im['bufferView']]
    png = binchunk[bv.get('byteOffset',0): bv.get('byteOffset',0)+bv['byteLength']]
    print('image', im.get('name'), im.get('mimeType'), len(png), 'sig', png[:8])
    # parse PNG
    pos=8; idat=b''
    while pos < len(png):
        ln, = struct.unpack('>I', png[pos:pos+4]); typ = png[pos+4:pos+8]; data = png[pos+8:pos+8+ln]; pos += 12+ln
        if typ==b'IHDR':
            w,h,bd,ct,_,_,_ = struct.unpack('>IIBBBBB', data); print(' IHDR', w,h,'bitdepth',bd,'colortype',ct)
        elif typ==b'IDAT': idat+=data
    raw = zlib.decompress(idat)
    ch = {6:4,2:3,0:1,4:2}[ct]
    stride = w*ch+1
    rows=[]; prev=bytearray(w*ch)
    for y in range(h):
        f = raw[y*stride]; line = bytearray(raw[y*stride+1:(y+1)*stride])
        for x in range(len(line)):
            a = line[x-ch] if x>=ch else 0
            b = prev[x]; c = prev[x-ch] if x>=ch else 0
            if f==1: line[x]=(line[x]+a)&255
            elif f==2: line[x]=(line[x]+b)&255
            elif f==3: line[x]=(line[x]+((a+b)>>1))&255
            elif f==4:
                pa=abs(b-c); pb=abs(a-c); pc=abs(a+b-2*c)
                pr = a if pa<=pb and pa<=pc else (b if pb<=pc else c)
                line[x]=(line[x]+pr)&255
        rows.append(line); prev=line
    if ch==4:
        alphas=[r[i] for r in rows for i in range(3,len(r),4)]
        n=len(alphas); z=sum(1 for a in alphas if a==0); f=sum(1 for a in alphas if a==255)
        print(' alpha: total',n,'zero(hole)',z,'(%.1f%%)'%(100*z/n),'255(solid)',f,'(%.1f%%)'%(100*f/n),'other',n-z-f)
