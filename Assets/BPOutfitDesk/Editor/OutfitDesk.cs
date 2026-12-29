using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using nadena.dev.modular_avatar.core;
using Merge = nadena.dev.modular_avatar.core.ModularAvatarMergeArmature;

namespace XIAOYAO7412.BP {
// Cache only a completed negative dependency check for one exact set of meshes.
// A domain reload or changed identity always starts with a full scan.
internal sealed class TrialImports : AssetPostprocessor {
    internal static string certificate;
    internal static HashSet<string> clean = new HashSet<string>(StringComparer.Ordinal);
    internal static int revision;
    internal static void Touch(string[] paths){
        revision++;
        foreach(var p in paths){
            if(string.IsNullOrEmpty(p) || AssetDatabase.IsValidFolder(p)){certificate=null;continue;}
            clean.Remove(p);
        }
    }
    static void OnPostprocessAllAssets(string[] imported,string[] deleted,string[] moved,string[] from){
        Touch(imported);Touch(deleted);Touch(moved);Touch(from);
    }
}
internal sealed class TrialSaves : AssetModificationProcessor {
    static string[] OnWillSaveAssets(string[] paths){TrialImports.Touch(paths);return paths;}
}
[InitializeOnLoad]
internal static class TrialScenes {
    static TrialScenes(){
        EditorSceneManager.sceneSaved+=s=>TrialImports.Touch(new[]{s.path});
        PrefabUtility.prefabInstanceUpdated+=go=>{
            var path=PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
            if(!string.IsNullOrEmpty(path))TrialImports.Touch(new[]{path});
        };
    }
}

public sealed class OutfitDesk : EditorWindow {
    GameObject avatar, outfit;
    Dictionary<string,string> edits = new Dictionary<string,string>();
    Plan plan;
    
