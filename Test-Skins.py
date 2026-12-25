"""Conversion checks. Run after dotnet build -c Release."""
from pathlib import Path
import itertools
import math
import json
import struct
import subprocess
import sys
import tempfile
import zlib

from novalis_skin import prepare

root = Path(__file__).resolve().parent
cli = ['dotnet', root/'bin/Release/net10.0/rac-anim-convert.dll']


def run(*args, fail=False):
	r = subprocess.run([*cli, *args], capture_output=True, text=True)
	if (r.returncode == 0) == fail:
		raise RuntimeError(f'{args}: {r.stderr} {r.stdout}')


def portable(folder):
	tri = dict(positions=[[0,0,0],[1,0,0],[0,1,0]], indices=[0,1,2],
		joints=[1,2,3], weights=[[1,0,0],[0,1,0],[0,.25,.75]], lod=1, material=0, part=1)
	mesh = folder/'mesh.json'
	mapping = folder/'map.json'
	mapping.write_text('{"1":0,"2":1,"3":1}')
	clip = json.loads((root/'examples/source.json').read_text())
	rig = json.loads((root/'examples/target.json').read_text())
	source = folder/'clip.json'
	target = folder/'rig.json'
	for a,b in itertools.permutations(range(1,7), 2):
		clip['rig']['game'] = f'rac{a}'
		rig['rig']['game'] = f'rac{b}'
		source.write_text(json.dumps(clip))
		target.write_text(json.dumps(rig))
		motion = folder/f'motion-{a}-{b}.json'
		run('anim',source,target,motion)
		result = json.loads(motion.read_text())
		assert result['rig'] == rig['rig']
		assert [frame['time'] for frame in result['frames']] == [0,1]
		end = result['frames'][1]
		assert end['root'] == [1,0,0]
		assert all(math.isclose(x,y,abs_tol=1e-5) for x,y in zip(end['rotations'][1],clip['frames'][1]['rotations'][1],strict=True))
		mesh.write_text(json.dumps(dict(game=f'rac{a}', defaultLod=1, meshes=[tri,dict(tri,lod=0)])))
		out = folder/f'{a}-{b}.json'
		run('mesh-convert', f'rac{a}', mesh, f'rac{b}', mapping, out)
		result = json.loads(out.read_text())
		assert result['game'] == f'rac{b}' and len(result['meshes']) == 1
		part = result['meshes'][0]
		assert part['joints'] == [0,1] and part['weights'] == [[1,0],[0,1],[0,1]]
	run('mesh-convert','rac6',mesh,'rac1','-','-',fail=True)
	print('30 portable animation and 30 portable mesh directions passed, missing mapping rejected.')


def fixture(joints=111,width=32,images=2):
	def chunk(name,data):
		return struct.pack('>I',len(data))+name+data+struct.pack('>I',zlib.crc32(name+data))
	png = (b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',128,128,8,3,0,0,0))+
		chunk(b'PLTE',bytes([40,90,190]))+chunk(b'IDAT',zlib.compress(bytes(129*128)))+chunk(b'IEND',b''))
	data = bytearray(struct.pack('<4s7I',b'RSK1',joints,1,208,2,224,images,width))
	data += struct.pack('<4I',48,8,176,2)
	for i in range(2):
		data += bytes(40)+struct.pack('<I',6)+bytes(20)
	data += bytes(32)+struct.pack('<4I',48,0,112,images-1)
	for i in range(images):
		data += struct.pack('<4I',i,len(png),128,128)+png+bytes(-len(png)%16)
	return data


def preview():
	data = fixture()
	payload,count = prepare(data,0x02440000)
	assert count == 1
	a,q,v,_ = struct.unpack_from('<4I',payload)
	assert a == 0x02440010 and a+16*q == v
	assert payload[-128:-120] != payload[-64:-56]
	try:
		prepare(data[:-10],0x02440000)
	except (ValueError,struct.error):
		pass
	else:
		raise AssertionError('Truncated texture accepted')
	print('Two-material preview layout and truncation checks passed.')


