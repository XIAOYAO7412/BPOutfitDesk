using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using nadena.dev.modular_avatar.core;
namespace XIAOYAO7412.BP {
internal sealed class BodyTree {
    struct Face {
        public Vector3 a,b,c,n,center;
        public int zones;
        public Vector3 Closest(Vector3 p) {
            var ab=b-a;var ac=c-a;var ap=p-a;
            float d1=Vector3.Dot(ab,ap),d2=Vector3.Dot(ac,ap);
            if(d1<=0&&d2<=0)return a;
            var bp=p-b;float d3=Vector3.Dot(ab,bp),d4=Vector3.Dot(ac,bp);
            if(d3>=0&&d4<=d3)return b;
            float vc=d1*d4-d3*d2;
            if(vc<=0&&d1>=0&&d3<=0)return a+ab*(d1/(d1-d3));
            var cp=p-c;float d5=Vector3.Dot(ab,cp),d6=Vector3.Dot(ac,cp);
            if(d6>=0&&d5<=d6)return c;
            float vb=d5*d2-d1*d6;
            if(vb<=0&&d2>=0&&d6<=0)return a+ac*(d2/(d2-d6));
            float va=d3*d6-d5*d4;
            if(va<=0&&d4>=d3&&d5>=d6)return b+(c-b)*((d4-d3)/(d4-d3+d5-d6));
            return a+(ab*vb+ac*vc)/(va+vb+vc);
        }
        public bool Crosses(Vector3 p,Vector3 q) {
            float h=Vector3.Dot(p-a,n),k=Vector3.Dot(q-a,n);
            if(h*k>=0)return false;
            var t=p+(q-p)*(h/(h-k));
            return Vector3.Dot(Vector3.Cross(b-a,t-a),n)>0 && Vector3.Dot(Vector3.Cross(c-b,t-b),n)>0 && Vector3.Dot(Vector3.Cross(a-c,t-c),n)>0;
        }
    }
    public struct Hit {public Vector3 normal,point;public float sq,dist;public bool ok;}
    class Node { public int start,end,mask;public Bounds box;public Node l,r; }
    Face[] fs;Node root;
    public BodyTree(Vector3[] v,int[] triangles,int[] zones) {
        var faces=new List<Face>();
        for(int i=0;i<triangles.Length;i+=3) {
            int x=triangles[i],y=triangles[i+1],z=triangles[i+2];
            var a=v[x];var b=v[y];var c=v[z];
            var n=Vector3.Cross(b-a,c-a);
            int mask=zones[x]|zones[y]|zones[z];
            if(mask==0||n.sqrMagnitude<1e-18f)continue;
            faces.Add(new Face{a=a,b=b,c=c,n=n/n.magnitude,center=(a+b+c)/3,zones=mask});
        }
        fs=faces.ToArray();
        if(fs.Length==0)throw new Exception("所选身体区域没有三角面");
        root=Build(0,fs.Length);
    }
    Node Build(int start,int end) {
        var t=new Node{start=start,end=end,box=new Bounds(fs[start].a,Vector3.zero)};
        for(int i=start;i<end;i++){var f=fs[i];t.box.Encapsulate(f.a);t.box.Encapsulate(f.b);t.box.Encapsulate(f.c);t.mask|=f.zones;}
        if(end-start>8){
            var s=t.box.size;int j=s.x>s.y?0:1;if(s.z>s[j])j=2;
            Array.Sort(fs,start,end-start,Comparer<Face>.Create((u,v)=>u.center[j].CompareTo(v.center[j])));
            int m=(start+end)/2;t.l=Build(start,m);t.r=Build(m,end);
        }
        return t;
    }
    public Hit Near(Vector3 p,int mask,float radius) {
        var best=new Hit{sq=radius*radius};Find(root,p,mask,ref best);return best;
    }
    void Find(Node t,Vector3 p,int mask,ref Hit best){
        if((t.mask&mask)==0)return;
        if(t.l!=null){
            // Reuse both lower bounds for ordering and pruning.
            float dl=t.l.box.SqrDistance(p),dr=t.r.box.SqrDistance(p);
            if(dl<dr){
                if(dl<=best.sq)Find(t.l,p,mask,ref best);
                if(dr<=best.sq)Find(t.r,p,mask,ref best);
            }else{
                if(dr<=best.sq)Find(t.r,p,mask,ref best);
                if(dl<=best.sq)Find(t.l,p,mask,ref best);
            }
            return;
        }
        for(int i=t.start;i<t.end;i++){
            var f=fs[i];if((mask&f.zones)==0)continue;
            var q=f.Closest(p);var v=p-q;float sq=v.sqrMagnitude;
            if(sq>=best.sq)continue;
            best=new Hit{normal=f.n,point=q,sq=sq,ok=true,dist=Vector3.Dot(v,f.n)};
        }
    }
    // Outermost torso contact along the avatar's front/back axis.
    public float Depth(Vector3 p,float sign,float reach) {
        float best=float.NegativeInfinity;
        void Visit(Node t){
            if((t.mask&25)==0)return;
            var lo=t.box.min;var hi=t.box.max;
            if(p.x<lo.x||p.x>hi.x||p.y<lo.y||p.y>hi.y||p.z+reach<lo.z||p.z-reach>hi.z)return;
            if(t.l!=null){Visit(t.l);Visit(t.r);return;}
            for(int i=t.start;i<t.end;i++){
                var f=fs[i];
                if((f.zones&25)==0||Mathf.Abs(f.n.z)<.12f)continue;
                float dz=Vector3.Dot(f.a-p,f.n)/f.n.z;
                if(Mathf.Abs(dz)>reach||dz*sign<=best)continue;
                var q=p+Vector3.forward*dz;
                if(Vector3.Dot(Vector3.Cross(f.b-f.a,q-f.a),f.n)>=0 &&
                   Vector3.Dot(Vector3.Cross(f.c-f.b,q-f.b),f.n)>=0 &&
                   Vector3.Dot(Vector3.Cross(f.a-f.c,q-f.c),f.n)>=0)best=dz*sign;
            }
        }
        Visit(root);return best;
    }