    string message, query="";
    bool error;
    [MenuItem("Tools/BP 衣装适配工作台")]
    static void Open() => GetWindow<OutfitDesk>("BP 衣装适配").minSize = new Vector2(580,440);
    static string PathOf(Transform t,Transform root) => AnimationUtility.CalculateTransformPath(t,root);
    static void Check(bool ok,string why) { if(!ok) throw new InvalidOperationException(why); }
    static string Key(string name) {
        var s = new string(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        if(s.StartsWith("left") || s.StartsWith("right")) return s.Replace("toes","toe");
        if(s.EndsWith("l") || s.EndsWith("r"))
            s=(s.EndsWith("l")?"left":"right")+s.Substring(0,s.Length-1);
        return s.Replace("toes","toe");
    }
    class Plan {
        public Transform arm, target, hips;
        public string prefix="",suffix="";
        public Dictionary<Transform,Transform> pairs=new Dictionary<Transform,Transform>();
        public List<Transform> extra=new List<Transform>();
        public Transform[] candidates;
        public string[] labels;
        public List<string> errors=new List<string>();
        public string Describe(Transform t)=>PathOf(t,target);
        public Plan(GameObject bp,GameObject dress,Dictionary<string,string> overrides) {
            Check(bp && dress && bp!=dress,"请分别选择 BP 根对象与独立衣装。");

            var all=bp.GetComponentsInChildren<Transform>(true);
            var hs=all.Where(t=>t.name=="Hips" && PathOf(t,bp.transform).Contains("Root_J/")).ToArray();
            Check(hs.Length==1,"需要唯一的 Root_J 下的 Hips，请检查 BP 根对象。");
            hips=hs[0]; target=hips.parent;
            candidates=hips.GetComponentsInChildren<Transform>(true);
            labels=new[]{"保留原骨"}.Concat(candidates.Select(t=>t.name+"  ·  "+Describe(t).Replace("/", " › "))).ToArray();
            var merges=dress.GetComponentsInChildren<Merge>(true);
            Check(merges.Length<=1,"检测到多个 MA 合并骨架，请拆分后分别适配。");
            if(merges.Length==1) {
                arm=merges[0].transform;
                prefix=merges[0].prefix??""; suffix=merges[0].suffix??"";
            } else {
                var roots=dress.GetComponentsInChildren<Transform>(true).Where(t=>Key(t.name)=="hips").ToArray();
                Check(roots.Length==1,"未找到唯一衣装 Hips 或 MA 合并骨架。");
                arm=roots[0].parent;
            }
            Check(arm && arm!=dress.transform && arm.IsChildOf(dress.transform),"请选择包含独立骨架的衣装根节点。");
            var human=new HashSet<string>(Enum.GetNames(typeof(HumanBodyBones)).Select(Key));
            foreach(var t in arm.GetComponentsInChildren<Transform>(true).Skip(1)) {
                var path=PathOf(t,arm);
                if(arm.Find(path)!=t) errors.Add("路径重复或含斜杠 "+path);
                string s=t.name;
                if(prefix.Length>0 && s.StartsWith(prefix)) s=s.Substring(prefix.Length);
                if(suffix.Length>0 && s.EndsWith(suffix)) s=s.Substring(0,s.Length-suffix.Length);
                var k=Key(s.Trim());
                Transform dest=null;
                if(overrides.TryGetValue(path,out var manual)) {
                    if(manual!="") dest=target.Find(manual);
                    if(manual!="" && !dest) errors.Add("目标失效 "+manual);
                } else if(human.Contains(k) && !t.GetComponent<Renderer>()) {
                    var list=candidates.Where(x=>Key(x.name)==k).ToArray();
                    if(list.Length==1) dest=list[0];
                    else if(list.Length>1) errors.Add("请明确同名目标 "+path);
                }
                if(dest) pairs[t]=dest;
            }
            if(!pairs.Values.Contains(hips)) errors.Add("必须匹配 Hips。");
            foreach(var g in pairs.GroupBy(p=>p.Value).Where(g=>g.Count()>1))
                errors.Add("目标重复 "+g.Key.name+"，请手动改选。");
            foreach(var p in pairs) {
                if(target.Find(Describe(p.Value))!=p.Value) errors.Add("BP 路径不唯一 "+p.Value.name);
                for(var x=p.Value.parent;x!=target;x=x.parent)
                    if(!pairs.ContainsValue(x) && !extra.Contains(x)) extra.Add(x);
            }
        }
        public string Apply(GameObject bp,GameObject dress) {
            Check(errors.Count==0,string.Join("\n",errors));
            var before=dress.GetComponentsInChildren<Component>(true);
            var skins=dress.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Select(r=>new {r,b=r.bones,m=r.sharedMesh,root=r.rootBone}).ToArray();
            var matrices=arm.GetComponentsInChildren<Transform>(true).ToDictionary(x=>x,x=>x.localToWorldMatrix);
            var merge=arm.GetComponent<Merge>()??arm.gameObject.AddComponent<Merge>();
            merge.LockMode=ArmatureLockMode.NotLocked;
            merge.mergeTarget=new AvatarObjectReference();
            merge.mergeTarget.Set(target.gameObject);
            var map=pairs.ToDictionary(p=>p.Value,p=>p.Key);
            map[target]=arm;
            foreach(var x in extra) {
                var node=new GameObject(x.name);
                SceneManager.MoveGameObjectToScene(node,dress.scene);
                map[x]=node.transform;
            }
            foreach(var x in map.Keys.Where(x=>x!=target).OrderBy(x=>Describe(x).Split('/').Length)) {
                var t=map[x];
                t.name=prefix+x.name+suffix;
                if(extra.Contains(x)) {
                    t.SetParent(map[x.parent],false);
                    t.SetPositionAndRotation(x.position,x.rotation);
                } else if(t.parent!=map[x.parent]) t.SetParent(map[x.parent],true);
            }
            foreach(var m in dress.GetComponentsInChildren<ModularAvatarMeshSettings>(true)) {
                foreach(var r in new[]{m.ProbeAnchor,m.RootBone}) {
                    if(r==null) continue;
                    var path=r.referencePath??"";
                    if(path=="Armature/Hips" || path=="AutoAnchorObject" || path==arm.name+"/Hips")
                        {
                            r.Set(hips.gameObject);
                            Check(r.Get(m)==hips.gameObject && r.referencePath==PathOf(hips,bp.transform),"MA 锚点解析失败 "+m.name);
                        }
                }
            }
            var actual=merge.GetBonesMapping();
            Check(merge.mergeTarget.referencePath==PathOf(target,bp.transform),"MA 目标路径异常");
            Check(actual!=null,"MA 无法解析目标。请确认本体含 Avatar Descriptor。");
            foreach(var p in map.Where(p=>p.Key!=target))
                Check(actual.Any(a=>a.Item1==p.Key && a.Item2==p.Value),"MA 未配对 "+Describe(p.Key));
            Check(actual.Count==map.Count-1,"MA 意外合并了保留骨，请检查名称。");
            foreach(var p in matrices)
                for(int i=0;i<16;i++) Check(Mathf.Abs(p.Key.localToWorldMatrix[i]-p.Value[i])<0.0005f,"世界矩阵变化过大，请检查非均匀缩放 "+p.Key.name);
            foreach(var s in skins)
                Check(s.r.sharedMesh==s.m && s.r.rootBone==s.root && s.b.SequenceEqual(s.r.bones) && s.b.All(b=>b && b.IsChildOf(dress.transform)), "蒙皮引用缺失或指向衣装外 "+s.r.name);
            Check(before.All(c=>c && c.transform.IsChildOf(dress.transform)),"组件缺失或已脱离衣装。");
            return $"匹配 {pairs.Count}，新增 {extra.Count}，MA 核对 {actual.Count}，蒙皮 {skins.Length} 个 / {skins.Sum(s=>s.b.Length)} 引用，物理组件 {before.Count(c=>c.GetType().Name.Contains("PhysBone"))}";
        }
    }
    [SerializeField] bool autoFrame=true;
    string framePreview;
    static bool AlreadyMapped(Plan p) {
        var m=p.arm.GetComponent<Merge>();
        if(!m || m.mergeTargetObject!=p.target.gameObject)return false;
        var pairs=m.GetBonesMapping();
        return pairs!=null && p.pairs.All(v=>pairs.Any(x=>x.Item1==v.Value && x.Item2==v.Key));
    }
    // Preview in the same coordinate frame used by Instantiate(..., parent, false).
    static string Align(Transform a,Transform d,Plan plan,bool apply) {
        bool nested=d.IsChildOf(a);
        var parent=nested?a.worldToLocalMatrix*d.parent.localToWorldMatrix:Matrix4x4.identity;
        var root=parent*Matrix4x4.TRS(d.localPosition,d.localRotation,d.localScale);
        var from=new Dictionary<string,Vector3>();
        var to=new Dictionary<string,Vector3>();
        var nodes=new Dictionary<string,Transform>();
        foreach(var pair in plan.pairs) {
            string key=pair.Value.name;
            from[key]=root.MultiplyPoint3x4(d.InverseTransformPoint(pair.Key.position));
            to[key]=a.InverseTransformPoint(pair.Value.position);
            nodes[key]=pair.Key;
        }
        float Median(IEnumerable<float> data){
            var f=data.OrderBy(x=>x).ToArray();
            return (f[(f.Length-1)/2]+f[f.Length/2])*.5f;
        }
        var samples=new List<float>();
        void Span(string top,string bottom,bool vertical=false){
            if(!from.ContainsKey(top)||!from.ContainsKey(bottom))return;
            var u=from[top]-from[bottom];var v=to[top]-to[bottom];
            if(u.magnitude<.0001f||v.magnitude<.0001f||Vector3.Dot(u.normalized,v.normalized)<.91f)return;
            if(vertical && (u.y<=0||v.y<=0))return;
            samples.Add(vertical?v.y/u.y:v.magnitude/u.magnitude);
        }
        foreach(var side in new[]{"Left","Right"}){
            Span("Neck",side+"Foot",true);
            Span("Head",side+"Foot",true);
            Span(side+"Shoulder",side+"Foot",true);
            Span(side+"UpperLeg",side+"Foot");
            Span(side+"UpperArm",side+"Hand");
        }
        Span("LeftHand","RightHand");
        Span("LeftLowerArm","RightLowerArm");
        if(samples.Count<3)return "整体对齐已跳过 · 可靠骨段不足，请手动调整衣装根节点";
        float median=Median(samples);
        var good=samples.Where(s=>Mathf.Abs(s/median-1)<.12f).ToArray();
        if(good.Length<3 || good.Length*2<samples.Count || median<.2f || median>5)
            return "整体对齐已跳过 · 骨段比例不一致，请检查姿势和单位";
        float scale=Median(good);
        var anchors=new[]{"LeftUpperArm","RightUpperArm","LeftShoulder","RightShoulder","LeftHand","RightHand","LeftLowerLeg","RightLowerLeg","LeftFoot","RightFoot","Neck","Head","Chest","LeftUpperLeg","RightUpperLeg"}.Where(from.ContainsKey).ToArray();
        if(anchors.Length<4)return "整体对齐已跳过 · 可用骨点不足";
        Vector3 origin=root.MultiplyPoint3x4(Vector3.zero);
        Vector3 Offset(float factor) {
            var residual=anchors.Select(k=>to[k]-(origin+(from[k]-origin)*factor)).ToArray();
            return new Vector3(Median(residual.Select(v=>v.x)),Median(residual.Select(v=>v.y)),Median(residual.Select(v=>v.z)));
        }
        float height=anchors.Max(k=>to[k].y)-anchors.Min(k=>to[k].y);
        if(height<.1f)height=anchors.Max(k=>to[k].x)-anchors.Min(k=>to[k].x);
        if(Mathf.Abs(scale-1)<.045f){
            if(Offset(1).magnitude<.045f*height)
                return $"整体对齐已跳过 · 已接近目标（估算 ×{scale:F3}），保留现有变换";
            scale=1;
        }
        Vector3 shift=Offset(scale);
        float unit=1000*Mathf.Abs(a.lossyScale.y);
        var before=anchors.Average(k=>(from[k]-to[k]).magnitude);
        var moves=new Dictionary<Transform,Vector3>();
        foreach(string k in anchors.Concat(new[]{"Hips","Spine","LeftLowerArm","RightLowerArm"}).Distinct()){
            if(!from.ContainsKey(k))continue;
            var x=origin+(from[k]-origin)*scale+shift;
            var e=to[k]-x;
            // Humanoid hip pivots can be far above the leg joints. Leave that offset mostly intact.
            float cap=k=="Hips"||k=="Spine"?.009f:k=="Chest"?.013f:.038f;
            float gain=k=="Hips"||k=="Spine"?.12f:k.EndsWith("Shoulder")?.72f:.90f;
            if(scale!=1) x+=Vector3.ClampMagnitude(e*gain,cap*height);
            moves[nodes[k]]=x;
        }
        float after=anchors.Average(k=>(moves[nodes[k]]-to[k]).magnitude);
        if(after>=before)return "整体对齐已跳过 · 当前骨点更接近目标";
        if(apply){
            var m=plan.arm.GetComponent<Merge>();
            if(m)m.LockMode=ArmatureLockMode.NotLocked;
            d.localScale*=scale;
            d.position=a.TransformPoint(origin+shift);
            if(scale!=1)foreach(var kv in moves.OrderBy(p=>PathOf(p.Key,d).Split('/').Length))
                kv.Key.position=a.TransformPoint(kv.Value);
        }
        return $"衣装整体 ×{scale:F3}，本体坐标偏移 {shift.ToString("F4")}，{anchors.Length} 个骨点平均误差 {before*unit:F1} → {after*unit:F1} mm";
    }

    const string Generated="Assets/BPOutfitDesk/Generated/";
    const string Unsafe="。已停止更新，可改用「另存新试穿副本」。";
    [Serializable] sealed class TrialSlot {
        public string renderer,original,asset,path,sourceHash;
        public int mode; public float loose; public bool hasLoose;
    }
    [Serializable] sealed class Trial {
        public string id,scene,avatarId,dressId,bodyId,slots;
        public bool tight,skip;
        public float gap,strength,pull,stocking,knee;public bool hasLegSettings,hasGlove;public float glove;
        public TrialSlot[] items;
    }
    static string Id(UnityEngine.Object obj)=>GlobalObjectId.GetGlobalObjectIdSlow(obj).ToString();
    static T FindId<T>(string id) where T:UnityEngine.Object {
        if(string.IsNullOrEmpty(id)||!GlobalObjectId.TryParse(id,out var key))return null;
        return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(key) as T;
    }
    static string FolderOf(string path)=>System.IO.Path.GetDirectoryName(path)?.Replace('\\','/')??"";
    static string MeshFile(string folder,int i)=>folder+"/BPTrial_"+AssetDatabase.AssetPathToGUID(folder)+"_"+i+".asset";
    static Trial ReadTrial(string folder) {
        var file=folder+"/Trial.json";
        if(!folder.StartsWith(Generated,StringComparison.Ordinal)||!System.IO.File.Exists(file))return null;
        var t=JsonUtility.FromJson<Trial>(System.IO.File.ReadAllText(file));
        Check(t!=null && !string.IsNullOrEmpty(t.id) && t.id==AssetDatabase.AssetPathToGUID(folder) && t.items!=null && t.items.Length>0,"试穿记录无效"+Unsafe);
        return t;
    }
    static SkinnedMeshRenderer[] Renderers(GameObject root)=>root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r=>r.sharedMesh && r.bones.Length>0).ToArray();
    static string Dependency(Mesh m)=>AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(m)).ToString();
    static Mesh Original(TrialSlot item) {
        var src=FindId<Mesh>(item.original);
        Check(src && Id(src)==item.original && Dependency(src)==item.sourceHash,"找不到原始网格或原始资产已改变"+Unsafe);
        return src;
    }
    // Resolve the owner record even when the user chose Save As on an existing trial.
    static Mesh Baseline(Mesh mesh) {
        var path=AssetDatabase.GetAssetPath(mesh);
        Check(!string.IsNullOrEmpty(path),"衣装包含未保存网格，请先保存源资产");
        var trial=ReadTrial(FolderOf(path));
        if(trial==null)return mesh;
        var slot=trial.items.SingleOrDefault(s=>s.asset==Id(mesh));
        Check(slot!=null,"网格与试穿记录不一致，请重新选择原始衣装");
        return Original(slot);
    }
    Dictionary<SkinnedMeshRenderer,Mesh> ResetSource(GameObject dress) {
        var result=new Dictionary<SkinnedMeshRenderer,Mesh>();
        foreach(var r in Renderers(dress)){
            var src=Baseline(r.sharedMesh);
            Check(src.vertexCount==r.sharedMesh.vertexCount && src.bindposes.SequenceEqual(r.sharedMesh.bindposes),"原网格绑定不一致 "+r.name);
            result.Add(r,src);
            // A held mesh receives no deformation. Preserve its existing fit when
            // the preliminary pass is skipped, but retain the immutable source ID.
            if(tight && options.fitted && options.modes.TryGetValue(PathOf(r.transform,dress.transform),out var mode)
               && mode==TightFit.Mode.保持)continue;
            r.sharedMesh=src;
        }
        return result;
    }
    string SaveTrial(GameObject a,GameObject d,SkinnedMeshRenderer chosen,Dictionary<SkinnedMeshRenderer,Mesh> sources) {
        Check(sources.Count>0,"衣装没有可管理的蒙皮网格");
        var folder=new SurfaceFit.Output().Folder();
        var scenePath=folder+"/Trial.unity";
        var rs=Renderers(d);
        var trial=new Trial{id=AssetDatabase.AssetPathToGUID(folder),items=new TrialSlot[rs.Length],
            tight=tight,skip=options.fitted,hasGlove=true,glove=options.glove,hasLegSettings=true,stocking=options.stocking,knee=options.knee,gap=gap,pull=options.pull,strength=strength,slots=options.slots};
        Check(!string.IsNullOrEmpty(trial.id)&&rs.Length==sources.Count,"无法确认试穿输出");
        var keys=new HashSet<string>();
        for(int i=0;i<rs.Length;i++){
            var r=rs[i];var path=PathOf(r.transform,d.transform);
            Check(keys.Add(path),"衣装渲染器路径重复 "+path);
            var src=sources[r];
            Check(FindId<Mesh>(Id(src))==src,"原网格缺少稳定标识 "+r.name);
            var dest=Instantiate(r.sharedMesh);
            dest.name="BPTrial_"+trial.id+"_"+i;
            var file=MeshFile(folder,i);
            Check(!System.IO.File.Exists(file),"输出文件冲突 "+file);
            AssetDatabase.CreateAsset(dest,file);
            Check(AssetDatabase.LoadMainAssetAtPath(file)==dest,"无法保存 "+file);
            r.sharedMesh=dest;
            options.modes.TryGetValue(path,out var mode);
            trial.items[i]=new TrialSlot{original=Id(src),sourceHash=Dependency(src),asset=Id(dest),path=path,mode=(int)mode,hasLoose=true,loose=options.Extra(path)};
        }
        Check(!System.IO.File.Exists(scenePath)&&EditorSceneManager.SaveScene(a.scene,scenePath),"无法另存试穿场景");
        trial.scene=AssetDatabase.AssetPathToGUID(scenePath);
        trial.avatarId=Id(a);trial.dressId=Id(d);trial.bodyId=chosen?Id(chosen):"";
        for(int i=0;i<rs.Length;i++)trial.items[i].renderer=Id(rs[i]);
        Check(FindId<GameObject>(trial.dressId)==d && trial.items.All(s=>FindId<SkinnedMeshRenderer>(s.renderer)),"试穿对象标识无效");
        var record=folder+"/Trial.json";
        System.IO.File.WriteAllText(record,JsonUtility.ToJson(trial,true));
        AssetDatabase.ImportAsset(record);
        foreach(var r in rs)MarkOwned(r.sharedMesh,trial.scene);
        avatar=a;outfit=d;lastDress=d;body=chosen;edits.Clear();plan=null;framePreview="";
        return scenePath;
    }
    void SelectTrial(){
        try{
            var go=Selection.activeGameObject;
            Check(go && go.scene.IsValid(),"请在层级窗口选中试穿场景内的对象");
            var t=ReadTrial(FolderOf(go.scene.path));
            Check(t!=null && t.scene==AssetDatabase.AssetPathToGUID(go.scene.path),"选中场景没有本版本的专属记录"+Unsafe);
            var a=FindId<GameObject>(t.avatarId);var d=FindId<GameObject>(t.dressId);
            Check(a && d && a.scene==go.scene && d.transform.IsChildOf(a.transform),"试穿对象已更换"+Unsafe);
            avatar=a;outfit=lastDress=d;body=FindId<SkinnedMeshRenderer>(t.bodyId);
            options=new TightFit.Options{slots=t.slots,glove=ReadGlove(t),pull=t.pull,stocking=t.hasLegSettings?t.stocking:.9f,knee=t.hasLegSettings?t.knee:2f,fitted=t.skip};
            foreach(var slot in t.items){
                options.modes[slot.path]=(TightFit.Mode)slot.mode;
                options.loose[slot.path]=ReadLoose(t,slot);
            }
            fit=true;tight=t.tight;strength=t.strength;gap=t.gap;edits.Clear();Analyze();
            if(!error)message="已载入试穿和另存时的参数。更新仅写回网格。";
        }catch(Exception ex){error=true;message=ex.Message;}
    }
    static string LooseKey(Trial t,TrialSlot s)=>"BPOutfitDesk.extra."+t.id+"."+s.asset;
    static float ReadLoose(Trial t,TrialSlot s)=>Mathf.Clamp(EditorPrefs.GetFloat(LooseKey(t,s),s.hasLoose?s.loose:5f),0,14);
    static string GloveKey(Trial t)=>"BPOutfitDesk.glove."+t.scene+"."+t.id;
    static float ReadGlove(Trial t)=>Mathf.Clamp01(EditorPrefs.GetFloat(GloveKey(t),t.hasGlove?t.glove:1f));
    sealed class Backup {
        public float glove;
        public Dictionary<string,float> loose=new Dictionary<string,float>();
        public bool changedGlove;public string folder;
        public string scene;
        public Dictionary<string,Vector3[]> before=new Dictionary<string,Vector3[]>(),after=new Dictionary<string,Vector3[]>();
    }
    Backup lastUpdate;
    static void VerifyExclusive(string owner,Dictionary<Mesh,SkinnedMeshRenderer> owners) {
        var paths=new HashSet<string>(owners.Keys.Select(AssetDatabase.GetAssetPath),StringComparer.OrdinalIgnoreCase);
        var yaml=System.IO.File.ReadAllText(owner);
        Check(yaml.StartsWith("%YAML"),"无法验证二进制场景的引用"+Unsafe);
        foreach(var path in paths){
            var guid=AssetDatabase.AssetPathToGUID(path);
            int first=yaml.IndexOf(guid,StringComparison.Ordinal);
            Check(first>=0 && first==yaml.LastIndexOf(guid,StringComparison.Ordinal),"已保存场景中存在重复或失效网格引用"+Unsafe);
        }
        Check(!EditorApplication.isUpdating && !AssetDatabase.IsAssetImportWorkerProcess(),"资源正在导入，请稍后重试");
        var revision=TrialImports.revision;
        var key=owner+"|"+AssetDatabase.AssetPathToGUID(owner)+"|"+string.Join("|",paths.OrderBy(p=>p,StringComparer.Ordinal).Select(p=>p+":"+AssetDatabase.AssetPathToGUID(p)));
        bool full=TrialImports.certificate!=key;
        TrialImports.certificate=null; // cancellation, exceptions and shared hits fail closed
        var current=new HashSet<string>(AssetDatabase.GetAllAssetPaths().Where(p=>
            (p.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)||p.StartsWith("Packages/",StringComparison.OrdinalIgnoreCase))
            && p!=owner && !paths.Contains(p)),StringComparer.Ordinal);
        var files=current.Where(p=>(full || !TrialImports.clean.Contains(p)) && !AssetDatabase.IsValidFolder(p)).ToArray();