def native(base):
	games = [base/x for x in ['rac_scus_971_99','gc_scus_972_68_v200','uya_scus_973_53','dl_scus_974_65']]
	hero = 'moby_classes/hero/0_ratchet'
	armor = 'globals/armor/armors/0'
	rigs = {f'rac{i+1}':x/hero for i,x in enumerate(games[:3])}
	rigs.update(rac3mp=games[2]/'moby_classes/unsorted/5916',rac4=games[3]/armor,rac4mp=games[3]/'moby_classes/unsorted/9500')
	for a,rig in rigs.items():
		extra = [rig] if a in ('rac2','rac3') else []
		source = games[int(a[-1])-1]/armor if extra else rig
		for target,dst in rigs.items():
			run('skin-convert',a,source,target,dst,'-',*extra)
		run('auto',source,rigs['rac1'],'-')
	run('skin',rigs['rac3mp'],'rac1','-')
	run('anim',rigs['rac4mp'],'rac3mp','-','--clip','@0')
	run('anim',rigs['rac3mp'],'rac1','-',fail=True)
	run('skin',rigs['rac4mp'],'rac3mp','-','--clip','@0',fail=True)
	run('auto',rigs['rac3mp'],'rac1','-')
	run('auto',rigs['rac4mp'],'rac3mp','-','--clip','@0')
	with tempfile.TemporaryDirectory() as temp:
		folder = Path(temp)
		core = bytearray(0x700)
		struct.pack_into('<I',core,0,0x610)
		core[4],core[8] = 1,92
		struct.pack_into('<I',core,24,0x50)
		struct.pack_into('<f',core,36,0.2)
		struct.pack_into('<4I',core,0x610,0x620,1,0x630,0x01000004)
		struct.pack_into('<8I',core,0x630,0,0,0,1,0,1,32,48)
		core[0x651] = 91 << 1
		(folder/'core.bin').write_bytes(core)
		(folder/'gameinfo.txt').write_text('game: "rac"')
		mapping = folder/'map.json'
		args = ['auto',folder,rigs['rac4'],'-']
		run(*args,fail=True)
		for value in [{}, {'91':107}, {'92':0}]:
			mapping.write_text(json.dumps(value))
			run(*args,'--map',mapping,fail=True)
		mapping.write_text('{"91":106}')
		run(*args,'--map',mapping)
		for i in range(1,92):
			struct.pack_into('<3fI',core,0x50+16*i,1 if i%2 else -1,0,.5,((i-1)//2)<<6)
		(folder/'core.bin').write_bytes(core)
		for name,target in rigs.items():
			saved = folder/'maps'/f'{name}.json'
			auto = folder/f'{name}.bin'
			replay = folder/f'{name}-manual.bin'
			run('skin',folder,target,auto,'--save-map',saved)
			result = json.loads(saved.read_text())
			assert len(result)==92 and result['0']==0 and len(set(result.values()))>1
			run('skin',folder,target,replay,'--map',saved)
			assert auto.read_bytes()==replay.read_bytes()
			default = folder/f'{name}-default.bin'
			run('skin',folder,target,default)
			assert default.read_bytes()==auto.read_bytes()
			result['91'] = 1 if result['91']==0 else 0
			mapping.write_text(json.dumps(result))
			edited = folder/f'{name}-edited.bin'
			run('skin',folder,target,edited,'--map',mapping)
			assert edited.read_bytes()!=auto.read_bytes()
			run('skin',folder,target,'-','--save-map',saved,fail=True)
		run(*args,'--map',mapping,'--save-map',mapping,fail=True)
		struct.pack_into('<I',core,0x50+16+12,1<<6)
		(folder/'core.bin').write_bytes(core)
		run(*args,fail=True)
	print('36 native profile dry runs, auto discovery and custom joint checks passed.')


def levels(base):
	from skin_locator import locate, handheld
	for game in ('rac1','rac2','rac3','rac4','rac5','rac6'):
		for path in sorted((base/game/'eemem').rglob('*.bin')):
			b = path.read_bytes()
			if game in ('rac5','rac6'):
				print(path.name, len(list(handheld(b,game))), 'resources')
				continue
			found = list(locate(b,game))
			menu = any(word in path.stem.lower() for word in ('menu','lobby'))
			assert not (menu and found), path
			if not found:
				print(path.name, 'menu' if menu else 'no player found')
				continue
			for h,j,actors,slots in found:
				width = 32 if game=='rac1' else 16
				for images in (2,1):
					try:
						prepare(fixture(j,width,images),0x02500080,joints_expected=j,header=width,slots=slots)
					except ValueError:
						if images==1:
							raise
						continue
					print(path.name, f'0x{h:08x}', images, 'test material(s)')
					break


if __name__ == '__main__':
	if sys.argv[1:2]==['--levels']:
		levels(Path(sys.argv[2]))
		sys.exit(0)
	run('anim',root/'examples/source.json',root/'examples/target.json','-')
	run('skin',root/'examples/source.json',root/'examples/target.json','-',fail=True)
	with tempfile.TemporaryDirectory() as folder:
		portable(Path(folder))
	preview()
	if len(sys.argv) > 1:
		native(Path(sys.argv[1]))
