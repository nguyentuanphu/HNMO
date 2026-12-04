import sys,struct,glob,os
K=[0xFC,0xCF,0xAB]
D=sys.argv[1]
for f in sys.argv[2:]:
    b=open(os.path.join(D,f),'rb').read()
    print('==',f,len(b))
    print(' raw  ',b[:32].hex(' '))
    x=bytes(c^K[i%3] for i,c in enumerate(b))
    print(' xor0 ',x[:64].hex(' '))
    print(' xor0a',''.join(chr(c) if 32<=c<127 else '.' for c in x[:200]))
    x4=b[:4]+bytes(c^K[i%3] for i,c in enumerate(b[4:]))
    print(' cnt raw',struct.unpack('<I',b[:4])[0],' cnt xor',struct.unpack('<I',x[:4])[0], 'tail raw', b[-4:].hex())
    print(' xor4a',''.join(chr(c) if 32<=c<127 else '.' for c in x4[4:204]))
