using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

// Opt-in for offline photo jobs only. Mesh proxies and camera live on the isolated preview stage.
sealed partial class ItemPreviews
{
    Texture2D sheet;
    int panel;
    string selection;
    bool motion;
    public string SurveyLayout { get; private set; }
    readonly List<Renderer> parts = new List<Renderer>();
    readonly List<Renderer> selectedParts = new List<Renderer>();
    readonly Dictionary<Renderer,Mesh> skinParts=new Dictionary<Renderer,Mesh>();
    // A zero-scale ancestor hides weighted faces, even on an enabled skinned renderer.
    static bool Visible(Transform bone,Transform root)
    {
        if(bone==null)return true;
        for(var b=bone;b!=null && b!=root;b=b.parent)
            if(!b.gameObject.activeSelf || b.localScale.sqrMagnitude<1e-8f)return false;
        return true;
    }
    static float Weight(bool[] shown,int i,float w)
    {
        return i>=0 && i<shown.Length && !shown[i]?0:w;
    }
    static Mesh VisibleMesh(SkinnedMeshRenderer source,Mesh mesh,Transform root)
    {
        if(source==null || !mesh.isReadable || mesh.vertexCount>250000 || mesh.subMeshCount>128)return null;
        var bones=source.bones;
        var shown=new bool[bones.Length];
        int count=0;
        for(int i=0;i<bones.Length;i++)
        {
            shown[i]=Visible(bones[i],root);
            if(shown[i])count++;
        }
        if(count==0 || count==bones.Length)return null;
        var weights=mesh.boneWeights;
        if(weights.Length!=mesh.vertexCount)return null;
        var use=new bool[weights.Length];
        for(int i=0;i<weights.Length;i++)
        {
            var w=weights[i];
            use[i]=Weight(shown,w.boneIndex0,w.weight0)+Weight(shown,w.boneIndex1,w.weight1)
                +Weight(shown,w.boneIndex2,w.weight2)+Weight(shown,w.boneIndex3,w.weight3)>.49f;
        }
        var vertices=mesh.vertices;
        var subsets=new List<int[]>(mesh.subMeshCount);
        var bounds=new Bounds();
        int total=0,kept=0;
        for(int i=0;i<mesh.subMeshCount;i++)
        {
            if(mesh.GetTopology(i)!=MeshTopology.Triangles)return null;
            int[] src=mesh.GetTriangles(i);
            int next=0;
            total+=src.Length;
            for(int j=0;j<src.Length;j+=3)
            {
                if(!use[src[j]] || !use[src[j+1]] || !use[src[j+2]])continue;
                for(int k=0;k<3;k++)
                {
                    int v=src[j+k];
                    if(kept++==0)bounds=new Bounds(vertices[v],Vector3.zero);
                    else bounds.Encapsulate(vertices[v]);
                    src[next++]=v;
                }
            }
            Array.Resize(ref src,next);
            subsets.Add(src);
        }
        if(kept<3 || kept>=total || !(bounds.size.sqrMagnitude>1e-9f))return null;
        var cut=(Mesh)Object.Instantiate(mesh);
        try
        {
            cut.hideFlags=HideFlags.HideAndDontSave;
            for(int i=0;i<subsets.Count;i++)cut.SetTriangles(subsets[i],i,false);
            cut.bounds=bounds;
            return cut;
        }
        catch{Object.DestroyImmediate(cut);throw;}
    }
    static readonly Vector2[] views={new Vector2(-36,-20),new Vector2(48,5),new Vector2(145,14),new Vector2(5,35)};
    static readonly float[] times={.055f,.20f,.52f,1.15f};
    static readonly float[] lateTimes={.25f,.8f,1.65f,3.1f};
    static readonly string[] terms={"magazine|mag|magazine|magazin|弹匣|弾倉","sight|optic|scope|瞄准","grip|握把","stock|枪托","receiver|机匣","shield|盾","sword|blade|剑|刀","wing|羽|翼","halo|ringhalo|光环","bag|backpack|バッグ|背包","glass|眼镜","gun|rifle|weapon|武器","bullet|ammo|子弹","hat|帽","helmet|头盔","door|车门","wheel|tyre|tire|轮","tail|尻尾|尾巴","hand|手掌","arm|手臂","leg|脚","book|本子","phone|手机","boot|shoe|靴","necklace|项链","sheath|鞘","barrel|枪管","camera|相机","belt|腰带","skirt|裙","bottle|瓶","glove|手套","holster|枪套"};
    static string PartKey(string value)
    {
        string key="";
        foreach(var word in (value??"").ToLowerInvariant().Split(' ','-','_','(',')','.',':','/'))
        {
            var token=word.TrimEnd('0','1','2','3','4','5','6','7','8','9');
            if (token.Length<2) continue;
            foreach(string g in terms)
                if (("|"+g+"|").Contains("|"+token+"|")) key=g;
        }
        return key;
    }
    void TrackPart(Renderer source,Mesh mesh,Renderer renderer,Transform root)
    {
        parts.Add(renderer);
        var cut=VisibleMesh(source as SkinnedMeshRenderer,mesh,root);
        if(cut!=null)skinParts.Add(renderer,cut);
        if(String.IsNullOrEmpty(selection))return;
        var path=mesh.name.ToLowerInvariant();
        for(var t=source.transform;t!=null && t!=root;t=t.parent)path+=" "+t.name.ToLowerInvariant();
        foreach(string token in selection.Split('|'))
        {
            if (token.Length<3 && token[0]<128)continue;
            if (System.Text.RegularExpressions.Regex.IsMatch(path,"(?:^|[^a-z])"+token+"(?:$|[^a-z])"))
            { selectedParts.Add(renderer);break; }
        }
    }
    internal Texture Survey(Studio.Info.ItemLoadInfo asset,string name,string mode)
    {
        if(sheet!=null || modelActive)throw new InvalidOperationException("Stage busy");
        selection=PartKey(name);
        bindingMode=mode=="bind" || mode=="bind-fx" || mode=="bind-rescue";
        bindingLog.Length=0;
        rescueMode=mode=="rescue" || mode=="rescue-fx" || mode=="bind-rescue";
        focusMode=bindingMode || rescueMode || mode=="focus" || mode=="focus-fx" || mode=="outline";
        outlineOnly=mode=="outline";
        motion=mode=="effect" || mode=="focus-fx" || mode=="rescue-fx" || mode=="bind-fx";
        SurveyLayout="views";
        sheet=new Texture2D(DetailSize,DetailSize,TextureFormat.RGB24,false,true){hideFlags=HideFlags.HideAndDontSave};
        bool keep=false;
        try
        {
            var result=RenderDetail(asset,Vector2.zero,false);
            keep=result!=null;
            return result;
        }
        finally
        {
            EndFocus();
            if(!keep)Object.Destroy(sheet);
            sheet=null;
            foreach(var cut in skinParts.Values)Object.DestroyImmediate(cut);
            skinParts.Clear();
            parts.Clear(); selectedParts.Clear(); selection=null;
        }
    }
    Texture SurveyFrames(GameObject prefab,Bounds bounds,bool mesh)
    {
        if(bindingMode)
        {
            if(companion!=null)RestoreSiblingMaps();
            InspectBindings(prefab);
        }
        if (focusMode && outlineOnly && !mesh) return null;
        if(bindingMode && mesh && !inactiveProxy && captureMember!=null)
        {
            try { CollectAssembly(prefab.transform.localPosition); }
            catch(Exception ex){Note("assemblyError",ex.GetType().Name);}
        }
        if (motion || !mesh)
        {
            if (DrawMotion(prefab)) { if(SurveyLayout!="emitters")SurveyLayout="motion";return sheet; }
            if(!mesh)return null;
        }
        if (skinParts.Count>0)
        {
            selectedParts.Clear();
            selectedParts.AddRange(skinParts.Keys);
        }
        bool isolate=skinParts.Count>0 || (selectedParts.Count>0 && selectedParts.Count<parts.Count);
        if (focusMode) return FocusFrames(bounds,isolate);
        for(panel=0;panel<4;panel++)
        {
            bool detail=isolate && panel>=2;
            if(detail && panel==2)
            {
                foreach(var mr in parts)mr.enabled=false;
                foreach(var cut in skinParts)cut.Key.GetComponent<MeshFilter>().sharedMesh=cut.Value;
                bounds=selectedParts[0].bounds;
                foreach(var mr in selectedParts){mr.enabled=true;bounds.Encapsulate(mr.bounds);}
                SurveyLayout=skinParts.Count>0?"skin":"parts";
            }
            DrawStage(bounds,detail?(panel==2?views[0]:new Vector2(95,0)):views[panel],Mode.Detail,null,1,Vector2.zero);
        }
        return sheet;
    }
    static readonly ParticleSystem.Particle[] points=new ParticleSystem.Particle[512];
    static bool RenderOnly(GameObject prefab)
    {
        foreach (var c in prefab.GetComponentsInChildren<Component>(true))
            if (c==null || !(c is Transform || c is ParticleSystem || c is ParticleSystemRenderer || c is Studio.ItemComponent ||
                c is MeshFilter || c is MeshRenderer || c is AudioSource || c is Animator || c is Light || c is TrailRenderer || c is Animation)) return false;
        return true;
    }
    bool DrawMotion(GameObject prefab)
    {
        var systems=prefab.GetComponentsInChildren<ParticleSystem>(true);
        if(systems.Length==0 || systems.Length>64)return false;
        bool partial=!RenderOnly(prefab);
        var host=new GameObject("Offline particle frame");
        host.hideFlags=HideFlags.HideAndDontSave;
        host.SetActive(false);
        try {
            GameObject clone;
            if(!partial)clone=(GameObject)Object.Instantiate(prefab,host.transform,false);
            else
            {
                // Only copy safe, non-overlapping particle subtrees. Never instantiate the foreign root.
                clone=new GameObject("Safe emitters");
                clone.transform.SetParent(host.transform,false);
                var placed=new HashSet<Transform>();
                foreach(var ps in systems)
                {
                    Transform t=ps.transform;
                    bool skip=false;
                    for(var b=t.parent;b!=null;b=b.parent)
                        if(placed.Contains(b) || !b.gameObject.activeSelf){skip=true;break;}
                    if(skip || !ps.gameObject.activeSelf || !RenderOnly(ps.gameObject))continue;
                    placed.Add(t);
                    var child=(GameObject)Object.Instantiate(ps.gameObject,clone.transform,false);
                    child.transform.localPosition=prefab.transform.InverseTransformPoint(t.position);
                    child.transform.localRotation=Quaternion.Inverse(prefab.transform.rotation)*t.rotation;
                    child.transform.localScale=t.lossyScale;
                }
                if(placed.Count==0)return false;
            }
            foreach (var c in clone.GetComponentsInChildren<Studio.ItemComponent>(true)) Object.DestroyImmediate(c);
            // Built-in emitters often include an audio track or lights. Never activate those components.
            foreach(var b in clone.GetComponentsInChildren<Behaviour>(true))b.enabled=false;
            foreach(var t in clone.GetComponentsInChildren<TrailRenderer>(true))t.enabled=false;
            clone.transform.position=Stage;
            clone.SetActive(true);
            foreach(var t in clone.GetComponentsInChildren<Transform>(true))t.gameObject.layer=Layer;
            var list=clone.GetComponentsInChildren<ParticleSystem>(true);
            foreach(var ps in list){
                var main=ps.main;
                main.maxParticles=Mathf.Min(512,main.maxParticles);
                var col=ps.collision;col.enabled=false;
                var ext=ps.externalForces;ext.enabled=false;
                var lights=ps.lights;lights.enabled=false;
                var sub=ps.subEmitters;sub.enabled=false;
            }
            foreach(var mr in clone.GetComponentsInChildren<MeshRenderer>(true)) mr.enabled=false;
            host.SetActive(true);

            bool anyFrame=false;
            var moments=rescueMode?lateTimes:times;
            fitPanel=rescueMode;
            var previous=new Bounds(Stage,Vector3.one*2);
            for(panel=0;panel<4;panel++)
            {
                var bounds=new Bounds();
                bool any=false;
                foreach(var ps in list)
                {
                    if(!ps.gameObject.activeInHierarchy)continue;
                    ps.Simulate(moments[panel]-(panel==0?0:moments[panel-1]),false,panel==0,true);
                    int count=ps.GetParticles(points);
                    for(int i=0;i<count;i++)
                    {
                        var part=points[i];
                        var pt=part.position;
                        if(ps.main.simulationSpace==ParticleSystemSimulationSpace.Local)pt=ps.transform.TransformPoint(pt);
                        if(!((pt-Stage).sqrMagnitude<10000))continue;
                        float size=Mathf.Clamp(part.GetCurrentSize(ps),.03f,12f);
                        if(float.IsNaN(size))continue;
                        var b=new Bounds(pt,Vector3.one*size);
                        if(!any)bounds=b;else bounds.Encapsulate(b);
                        any=true;
                    }
                }
                if(any){previous=bounds;anyFrame=true;}
                DrawStage(previous,Vector2.zero,Mode.Detail,null,1,Vector2.zero);
            }
            if(partial && anyFrame)SurveyLayout="emitters";
            return anyFrame;
        }finally{host.SetActive(false);Object.DestroyImmediate(host);}
    }
}