    public bool Cross(Vector3 a,Vector3 b){
        var bb=new Bounds(a,Vector3.zero);bb.Encapsulate(b);return Cross(root,bb,a,b);
    }
    bool Cross(Node t,Bounds bb,Vector3 a,Vector3 b){
        if(!t.box.Intersects(bb))return false;
        if(t.l!=null)return Cross(t.l,bb,a,b)||Cross(t.r,bb,a,b);
        for(int i=t.start;i<t.end;i++)if(fs[i].Crosses(a,b))return true;
        return false;
    }
}
internal static class TightFit {
    internal enum Mode { 保持, 仅防穿, 贴身, 手套适配, 丝袜适配, 宽松, 宽松保留原形, 分区外套, 裤装贴合, 靴子防裂 }
    internal class Options {
        public Dictionary<string,Mode> modes=new Dictionary<string,Mode>();
        public string slots="";
        public Dictionary<string,float> loose=new Dictionary<string,float>();
        public float Extra(string path)=>loose.TryGetValue(path,out var value)?Mathf.Clamp(value,0,14):5;
        public float glove=1f,pull=.90f,stocking=.9f,knee=2f;
        public bool fitted=true;
    }
    // One bit per palm or digit. Never borrow the other hand or a nearby digit.
    // Expand the already collision-corrected surface in local bone cross sections.
    static void Expand(SurfaceFit.Skin s,Dictionary<Transform,string> source,Dictionary<Transform,string> target,
                       Vector3[] delta,float mm,float amount,BodyTree surface,List<BodyTree> layers,Vector3 hip,float torso,Vector3[] guide){
        if(amount<=0)return;
        var axes=new Dictionary<string,(Vector3 p,Vector3 axis,float length,bool end)>();
        void Chain(params string[] chain){
            for(int j=1;j<chain.Length;j++){
                var a=target.FirstOrDefault(k=>k.Value==chain[j-1]).Key;
                var b=target.FirstOrDefault(k=>k.Value==chain[j]).Key;
                if(!a||!b)continue;
                var start=s.root.InverseTransformPoint(a.position);
                var v=s.root.InverseTransformPoint(b.position)-start;
                if(v.magnitude>5*mm)axes[chain[j-1]]=(start,v.normalized,v.magnitude,chain[j].EndsWith("Hand")||chain[j].EndsWith("Foot"));
            }
        }
        Chain("Hips","Spine","Chest","Neck");Chain("Chest","UpperChest","Neck");
        foreach(string side in new[]{"Left","Right"}){
            Chain(side+"Shoulder",side+"UpperArm",side+"LowerArm",side+"Hand");
            Chain(side+"UpperLeg",side+"LowerLeg",side+"Foot");
        }
        var names=s.r.bones.Select(b=>{while(b){if(source.TryGetValue(b,out var name))return name;b=b.parent;}return "";}).ToArray();
        int n=delta.Length;
        var p=new Vector3[n];var d=new Vector3[n];var ids=new int[n];
        var anchors=new List<(Vector3 p,float z)>();
        var weld=new Dictionary<Vector3Int,int>();var locked=new bool[n];
        var adj=new List<int>[n];
        for(int i=0;i<n;i++){
            p[i]=s.points[i]+delta[i];adj[i]=new List<int>();
            var key=Vector3Int.RoundToInt(s.points[i]*(100/mm));
            if(!weld.TryGetValue(key,out ids[i]))weld[key]=ids[i]=i;
            void Add(int index,float w){
                if(w<=0||!axes.TryGetValue(names[index],out var ax))return;
                var q=p[i]-ax.p;float u=Vector3.Dot(q,ax.axis);
                var radial=q-u*ax.axis;
                float fade=ax.end?Mathf.SmoothStep(0,1,Mathf.InverseLerp(.98f,.65f,u/ax.length)):1;
                d[i]+=w*fade*Vector3.ClampMagnitude(radial/(40*mm),1)*(mm*amount);
            }
            var bw=s.w[i];Add(bw.boneIndex0,bw.weight0);Add(bw.boneIndex1,bw.weight1);
            Add(bw.boneIndex2,bw.weight2);Add(bw.boneIndex3,bw.weight3);
            if(d[i].sqrMagnitude<1e-16f)locked[ids[i]]=true;
            if(surface!=null && torso>60*mm && !locked[ids[i]]){
                var q=(p[i]-hip)/torso;
                float Fade(float a,float b,float x)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,x));
                float front=Fade(1.25f,.60f,Mathf.Abs(q.x))*Fade(-.4f,.23f,q.y)*Fade(.02f,.44f,q.z);
                float upper=Fade(.48f,1.12f,q.y)*Fade(2.18f,1.75f,q.y)*Fade(2.04f,1.36f,Mathf.Abs(q.x));
                // Move the front panel as a patch, preserving thickness and open edges.
                float limit=amount*mm;
                float side=Fade(.30f,.72f,Mathf.Abs(q.x));
                float cap=Fade(.68f,1.18f,q.y)*Fade(2.15f,1.82f,q.y)*Fade(2.18f,1.58f,Mathf.Abs(q.x));
                d[i].z-=front*limit*1.36f*(1-Fade(.38f,.82f,Mathf.Abs(q.x)))*(1-Fade(1.16f,1.54f,q.y));
                d[i]+=Vector3.ClampMagnitude(guide[i],1.5f*limit)*cap*(.88f-.66f*front*(1-side));
                if(upper>0 && q.z<0){
                    float sign=Mathf.Sign(q.z);
                    float depth=surface.Depth(p[i],sign,39*mm)+5*mm;
                    foreach(var liner in layers)depth=Mathf.Max(depth,liner.Depth(p[i],sign,39*mm)+4*mm);
                    float need=Mathf.Min(1.68f*limit,depth+3*mm)-d[i].z*sign;
                    if(need>0 && depth>0)
                        anchors.Add((p[i],upper*sign*need));
                }
            }
        }
        if(anchors.Count!=0){
            float radius=Mathf.Min(torso*.19f,42*mm);
            for(int i=0;i<n;i++)if(i==ids[i]&&!locked[i]){
                float up=0,down=0;
                foreach(var a in anchors){
                    float sq=(p[i]-a.p).sqrMagnitude/(radius*radius);
                    if(sq>4)continue;
                    float push=a.z*Mathf.Exp(-sq*.5f);
                    up=Mathf.Max(up,push);down=Mathf.Min(down,push);
                }
                d[i].z+=up+down;
            }
        }
        var t=s.r.sharedMesh.triangles.Select(i=>ids[i]).ToArray();
        var rows=new List<(int a,int b,int c,float f,float cap)>();
        for(int k=0;k<t.Length;k+=3)for(int j=0;j<3;j++){
            int a=t[k+j],b=t[k+(j+1)%3],c=t[k+(j+2)%3];
            if(a==b||b==c||a==c)continue;
            if(!adj[a].Contains(b)){adj[a].Add(b);adj[b].Add(a);rows.Add((a,b,b,0,.21f*Vector3.Distance(p[a],p[b])));}
            var e=p[c]-p[b];float f=Vector3.Dot(p[a]-p[b],e)/Mathf.Max(1e-16f,e.sqrMagnitude);
            if(f>0&&f<1)rows.Add((a,b,c,f,.16f*(p[a]-p[b]-f*e).magnitude));
        }
        var tmp=new Vector3[n];
        for(int pass=0;pass<(surface!=null?12:5);pass++){
            for(int i=0;i<n;i++)if(ids[i]==i&&!locked[i]){
                var sum=d[i];foreach(var j in adj[i])sum+=d[j];
                tmp[i]=Vector3.Lerp(d[i],sum/(1+adj[i].Count),.55f);
            }
            Array.Copy(tmp,d,n);
        }
        for(int pass=0;pass<90;pass++){
            bool changed=false;
            foreach(var r in rows){
                var v=d[r.a]-Vector3.LerpUnclamped(d[r.b],d[r.c],r.f);float len=v.magnitude;
                if(len<=r.cap+.0001f*mm)continue;
                float a=locked[r.a]?0:1,b=locked[r.b]?0:1-r.f,c=locked[r.c]?0:r.f;
                var step=v*((1-r.cap/len)/Mathf.Max(1e-8f,a+b*b+c*c));
                d[r.a]-=a*step;d[r.b]+=b*step;d[r.c]+=c*step;changed=true;
            }
            if(!changed)break;
        }
        for(int i=0;i<n;i++)delta[i]+=d[ids[i]];
    }

    // Smooth in rest space across separate tongue, welt, sole and lace islands.
    // Bone names select the side. No bone transforms or skin weights are changed.
    static Vector3[] Boots(SurfaceFit.Skin skin,Dictionary<Transform,string> source,
        Dictionary<Transform,string> target,Vector3[] guide,float mm,float allowance,BodyTree body){
        var points=skin.points;
        var result=new Vector3[points.Length];
        var zone=skin.r.bones.Select(b=>Zone(b,source)).ToArray();
        var seam=new bool[points.Length];
        bool found=false;
        foreach(var side in new[]{"Left","Right"}){
            var foot=target.FirstOrDefault(pair=>pair.Value==side+"Foot").Key;
            var knee=target.FirstOrDefault(pair=>pair.Value==side+"LowerLeg").Key;
            if(!foot||!knee)continue;
            var ankle=skin.root.InverseTransformPoint(foot.position);
            var leg=skin.root.InverseTransformPoint(knee.position)-ankle;
            float length=leg.magnitude;if(length<80*mm)continue;
            var axis=leg/length;
            int bit=side=="Left"?2:4;
            var indices=Enumerable.Range(0,points.Length).Where(i=>zone[skin.w[i].boneIndex0]==bit).ToArray();
            if(indices.Length==0)continue;
            float floor=indices.Min(i=>points[i].y);
            float sole=ankle.y-floor;
            if(sole<10*mm||sole>length*.65f)continue;
            found=true;
            float cell=Mathf.Clamp(length*.026f,6*mm,14*mm);
            var bins=new Dictionary<Vector3Int,(Vector3 p,Vector3 d,float w)>();
            foreach(int i in indices){
                var key=Vector3Int.FloorToInt(points[i]/cell);
                bins.TryGetValue(key,out var v);
                float w=1+guide[i].magnitude/(3*mm);
                bins[key]=(v.p+points[i]*w,v.d+guide[i]*w,v.w+w);
            }
            var samples=bins.Values.Select(v=>(p:v.p/v.w,d:v.d/v.w)).ToArray();
            foreach(int i in indices){
                var p=points[i];float h=p.y-floor;
                seam[i]=h>=.27f*sole&&h<=1.08f*sole;
                float fade=Mathf.SmoothStep(0,1,Mathf.InverseLerp(sole*.23f,sole*.64f,h));
                if(fade<=0)continue;
                var radial=Vector3.ProjectOnPlane(p-ankle,axis);
                float u=Vector3.Dot(p-ankle,axis)/length;
                float shaft=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.02f,.36f,u));
                float radius=cell*3.4f;float total=0;var sum=Vector3.zero;
                foreach(var v in samples){
                    float t=1-(p-v.p).sqrMagnitude/(radius*radius);
                    if(t<=0)continue;
                    float w=t*t*t*(1+v.d.magnitude/(4*mm));
                    sum+=w*v.d;total+=w;
                }
                var move=sum/Mathf.Max(total,1e-6f);
                result[i]=fade*(move*1.28f+Vector3.ClampMagnitude(radial/(cell*4),1)*(shaft*allowance*mm));
            }
            // Spread residual body contacts across adjoining parts in the same rest-space neighbourhood.
            for(int pass=0;pass<2;pass++){
                var contacts=new List<(Vector3 p,Vector3 move)>();
                foreach(int i in indices){
                    var h=body.Near(points[i]+result[i],bit,15*mm);
                    if(!h.ok||h.dist>=3*mm||h.dist< -12*mm||Mathf.Abs(h.dist)<.55f*Mathf.Sqrt(h.sq))continue;
                    contacts.Add((points[i],h.normal*Mathf.Min(7*mm,4*mm-h.dist)));
                }
                if(contacts.Count==0)break;
                foreach(int i in indices){
                    var p=points[i];
                    float fade=Mathf.SmoothStep(0,1,Mathf.InverseLerp(sole*.23f,sole*.64f,p.y-floor));
                    if(fade<=0)continue;
                    var sum=Vector3.zero;float weight=0,peak=0;
                    foreach(var c in contacts){
                        float t=1-(p-c.p).sqrMagnitude/(cell*cell*10);
                        if(t<=0)continue;
                        sum+=t*t*c.move;weight+=t*t;peak=Mathf.Max(peak,t*t*c.move.magnitude);
                    }
                    if(weight>0)result[i]+=fade*Vector3.ClampMagnitude(sum/weight,peak);
                }
            }
        }
        if(!found)throw new Exception("未找到可用的靴子脚部和小腿骨骼，请确认选择了独立靴子网格。");
        // Bound edge strain and shear within every part, including thin lace triangles.
        var weld=new Dictionary<Vector3Int,int>();
        int Id(int i){
            var key=Vector3Int.RoundToInt(points[i]*(100/mm));
            if(!weld.TryGetValue(key,out int id))weld[key]=id=i;
            return id;
        }
        var tris=skin.r.sharedMesh.triangles.Select(Id).ToArray();
        var rows=new List<(int a,int b,int c,float f,float cap)>();
        for(int k=0;k<tris.Length;k+=3)for(int j=0;j<3;j++){
            int a=tris[k+j],b=tris[k+(j+1)%3],c=tris[k+(j+2)%3];
            if(a==b||a==c||b==c)continue;
            var edge=points[c]-points[b];
            rows.Add((b,c,c,0,.24f*edge.magnitude));
            float f=Vector3.Dot(points[a]-points[b],edge)/Mathf.Max(1e-16f,edge.sqrMagnitude);
            if(f>0&&f<1)rows.Add((a,b,c,f,.19f*(points[a]-points[b]-f*edge).magnitude));
        }
        // Neighbouring pieces may overlap without sharing triangle edges.
        // Bound relative movement only. This does not weld the shoe or change its topology.
        float span=4*mm;
        var cells=new Dictionary<Vector3Int,List<int>>();
        foreach(int i in weld.Values){
            if(!seam[i])continue;
            var key=Vector3Int.FloorToInt(points[i]/span);
            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++){
                if(!cells.TryGetValue(key+new Vector3Int(x,y,z),out var group))continue;
                foreach(int j in group){
                    float dist=Vector3.Distance(points[i],points[j]);
                    if(dist<span)rows.Add((i,j,j,0,.26f*dist));
                }
            }
            if(!cells.TryGetValue(key,out var bucket))cells[key]=bucket=new List<int>();
            bucket.Add(i);
        }
        for(int pass=0;pass<70;pass++){
            bool changed=false;
            foreach(var row in rows){
                var diff=result[row.a]-Vector3.LerpUnclamped(result[row.b],result[row.c],row.f);
                float len=diff.magnitude;if(len<=row.cap+mm*.0001f)continue;
                float f=row.f,g=1-f;
                var correction=diff*((1-row.cap/len)/(1+g*g+f*f));
                result[row.a]-=correction;result[row.b]+=g*correction;result[row.c]+=f*correction;changed=true;
            }
            if(!changed)break;
        }
        for(int i=0;i<result.Length;i++)result[i]=result[Id(i)];
        return result;
    }

    static int HandPart(string name){
        if(name==null)return 0;
        int side=name.StartsWith("Left")?0:name.StartsWith("Right")?6:-1;
        if(side<0)return 0;
        int digit=name.EndsWith("Hand")?0:name.Contains("Thumb")?1:name.Contains("Index")?2:
            name.Contains("Middle")?3:name.Contains("Ring")?4:name.Contains("Little")?5:-1;
        return digit<0?0:1<<(side+digit);
    }
    static Vector3[] Glove(SurfaceFit.Skin s,SurfaceFit.Skin body,Dictionary<Transform,string> source,
                           Dictionary<Transform,string> target,int[] tri,float mm){
        string Name(Transform bone,Dictionary<Transform,string> map){
            while(bone){
                if(map.TryGetValue(bone,out var name)&&HandPart(name)!=0)return name;
                bone=bone.parent;
            }
            return null;
        }
        var bparts=body.r.bones.Select(b=>HandPart(Name(b,target))).ToArray();
        var bz=body.w.Select(w=>bparts[w.boneIndex0]).ToArray();
        var faces=new List<int>();
        for(int i=0;i<tri.Length;i+=3){
            int faceParts=bz[tri[i]]|bz[tri[i+1]]|bz[tri[i+2]];
            int digits=faceParts & ~(1|64);
            if(faceParts==0 || (digits&(digits-1))!=0 || ((faceParts&63)!=0 && (faceParts>>6)!=0))continue;
            faces.Add(tri[i]);faces.Add(tri[i+1]);faces.Add(tri[i+2]);
        }
        if(faces.Count==0)throw new Exception("所选身体表面缺少手部权重，请检查子网格选择。");
        var surface=new BodyTree(body.points,faces.ToArray(),bz);
        var bones=s.r.bones;var parts=bones.Select(b=>HandPart(Name(b,source))).ToArray();
        var offsets=new Vector3[bones.Length];
        for(int i=0;i<bones.Length;i++){
            if(parts[i]==0)continue;
            var name=Name(bones[i],source);
            var src=source.FirstOrDefault(k=>k.Value==name).Key;
            var dst=target.FirstOrDefault(k=>k.Value==name).Key;
            if(src&&dst)offsets[i]=Vector3.ClampMagnitude(s.root.InverseTransformVector(dst.position-src.position),35*mm);
        }
        var p=s.points;int n=p.Length;var ids=new int[n];var group=new Dictionary<Vector3Int,int>();
        var d=new Vector3[n];var part=new int[n];var adj=new List<int>[n];
        for(int i=0;i<n;i++){
            adj[i]=new List<int>();
            var key=Vector3Int.RoundToInt(p[i]*(100/mm));
            if(!group.TryGetValue(key,out ids[i]))group[key]=ids[i]=i;
            var w=s.w[i];part[i]=parts[w.boneIndex0];
            d[i]=offsets[w.boneIndex0]*w.weight0+offsets[w.boneIndex1]*w.weight1+
                 offsets[w.boneIndex2]*w.weight2+offsets[w.boneIndex3]*w.weight3;
        }
        if(!part.Any(x=>x!=0))throw new Exception(s.r.name+" 没有可匹配的手部权重，请检查 MA 映射或改为保持。");
        var t=s.r.sharedMesh.triangles.Select(k=>ids[k]).ToArray();
        var rows=new List<(int a,int b,int c,float f,float cap)>();
        for(int k=0;k<t.Length;k+=3)for(int j=0;j<3;j++){
            int a=t[k+j],b=t[k+(j+1)%3],c=t[k+(j+2)%3];
            if(a==b||a==c||b==c)continue;
            if(!adj[a].Contains(b)){adj[a].Add(b);adj[b].Add(a);rows.Add((a,b,b,0,.255f*(p[a]-p[b]).magnitude));}
            var edge=p[c]-p[b];
            float f=Mathf.Clamp01(Vector3.Dot(p[a]-p[b],edge)/Mathf.Max(1e-16f,edge.sqrMagnitude));
            if(f>0&&f<1)rows.Add((a,b,c,f,.175f*(p[a]-p[b]-f*edge).magnitude));
        }
        // Bound relative motion across the original finger gaps. These constraints
        // affect displacement only and never create edges in the output mesh.
        float span=10*mm;
        var bins=new Dictionary<Vector3Int,List<int>>();
        for(int i=0;i<n;i++)if(i==ids[i] && (part[i]&~65)!=0){
            var key=Vector3Int.FloorToInt(p[i]/span);
            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++){
                if(!bins.TryGetValue(key+new Vector3Int(x,y,z),out var nearby))continue;
                foreach(int j in nearby){
                    if(part[i]==part[j] || (part[i]<64)!=(part[j]<64))continue;
                    float length=Vector3.Distance(p[i],p[j]);
                    if(length<span)rows.Add((i,j,j,0,.24f*length));
                }
            }
            if(!bins.TryGetValue(key,out var bucket))bins[key]=bucket=new List<int>();
            bucket.Add(i);
        }
        var tmp=new Vector3[n];
        for(int round=0;round<12;round++){
            for(int i=0;i<n;i++)if(ids[i]==i && part[i]!=0){
                var h=surface.Near(p[i]+d[i],part[i],12*mm);
                float gap=(part[i]&65)!=0?4*mm:2.5f*mm;
                if(h.ok && h.dist<gap && h.dist> -10*mm && Mathf.Abs(h.dist)>.52f*Mathf.Sqrt(h.sq))
                    d[i]+=h.normal*Mathf.Min(4*mm,(gap-h.dist)*.85f);
            }
            for(int i=0;i<n;i++)if(ids[i]==i){
                var sum=Vector3.zero;int count=0;
                foreach(int j in adj[i])if(part[i]==part[j]){sum+=d[j];count++;}
                tmp[i]=count==0?d[i]:Vector3.Lerp(d[i],sum/count,.13f);
            }
            Array.Copy(tmp,d,n);
            for(int pass=0;pass<(round==11?140:28);pass++){
                bool changed=false;
                foreach(var r in rows){
                    var diff=d[r.a]-Vector3.LerpUnclamped(d[r.b],d[r.c],r.f);
                    float len=diff.magnitude;
                    if(len<=r.cap+mm*.0001f)continue;
                    float f=r.f,g=1-f;var step=diff*((1-r.cap/len)/(1+f*f+g*g));
                    d[r.a]-=step;d[r.b]+=g*step;d[r.c]+=f*step;changed=true;
                }
                if(!changed)break;
            }
        }
        for(int i=0;i<n;i++)d[i]=d[ids[i]];
        return d;
    }

    static int Zone(Transform b,Dictionary<Transform,string> names) {
        while(b){
            if(names.TryGetValue(b,out var n)){
                if(n=="Head")return 0;
                if(n.Contains("Hand")||n.Contains("Distal")||n.Contains("Proximal")||n.Contains("Intermediate"))return n.StartsWith("Left")?32:64;
                if(n.EndsWith("Leg")||n.EndsWith("Foot")||n.EndsWith("Toes"))return n.StartsWith("Left")?2:4;
                if(n.EndsWith("Arm"))return n.StartsWith("Left")?8:16;
                if(n.EndsWith("Shoulder"))return n.StartsWith("Left")?9:17;
                if(n=="Neck"||n=="Spine"||n=="Chest"||n=="UpperChest"||n=="Hips")return 1;
                return 0;
            }
            b=b.parent;
        }
        return 0;
    }
    static int[] Zones(SkinnedMeshRenderer r,Dictionary<Transform,string> map) {
        var bones=r.bones.Select(b=>Zone(b,map)).ToArray();
        return r.sharedMesh.boneWeights.Select(w=>bones[w.boneIndex0]|(w.weight1>.19f?bones[w.boneIndex1]:0)).ToArray();
    }
    class Pose {
        public Matrix4x4[] m;
        public Vector3[] points;
        public Pose(SurfaceFit.Skin skin,Dictionary<Transform,string> map,Dictionary<string,Matrix4x4> rotations) {
            var bone=skin.r.bones.Select(b=>{
                while(b){
                    if(map.TryGetValue(b,out string n)&&rotations.TryGetValue(n,out var mat))return mat;
                    b=b.parent;
                }
                return Matrix4x4.identity;
            }).ToArray();
            m=new Matrix4x4[skin.points.Length];points=new Vector3[m.Length];
            for(int i=0;i<m.Length;i++){
                var w=skin.w[i];
                var t=Matrix4x4.identity;
                for(int k=0;k<3;k++)for(int j=0;j<4;j++)
                    t[k,j]=bone[w.boneIndex0][k,j]*w.weight0+bone[w.boneIndex1][k,j]*w.weight1+
                    bone[w.boneIndex2][k,j]*w.weight2+bone[w.boneIndex3][k,j]*w.weight3;
                m[i]=t;
                points[i]=t.MultiplyPoint3x4(skin.points[i]);
            }
        }
    }
    static Dictionary<string,Matrix4x4> Sample(Transform avatar,Dictionary<Transform,string> map,bool alternate=false){
        var rotations=new Dictionary<string,Matrix4x4>();
        foreach(var side in new[]{"Left","Right"}){
            int sign=side=="Left"?1:-1;
            void Turn(string name,string parent,Vector3 axis,float angle){
                var b=map.FirstOrDefault(pair=>pair.Value==side+name).Key;
                if(!b)return;
                if(!rotations.TryGetValue(side+parent,out var mat))mat=Matrix4x4.identity;
                var pivot=mat.MultiplyPoint3x4(avatar.InverseTransformPoint(b.position));
                rotations[side+name]=Matrix4x4.Translate(pivot)*Matrix4x4.Rotate(Quaternion.AngleAxis(angle,axis))*Matrix4x4.Translate(-pivot)*mat;
            }
            Turn("UpperArm","",Vector3.forward,sign*(alternate?72:58));
            Turn("LowerArm","UpperArm",Vector3.right,alternate?-24:-42);
            Turn("UpperLeg","",Vector3.right,alternate?(sign==-1?-25:0):(sign==1?-32:10));
            Turn("LowerLeg","UpperLeg",Vector3.right,alternate?(sign==-1?42:0):(sign==1?55:12));
        }
        return rotations;
    }
    internal static string Run(Transform avatar,Transform dress,SkinnedMeshRenderer chosen,Options opt,float gapMM,bool save,List<Mesh> temp,SurfaceFit.Output output=null,Dictionary<SkinnedMeshRenderer,Mesh> originals=null){
        var ma=dress.GetComponentInChildren<ModularAvatarMergeArmature>(true);
        if(!ma || !ma.mergeTargetObject || ma.mergeTargetObject.transform.IsChildOf(dress))throw new Exception("请先确认 MA 指向本体");
        var pairs=ma.GetBonesMapping();
        var target=pairs.ToDictionary(p=>p.Item1,p=>p.Item1.name);
        var source=pairs.ToDictionary(p=>p.Item2,p=>p.Item1.name);
        if(!chosen){
            var candidates=avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r=>!r.transform.IsChildOf(dress)&&r.sharedMesh&&r.bones.Count(b=>b&&target.ContainsKey(b))>=6).ToArray();
            if(candidates.Length!=1)throw new Exception("请指定身体网格");
            chosen=candidates[0];
        }
        var body=new SurfaceFit.Skin(chosen,avatar,target,true);
        int[] slots=string.IsNullOrWhiteSpace(opt.slots)?Enumerable.Range(0,chosen.sharedMesh.subMeshCount).ToArray():opt.slots.Replace('，',',').Split(',').Select(int.Parse).Distinct().ToArray();
        if(slots.Any(i=>i<0||i>=chosen.sharedMesh.subMeshCount))throw new Exception("身体子网格序号超出范围");
        int[] tri=slots.SelectMany(i=>chosen.sharedMesh.GetTriangles(i)).ToArray();
        var zones=Zones(chosen,target);
        var tree=new BodyTree(body.points,tri,zones);
        // BP material order changes with the export. Only use positively identified
        // body skin here, or the user's explicit surface selection on other rigs.
        BodyTree hemSkin=null;
        var materials=chosen.sharedMaterials;
        string MaterialName(int i)=>i<materials.Length && materials[i]?materials[i].name:"";
        bool IsLower(int i)=>MaterialName(i).StartsWith("皮肤_下身",StringComparison.Ordinal);
        if(slots.Any(IsLower)){
            var skinIndices=slots.Where(i=>IsLower(i)||MaterialName(i).StartsWith("皮肤_上身",StringComparison.Ordinal))
                                 .SelectMany(i=>chosen.sharedMesh.GetTriangles(i)).ToArray();
            if(skinIndices.Length>0 && skinIndices.Any(i=>zones[i]!=0))
                hemSkin=new BodyTree(body.points,skinIndices,zones);
        }else if(!string.IsNullOrWhiteSpace(opt.slots) && !materials.Any(m=>m && m.name.Contains("__BP_")))hemSkin=tree;
        var upper=slots.Where(i=>MaterialName(i).StartsWith("皮肤_上身",StringComparison.Ordinal)).ToArray();
        var handTri=upper.Length==0?tri:upper.SelectMany(i=>chosen.sharedMesh.GetTriangles(i)).ToArray();
        var turns=Sample(avatar,target);var turnsB=Sample(avatar,target,true);
        var posedB=new BodyTree(new Pose(body,target,turnsB).points,tri,zones);
        var posed=new BodyTree(new Pose(body,target,turns).points,tri,zones);
        float unit=.001f/Mathf.Max(.001f,Mathf.Abs(avatar.lossyScale.y));
        float gap=Mathf.Max(1,gapMM)*unit;
        var hips=target.FirstOrDefault(k=>k.Value=="Hips").Key;
        var chest=target.FirstOrDefault(k=>k.Value=="Chest").Key;
        var hip=hips?avatar.InverseTransformPoint(hips.position):Vector3.zero;
        float torso=hips&&chest?avatar.InverseTransformPoint(chest.position).y-hip.y:0;
        var results=new List<(SkinnedMeshRenderer r,Mesh mesh)>();
        bool restored=false;int before=0,after=0;
        var layers=new List<BodyTree>();
        Mode Choice(SkinnedMeshRenderer r)=>opt.modes.TryGetValue(AnimationUtility.CalculateTransformPath(r.transform,dress),out var m)?m:Mode.保持;
        bool layered=opt.modes.ContainsValue(Mode.分区外套);
        foreach(var r in dress.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderBy(x=>layered&&Choice(x)==Mode.分区外套)){
            string key=AnimationUtility.CalculateTransformPath(r.transform,dress);
            if(!opt.modes.TryGetValue(key,out var mode)||mode==Mode.保持||!r.sharedMesh)continue;
            // Distal sleeve vertices already follow the aligned skeleton. Avoid
            // stacking the coarse back warp on a continuous long-sleeved top.
            bool coat=mode==Mode.分区外套;
            bool preserve=coat||mode==Mode.宽松保留原形;
            if(mode==Mode.靴子防裂 && originals!=null && originals.TryGetValue(r,out var shoeSource))r.sharedMesh=shoeSource;
            if(preserve){
                if(originals==null||!originals.TryGetValue(r,out var aligned)||!aligned)throw new Exception("无法确认衣装原网格，请重新选择原始衣装。");
                r.sharedMesh=aligned;
                if(opt.Extra(key)==0){restored=true;continue;}
            }
            var weights=Zones(r,source);
            bool top=(mode==Mode.仅防穿||mode==Mode.宽松) && weights.Any(w=>(w&1)!=0) &&
                weights.Any(w=>(w&24)!=0) && !weights.Any(w=>(w&6)!=0);
            if(top && !opt.fitted && originals!=null && originals.TryGetValue(r,out var original)){
                var bones=r.bones;
                bool distal(Transform b){
                    while(b){
                        if(source.TryGetValue(b,out var name))return name.EndsWith("LowerArm") || name.EndsWith("Hand");
                        b=b.parent;
                    }
                    return false;
                }
                var distalBones=bones.Select(distal).ToArray();
                if(original.boneWeights.Any(w=>distalBones[w.boneIndex0]))r.sharedMesh=original;
            }
            var skin=new SurfaceFit.Skin(r,avatar,source);
            var v=skin.points;var mask=weights;var indices=r.sharedMesh.triangles;
            Vector3[] rest=v;
            if(mode==Mode.贴身 && originals!=null && originals.TryGetValue(r,out var asset) && asset!=r.sharedMesh){
                var fitted=r.sharedMesh;
                try{r.sharedMesh=asset;rest=skin.Bake();}finally{r.sharedMesh=fitted;}
            }
            bool pants=mode==Mode.裤装贴合;
            bool socks=mode==Mode.丝袜适配;
            float[] extra=null;
            if(socks && opt.knee>0){
                extra=new float[v.Length];
                foreach(var side in new[]{"Left","Right"}){
                    var knee=target.FirstOrDefault(z=>z.Value==side+"LowerLeg").Key;
                    var ankle=target.FirstOrDefault(z=>z.Value==side+"Foot").Key;
                    if(!knee||!ankle)continue;
                    var center=avatar.InverseTransformPoint(knee.position);
                    float radius=Vector3.Distance(center,avatar.InverseTransformPoint(ankle.position))*.38f;
                    int bit=side=="Left"?2:4;
                    for(int i=0;i<v.Length;i++)if((mask[i]&bit)!=0)
                        extra[i]=unit*opt.knee*Mathf.SmoothStep(0,1,Mathf.InverseLerp(radius,radius*.38f,Vector3.Distance(v[i],center)));
                }
            }
            var delta=preserve&&!coat?new Vector3[v.Length]:mode==Mode.手套适配?Glove(skin,body,source,target,handTri,unit):Solve(tree,posed,new Pose(skin,source,turns),posedB,new Pose(skin,source,turnsB),v,mask,indices,socks||mode==Mode.贴身,gap,socks?opt.stocking:opt.pull,unit,hip,torso,rest,hemSkin,extra,pants);
            if(mode==Mode.靴子防裂)delta=Boots(skin,source,target,delta,unit,opt.Extra(key),tree);
            var guide=coat?delta:null;
            if(coat)delta=new Vector3[v.Length];
            if(preserve||mode==Mode.宽松)Expand(skin,source,target,delta,unit,opt.Extra(key),coat?tree:null,layers,hip,torso,guide);
            if(mode==Mode.手套适配 && opt.glove!=1f)
                for(int k=0;k<delta.Length;k++)delta[k]*=Mathf.Clamp01(opt.glove);
            if(layered&&mode==Mode.贴身&&weights.Any(w=>(w&1)!=0)&&!Zones(r,source).Any(w=>(w&6)!=0))
                layers.Add(new BodyTree(v.Select((q,i)=>q+delta[i]).ToArray(),indices,weights));
            if(!delta.Any(p=>p.sqrMagnitude>1e-11f))continue;
            var mesh=skin.Apply(delta);
            mesh.name=r.name+"_TightFit";temp.Add(mesh);
            results.Add((r,mesh));
            for(int i=0;i<v.Length;i++) {
                if(tree.Near(v[i],mask[i],unit*60).dist<-unit)before++;
                if(tree.Near(skin.points[i],mask[i],unit*60).dist<-unit)after++;
            }
        }
        if(restored&&results.Count==0)return "已恢复整体对齐后的原形。";
        if(results.Count==0)throw new Exception("请为需要贴合的网格选择贴身或仅防穿，并检查身体子网格");
        string folder="";
        if(save){
            folder=(output??new SurfaceFit.Output()).Folder();
            if(string.IsNullOrEmpty(folder))throw new Exception("无法保存贴身网格");
            for(int i=0;i<results.Count;i++){
                AssetDatabase.CreateAsset(results[i].mesh,folder+"/Tight_"+i+".asset");
                if(!AssetDatabase.Contains(results[i].mesh))throw new Exception("保存失败 "+results[i].r.name);
            }
        }
        return $"贴身处理 {results.Count} 件，近表面疑似内陷顶点（超过 1 mm）{before} → {after}。{folder}";
    }
    // Accumulate a common displacement across a patch, including seams and narrow strips.
    // Only use outward-facing torso samples. Avoid chasing a thigh through an opening.
    static void FitBands(BodyTree tree,Vector3[] p,Vector3[] delta,int[] mask,int[] id,
                         Vector3 hip,float torso,float gap,float strength,float mm) {
        if(torso<80*mm || strength<=0)return;
        int n=p.Length;
        float pitch=Mathf.Clamp(torso*.12f,22*mm,48*mm);
        var field=new Dictionary<Vector3Int,Vector4>();
        var clearance=new float[n];var attenuation=new float[n];
        var normal=new Vector3[n];
        float Ramp(float lo,float hi,float x)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(lo,hi,x));
        Vector4 Gather(Vector3 q,Vector4 sample,bool write){
            Vector3 cell=(q-hip)/pitch;
            var k=Vector3Int.FloorToInt(cell);
            Vector3 f=cell-(Vector3)k;
            Vector4 sum=Vector4.zero;
            for(int x=0;x<2;x++)for(int y=0;y<2;y++)for(int z=0;z<2;z++){
                float w=(x==0?1-f.x:f.x)*(y==0?1-f.y:f.y)*(z==0?1-f.z:f.z);
                var key=k+new Vector3Int(x,y,z);
                field.TryGetValue(key,out var value);
                if(write)field[key]=value+w*sample;
                else sum+=w*value;
            }
            return sum;
        }
        for(int i=0;i<n;i++){
            if(id[i]!=i || (mask[i]&7)==0)continue;
            var q=p[i]+delta[i];var relative=q-hip;
            float y=relative.y/torso;
            float fade=Ramp(-.48f,-.08f,y)*Ramp(.90f,.58f,y);
            if(fade<=0)continue;
            var radial=new Vector3(relative.x,0,relative.z);
            if(radial.magnitude<.18f*torso || radial.magnitude>.87f*torso)continue;
            var hit=tree.Near(q,relative.x<0?3:5,Mathf.Min(80*mm,torso*.30f));
            if(!hit.ok)continue;
            var axis=radial.normalized;
            if(Mathf.Abs(relative.x)<.16f*torso && relative.z>0)axis=Vector3.forward;
            // Back panels already sit close to the body. Fade out toward the spine.
            fade*=Ramp(-.52f,.05f,axis.z);
            float agree=Vector3.Dot(axis,hit.normal);
            float safe=Ramp(.26f,.70f,agree)*Ramp(.44f,.85f,hit.dist/Mathf.Max(.000001f,Mathf.Sqrt(hit.sq)));
            float spare=Mathf.Max(0,hit.dist-gap*1.12f+mm*.45f);
            float desired=Mathf.Min(23*mm,spare)*safe;
            var step=-Vector3.Lerp(axis,hit.normal,.24f)*desired;
            Gather(q,new Vector4(step.x,step.y,step.z,1),true);
            clearance[i]=spare;
            normal[i]=hit.normal;
            attenuation[i]=fade*safe;
        }
        for(int i=0;i<n;i++){
            if(attenuation[i]<=0 || clearance[i]<=0)continue;
            var sum=Gather(p[i]+delta[i],Vector4.zero,false);
            if(sum.w<.001f)continue;
            var shift=new Vector3(sum.x,sum.y,sum.z)/sum.w;
            if(Vector3.Dot(shift,normal[i])>=0)continue;
            delta[i]+=Vector3.ClampMagnitude(shift,clearance[i]*.96f)*strength*attenuation[i];
        }
    }

    static Vector3[] Solve(BodyTree tree,BodyTree posed,Pose pose,BodyTree posedB,Pose poseB,Vector3[] p,int[] mask,int[] tr,bool tight,float gap,float strength,float mm,Vector3 hip,float torso,Vector3[] rest,BodyTree hemSkin,float[] extra,bool pants){
        int n=p.Length;
        var group=new Dictionary<Vector3Int,int>();
        var id=new int[n];
        for(int i=0;i<n;i++){
            var key=Vector3Int.RoundToInt(p[i]*(100/mm));
            if(!group.TryGetValue(key,out id[i]))group[key]=id[i]=i;
            mask[id[i]]|=mask[i];
            if((mask[i]&24)!=0)mask[id[i]]|=1;
            if((mask[i]&8)!=0)mask[id[i]]|=32;
            if((mask[i]&16)!=0)mask[id[i]]|=64;
            if((mask[i]&1)!=0 && Mathf.Abs(p[i].x)>55*mm)mask[id[i]]|=p[i].x<0?10:20;
            if((mask[i]&6)!=0)mask[id[i]]|=1;
        }
        var edges=new List<int>[n];
        for(int i=0;i<n;i++)edges[i]=new List<int>();
        for(int i=0;i<tr.Length;i+=3)for(int j=0;j<3;j++){
            int x=id[tr[i+j]],y=id[tr[i+(j+1)%3]];
            if(x==y||edges[x].Contains(y))continue;
            edges[x].Add(y);edges[y].Add(x);
        }
        var delta=new Vector3[n];var tmp=new Vector3[n];
        var goal=new Vector3[n];var near=new bool[n];
        for(int i=0;i<n;i++)if(id[i]==i&&mask[i]!=0){
            float waist=pants&&torso>60*mm?Mathf.SmoothStep(0,1,Mathf.InverseLerp(.15f,.38f,(p[i].y-hip.y)/torso)):0;
            var h=tree.Near(p[i],mask[i],mm*(tight||waist>0?70:40));
            if(!h.ok || Mathf.Abs(h.dist)<.45f*Mathf.Sqrt(h.sq))continue;
            near[i]=true;
            float clearance=tight?gap+(extra==null?0:extra[i]):gap+mm*2*(1-waist);
            float amount=clearance-h.dist;
                        if(amount<0){
                if((!tight&&waist==0) || Vector3.Dot(p[i]-h.point,h.normal)<.78f*Mathf.Sqrt(h.sq))amount=0;
                else {
                    amount*=strength*(pants?waist:1);
                    if((mask[i]&1)!=0 && Mathf.Abs(p[i].x)<50*mm && Mathf.Abs(h.normal.x)>.62f)amount*=.15f;
                }
            }
            goal[i]=h.normal*Mathf.Clamp(amount,-43*mm,30*mm);
        }
        for(int pass=0;pass<16;pass++){
            for(int i=0;i<n;i++)if(id[i]==i){
                Vector3 avg=Vector3.zero;
                foreach(int j in edges[i])avg+=delta[j];
                if(edges[i].Count>0)avg/=edges[i].Count;
                var next=Vector3.Lerp(avg,goal[i],near[i]?.19f:.04f);
                if(pass>=5 && mask[i]!=0){
                    float localGap=gap+(extra==null?0:extra[i]);var mB=poseB.m[i];
                    var hitB=posedB.Near(poseB.points[i]+mB.MultiplyVector(next),mask[i],20*mm);
                    if(hitB.ok&&hitB.dist<localGap&&hitB.dist>-16*mm&&Mathf.Abs(hitB.dist)>.6f*Mathf.Sqrt(hitB.sq)){
                        var push=mB.transpose.MultiplyVector(hitB.normal);
                        if(push.sqrMagnitude>.32f)next+=push.normalized*Mathf.Min(7*mm,(localGap-hitB.dist)*.68f);
                    }
                    var m=pose.m[i];
                    var bent=pose.points[i]+m.MultiplyVector(next);
                    var collision=posed.Near(bent,mask[i],22*mm);
                    if(collision.ok && collision.dist<localGap && collision.dist>-17*mm && Mathf.Abs(collision.dist)>.6f*Mathf.Sqrt(collision.sq)){
                        var push=m.transpose.MultiplyVector(collision.normal);
                        if(push.sqrMagnitude>.32f)next+=push.normalized*Mathf.Min(8*mm,(localGap-collision.dist)*.74f);
                    }
                    var h=tree.Near(p[i]+next,mask[i],35*mm);
                    if(h.ok && h.dist<localGap && Mathf.Abs(h.dist)>.5f*Mathf.Sqrt(h.sq))
                        next+=h.normal*Mathf.Min(9*mm,(localGap-h.dist)*.78f);
                }
                tmp[i]=Vector3.Lerp(delta[i],next,.84f);
            }
            for(int i=0;i<n;i++)if(id[i]==i){
                var smooth=Vector3.zero;
                foreach(int j in edges[i])smooth+=tmp[j];
                delta[i]=edges[i].Count==0?tmp[i]:Vector3.Lerp(tmp[i],smooth/edges[i].Count,.40f);
            }
        }
        // Long triangles can cut across a convex body even when their corners clear it.
        var add=new Vector3[n];var hits=new int[n];
        for(int pass=0;pass<4;pass++){
            Array.Clear(add,0,n);Array.Clear(hits,0,n);
            for(int i=0;i<n;i++)if(id[i]==i)foreach(var j in edges[i]){
                if(i>j||mask[i]==0||mask[j]==0)continue;
                var u=p[i]+delta[i];var v=p[j]+delta[j];
                for(int bent=0;bent<3;bent++){
                    var sample=bent==2?poseB:pose;
                    var x=bent==0?u:sample.m[i].MultiplyPoint3x4(u);
                    var y=bent==0?v:sample.m[j].MultiplyPoint3x4(v);
                    var surface=bent==0?tree:bent==2?posedB:posed;
                    if(!surface.Cross(x,y))continue;
                    var h=surface.Near((x+y)*.5f,mask[i]|mask[j],20*mm);
                    if(!h.ok||h.dist>gap)continue;
                    float step=Mathf.Clamp(gap-h.dist,mm,6*mm);
                    add[i]+=step*(bent==0?h.normal:sample.m[i].transpose.MultiplyVector(h.normal));hits[i]++;
                    add[j]+=step*(bent==0?h.normal:sample.m[j].transpose.MultiplyVector(h.normal));hits[j]++;
                }
            }
            for(int i=0;i<n;i++)if(hits[i]>0)add[i]/=hits[i];
            for(int i=0;i<n;i++)if(id[i]==i){
                var sum=Vector3.zero;
                foreach(int j in edges[i])sum+=add[j];
                delta[i]+=.53f*add[i]+.47f*sum/Mathf.Max(1,edges[i].Count);
            }
        }
        // Filter in rest space first so opposite sides of thin trim move together.
        float cell=mm*(tight?14f:7f);
        var bins=new Dictionary<Vector3Int,List<int>>();
        for(int i=0;i<n;i++)if(id[i]==i){
            var key=Vector3Int.FloorToInt(p[i]/cell);
            if(!bins.TryGetValue(key,out var list))bins[key]=list=new List<int>();
            list.Add(i);
        }
        for(int i=0;i<n;i++)if(id[i]==i){
            var key=Vector3Int.FloorToInt(p[i]/cell);
            Vector3 sum=Vector3.zero;float total=0;
            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++){
                if(!bins.TryGetValue(key+new Vector3Int(x,y,z),out var list))continue;
                foreach(int j in list){
                    if((mask[i]&mask[j])==0)continue;
                    float w=1-(p[i]-p[j]).sqrMagnitude/(cell*cell);
                    if(w<=0)continue;
                    sum+=w*w*delta[j];total+=w*w;
                }
            }
            tmp[i]=total>0?Vector3.Lerp(delta[i],sum/total,.88f):delta[i];
        }
        Array.Copy(tmp,delta,n);
        // Each row limits the change of an edge or of the altitude to the longest edge.
        // Projection constrains shear even on skinny triangles with unchanged area.
        bool lower(int i)=>torso>0 && p[i].y<hip.y-torso*1.55f && (mask[i]&6)!=0;
        var rows=new List<(int x,int y,int z,float t,float cap)>();
        for(int i=0;i<n;i++)if(id[i]==i)foreach(int j in edges[i])if(j>i){
            float distance=Vector3.Distance(p[i],p[j]);
            float limit=tight?Mathf.Lerp(.14f,.30f,Mathf.InverseLerp(2*mm,16*mm,distance)):lower(i)?.32f:.34f;
            rows.Add((i,j,j,0,distance*limit));
        }
        for(int k=0;k<tr.Length;k+=3){
            int x=id[tr[k]],y=id[tr[k+1]],z=id[tr[k+2]];
            if(x==y||y==z||x==z)continue;
            float a=(p[y]-p[x]).sqrMagnitude,b=(p[z]-p[y]).sqrMagnitude,c=(p[x]-p[z]).sqrMagnitude;
            if(b>=a&&b>=c)(x,y,z)=(y,z,x);
            else if(c>=a)(x,y,z)=(z,x,y);
            var line=p[y]-p[x];
            float t=Mathf.Clamp01(Vector3.Dot(p[z]-p[x],line)/Mathf.Max(line.sqrMagnitude,1e-16f));
            float height=(p[z]-p[x]-t*line).magnitude;
            rows.Add((z,x,y,t,height*(tight?.22f:lower(x)?.29f:.33f)));
        }
        // Recheck the calf and foot after projection. Long edges may cut through
        // the shin even if both ends clear the surface.
        bool legs=Enumerable.Range(0,n).Any(lower);
        for(int round=0;round<(legs?11:3);round++){
            if(round>2){
                Array.Clear(add,0,n);
                float margin=Mathf.Clamp(gap+mm,5*mm,6.5f*mm);
                for(int i=0;i<n;i++)if(id[i]==i && lower(i)){
                    var q=p[i]+delta[i];
                    var h=tree.Near(q,mask[i]&6,22*mm);
                    if(h.ok && h.dist<margin && h.dist>-16*mm && add[i].sqrMagnitude<(margin-h.dist)*(margin-h.dist))
                        add[i]=h.normal*Mathf.Min(8*mm,margin-h.dist);
                    foreach(int j in edges[i])if(i<j && lower(j)){
                        var mid=(q+p[j]+delta[j])*.5f;
                        var m=tree.Near(mid,mask[i]&6,12*mm);
                        if(!m.ok || m.dist>=margin*.65f)continue;
                        var push=m.normal*Mathf.Min(6*mm,margin*.65f-m.dist);
                        if(push.sqrMagnitude>add[i].sqrMagnitude)add[i]=push;
                        if(push.sqrMagnitude>add[j].sqrMagnitude)add[j]=push;
                    }
                }
                for(int step=0;step<4;step++){
                    for(int i=0;i<n;i++)if(id[i]==i && lower(i)){
                        var sum=Vector3.zero;
                        foreach(int j in edges[i])sum+=add[j];
                        var avg=sum/Mathf.Max(1,edges[i].Count);
                        tmp[i]=Vector3.Lerp(add[i],avg,avg.sqrMagnitude>add[i].sqrMagnitude?.90f:.16f);
                    }
                    for(int i=0;i<n;i++)if(id[i]==i && lower(i))add[i]=tmp[i];
                }
                for(int i=0;i<n;i++)if(id[i]==i && lower(i))delta[i]+=add[i];
            }
            if(round==2 && tight)FitBands(tree,p,delta,mask,id,hip,torso,gap,strength,mm);
            if(round>0 && round<=2){
                // Spread contact relief along the garment rather than snapping single points.
                Array.Clear(add,0,n);
                for(int i=0;i<n;i++)if(i==id[i]&&mask[i]!=0){
                    var h=tree.Near(p[i]+delta[i],mask[i],14*mm);
                    if(h.ok && h.dist<gap*.65f && h.dist>-12*mm && Mathf.Abs(h.dist)>.55f*Mathf.Sqrt(h.sq))
                        add[i]=h.normal*Mathf.Min(7*mm,gap*.78f-h.dist);
                }
                for(int step=0;step<5;step++){
                    for(int i=0;i<n;i++)if(i==id[i]){
                        var sum=Vector3.zero;foreach(int j in edges[i])sum+=add[j];
                        var avg=sum/Mathf.Max(1,edges[i].Count);
                        tmp[i]=Vector3.Lerp(add[i],avg,avg.sqrMagnitude>add[i].sqrMagnitude?.85f:.18f);
                    }
                    Array.Copy(tmp,add,n);
                }
                for(int i=0;i<n;i++)if(i==id[i])delta[i]+=add[i];
            }
        for(int pass=0;pass<(round>=2?60:15);pass++){
            bool changed=false;
            foreach(var row in rows){
                var diff=delta[row.x]-Vector3.LerpUnclamped(delta[row.y],delta[row.z],row.t);
                if(diff.sqrMagnitude<=row.cap*row.cap)continue;
                float len=diff.magnitude;
                if(len-row.cap<.00005f*mm)continue;
                float a=1-row.t,b=row.t;
                var correction=diff*((1-row.cap/len)/(1+a*a+b*b));
                delta[row.x]-=correction;
                delta[row.y]+=a*correction;
                delta[row.z]+=b*correction;
                changed=true;
            }
            if(!changed)break;
        }
        }
        // After the ordinary solve, clear the outer surface of the torso.
        // Spread contacts in rest space so seams and trim move together.
        if(torso>80*mm){
            // Only fall back to the unwarped upper cut for unstable, sleeved
            // garments. Do not reset the ordinary fit of stable sleeves.
            bool sleeved=!tight && Enumerable.Range(0,n).Any(i=>(mask[i]&24)!=0 && Mathf.Abs(p[i].x-hip.x)>torso)
                && rows.Any(r=>p[r.x].y>hip.y+torso && r.cap>mm*.03f &&
                   (delta[r.x]-Vector3.LerpUnclamped(delta[r.y],delta[r.z],r.t)).sqrMagnitude>r.cap*r.cap*2.25f);
            var anchors=new List<(Vector3 q,float lift,float radius)>();
            for(int i=0;i<n;i++)if(i==id[i]){
                var local=p[i]-hip;
                if(sleeved){
                    float blend=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.55f*torso,.92f*torso,local.y));
                    delta[i]*=1-blend;
                }
                if((mask[i]&25)==0)continue;
                var q=p[i]+delta[i];local=q-hip;
                if(local.y<torso*1.09f || local.y>torso*1.88f || Mathf.Abs(local.x)>(sleeved?1.14f:.53f)*torso)continue;
                if(local.z<torso*.06f && (!sleeved || local.z>0))continue;
                float sign=Mathf.Sign(local.z);
                bool center=!sleeved && Mathf.Abs(local.x)<.17f*torso && local.z>.12f*torso;
                float lift=tree.Depth(q,sign,center?55*mm:sleeved?46*mm:38*mm)+Mathf.Clamp(gap,2*mm,4*mm);
                if(lift<=0)continue;
                lift=Mathf.Min(lift,center?20*mm:sleeved?26*mm:local.y>torso*1.39f?19*mm:13*mm);
                anchors.Add((p[i],lift*sign,Mathf.Max(10*mm,lift*(center?2.65f:sleeved?3.5f:local.y>torso*1.39f?2.6f:2.1f))));
            }
            for(int i=0;i<n;i++)if(i==id[i] && anchors.Count!=0){
                if(p[i].y<hip.y+.75f*torso || Mathf.Abs(p[i].x-hip.x)>torso*1.95f)continue;
                float up=0,down=0;
                foreach(var hit in anchors){
                    float sq=(p[i]-hit.q).sqrMagnitude/(hit.radius*hit.radius);
                    if(sq>6.25f)continue;
                    float z=hit.lift*Mathf.Exp(-sq*.5f);
                    up=Mathf.Max(up,z);down=Mathf.Min(down,z);
                }
                var q=p[i]+delta[i]-hip;
                float fade=sleeved?1:Mathf.SmoothStep(0,1,Mathf.InverseLerp(.99f*torso,1.15f*torso,q.y))*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.025f*torso,.18f*torso,q.z));
                delta[i].z+=fade*(up+down);
            }
        if(anchors.Count!=0 || sleeved)
        for(int pass=0;pass<90;pass++){
            bool changed=false;
            foreach(var row in rows){
                if(!sleeved && p[row.x].y<hip.y+torso*.95f)continue;var diff=delta[row.x]-Vector3.LerpUnclamped(delta[row.y],delta[row.z],row.t);
                if(diff.sqrMagnitude<=row.cap*row.cap)continue;
                float len=diff.magnitude;
                if(len-row.cap<.00005f*mm)continue;
                float a=1-row.t,b=row.t;
                var correction=diff*((1-row.cap/len)/(1+a*a+b*b));
                delta[row.x]-=correction;
                delta[row.y]+=a*correction;
                delta[row.z]+=b*correction;
                changed=true;
            }
            if(!changed)break;
        }
        }
        // A continuous center panel can bridge the pelvis. Move only in depth,
        // with a shared gradient bound and a conservative distance budget.
        if(tight && strength>0 && torso>80*mm){
            var travel=new float[n];var budget=new float[n];int seeds=0;
            float Ramp(float lo,float hi,float x)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(lo,hi,x));
            for(int i=0;i<n;i++)if(id[i]==i && (mask[i]&7)!=0){
                var q=p[i]+delta[i];var r=(q-hip)/torso;
                if(r.y<-.18f||r.y>.34f||Mathf.Abs(r.x)>.26f||r.z<.14f)continue;
                float fade=Ramp(-.12f,-.015f,r.y)*Ramp(.29f,.065f,r.y)*Ramp(.26f,.085f,Mathf.Abs(r.x))*Ramp(.14f,.22f,r.z);
                var h=tree.Near(q,7,55*mm);
                if(!h.ok || h.dist<=0 || h.normal.z<.25f)continue;
                float depth=tree.Depth(q,1,55*mm);
                if(float.IsInfinity(depth))continue;
                float clearance=Mathf.Min(Mathf.Sqrt(h.sq),-depth);
                budget[i]=Mathf.Max(0,clearance-gap-1.5f*mm);
                travel[i]=Mathf.Min(budget[i],fade*11*mm*strength);
                if(Mathf.Abs(r.x)<.07f&&Mathf.Abs(r.y)<.10f&&travel[i]>4*mm)seeds++;
            }
            if(seeds>=4){
                for(int k=0;k<12;k++)for(int i=0;i<n;i++)if(travel[i]>0){
                    float sum=0;
                    foreach(int j in edges[i]){
                        travel[i]=Mathf.Min(travel[i],travel[j]+.20f*Vector3.Distance(p[i],p[j]));
                        sum+=travel[j];
                    }
                    if(k<5 && edges[i].Count>0)travel[i]=Mathf.Min(budget[i],Mathf.Lerp(travel[i],sum/edges[i].Count,.35f));
                }
                // Reject excessive shear or changes to already stressed triangles.
                Vector3 Moved(int i)=>p[i]+delta[id[i]]-Vector3.forward*travel[id[i]];
                for(int round=0;round<8;round++){
                    bool changed=false;
                    for(int k=0;k<tr.Length;k+=3){
                        int x=tr[k],y=tr[k+1],z=tr[k+2];
                        if(travel[id[x]]+travel[id[y]]+travel[id[z]]<=0)continue;
                        var a=Moved(x);var b=Moved(y);var c=Moved(z);
                        var old=Vector3.Cross(rest[y]-rest[x],rest[z]-rest[x]);var now=Vector3.Cross(b-a,c-a);
                        bool UnsafeEdge(Vector3 edge,int l,int r){
                            var sq=(rest[l]-rest[r]).sqrMagnitude;
                            return edge.sqrMagnitude<.43f*sq||edge.sqrMagnitude>1.81f*sq;
                        }
                        if(now.sqrMagnitude>.37f*old.sqrMagnitude && now.sqrMagnitude<2.52f*old.sqrMagnitude &&
                            Vector3.Dot(old,now)>.72f*old.magnitude*now.magnitude &&
                            !UnsafeEdge(b-a,x,y)&&!UnsafeEdge(c-a,x,z)&&!UnsafeEdge(c-b,y,z))continue;
                        travel[id[x]]=travel[id[y]]=travel[id[z]]=0;
                        changed=true;
                    }
                    if(!changed)break;
                    if(round==7){Array.Clear(travel,0,n);break;}
                    for(int step=0;step<8;step++)for(int i=0;i<n;i++)if(travel[i]>0)
                        foreach(int j in edges[i])travel[i]=Mathf.Min(travel[i],travel[j]+.18f*Vector3.Distance(p[i],p[j]));
                }
                for(int i=0;i<n;i++)if(travel[i]>0)delta[i].z-=travel[i];
            }
        }
        // On a narrow panel passing below the pelvis, side normals can point
        // into either thigh. Move the strip as a unit along the downward axis.
        if(hemSkin!=null && tight && torso>80*mm){
            var contacts=new List<(Vector3 center,float lift)>();
            for(int i=0;i<n;i++)if(id[i]==i && (mask[i]&7)!=0){
                var q=p[i]+delta[i];var local=(q-hip)/torso;
                if(local.y<-.39f || local.y>-.045f || Mathf.Abs(local.x)>.15f ||
                   local.z<-.08f || local.z>.19f)continue;
                var h=hemSkin.Near(q,7,15*mm);
                if(!h.ok || h.dist>0 || h.normal.y>-.52f || h.dist< -13*mm)continue;
                float move=(Mathf.Min(gap,2.5f*mm)-h.dist)/-h.normal.y;
                contacts.Add((q,Mathf.Min(move,10.5f*mm)));
            }
            if(contacts.Count>=3){
                float[] ease=null;
                float radius=Mathf.Clamp(.108f*torso,28*mm,42*mm);
                for(int i=0;i<n;i++)if(id[i]==i && (mask[i]&7)!=0){
                    var q=p[i]+delta[i];var local=(q-hip)/torso;
                    if(Mathf.Abs(local.x)>.46f || local.y<-.7f || local.y>.3f || Mathf.Abs(local.z)>.58f)continue;
                    float push=0;
                    foreach(var contact in contacts){
                        var sq=(q-contact.center).sqrMagnitude/(radius*radius);
                        if(sq<6.25f){float w=1-sq/6.25f;push=Mathf.Max(push,contact.lift*w*w*w);}
                    }
                    delta[i].y-=push;
                    // Ease the transition above the lifted edge. The skin defines
                    // the desired gap, but a worn underlayer limits available space.
                    var r=(p[i]+delta[i]-hip)/torso;
                    if(strength>0 && r.y>-.23f && r.y<.08f && r.z>.13f && Mathf.Abs(r.x)<.22f){
                        var pos=p[i]+delta[i];
                        var skin=hemSkin.Near(pos,7,42*mm);
                        var obstacle=tree.Near(pos,7,42*mm);
                        if(!skin.ok || !obstacle.ok || skin.normal.z<.35f || obstacle.dist<=gap)continue;
                        float Smooth(float a,float b,float value)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,value));
                        float blend=Smooth(-.23f,-.14f,r.y)*Smooth(.08f,-.1f,r.y)*Smooth(.13f,.225f,r.z)*Smooth(.22f,.08f,Mathf.Abs(r.x));
                        float spare=Mathf.Min(skin.dist,obstacle.dist)-gap;
                        if(ease==null)ease=new float[n];
                        ease[i]=blend*strength*Mathf.Min(3.5f*mm,Mathf.Max(0,spare)*.32f);
                    }
                }
                if(ease!=null){
                    Vector3 Point(int k)=>p[k]+delta[id[k]]-Vector3.forward*ease[id[k]];
                    for(int pass=0;pass<6;pass++){
                        bool retry=false;
                        for(int k=0;k<tr.Length;k+=3){
                            int x=tr[k],y=tr[k+1],z=tr[k+2];
                            if(ease[id[x]]+ease[id[y]]+ease[id[z]]<=0)continue;
                            var a=Point(x);var b=Point(y);var c=Point(z);
                            bool Good(Vector3 d,int u,int v){
                                var l=(rest[u]-rest[v]).sqrMagnitude;
                                return d.sqrMagnitude>.43f*l && d.sqrMagnitude<1.81f*l;
                            }
                            var before=Vector3.Cross(rest[y]-rest[x],rest[z]-rest[x]);
                            var after=Vector3.Cross(b-a,c-a);
                            if(after.sqrMagnitude>.37f*before.sqrMagnitude && after.sqrMagnitude<2.52f*before.sqrMagnitude &&
                               Vector3.Dot(before,after)>.72f*before.magnitude*after.magnitude &&
                               Good(a-b,x,y)&&Good(b-c,y,z)&&Good(c-a,z,x))continue;
                            ease[id[x]]=ease[id[y]]=ease[id[z]]=0;retry=true;
                        }
                        if(!retry){
                            for(int i=0;i<n;i++)delta[i].z-=ease[i];
                            break;
                        }
                        for(int step=0;step<8;step++)for(int i=0;i<n;i++)if(ease[i]>0)
                            foreach(int j in edges[i])ease[i]=Mathf.Min(ease[i],ease[j]+.10f*Vector3.Distance(p[i],p[j]));
                    }
                }
            }
        }
        if(pants){
            // Limit only triangles that lose area, bend sharply or stretch.
            // Orthogonal projections move the opposite edge in proportion to its barycentric weights.
            for(int pass=0;pass<90;pass++){
                bool changed=false;
                for(int k=0;k<tr.Length;k+=3){
                    int a=tr[k],b=tr[k+1],c=tr[k+2];
                    var x=p[b]-p[a];var y=p[c]-p[a];
                    var u=x+(delta[id[b]]-delta[id[a]]);var v=y+(delta[id[c]]-delta[id[a]]);
                    bool Safe(float src,float dst)=>src<mm*mm*.000001f||(dst>=.45f*src&&dst<=1.77f*src);
                    var h=Vector3.Cross(x,y);var nrm=Vector3.Cross(u,v);
                    if(Safe(x.sqrMagnitude,u.sqrMagnitude)&&Safe(y.sqrMagnitude,v.sqrMagnitude)&&Safe((x-y).sqrMagnitude,(u-v).sqrMagnitude)&&
                        (h.sqrMagnitude<1e-23f||(nrm.sqrMagnitude>.395f*h.sqrMagnitude&&nrm.sqrMagnitude<2.47f*h.sqrMagnitude&&Vector3.Dot(nrm,h)>.91f*nrm.magnitude*h.magnitude)))continue;
                    for(int j=0;j<3;j++){
                        int r=tr[k+j],s=tr[k+(j+1)%3],t=tr[k+(j+2)%3];
                        var line=p[t]-p[s];float f=Mathf.Clamp01(Vector3.Dot(p[r]-p[s],line)/Mathf.Max(1e-20f,line.sqrMagnitude));
                        float g=1-f;float cap=(p[r]-p[s]-f*line).magnitude*.18f;
                        int ir=id[r],isrc=id[s],it=id[t];
                        var diff=delta[ir]-Vector3.LerpUnclamped(delta[isrc],delta[it],f);
                        float len=diff.magnitude;
                        if(len<=cap+1e-9f)continue;
                        float denom=1+g*g+f*f+(isrc==it?2*g*f:0)-(ir==isrc?2*g:0)-(ir==it?2*f:0);
                        if(denom<1e-6f)continue;
                        var step=diff*((1-cap/len)/denom);
                        delta[ir]-=step;delta[isrc]+=g*step;delta[it]+=f*step;changed=true;
                    }
                }
                if(!changed)break;
            }
        }
        for(int i=0;i<n;i++)delta[i]=delta[id[i]];

        return delta;
    }
}
}