        bool progress=!Application.isBatchMode && files.Length>4096;
        try{
        for(int offset=0;offset<files.Length;offset+=1024){
            if(progress && EditorUtility.DisplayCancelableProgressBar("检查试穿网格引用","检查其他场景、Prefab 和资产",(float)offset/files.Length))
                throw new OperationCanceledException("已取消，未更新网格。");
            var batch=new string[Math.Min(files.Length-offset,1024)];
            Array.Copy(files,offset,batch,0,batch.Length);
            var refs=AssetDatabase.GetDependencies(batch,false);
            if(!refs.Any(paths.Contains))continue;
            var shared=batch.FirstOrDefault(p=>AssetDatabase.GetDependencies(p,false).Any(paths.Contains));
            throw new InvalidOperationException("网格已被其他资产引用 "+shared+Unsafe);
        }
        }finally{if(progress)EditorUtility.ClearProgressBar();}
        foreach(var r in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            if(r && r.gameObject.scene.IsValid() && r.sharedMesh && owners.TryGetValue(r.sharedMesh,out var expected))
                Check(r==expected,"其他对象正在使用此网格 "+r.name+Unsafe);
        foreach(var f in Resources.FindObjectsOfTypeAll<MeshFilter>())
            if(f && f.gameObject.scene.IsValid() && f.sharedMesh)Check(!owners.ContainsKey(f.sharedMesh),"其他 MeshFilter 共用网格"+Unsafe);
        foreach(var c in Resources.FindObjectsOfTypeAll<MeshCollider>())
            if(c && c.gameObject.scene.IsValid() && c.sharedMesh)Check(!owners.ContainsKey(c.sharedMesh),"其他碰撞体共用网格"+Unsafe);
        // Check serialized references which have not reached the AssetDatabase yet.
        void CheckFields(UnityEngine.Object o){
            using(var so=new SerializedObject(o)){
                var it=so.GetIterator();
                var visited=new HashSet<long>();bool descend=true;
                while(it.Next(descend)){
                    descend=it.propertyType!=SerializedPropertyType.String;
                    if(it.propertyType==SerializedPropertyType.ManagedReference)descend=visited.Add(it.managedReferenceId);
                    if(it.propertyType==SerializedPropertyType.ObjectReference &&
                       it.objectReferenceValue is Mesh mesh && owners.ContainsKey(mesh))
                        throw new InvalidOperationException("检测到未保存的共享引用 "+o.name+" / "+it.propertyPath+Unsafe);
                }
            }
        }
        foreach(var b in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
            if(b && (b.gameObject.scene.IsValid() || EditorUtility.IsDirty(b)))CheckFields(b);
        foreach(var b in Resources.FindObjectsOfTypeAll<ScriptableObject>())
            if(b && !(b is EditorWindow) && !(b is Editor) && EditorUtility.IsDirty(b))CheckFields(b);
        Check(revision==TrialImports.revision && !EditorApplication.isUpdating,"检查期间资源发生变化，请重试");
        TrialImports.clean=current;
        TrialImports.certificate=key;
    }
    Dictionary<string,Mesh> ValidateTrial(){
        Check(!EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling,"请等待编辑模式就绪");
        Check(avatar && outfit && avatar.scene.IsValid() && avatar.scene==outfit.scene && outfit.transform.IsChildOf(avatar.transform),"请选中已另存试穿中的本体和衣装"+Unsafe);
        var owner=outfit.scene.path;
        var folder=FolderOf(owner);
        var t=ReadTrial(folder);
        Check(t!=null && owner==folder+"/Trial.unity" && AssetDatabase.AssetPathToGUID(owner)==t.scene && t.avatarId==Id(avatar) && t.dressId==Id(outfit),"无法确认当前试穿的专属身份"+Unsafe);
        var rs=Renderers(outfit);
        Check(rs.Length==t.items.Length,"试穿网格数量已改变"+Unsafe);
        var map=new Dictionary<string,Mesh>();
        var owned=new Dictionary<Mesh,SkinnedMeshRenderer>();
        for(int i=0;i<t.items.Length;i++){
            var s=t.items[i];var r=FindId<SkinnedMeshRenderer>(s.renderer);
            Check(r && rs.Contains(r) && PathOf(r.transform,outfit.transform)==s.path,"渲染器已更换或路径改变"+Unsafe);
            var m=r.sharedMesh;var path=MeshFile(folder,i);
            Check(m && AssetDatabase.GetAssetPath(m)==path && AssetDatabase.LoadMainAssetAtPath(path)==m && Id(m)==s.asset &&
                m.name=="BPTrial_"+t.id+"_"+i,"专属网格标识异常 "+r.name+Unsafe);
            Check(!EditorUtility.IsDirty(m) && AssetDatabase.IsOpenForEdit(path),"网格只读或另有未保存修改 "+r.name+Unsafe);
            var src=Original(s);
            Check(m!=src && m.vertexCount==src.vertexCount && m.bindposes.SequenceEqual(src.bindposes) && m.triangles.SequenceEqual(src.triangles) && m.boneWeights.SequenceEqual(src.boneWeights),"网格绑定或拓扑已改变"+Unsafe);
            map.Add(s.path,m);owned.Add(m,r);
        }
        VerifyExclusive(owner,owned);
        return map;
    }
    static void WriteVertices(Mesh m,Vector3[] data){
        m.vertices=data;m.RecalculateBounds();EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssetIfDirty(m);
        Check(!EditorUtility.IsDirty(m) && m.vertices.SequenceEqual(data),"保存网格失败 "+m.name);
    }
    void UpdateTrial(bool rollback){
        try{
            error=false;
            Check(fit||rollback,"请开启初步尺寸适配");
            var assets=ValidateTrial();
            var record=ReadTrial(FolderOf(outfit.scene.path));
            var next=new Dictionary<string,Vector3[]>();
            string report="";
            if(rollback){
                Check(lastUpdate!=null && lastUpdate.scene==Id(outfit),"没有属于当前试穿的上次更新");
                foreach(var pair in assets)Check(pair.Value.vertices.SequenceEqual(lastUpdate.after[pair.Key]),"网格在更新后又发生变化，已停止回退");
                next=lastUpdate.before;
            }else{
                var p=new Plan(avatar,outfit,new Dictionary<string,string>());
                Check(p.errors.Count==0 && AlreadyMapped(p),"当前骨架或 MA 映射已改变"+Unsafe);
                report=Run(avatar,outfit,new Dictionary<string,string>(),true,false,next);
            }
            var backup=new Backup{folder=FolderOf(outfit.scene.path),scene=Id(outfit),after=next,glove=ReadGlove(record),
                changedGlove=tight && options.modes.ContainsValue(TightFit.Mode.手套适配)};
            foreach(var pair in assets){
                Check(next.TryGetValue(pair.Key,out var v) && v.Length==pair.Value.vertexCount && v.All(q=>q.sqrMagnitude<float.PositiveInfinity),"计算结果无效，已停止写入");
                backup.before.Add(pair.Key,pair.Value.vertices);
            }
            if(!rollback && assets.All(pair=>backup.before[pair.Key].SequenceEqual(next[pair.Key]))){
                message="结果与当前网格一致，未写入文件，保留上次回退记录。";return;
            }
            try{
                foreach(var pair in assets)
                    if(!backup.before[pair.Key].SequenceEqual(next[pair.Key]))WriteVertices(pair.Value,next[pair.Key]);
                foreach(var slot in record.items){
                    float val;
                    if(rollback){if(!lastUpdate.loose.TryGetValue(slot.path,out val))continue;}
                    else{
                        if(!tight||!options.modes.TryGetValue(slot.path,out var mode)||(mode!=TightFit.Mode.宽松&&mode!=TightFit.Mode.靴子防裂&&mode!=TightFit.Mode.分区外套&&mode!=TightFit.Mode.宽松保留原形))continue;
                        backup.loose[slot.path]=ReadLoose(record,slot);val=options.Extra(slot.path);
                    }
                    EditorPrefs.SetFloat(LooseKey(record,slot),val);options.loose[slot.path]=val;
                }
                if(rollback?lastUpdate.changedGlove:backup.changedGlove){
                    float value=rollback?lastUpdate.glove:options.glove;
                    EditorPrefs.SetFloat(GloveKey(record),value);
                    options.glove=value;
                }
            }catch(Exception cause){
                var problems=new List<string>();
                foreach(var pair in assets)try{WriteVertices(pair.Value,backup.before[pair.Key]);}catch(Exception ex){problems.Add(ex.Message);}
                throw new Exception(cause.Message+(problems.Count==0?"，已恢复更新前数据":"，恢复失败 "+string.Join("、",problems)),cause);
            }
            lastUpdate=rollback?null:backup;
            SceneView.RepaintAll();
            message=rollback?"已回退上次网格更新。":"已从原始网格重算并更新当前试穿。"+report;
        }catch(Exception ex){error=true;message=ex.Message;}
    }

    bool fit,tight;

    TightFit.Options options=new TightFit.Options();
    GameObject lastDress;

    float strength=1,gap=4;
    SkinnedMeshRenderer body;
    string Run(GameObject bp,GameObject dress,Dictionary<string,string> edits,bool preview,bool build,Dictionary<string,Vector3[]> pending=null) {
        var old=SceneManager.GetActiveScene();
        var scene=preview?EditorSceneManager.NewPreviewScene():EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
        bool keep=false; var temporary=new List<Mesh>();
        try {
            var holder=new GameObject("BP 试穿");
            holder.SetActive(false);
            SceneManager.MoveGameObjectToScene(holder,scene);
            var a=Instantiate(bp,holder.transform,false);
            a.name=bp.name;
            bool worn=dress.transform.IsChildOf(bp.transform);
            var d=worn?a.transform.Find(PathOf(dress.transform,bp.transform)).gameObject:Instantiate(dress,a.transform,false);
            d.name=dress.name;
            var p=new Plan(a,d,edits);
            bool ready=worn && AlreadyMapped(p);
            var sources=fit?ResetSource(d):null;
            var adjustment=pending==null && fit && autoFrame ? Align(a.transform,d.transform,p,true) : "";
            SkinnedMeshRenderer chosen=null;
            var result=ready?"沿用场景内 MA 配置":p.Apply(a,d);
            if(fit) {
                if(adjustment!="")result+="\n"+adjustment;
                var output=new SurfaceFit.Output();
                if(body) {
                    Check(body.transform.IsChildOf(bp.transform) && !body.transform.IsChildOf(dress.transform),"身体网格必须位于所选 BP 本体内");
                    chosen=a.transform.Find(PathOf(body.transform,bp.transform)).GetComponent<SkinnedMeshRenderer>();
                }
                if(!tight || !options.fitted)
                    result+="\n"+SurfaceFit.Fit(a.transform,d.transform,strength,gap,false,temporary,chosen,output);
                if(tight)
                    result+="\n"+TightFit.Run(a.transform,d.transform,chosen,options,gap,false,temporary,output,sources);
            }
            if(pending!=null)foreach(var r in Renderers(d))pending.Add(PathOf(r.transform,d.transform),r.sharedMesh.vertices);
            if(preview && build) {
                using(var scope=new nadena.dev.ndmf.OverrideTemporaryDirectoryScope(null)) {
                    var ctx=nadena.dev.ndmf.AvatarProcessor.ProcessAvatar(a,nadena.dev.ndmf.platform.AmbientPlatform.CurrentPlatform);
                    Check(ctx.Successful,result+" · NDMF 有错误，请查看报告");
                    result+=" · NDMF 通过";
                }
            }
            if(!preview) {
                holder.SetActive(true);
                if(fit)result+="\n已另存 "+SaveTrial(a,d,chosen,sources);
                else Undo.RegisterCreatedObjectUndo(holder,"生成 BP 试穿");
                if(!fit)EditorSceneManager.MarkSceneDirty(scene);
                Selection.activeGameObject=d;
                keep=true;
            }
            return result;
        } finally {
            if(old.IsValid() && old.isLoaded && SceneManager.GetActiveScene()!=old) SceneManager.SetActiveScene(old);
            if(preview) EditorSceneManager.ClosePreviewScene(scene);
            else if(!keep) EditorSceneManager.CloseScene(scene,true);
            foreach(var mesh in temporary)if(mesh && !AssetDatabase.Contains(mesh))DestroyImmediate(mesh);
        }
    }
    void Analyze() {
        plan=null; framePreview=""; error=false; message="";
        try { plan=new Plan(avatar,outfit,edits); if(fit && autoFrame && plan.errors.Count==0)framePreview=Align(avatar.transform,outfit.transform,plan,false); Check(!avatar.transform.IsChildOf(outfit.transform) && (!outfit.transform.IsChildOf(avatar.transform) || fit),"已穿入的衣装请启用初步尺寸适配。");  }
        catch(Exception ex) { plan=null;error=true;message=ex.Message; }
    }
        internal sealed class Orphan {
        public string path,guid,hash;
        public long bytes;
        public string Key=>path+"|"+guid+"|"+bytes+"|"+hash;
    }
    List<Orphan> previewMeshes;
    static string Owner(string path,string scene)=>"BPDesk016_"+AssetDatabase.AssetPathToGUID(FolderOf(path))+"_"+AssetDatabase.AssetPathToGUID(path)+"_"+scene;
    internal static void MarkOwned(Mesh mesh,string scene){
        string p=AssetDatabase.GetAssetPath(mesh);
        AssetDatabase.SetLabels(mesh,new[]{Owner(p,scene)});
    }
    static bool Linked(string path){
        for(var p=path;!string.IsNullOrEmpty(p);p=System.IO.Path.GetDirectoryName(p))
            if((System.IO.File.GetAttributes(p)&System.IO.FileAttributes.ReparsePoint)!=0)return true;
        return false;
    }
    internal static List<Orphan> ScanUnused(){
        Check(!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating,"请等编辑器空闲后扫描。");
        var rev=TrialImports.revision;
        var list=new List<Orphan>();
        var files=AssetDatabase.GetAllAssetPaths().Where(p=>(p.StartsWith("Assets/")||p.StartsWith("Packages/"))&&!AssetDatabase.IsValidFolder(p)).ToArray();
        var held=new HashSet<string>();
        foreach(var desk in Resources.FindObjectsOfTypeAll<OutfitDesk>())
            if(desk.lastUpdate!=null)held.Add(desk.lastUpdate.folder);
        foreach(var path in files.Where(p=>p.StartsWith(Generated,StringComparison.Ordinal)&&p.EndsWith(".asset"))){
            var folder=FolderOf(path);
            if(!System.Text.RegularExpressions.Regex.IsMatch(folder,"^"+Generated+"Fit_[0-9]{8}_[0-9]{6}_[a-f0-9]{8}$")||held.Contains(folder))continue;
            if(!System.IO.File.Exists(path)||Linked(path)||!System.IO.File.Exists(path+".meta")||Linked(path+".meta"))continue;
            if(System.IO.Directory.EnumerateFiles(folder).Any(f=>f.EndsWith(".unity",StringComparison.OrdinalIgnoreCase)||f.EndsWith(".json",StringComparison.OrdinalIgnoreCase)))continue;
            var id=AssetDatabase.AssetPathToGUID(folder);
            var guid=AssetDatabase.AssetPathToGUID(path);
            if(id.Length!=32||guid.Length!=32||!System.Text.RegularExpressions.Regex.IsMatch(path,"^"+folder+"/BPTrial_"+id+"_[0-9]+[.]asset$"))continue;
            var mesh=AssetDatabase.LoadMainAssetAtPath(path) as Mesh;
            if(!mesh||EditorUtility.IsDirty(mesh)||mesh.name!=System.IO.Path.GetFileNameWithoutExtension(path)||AssetDatabase.LoadAllAssetsAtPath(path).Length!=1)continue;
            var labels=AssetDatabase.GetLabels(mesh);
            if(labels.Length!=1)continue;
            string scene=labels[0].Split('_').Last();
            if(!System.Text.RegularExpressions.Regex.IsMatch(scene,"^[0-9a-f]{32}$")||labels[0]!=Owner(path,scene)||!string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(scene)))continue;
            list.Add(new Orphan{path=path,guid=guid,bytes=new System.IO.FileInfo(path).Length,hash=AssetDatabase.GetAssetDependencyHash(path).ToString()});
        }
        if(list.Count==0)return list;
        foreach(var file in files.Where(p=>p.EndsWith("/Trial.json",StringComparison.OrdinalIgnoreCase))){
            var json=System.IO.File.ReadAllText(file);
            list.RemoveAll(o=>json.IndexOf(o.guid,StringComparison.OrdinalIgnoreCase)>=0||json.Contains(o.path));
        }
        var refs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var others=files.Except(list.Select(o=>o.path)).ToArray();
        try{
            for(int i=0;i<others.Length;i+=1024){
                if(!Application.isBatchMode&&EditorUtility.DisplayCancelableProgressBar("扫描未引用网格","检查项目依赖",(float)i/others.Length))throw new OperationCanceledException("已取消扫描");
                refs.UnionWith(AssetDatabase.GetDependencies(others.Skip(i).Take(1024).ToArray(),false));
            }
        }finally{if(!Application.isBatchMode)EditorUtility.ClearProgressBar();}
        foreach(var o in list)refs.UnionWith(AssetDatabase.GetDependencies(o.path,false).Where(p=>p!=o.path));
        var roots=Resources.FindObjectsOfTypeAll<UnityEngine.Object>().Where(o=>o&&
            ((o is GameObject||o is Component||o is ScriptableObject)&&!EditorUtility.IsPersistent(o)||EditorUtility.IsDirty(o))).ToArray();
        foreach(var obj in EditorUtility.CollectDependencies(roots))if(obj is Mesh)refs.Add(AssetDatabase.GetAssetPath(obj));
        foreach(var obj in Selection.objects)if(obj is Mesh)refs.Add(AssetDatabase.GetAssetPath(obj));
        Check(rev==TrialImports.revision&&!EditorApplication.isUpdating,"扫描期间项目发生变化，请重试。");
        return list.Where(o=>!refs.Contains(o.path)).OrderBy(o=>o.path,StringComparer.Ordinal).ToList();
    }
    internal static void TrashUnused(List<Orphan> shown){
        var now=ScanUnused();
        Check(shown.Select(o=>o.Key).SequenceEqual(now.Select(o=>o.Key)),"候选或引用已变化，已停止，请重新扫描。");
        foreach(var o in now){
            Check(AssetDatabase.AssetPathToGUID(o.path)==o.guid&&!Linked(o.path)&&AssetDatabase.MoveAssetToTrash(o.path),"未能移入回收站，已停止，请重新扫描。");
        }
    }
    void CleanupPanel(){
        if(GUILayout.Button("清理未引用的生成网格（先扫描）")){
            previewMeshes=null;
            try{previewMeshes=ScanUnused();}catch(Exception ex){error=true;message=ex.Message;}
        }
        var items=previewMeshes;
        if(items==null)return;
        string summary=$"{items.Count} 个候选，共 {items.Sum(o=>o.bytes)/1024.0:F1} KiB";
        Tip(summary+"。仅检查 v0.1.6 起带专属标记、原场景和试穿记录均已移除的网格。旧版及引用不明的网格保留。",MessageType.Info);
        foreach(var o in items)Tip(o.path+"  "+(o.bytes/1024.0).ToString("F1")+" KiB",MessageType.None);
        if(items.Count>0&&GUILayout.Button("复查并移入回收站")&&EditorUtility.DisplayDialog("确认清理生成网格",summary+"。将复查引用并移入系统回收站。此操作不支持 Unity 撤销。","确认移入回收站","取消")){
            previewMeshes=null;
            try{TrashUnused(items);message="已移入回收站。";error=false;}catch(Exception ex){error=true;message=ex.Message;}
        }
        if(GUILayout.Button("关闭清理预览"))previewMeshes=null;
    }

