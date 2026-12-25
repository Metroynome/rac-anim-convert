"""Temporary NTSC-U Novalis skin test. Requires PCSX2 expanded RAM."""
import hashlib
import pathlib
import socket
import struct
import sys

if not __debug__:
	raise SystemExit("Run with Python assertions enabled.")
if len(sys.argv) != 2:
	raise SystemExit("Usage: python Test-Novalis.py <skin-rac1 output> | --restore")

s=socket.create_connection(('127.0.0.1',28011),3)
stream=s.makefile("rb")
def rpc(data):
	s.sendall(struct.pack('<I',len(data)+4)+data)
	n=struct.unpack('<I',stream.read(4))[0]
	r=stream.read(n-4)
	assert r[0]==0
	return r[1:]
def read(a,n):
	assert n%4==0
	return b''.join(rpc(b''.join(struct.pack('<BI',2,a+i) for i in range(j,min(j+2048,n),4))) for j in range(0,n,2048))
def u(b,i=0):return struct.unpack_from('<I',b,i)[0]
hero=0x0118f180
base=0x02400000
def write(a,b):
	assert len(b)%4==0
	for j in range(0,len(b),2048):
		rpc(b''.join(struct.pack('<BII',6,a+i,u(b,i)) for i in range(j,min(j+2048,len(b)),4)))
	assert read(a,len(b))==b
orig=bytes.fromhex('50f418013f160055')
assert read(hero+8,8)==bytes.fromhex('6f6f3eff8640203f')

dst=0x02420000
active=struct.pack('<II',dst,0x17000017)
from novalis_skin import quad, upload, prepare
preview=0x02440000

def switch(before, after):
	assert read(hero,8)==before
	rpc(bytes([7])+struct.pack('<I',hero)+after)
	assert read(hero,8)==after

if sys.argv[1]=='--restore':
	current=read(hero,8)
	address,flags=struct.unpack('<II',current)
	count=flags&255
	assert address in (dst,0x02430000,preview) and 0<count<128 and flags==count*0x01000001
	assert u(read(address,4))==address+count*16
	switch(current,orig)
	sys.exit()
assert read(hero,8)==orig
b=pathlib.Path(sys.argv[1]).read_bytes()
if b.startswith(b'RSK1'):
	assert read(0x01193850+48,4)==bytes.fromhex('1f343121')
	payload,count=prepare(b,preview)
	assert len(payload)<=0x40000
	old=read(preview,len(payload))
	assert old==payload or not any(old), 'Preview space occupied. Restart before changing skins.'
	if old!=payload:
		write(preview,payload)
	switch(orig,struct.pack('<II',preview,count*0x01000001))
	print(f'Novalis preview active with {count} packets.')
	sys.exit()
if hashlib.sha256(b).hexdigest()!='72edeb0660004c1a4a63611411ad2644ee46fee2bd42307e0a7480eabaf86ec6':
	raise SystemExit('Unknown Novalis test bundle.')
mesh=bytearray(b[:-0x4400])
for i in range(23):
	for field in (0,8):
		pos=i*16+field
		struct.pack_into('<I',mesh,pos,u(mesh,pos)+base)
mesh[880:944]=read(0x01192ff0,64)
pkt=bytearray(mesh[:368])
first=bytearray(mesh[368:944])
t=read(0x011958f0+48,8)
tex=int.from_bytes(t,'little')
assert (tex&0x3fff)==0x355f and (tex>>26)&255==0x77
# Use the unused part of the original hero's 256x256 allocation for this palette.
cb=0x3430
tex=(tex&~(0x3fff<<37))|(cb<<37)
first[-48:-32]=quad(0,0,8,0)
first[-32:-16]=struct.pack('<QQ',tex,6)
first[-16:]=quad(0x60,0,0x14,0)
prefix=upload(cb,16,0,b[-0x4400:-0x4000])+upload(0x355f,128,19,b[-0x4000:])
prefix+=quad(0,0,0,0x50000002)+quad(0x8001,0x10000000,14,0)+quad(0,0,63,0)
struct.pack_into('<II',pkt,0,dst+len(pkt),(len(prefix)+len(first))//16)
payload=pkt+prefix+first

# Stage both buffers before switching the draw table in one PINE write.
for address,data in [(base,mesh),(dst,payload)]:
	current=read(address,len(data))
	# The first packet is replaced by the textured copy. Its original
	# mipmap pointer can change as the game streams textures.
	if address==base and current[:928]==data[:928] and current[944:]==data[944:]:
		continue
	assert not any(current) or current==data, "Expanded memory occupied"
	if current!=data:
		write(address,data)
assert read(hero,8)==orig
switch(orig,active)
print('Novalis test skin active.')
