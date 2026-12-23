import sys,re,os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fbx
P1,P2,P3,P4,P5=11400714785074694791,14029467366897019727,1609587929392839161,9650029242287828579,2870177450012600261;M=2**64-1
rol=lambda x,r:((x<<r)|(x>>(64-r)))&M
def xxh(b):
    n=len(b);i=0
    rnd=lambda a,v:rol((a+v*P2)&M,31)*P1&M
    if n>=32:
        v=[(P1+P2)&M,P2,0,(-P1)&M]
        while i<=n-32:
            for k in range(4): v[k]=rnd(v[k],int.from_bytes(b[i:i+8],'little'));i+=8
        h=(rol(v[0],1)+rol(v[1],7)+rol(v[2],12)+rol(v[3],18))&M
        for k in range(4): h=((h^rnd(0,v[k]))*P1+P4)&M
    else: h=P5
    h=(h+n)&M
    while i<=n-8: h=(rol(h^rnd(0,int.from_bytes(b[i:i+8],'little')),27)*P1+P4)&M;i+=8
    if i<=n-4: h=(rol(h^(int.from_bytes(b[i:i+4],'little')*P1&M),23)*P2+P3)&M;i+=4
    while i<n: h=rol(h^(b[i]*P5&M),11)*P1&M;i+=1
    h^=h>>33;h=h*P2&M;h^=h>>29;h=h*P3&M;h^=h>>32
    return h-2**64 if h>=2**63 else h
if __name__=='__main__':
    A=sys.argv[1];g={}
    for d,_,fs in os.walk(A+'/Models/Environment'):
        for f in fs:
            if f.endswith('.meta'): g[re.search(r'guid: (\w+)',open(d+'/'+f).read())[1]]=d+'/'+f[:-5]
    want={}
    for l in open(sys.argv[2]):
        m=re.search(r'(\d+) m_Mesh: \{fileID: (-?\d+), guid: (\w+)',l)
        if m[3] in g: want.setdefault(g[m[3]],[]).append(int(m[2]))
    for p,ids in want.items():
        top=fbx.read(p);o=[t for t in top if t['name']=='Objects'][0]
        names={x['props'][1].split(b'\0')[0].decode() for x in fbx.find(o,'Geometry')+fbx.find(o,'Model')}
        found={xxh(f'Type:Mesh->{n}{k}'.encode()):n for n in names for k in range(3)}
        ge=fbx.find(o,'Geometry')
        print(os.path.basename(p),names,[found.get(i,i) for i in ids],[(fbx.find(x,'LayerElementNormal') and [ (k['name'],k['props'][0] if not isinstance(k['props'][0],list) else len(k['props'][0])) for k in fbx.find(x,'LayerElementNormal')[0]['kids']]) for x in ge])
