import sys,struct,os
K=[0xFC,0xCF,0xAB]
def unx(b): return bytes(c^K[i%3] for i,c in enumerate(b))
D,f,hdr,size=sys.argv[1],sys.argv[2],int(sys.argv[3]),int(sys.argv[4])
n=int(sys.argv[5]) if len(sys.argv)>5 else 4
b=open(os.path.join(D,f),'rb').read()
for r in range(n):
    x=unx(b[hdr+r*size:hdr+(r+1)*size])
    print('rec',r, 'ints',list(struct.unpack('<%di'%(len(x)//4),x[:len(x)//4*4]))[:40])
    print('  asc',''.join(chr(c) if 32<=c<127 else '.' for c in x))
