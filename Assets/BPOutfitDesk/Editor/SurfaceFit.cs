using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using nadena.dev.modular_avatar.core;
namespace XIAOYAO7412.BP {
internal sealed class SurfaceFit {
    internal sealed class Output {
        string folder;
        public string Folder(){
            if(!string.IsNullOrEmpty(folder))return folder;
            string root="Assets";
            foreach(string part in new[]{"BPOutfitDesk","Generated"}){
                if(!AssetDatabase.IsValidFolder(root+"/"+part))AssetDatabase.CreateFolder(root,part);
                root+="/"+part;
                if(!AssetDatabase.IsValidFolder(root))throw new Exception("无法创建 "+root);
            }
            folder=AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(root,"Fit_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+"_"+Guid.NewGuid().ToString("N").Substring(0,8)));
            if(string.IsNullOrEmpty(folder))throw new Exception("无法创建独立输出目录");
            return folder;
        }
    }
    internal class Skin {
        public SkinnedMeshRenderer r;
        public Vector3[] points;
        public int[] zone;
        public BoneWeight[] w;
        public Transform root;
        public Vector3[] Bake() {
            var m=new Mesh();
            try {
                r.BakeMesh(m,true);
                var mat=root.worldToLocalMatrix*r.transform.localToWorldMatrix;
                return m.vertices.Select(mat.MultiplyPoint3x4).ToArray();
            } finally { UnityEngine.Object.DestroyImmediate(m); }
        }
        public Skin(SkinnedMeshRenderer renderer,Transform avatar,Dictionary<Transform,string> names,bool baseMesh=false) {
            r=renderer;root=avatar;
            var bones=r.bones;
            var zones=bones.Select(b=>{
                if(baseMesh)while(b && !names.ContainsKey(b))b=b.parent;
                if(!b || !names.TryGetValue(b,out var n))return 0;
                if(n.EndsWith("Leg")||n.EndsWith("Foot")||n.EndsWith("Toes"))return n.StartsWith("Left")?1:2;
                if(n=="Hips"||n=="Chest"||n=="Spine"||n=="UpperChest"||n.EndsWith("Shoulder"))return 3;
                return 0;
            }).ToArray();
            points=Bake();
            w=r.sharedMesh.boneWeights;
            if(w.Length!=points.Length) throw new Exception("无法读取权重 "+r.name);
            zone=w.Select(b=>zones[b.boneIndex0]).ToArray();
        }
        public Mesh Apply(Vector3[] delta) {
            var src=r.sharedMesh;
            if(src.GetBonesPerVertex().ToArray().Any(v=>v>4))throw new Exception("暂不支持超过四权重的衣装 "+r.name);
            var v=src.vertices;
            var bind=src.bindposes;
            var matrices=r.bones.Select((b,i)=>root.worldToLocalMatrix*b.localToWorldMatrix*bind[i]).ToArray();
            for(int i=0;i<v.Length;i++) {
                if(delta[i].sqrMagnitude<1e-14f) continue;
                var b=w[i];
                var m=Matrix4x4.identity;
                for(int j=0;j<3;j++)for(int k=0;k<3;k++)
                    m[j,k]=matrices[b.boneIndex0][j,k]*b.weight0+matrices[b.boneIndex1][j,k]*b.weight1+
                        matrices[b.boneIndex2][j,k]*b.weight2+matrices[b.boneIndex3][j,k]*b.weight3;
                if(Mathf.Abs(m.determinant)<1e-12f)throw new Exception("不可逆蒙皮矩阵 "+r.name);
                v[i]+=m.inverse.MultiplyVector(delta[i]);
            }
            var mesh=UnityEngine.Object.Instantiate(src);
            mesh.name=src.name+"_BPFit";
            mesh.vertices=v;
            mesh.RecalculateBounds();
            r.sharedMesh=mesh;
            var check=Bake();
            float worst=0;
            for(int i=0;i<v.Length;i++)worst=Mathf.Max(worst,(check[i]-points[i]-delta[i]).magnitude);
            if(!(worst<.001f))throw new Exception(r.name+" 蒙皮复测误差过大 "+worst);
            points=check;
            return mesh;
        }
    }
    static float Q(IEnumerable<float> values,float q) {
        var t=values.OrderBy(a=>a).ToArray();
        return t[Mathf.RoundToInt((t.Length-1)*q)];
    }
    static float Fade(float a,float b,float x)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,x));
    struct Section {
        public float x,z,w,h;
        public Section(Vector3[] v) {
            float lo=Q(v.Select(p=>p.x),.035f),hi=Q(v.Select(p=>p.x),.965f);
            x=(lo+hi)/2;w=hi-lo;
            lo=Q(v.Select(p=>p.z),.035f);hi=Q(v.Select(p=>p.z),.965f);
            z=(lo+hi)/2;h=hi-lo;
        }
    }
    class Slice {
        public float y,band,initial;
        public int side;
        public Section from,to;
        public Vector3 Delta(Vector3 p,float gap,float length) {
            float sx=Mathf.Clamp((to.w+2*gap)/from.w,1,1.20f);
            float sz=Mathf.Clamp((to.h+2*gap)/from.h,1,1.20f);
            return new Vector3(Mathf.Clamp(to.x-from.x,-.04f*length,.04f*length)+(p.x-from.x)*(sx-1),0,
                Mathf.Clamp(to.z-from.z,-.075f*length,.075f*length)+(p.z-from.z)*(sz-1));
        }
    }
    static Vector3[] Region(Skin s,int side)=>s.points.Where((p,i)=>s.zone[i]==side).ToArray();
    static Vector3[] Band(Vector3[] pts,float y,float e)=>pts.Where(p=>Mathf.Abs(p.y-y)<e).ToArray();
    public static string Fit(Transform a,Transform d,float strength,float gapMM,bool save,List<Mesh> temporary,SkinnedMeshRenderer chosen=null,Output output=null) {
        var ma=d.GetComponentInChildren<ModularAvatarMergeArmature>(true);
        if(!ma || !ma.mergeTargetObject || ma.mergeTargetObject.transform.IsChildOf(d))throw new Exception("请先完成 MA 合并设置");
        var pairs=ma.GetBonesMapping();
        var target=pairs.ToDictionary(p=>p.Item1,p=>p.Item1.name);
        var source=pairs.ToDictionary(p=>p.Item2,p=>p.Item1.name);
        float Y(string name)=>a.InverseTransformPoint(target.First(p=>p.Value==name).Key.position).y;
        float hip=Y("Hips"),ankle=Y("LeftFoot"),neck=Y("Neck"),length=hip-ankle;
        if(length<.15f || neck<=hip)throw new Exception("请在直立参考姿势下选择含髋、左脚和颈部的衣装");
        var bodies=a.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r=>!r.transform.IsChildOf(d)&&r.sharedMesh && r.bones.Count(b=>b && target.ContainsKey(b))>=6).ToArray();
        if(!chosen && bodies.Length!=1)throw new Exception("请指定含躯干和腿的身体蒙皮网格");
        var body=new Skin(chosen?chosen:bodies[0],a,target,true);
        var clothes=d.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r=>r.sharedMesh && r.bones.Length>0).Select(r=>new Skin(r,a,source)).ToArray();
        float gap=gapMM*.001f/Mathf.Max(.01f,Mathf.Abs(a.lossyScale.y));
        var slices=new List<Slice>();
        var layers=new Dictionary<int,Skin>();
        float dy=0;
        for(int side=1;side<=2;side++) {
            var b=Region(body,side);
            if(b.Length<60)continue;
            var layer=clothes.OrderByDescending(c=>Region(c,side).Where(p=>p.y<hip && p.y>ankle).Select(p=>Mathf.FloorToInt(12*(p.y-ankle)/length)).Distinct().Count()).FirstOrDefault();
            if(layer==null)continue;
            var g=Region(layer,side);
            if(g.Length<60)continue;
            layers[side]=layer;
            float floor=Q(b.Select(p=>p.y),.01f);
            float sole=Q(g.Select(p=>p.y),.01f);
            if(sole<ankle)dy=Mathf.Clamp(floor-sole-gap,-length*.032f,length*.032f);
            for(int j=-1;j<=10;j++) {
                float y=j<0?(ankle+floor)*.5f:ankle+length*(j+.7f)/12;
                float band=j<0?(ankle-floor)*.53f:length*.055f;
                var v=Band(b,y,band);var u=Band(g,y-dy*Fade(hip,ankle,y),band);
                if(v.Length<9 || u.Length<16)continue;
                var from=new Section(u);var to=new Section(v);
                if(from.w<to.w*.50f || from.h<to.h*.50f || from.w>to.w*1.85f || from.h>to.h*1.85f || Mathf.Min(from.w,from.h)<.01f)continue;
                var baseline=Band(g,y,band);
                if(baseline.Length<8)continue;
                slices.Add(new Slice{initial=new Section(baseline).z,side=side,y=y,band=band,from=from,to=to});
            }
        }
        var back=Region(body,3).Where(p=>p.y>hip && p.y<neck && p.z<0).ToArray();
        // Smooth depth map of the rear surface. Empty areas never attract fabric.
        float unit=length*.025f;
        var grid=new Dictionary<Vector2Int,float>();
        float Rear(int ix,int iy) {
            var key=new Vector2Int(ix,iy);
            if(grid.TryGetValue(key,out float z))return z;
            float x=ix*unit,y=hip+iy*unit;
            z=0;
            foreach(var v in back) {
                float sq=(v.x-x)*(v.x-x)+(v.y-y)*(v.y-y);
                if(sq<unit*unit*4)z=Mathf.Min(z,v.z+sq/(unit*5));
            }
            return grid[key]=z;
        }
        float Depth(Vector3 p) {
            float x=p.x/unit,y=(p.y-hip)/unit;
            int i=Mathf.FloorToInt(x),j=Mathf.FloorToInt(y);
            return Mathf.Lerp(Mathf.Lerp(Rear(i,j),Rear(i+1,j),x-i),Mathf.Lerp(Rear(i,j+1),Rear(i+1,j+1),x-i),y-j);
        }
        int count=0,total=0,left=0;
        float before=0,after=0;
        string folder="";
        foreach(var skin in clothes) {
            var delta=new Vector3[skin.points.Length];
            var checks=new List<int>();
            for(int i=0;i<delta.Length;i++) {
                var p=skin.points[i];
                int side=p.x<0?1:2;
                if(skin.zone[i]==1 || skin.zone[i]==2)side=skin.zone[i];
                if(layers.TryGetValue(side,out var layer) && layer==skin && p.y<hip+.08f*length) {
                    Vector3 sum=Vector3.zero;
                    float weights=0;
                    foreach(var sl in slices)if(sl.side==side) {
                        float f=(p.y-sl.y)/length;
                        float weight=Mathf.Exp(-f*f*180);
                        sum+=weight*sl.Delta(p,gap,length);
                        weights+=weight;
                    }
                    if(weights>.025f) {
                        var move=sum/weights;
                        move.y=dy*Fade(hip,ankle,p.y);
                        move.x*=Fade(0,length*.035f,Mathf.Abs(p.x));
                        delta[i]=move*Fade(hip+.08f*length,hip-.13f*length,p.y)*Fade(.025f,.3f,weights);
                    }
                }
                if(p.y>hip && p.y<neck+unit && p.z<0 && Mathf.Abs(p.x)<length*.27f && skin.zone[i]==3) {
                    float z=Depth(p);
                    if(z<-.012f) {
                        float fade=Fade(length*.27f,length*.21f,Mathf.Abs(p.x))*Fade(hip,hip+.12f*length,p.y)*Fade(neck+unit,neck-unit,p.y)*Fade(0,-.035f*length,p.z);
                        delta[i].z-=fade*Mathf.Clamp(p.z-z+gap,0,.043f*length);
                        if(fade>.8f)checks.Add(i);
                    }
                }
            }
            if(!delta.Any(v=>v.sqrMagnitude>1e-10f))continue;
            // Diffuse displacements only, keeping seams and the original surface detail.
            var tri=skin.r.sharedMesh.triangles;
            for(int pass=0;pass<3;pass++) {
                var sum=new Vector3[delta.Length];var num=new int[delta.Length];
                for(int i=0;i<tri.Length;i+=3)for(int j=0;j<3;j++) {
                    int k=tri[i+j];
                    sum[k]+=delta[tri[i+(j+1)%3]]+delta[tri[i+(j+2)%3]];num[k]+=2;
                }
                for(int i=0;i<delta.Length;i++)if(num[i]>0)delta[i]=Vector3.Lerp(delta[i],sum[i]/num[i],.45f);
            }
            for(int i=0;i<delta.Length;i++)delta[i]*=strength;
            var original=skin.points;
            foreach(var seam in Enumerable.Range(0,delta.Length).GroupBy(i=>Vector3Int.RoundToInt(original[i]*100000)).Where(g=>g.Count()>1)) {
                var avg=seam.Aggregate(Vector3.zero,(acc,i)=>acc+delta[i])/seam.Count();
                foreach(int i in seam)delta[i]=avg;
            }
            var mesh=skin.Apply(delta);
            temporary.Add(mesh);
            count++;
            total+=checks.Count(i=>original[i].z>Depth(original[i]));
            left+=checks.Count(i=>skin.points[i].z>Depth(skin.points[i]));
            if(save) {
                if(folder=="") {
                    
                    folder=(output??new Output()).Folder();
                    if(string.IsNullOrEmpty(folder))throw new Exception("无法创建独立网格目录");
                }
                AssetDatabase.CreateAsset(mesh,folder+"/Fit_"+count+".asset");
                if(!AssetDatabase.Contains(mesh))throw new Exception("无法保存衣装网格");
            }
        }
        if(count==0)throw new Exception("没有可靠的贴身截面，请检查姿势和身体网格");
        int n=0;
        foreach(var sl in slices) {
            var pts=Band(Region(layers[sl.side],sl.side),sl.y,sl.band);
            if(pts.Length<8)continue;
            var now=new Section(pts);
            before+=Mathf.Abs(sl.initial-sl.to.z);after+=Mathf.Abs(now.z-sl.to.z);n++;
        }
        float mm=1000*Mathf.Abs(a.lossyScale.z)/Mathf.Max(1,n);
        return $"尺寸适配 {count} 个网格，{n} 个腿脚截面前后平均偏差 {before*mm:F1} → {after*mm:F1} mm，背部疑似内陷采样点 {total} → {left}。{folder}";
    }
}
}


