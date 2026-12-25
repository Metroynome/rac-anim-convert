"""Find loaded skin classes in EE memory without level-specific addresses."""
import hashlib
import re
import struct
from pathlib import Path

rigs = {
	111: {'96f52cf1d8e4caf9dd4be8b16c441c6b17a5ac996086fbcb8fac1376ff7d8f1c'},
	86: {'015bc4ba807d3ae4f3607ee5ac1e2a54f660ce7612f1ed547e1fdc977ff1c7fb'},
	107: {'671e5f25768e5a1a89ef0760266f4b5c83642c1ce7561e02f97a4a9e13affe63',
		'0e1a260a43d4fe81dc203f701c7033f34ef7225602546f87e7188005303e09af'},
	69: {'4dc832c6f4941b566e2c2ec43b81a79ee773856b25742ccb7b4d1aaffff084ae'}
}


def u(b, p):
	return struct.unpack_from('<I', b, p)[0]


def refs(b, value):
	return (m.start() for m in re.finditer(re.escape(struct.pack('<I', value)), b))


def materials(b, h):
	table = u(b,h+32)
	slots = set()
	for p in range(table,table+16*b[h+4],16):
		if not 0x00100000 <= p <= len(b)-16:
			break
		tag = (u(b,p+12)&0x7fffffff)+16
		if not 0x00100000 <= tag <= len(b)-64 or u(b,tag+40)!=6:
			break
		tex = struct.unpack_from('<Q',b,tag+32)[0]
		if (tex>>20)&63 in (19,27):
			slots.add(tex)
	return sorted(slots)


def locate(b,game):
	classes = {'rac1':(111,), 'rac2':(111,), 'rac3':(111,86), 'rac4':(107,69)}
	if game not in classes:
		raise ValueError('GDE and cooked scenes require separate runtime renderers.')
	scale = bytes.fromhex('5555553e' if game=='rac4' else '5555153e')
	for match in re.finditer(re.escape(scale),b):
		h = match.start()-36
		if h%16 or not 0x00100000 <= h <= len(b)-72:
			continue
		j = b[h+8]
		if j not in classes[game] or not 0 < b[h+4] < 128:
			continue
		bind = u(b,h+24)
		if hashlib.sha256(b[bind:bind+16*j]).hexdigest() not in rigs[j]:
			continue
		table = u(b,h)
		if not 0x00100000 <= table <= len(b)-16*b[h+4] or table%16:
			continue
		if not all(0x00100000 <= u(b,p) < len(b) and 0 < u(b,p+4) < 256 and
			0x00100000 <= u(b,p+8) < len(b) for p in range(table,table+16*b[h+4],16)):
			continue
		# The same bind pose can be shared by many inactive player skins.
		oc = {'rac1':0xa6,'rac2':0xaa,'rac3':0xaa,'rac4':0xbc}[game]
		actors = []
		for ref in refs(b,h):
			a = ref-0x24
			if a%16 or not 0x00400000 <= a <= len(b)-192:
				continue
			actor = struct.unpack_from('<H',b,a+oc)[0]
			if j==111 and actor!=0 or j==107 and actor!=9207:
				continue
			if j == 86 and actor not in (0x16db,0x171c,0x18cb,0x18cc,0x18cf,0x1adc,0x1cfb,0x1cfc,0x1cfd,0x1cfe,
				0x1e07,0x1e4c,0x1e4d,0x1e59,0x1e65,0x1e68,0x1e69,0x1e77,0x1e78,0x1e7a,0x1e83):
				continue
			if j == 69 and not 0x251c <= actor <= 0x2531:
				continue
			if b[a+0x20] >= 128:
				continue
			actors.append(a)
		if actors:
			yield h,j,actors,materials(b,h)


def handheld(b,game):
	# Inventory only. These are loaded resources, not necessarily the active player.
	if game == 'rac5':
		for m in re.finditer(struct.pack('<II',0x10001,0x10000001),b):
			p = m.start()
			if p%16 or p+36>len(b):
				continue
			draw,skel = struct.unpack_from('<II',b,p+28)
			if not (0 < draw <= len(b)-48 and 0 < skel <= len(b)-16):
				continue
			magic,n,table,pose = struct.unpack_from('<4I',b,skel)
			if magic == 0x44444444 and 0<n<=128 and u(b,draw)==2 and 0<table<=len(b)-80*n and 0<pose<=len(b)-48*n:
				yield p,n
	elif game == 'rac6':
		# Only report intact IFF geometry blocks, not arbitrary SKEL strings.
		for m in re.finditer(b'GEOB',b):
			p = m.start()
			if p+8>len(b):
				continue
			end = p+4+u(b,p+4)
			if p+16 < end <= len(b) and b[p+8:p+12]==b'GEOH' and b'SKEL' in b[p+8:end] and b'GLOD' in b[p+8:end]:
				yield p,None


if __name__=='__main__':
	import sys
	for path in sorted(Path(sys.argv[1]).glob('rac[1-4]/eemem/**/*.bin')):
		game = next(d.name for d in path.parents if d.name in ('rac1','rac2','rac3','rac4'))
		b = path.read_bytes()
		print(path.name,[(hex(h),j,len(a),[(hex(t&16383),t>>20&63,t>>26&15) for t in slots[:4]]) for h,j,a,slots in locate(b,game)])
