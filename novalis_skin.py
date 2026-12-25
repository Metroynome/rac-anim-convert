"""Prepare an RSK1 RAC1 preview in expanded memory without editing game files."""
import struct
import zlib


def require(ok, message):
	if not ok:
		raise ValueError(message)


def image(png):
	require(png[:8] == b'\x89PNG\r\n\x1a\n', 'Invalid PNG')
	parts = {}
	p = 8
	while p < len(png):
		length, tag = struct.unpack_from('>I4s', png, p)
		end = p + 8 + length
		require(end + 4 <= len(png) and zlib.crc32(png[p+4:end]) == struct.unpack_from('>I', png, end)[0], 'Bad PNG chunk')
		parts.setdefault(tag, bytearray()).extend(png[p+8:end])
		p = end + 4
	w, h, depth, mode, comp, filt, interlace = struct.unpack('>IIBBBBB', parts[b'IHDR'])
	require(w == h and w in (16, 32, 64, 128, 256) and (depth, mode, comp, filt, interlace) == (8, 3, 0, 0, 0), 'Expected a square indexed Wrench PNG')
	decoder = zlib.decompressobj()
	raw = decoder.decompress(parts[b'IDAT'], (w+1)*h+1)
	require(decoder.eof and len(raw) == (w+1)*h, 'Unexpected image size')
	palette = bytearray(1024)
	rgb = parts[b'PLTE']
	alpha = parts.get(b'tRNS', b'')
	require(len(rgb) % 3 == 0 and 0 < len(rgb) <= 768, 'Invalid palette')
	for i in range(len(rgb)//3):
		slot = (i & ~24) | ((i & 8) << 1) | ((i & 16) >> 1)
		palette[4*slot:4*slot+3] = rgb[i*3:i*3+3]
		palette[4*slot+3] = (alpha[i]+1)//2 if i < len(alpha) else 128
	pixels = bytearray()
	step = max(1, w//128)
	for y in range(0, h, step):
		row = y*(w+1)
		require(raw[row] == 0, 'Expected unfiltered Wrench PNG')
		pixels.extend(raw[row+1:row+1+w:step])
	require(max(pixels) < len(rgb)//3, 'Pixel outside palette')
	return w//step, palette, pixels


def quad(*args):return struct.pack('<4I',*args)
def upload(addr,w,fmt,data):
	n=len(data)//16
	return (quad(0,0,0,0x50000005+n)+quad(3,0x10000000,14,0)+quad(0,addr|(max(2 if fmt==19 else 1,(w+63)//64)<<16)|(fmt<<24),80,0)+quad(w,w,82,0)+quad(0,0,83,0)+quad(0x8000|n,0x08000000,0,0)+data)


def prepare(data, address, *, joints_expected=111, header=32, slots=None):
	magic, joints, count, refs, changes, textures, images, width = struct.unpack_from('<4s7I', data)
	require((magic, joints, width) == (b'RSK1', joints_expected, header) and 0 < count < 128, 'Bundle does not match the active skeleton or vertex layout')
	require(32 + count*16 < refs <= refs + changes*8 <= textures <= len(data) and 0 < images <= 8, 'Invalid section layout or too many materials')
	# Prefer a single large indexed allocation for the whole preview.
	if slots is None:
		slots = [(8<<30)|(8<<26)|(19<<20)|0x341f]
	large = next((t for t in slots if (t>>20)&63==19 and (t>>26)&255==0x88),None)
	usable = sorted((t for t in slots if (t>>26)&15 == (t>>30)&15 and 5 <= (t>>26)&15 <= 8),key=lambda t:-(t>>26&15))
	require(images <= (3 if large else len(usable)), 'Not enough native texture slots')
	occupied = set()
	prefix = bytearray()
	tags = {}
	pos = textures
	for i in range(images):
		key, length, w, h = struct.unpack_from('<4I', data, pos)
		pos += 16
		require(key not in tags and pos+length <= len(data), 'Invalid embedded image')
		size, palette, pixels = image(data[pos:pos+length])
		require(w == h and min(w,128) == size, "Texture dimensions disagree")
		pos += (length+15) & ~15
		if large:
			block = (large&0x3fff) + 64*i
			cb = (large&0x3fff) + 208 + 4*i
			fmt = 19
		else:
			slot = usable[i]
			block,cb,fmt = slot&0x3fff, (slot>>37)&0x3fff, (slot>>20)&63
			limit = 1 << ((slot>>26)&15)
			while size > limit:
				pixels = b''.join(pixels[y*size:(y+1)*size:2] for y in range(0,size,2))
				size //= 2
		require(fmt in (19,27) and cb and (block or fmt==27), 'Unusable GS texture slot')
		blocks = max(32,size*size//(256 if fmt==19 else 64))
		region = set(range(block,block+blocks)) | set(range(cb,cb+4))
		require(len(region)==blocks+4 and max(region)<0x4000 and not region.intersection(occupied), 'Overlapping GS allocations')
		occupied.update(region)
		prefix += upload(cb,16,0,palette)
		prefix += upload(block,size,fmt,pixels)
		power = size.bit_length()-1
		stride = max(2 if fmt==19 else 1,size//64)
		tags[key] = (1<<63) | (cb<<37) | (1<<34) | (power<<30) | (power<<26) | (fmt<<20) | (stride<<14) | block
	require(pos == len(data), 'Bad texture allocation')
	prefix += quad(0,0,0,0x50000002) + quad(0x8001,0x10000000,14,0) + quad(0,0,63,0)
	mesh = bytearray(data[32:refs])
	table = bytearray(count*16)
	ranges = []
	for i in range(count):
		a, q, v, flags = struct.unpack_from('<4I', mesh, i*16)
		q &= 0xffff
		a -= 32
		v -= 32
		require(a >= len(table) and a%16 == 0 and 0 < q < 256 and a+q*16 == v and v+(flags&255)*16 <= len(mesh), 'Invalid packet range')
		ranges.append((a,v))
		offset = address + len(prefix)
		struct.pack_into('<4I', table, i*16, address+len(table) if i == 0 else offset+a, q+(len(prefix)//16 if i == 0 else 0), offset+v, flags)
	require(ranges[0][0] == len(table), 'Unexpected packet table')
	for i in range(changes):
		tag, key = struct.unpack_from('<II', data, refs+i*8)
		tag -= 32
		require(key in tags and any(a <= tag <= v-64 for a,v in ranges), 'Invalid material reference')
		require(struct.unpack_from('<I', mesh, tag+40)[0] == 6, 'Expected TEX0')
		# Retain the index byte at +12, including mid-packet material switches.
		mesh[tag:tag+8] = struct.pack('<I', 0x12c) + mesh[tag:tag+4]
		mesh[tag+16:tag+32] = quad(0,0,8,0)
		struct.pack_into('<4Q', mesh, tag+32, tags[key], 6, 0x60, 0x14)
	return table + prefix + mesh[len(table):], count
