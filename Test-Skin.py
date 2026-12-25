"""PCSX2 RSK1 preview for a stationary player in a loaded level."""
import argparse
import hashlib
from pathlib import Path
import socket
import struct

from novalis_skin import prepare, require
from skin_locator import handheld, locate, u

serials = {
	'rac1': ('SCUS97199','SCES50916','SCPS15037'),
	'rac2': ('SCUS97268','SCES51607','SCPS15056'),
	'rac3': ('SCUS97353','SCES52456','SCPS15084'),
	'rac4': ('SCUS97465','SCES53285','SCPS15099','SCPS15100'),
	'rac5': ('SCUS97615',),
	'rac6': ('SCUS97623',),
}
storage = 0x02500000
preview = storage + 128


class Pine:
	def __init__(self, port):
		self.conn = socket.create_connection(('127.0.0.1',port),5)
		self.stream = self.conn.makefile('rb')

	def rpc(self, request):
		self.conn.sendall(struct.pack('<I',len(request)+4)+request)
		size = u(self.stream.read(4),0)
		require(5 <= size <= 0x100000, 'Invalid PINE reply')
		data = self.stream.read(size-4)
		require(len(data)==size-4 and data[0]==0, 'PINE rejected operation')
		return data[1:]

	def game(self):
		text = self.rpc(bytes([12]))[4:].rstrip(b'\0').decode('ascii')
		key = ''.join(c for c in text.upper() if c.isalnum())
		return next((g for g,ids in serials.items() if key in ids),None)

	def read(self, address, size):
		require(size%8==0, 'Unaligned read')
		result = bytearray()
		for offset in range(0,size,32768):
			n = min(size-offset,32768)
			data = self.rpc(b''.join(struct.pack('<BI',3,address+i) for i in range(offset,offset+n,8)))
			require(len(data)==n,'Short memory read')
			result.extend(data)
		return bytes(result)

	def write(self,address,data):
		require(len(data)%8==0 and address%8==0, 'Unaligned write')
		for start in range(0,len(data),8192):
			self.rpc(b''.join(struct.pack('<BI',7,address+i)+data[i:i+8] for i in range(start,min(start+8192,len(data)),8)))
		require(self.read(address,len(data))==data,'Write verification failed')


def identity(pine,game,h,actor,expected):
	require(pine.game()==game and pine.read(h,48)==expected,'Model changed. Wait for gameplay and rescan.')
	require(u(pine.read(actor+32,8),4)==h,'Player changed during scan.')


def restore(pine,game):
	info = pine.read(storage,128)
	require(info[:8]==b'RSKTEST1' and info[8:12]==game.encode(), 'No matching active preview')
	h,actor,length,count = struct.unpack_from('<4I',info,12)
	require(0x100000<=h<0x02000000 and 0x400000<=actor<0x02000000 and 0<length<=0x40000, 'Invalid preview record')
	original = info[32:80]
	current = struct.pack('<II',preview,count*0x01000001)+original[8:]
	payload = pine.read(preview,length)
	require(hashlib.sha256(info[:80]+payload).digest()==info[80:112], 'Preview storage changed')
	identity(pine,game,h,actor,current)
	pine.write(h,original[:8])
	require(pine.read(storage,len(info)+length)==info+payload,'Storage changed during restore')
	pine.write(storage,bytes(len(info)+length))
	print('Original draw table restored. Restart the level to reload stock textures.')


def main():
	parser = argparse.ArgumentParser(description=__doc__)
	parser.add_argument('bundle',nargs='?',type=Path)
	parser.add_argument('--port',type=int,default=28011)
	parser.add_argument('--dump',type=Path)
	parser.add_argument('--game',choices=serials)
	parser.add_argument('--class-address',type=lambda x:int(x,0))
	parser.add_argument('--expanded',action='store_true',help='Confirm PCSX2 extra EE memory is enabled for live writes.')
	parser.add_argument('--restore',action='store_true')
	parser.add_argument('--apply',action='store_true',help='Apply trusted preview to PCSX2 with expanded EE RAM enabled.')
	args = parser.parse_args()
	require(not (args.apply or args.restore) or args.expanded,'Confirm extra EE RAM is enabled with --expanded before live writes.')
	if args.dump:
		require(args.game and not args.apply and not args.restore,'Dump checks require --game and are read-only.')
		game = args.game
		memory = args.dump.read_bytes()
	else:
		pine = Pine(args.port)
		game = pine.game()
		require(game and (not args.game or args.game==game),'Unsupported or mismatched running game.')
		if args.restore:
			require(not args.apply and not args.bundle,'Restore takes no bundle or --apply.')
			restore(pine,game)
			return
		# Low EE pages can be unmapped during gameplay. Preserve absolute offsets.
		memory = bytes(0x00100000) + pine.read(0x00100000,0x01f00000)
	if game in ('rac5','rac6'):
		items = list(handheld(memory,game))
		print(f'{game}: {len(items)} skinned resources detected. Inspection only.')
		require(not args.apply and not args.bundle,'This engine needs its own runtime renderer.')
		return
	found = list(locate(memory,game))
	for h,j,actors,slots in found:
		print(f'{game}: class 0x{h:08x}, {j} joints, {len(actors)} actor(s), {len(slots)} texture slots')
	if args.class_address is not None:
		found = [entry for entry in found if entry[0]==args.class_address]
	require(found,'No compatible active stock player. Wait for gameplay or restore the existing preview.')
	if not args.bundle:
		require(not args.apply,'Specify an RSK1 bundle.')
		return
	require(len(found)==1,'Multiple active classes. Choose --class-address from the list.')
	h,j,actors,slots = found[0]
	data,count = prepare(args.bundle.read_bytes(),preview,joints_expected=j,header=32 if game=='rac1' else 16,slots=slots)
	require(len(data)<=0x40000,'Preview exceeds reserved space')
	print(f'{count} packets prepared, {len(data)} bytes.')
	if not args.apply:
		return
	original = memory[h:h+48]
	info = bytearray(128)
	struct.pack_into('<8s4s4I',info,0,b'RSKTEST1',game.encode(),h,actors[0],len(data),count)
	info[32:80] = original
	info[80:112] = hashlib.sha256(info[:80]+data).digest()
	before = pine.read(storage,128+len(data))
	require(not any(before) or before==info+data,'Expanded memory occupied. Restart before changing previews.')
	require(pine.read(0x02000000+h,48)!=original,'Expanded memory aliases base RAM')
	identity(pine,game,h,actors[0],original)
	if not any(before):
		pine.write(storage,info+data)
	identity(pine,game,h,actors[0],original)
	pine.write(h,struct.pack('<II',preview,count*0x01000001))
	print('Preview active. Use --restore before leaving the level.')


if __name__=='__main__':
	try:
		main()
	except (ValueError,OSError,KeyError,struct.error) as e:
		raise SystemExit(str(e))
