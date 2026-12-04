import sys,struct,os
K=[0xFC,0xCF,0xAB]
def unx(b): return bytes(c^K[i%3] for i,c in enumerate(b))
D,f,hdr,size,r=sys.argv[1],sys.argv[2],int(sys.argv[3]),int(sys.argv[4]),int(sys.argv[5])
b=open(os.path.join(D,f),'rb').read()
x=unx(b[hdr+r*size:hdr+(r+1)*size])
for o in range(0,size,16):
    seg=x[o:o+16]
    print('%4d'%o, seg.hex(' '), ''.join(chr(c) if 32<=c<127 else '.' for c in seg))