    Vector2 outerScroll;
    internal const string Version = "v0.1.10";
    // Some built-in fields have no overload accepting a label or value style.
    // Limit changes to this IMGUI event, including ExitGUI and nested repaints.
    internal sealed class DeskType : IDisposable {
        static int depth;
        readonly List<(GUIStyle style,int size,float height)> saved=new List<(GUIStyle,int,float)>();
        internal DeskType(GUISkin skin,GUIStyle[] styles) {
            if(depth++!=0)return;
            try{
                foreach(var s in styles.Distinct()){
                    if(s==null)continue;
                    saved.Add((s,s.fontSize,s.fixedHeight));
                    int size=s.fontSize>0?s.fontSize:s.font && s.font.fontSize>0?s.font.fontSize:
                        skin.font && skin.font.fontSize>0?skin.font.fontSize:13;
                    s.fontSize=size+1;
                    if(s.fixedHeight>0 && s.fixedHeight<21)s.fixedHeight=21;
                }
            }catch{Dispose();throw;}
        }
        public void Dispose(){
            foreach(var item in saved){
                item.style.fontSize=item.size;
                item.style.fixedHeight=item.height;
            }
            depth--;
        }
    }
    void OnGUI() {
        var skin=GUI.skin;
        using(new DeskType(skin,new[]{skin.label,skin.button,skin.textField,skin.toggle,EditorStyles.label,
                    EditorStyles.boldLabel,EditorStyles.wordWrappedLabel,EditorStyles.numberField,
                    EditorStyles.textField,EditorStyles.popup,EditorStyles.objectField,EditorStyles.helpBox,
                    EditorStyles.toggle,EditorStyles.miniLabel}))DrawWindow();
    }
    void DrawWindow() {
        EditorGUILayout.LabelField("BP 衣装适配工作台  " + Version,EditorStyles.boldLabel);
        using(var view=new EditorGUILayout.ScrollViewScope(outerScroll)){
            outerScroll=view.scrollPosition;
            DrawDesk();
        }
    }
    internal static float TipHeight(GUIStyle style,GUIContent text,float width){
        // Leave a separate column for the icon. CalcHeight uses the same text
        // style and padding as the label drawn below, including explicit breaks.
        return Mathf.Ceil(Mathf.Max(30,style.CalcHeight(text,Mathf.Max(1,width-32))+8));
    }
    void Tip(string messageText,MessageType type){
        var box=EditorStyles.helpBox;
        var text=new GUIContent(messageText);
        var style=new GUIStyle(box){wordWrap=true,fixedHeight=0,fixedWidth=0,stretchHeight=true,alignment=TextAnchor.MiddleLeft};
        style.normal.background=null;
        style.normal.scaledBackgrounds=Array.Empty<Texture2D>();
        var width=Mathf.Max(64,Mathf.Min(position.width,EditorGUIUtility.currentViewWidth)-44);
        float height=TipHeight(style,text,width);
        var rect=GUILayoutUtility.GetRect(1,10000,height,height,GUILayout.ExpandWidth(true));
        if(Event.current.type!=EventType.Repaint)return;
        box.Draw(rect,GUIContent.none,false,false,false,false);
        var icon=EditorGUIUtility.IconContent(type==MessageType.Error?"console.erroricon.sml":type==MessageType.Warning?"console.warnicon.sml":"console.infoicon.sml").image;
        if(icon)GUI.DrawTexture(new Rect(rect.x+5,rect.center.y-9,18,18),icon,ScaleMode.ScaleToFit);
        style.Draw(new Rect(rect.x+26,rect.y+3,Mathf.Max(1,rect.width-32),rect.height-6),text,false,false,false,false);
    }
    void DrawDesk() {
        EditorGUILayout.LabelField("BP  •  衣装适配",EditorStyles.boldLabel);
        if(fit){if(!tight||!options.fitted)strength=EditorGUILayout.Slider("修正强度",strength,.1f,1f);gap=EditorGUILayout.Slider("预留间距 (mm)",gap,0,10);}
        EditorGUI.BeginChangeCheck();
        avatar=(GameObject)EditorGUILayout.ObjectField("BP 本体",avatar,typeof(GameObject),true);
        outfit=(GameObject)EditorGUILayout.ObjectField("衣装根对象",outfit,typeof(GameObject),true);
        fit=EditorGUILayout.ToggleLeft("初步尺寸适配（可选）",fit);
        if(fit) {
            autoFrame=EditorGUILayout.ToggleLeft("自动整体对齐 · 缩放、移动衣装并微调四肢（接近目标时自动跳过）",autoFrame);
            body=(SkinnedMeshRenderer)EditorGUILayout.ObjectField("身体网格（可自动）",body,typeof(SkinnedMeshRenderer),true);
            Tip("请使用相同直立姿势。先对齐整体，再核对 MA、修正腿脚和背部。已手调可关闭整体对齐。另存会在 Assets/BPOutfitDesk/Generated/ 新建场景和专属网格，并切换到副本。更新仅重算网格，保留骨架与手调变换。旧版无记录的网格另存时以当前形状为起点。",MessageType.Info);
        }
        if(fit){
            tight=EditorGUILayout.ToggleLeft("贴身适配 · 逐件设置",tight);
            if(tight && outfit){
                if(lastDress!=outfit){
                    lastDress=outfit;
                    options.modes.Clear();
                    options.fitted=outfit.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                        .Any(r=>r.sharedMesh && (r.sharedMesh.name.EndsWith("_BPFit") || r.sharedMesh.name.EndsWith("_TightFit")));
                }
                options.fitted=EditorGUILayout.ToggleLeft("已有局部网格修正，跳过腿脚和背部修正（不影响整体对齐）",options.fitted);
                if(options.fitted)Tip("跳过时，保持项沿用当前形状，其他项从原始网格重算。新衣装不会自动补做背部修正。",MessageType.Info);
                options.pull=EditorGUILayout.Slider("向内贴合强度",options.pull,0,1);
                options.slots=EditorGUILayout.TextField("身体子网格序号",options.slots);
                Tip("序号从 0 开始，逗号分隔。留空使用全部可识别区域。仅选皮肤，排除头发及内层饰物。贴身模式会向内收，宽松件建议仅防穿。动作余量为近似估计。",MessageType.Info);

                foreach(var r in outfit.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
                    var key=PathOf(r.transform,outfit.transform);
                    options.modes.TryGetValue(key,out var value);
                    bool glove=r.name.IndexOf("glove",StringComparison.OrdinalIgnoreCase)>=0 || r.name.Contains("手套");
                    options.modes[key]=(TightFit.Mode)EditorGUILayout.EnumPopup(new GUIContent(r.name+(glove?"（手套候选）":""),key),value);
                    if(options.modes[key]==TightFit.Mode.靴子防裂)
                        options.loose[key]=EditorGUILayout.Slider("靴筒外扩 (mm)",options.Extra(key),0,14);
                    else if(options.modes[key]==TightFit.Mode.分区外套||options.modes[key]==TightFit.Mode.宽松||options.modes[key]==TightFit.Mode.宽松保留原形)
                        options.loose[key]=EditorGUILayout.Slider("宽松外扩 (mm)",options.Extra(key),0,14);
                }
                if(options.modes.ContainsValue(TightFit.Mode.靴子防裂))Tip("仅用于独立靴子网格。鞋底附近平滑过渡，靴筒外扩 0 仍会修正身体穿插。保留衣装 Foot 的现有位置。",MessageType.Info);
                if(options.modes.ContainsValue(TightFit.Mode.分区外套))Tip("分区外套从原形起算，减少前襟外扩，参考身体及同件衣装中设为贴身的上衣修正肩背。0 mm 恢复对齐原形。请检查开口、袖口和腋下。",MessageType.Info);
                if(options.modes.ContainsValue(TightFit.Mode.裤装贴合))Tip("裤装贴合沿用贴身强度，在两腿根部增加防穿余量。",MessageType.Info);
                if(options.modes.ContainsValue(TightFit.Mode.宽松保留原形))Tip("宽松保留原形从整体对齐后的原网格外扩，跳过局部修正与防穿。0 mm 恢复对齐原形。可能露肤，请检查内搭、肩背和腋下。",MessageType.Info);
                if(options.modes.ContainsValue(TightFit.Mode.宽松))Tip("宽松在仅防穿基础上沿骨骼横截面外扩。0 表示不额外扩张。建议从 5 mm 开始，检查袖口、腋下和靴筒，必要时手动调整。",MessageType.Info);
                if(options.modes.ContainsValue(TightFit.Mode.手套适配)){
                    options.glove=EditorGUILayout.Slider("手套贴合强度",options.glove,0,1);
                    Tip("手套按掌和各指权重单独对齐。仅调整手套时请勾选跳过局部修正，其余项选保持。",MessageType.Info);
                }
                if(options.modes.ContainsValue(TightFit.Mode.丝袜适配)){
                    options.stocking=EditorGUILayout.Slider("丝袜贴合强度",options.stocking,0,1);
                    options.knee=EditorGUILayout.Slider("丝袜膝盖额外间距 (mm)",options.knee,0,5);
                }

            }
        }
        if(EditorGUI.EndChangeCheck()) { edits.Clear();plan=null;message=""; }
        using(new EditorGUILayout.HorizontalScope()) {
            if(GUILayout.Button("分析 / 刷新")) Analyze();
            if(GUILayout.Button("重置校正")) { edits.Clear();Analyze(); }
            using(new EditorGUI.DisabledScope(plan==null || plan.errors.Count>0)) {
                if(GUILayout.Button("验证副本")) Execute(true);
                if(GUILayout.Button("NDMF 验证")) Execute(true,true);
                if(GUILayout.Button(fit?"另存新试穿副本":"生成独立试穿场景")) Execute(false);
            }
        }
        using(new EditorGUILayout.HorizontalScope()){
            if(GUILayout.Button("载入选中试穿"))SelectTrial();
            using(new EditorGUI.DisabledScope(!fit))
                if(GUILayout.Button("更新当前试穿网格"))UpdateTrial(false);
            using(new EditorGUI.DisabledScope(lastUpdate==null))
                if(GUILayout.Button("回退上次更新"))UpdateTrial(true);
        }
        CleanupPanel();
        if(!string.IsNullOrEmpty(message)) Tip(message,error?MessageType.Error:MessageType.Info);
        Tip("更新会直接保存网格。回退仅在当前窗口会话保留一步。重开场景后选中试穿对象并载入另存时的参数。尺寸、轴向、穿模及动画路径需复核。原本体专用引用（如 Body_base）与形态键需手动设置。",MessageType.Warning);
        if(plan==null || !avatar || !outfit || !plan.arm || !plan.target) return;
        if(fit && autoFrame && framePreview!="")Tip("预计 "+framePreview,MessageType.Info);
        if(fit && outfit.transform.IsChildOf(avatar.transform) && AlreadyMapped(plan)){EditorGUILayout.LabelField("已穿入模式 · 保留原骨架、手动调整与 MA 映射");return;}
        var p=plan;
        EditorGUILayout.LabelField($"匹配 {p.pairs.Count}    补层 {p.extra.Count}    保留 {p.arm.GetComponentsInChildren<Transform>(true).Length-1-p.pairs.Count}",EditorStyles.boldLabel);
        EditorGUILayout.LabelField($"MA  {p.arm.name} → {PathOf(p.target,avatar.transform)}   前缀 [{p.prefix}] 后缀 [{p.suffix}]\n原 Armature/Hips、AutoAnchorObject 锚点 → 目标 Hips\n补层  "+string.Join("、",p.extra.Select(x=>x.name)),EditorStyles.wordWrappedLabel);
        foreach(var e in p.errors.Take(4)) Tip(e,MessageType.Error);
        query=EditorGUILayout.TextField("筛选衣装路径",query);
        
        foreach(var t in p.arm.GetComponentsInChildren<Transform>(true).Skip(1)) {
            var path=PathOf(t,p.arm);
            if(path.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
            p.pairs.TryGetValue(t,out var dest);
            int index=Array.IndexOf(p.candidates,dest)+1;
            using(new EditorGUILayout.HorizontalScope()) {
                GUILayout.Label(new GUIContent((edits.ContainsKey(path)?"* ":"")+t.name,path),GUILayout.Width(position.width*.38f));
                int next=EditorGUILayout.Popup(index,p.labels);
                if(next!=index) { edits[path]=next==0?"":p.Describe(p.candidates[next-1]); Analyze();break; }
            }
        }
        
    }
    void Execute(bool preview,bool build=false) {
        if(!preview && SceneManager.GetActiveScene().isDirty && string.IsNullOrEmpty(SceneManager.GetActiveScene().path)){
            error=true;message="当前场景尚未命名并有未保存的修改。请先另存当前场景，再生成独立试穿场景。";return;
        }
        Analyze();
        if(plan==null || plan.errors.Count>0) return;
        try { message=Run(avatar,outfit,edits,preview,build)+(preview?" · 临时副本已关闭" :fit?"":" · 已生成未保存场景"); }
        catch(Exception ex) { error=true;message=ex.Message;Debug.LogException(ex); }
    }
}
}
