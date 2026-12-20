using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object=UnityEngine.Object;

// Offline only. Retain geometry, never a live prefab, animation, texture or bundle reference.
sealed partial class ItemPreviews
{
    sealed class Member
    {
        internal GameObject root;
        internal string id;
        internal bool target;
        internal Bounds bounds;
        internal List<MeshRenderer> renderers=new List<MeshRenderer>();
    }
    readonly List<Member> assembly=new List<Member>();
    readonly List<Mesh> assemblyMeshes=new List<Mesh>();
    readonly Dictionary<int,Mesh> localCopies=new Dictionary<int,Mesh>();
    string captureMember;
    bool memberTarget;
    Member overlay;
    // Preserve the normal depth view in panel 0. Panel 2 shows occluded parts
    // at their real projected position and must not be read as a depth cue.
    void RevealTarget()
    {
        var clear=rigCamera.clearFlags;
        try
        {
            foreach(var p in assembly)if(p!=overlay)p.root.SetActive(false);
            rigCamera.clearFlags=CameraClearFlags.Depth;
            rigCamera.Render();
        }
        finally
        {
            rigCamera.clearFlags=clear;
            foreach(var p in assembly)p.root.SetActive(true);
        }
    }
    int assemblyVertices;
    Material contextTint, targetTint;
    internal void SetMember(string id,bool target)
    {
        captureMember=id;
        memberTarget=target;
    }
    internal void EndAssembly()
    {
        captureMember=null;
        foreach(var p in assembly)if(p.root!=null)Object.DestroyImmediate(p.root);
        assembly.Clear();
        foreach(var m in assemblyMeshes)if(m!=null)Object.DestroyImmediate(m);
        assemblyMeshes.Clear();
        localCopies.Clear();
        assemblyVertices=0;
        if(contextTint!=null)Object.DestroyImmediate(contextTint);
        if(targetTint!=null)Object.DestroyImmediate(targetTint);
        contextTint=targetTint=null;
    }
    Transform Replica(Transform src,Transform host,Dictionary<Transform,Transform> map,Vector3 origin)
    {
        if(src==stageRoot)return host;
        Transform result;
        if(map.TryGetValue(src,out result))return result;
        var parent=Replica(src.parent,host,map,origin);
        var go=new GameObject("Part");
        go.hideFlags=HideFlags.HideAndDontSave;
        go.layer=Layer;
        result=go.transform;
        result.SetParent(parent,false);
        result.localPosition=src.parent==stageRoot?origin:src.localPosition;
        result.localRotation=src.localRotation;
        result.localScale=src.localScale;
        map[src]=result;
        return result;
    }
    // Outlier vertices on control bones can extend kilometres away. Limit only
    // framing bounds on copies, never edit geometry or relocate individual parts.
    static void TrimBounds(Mesh copy)
    {
        if(!copy.isReadable || copy.vertexCount>700000)return;
        copy.RecalculateBounds();
        if(copy.vertexCount<50)return;
        Vector3[] points=copy.vertices;
        int step=Math.Max(1,points.Length/2048);
        var lows=copy.bounds.min;
        var highs=copy.bounds.max;
        for(int axis=0;axis<3;axis++)
        {
            var data=new List<float>();
            for(int j=0;j<points.Length;j+=step)data.Add(points[j][axis]);
            data.Sort();
            int m=Math.Max(1,data.Count/40);
            float lo=data[m],hi=data[data.Count-1-m],span=hi-lo;
            if(span>.00001f && highs[axis]-lows[axis]>span*16)
            { lows[axis]=lo-span*.1f;highs[axis]=hi+span*.1f; }
        }
        copy.bounds=new Bounds((lows+highs)*.5f,highs-lows);
    }
    void CollectAssembly(Vector3 origin)
    {
        if(captureMember==null || assembly.Count>=24 || parts.Count==0 || parts.Count>1500)return;
        var id=captureMember;
        captureMember=null;
        if(contextTint==null)
        {
            var shader=Shader.Find("Legacy Shaders/Diffuse") ?? Shader.Find("Diffuse") ?? Shader.Find("Standard");
            if(shader==null || !shader.isSupported)return;
            contextTint=new Material(shader){hideFlags=HideFlags.HideAndDontSave,color=new Color(.47f,.54f,.61f)};
            targetTint=new Material(shader){hideFlags=HideFlags.HideAndDontSave,color=new Color(1f,.39f,.035f)};
        }
        var p=new Member{id=id,target=memberTarget,root=new GameObject("Survey group")};
        p.root.SetActive(false);
        p.root.hideFlags=HideFlags.HideAndDontSave;
        p.root.transform.position=Stage;
        assembly.Add(p);
        bool ready=false;
        localCopies.Clear();
        try
        {
            var map=new Dictionary<Transform,Transform>();
            foreach(var mr in parts)
            {
                var src=mr.GetComponent<MeshFilter>().sharedMesh;
                Mesh cut;
                if(skinParts.TryGetValue(mr,out cut))src=cut;
                if(src==null || src.vertexCount==0 || src.subMeshCount<1 || src.subMeshCount>128)continue;
                Mesh copy;
                if(!localCopies.TryGetValue(src.GetInstanceID(),out copy))
                {
                    if(src.vertexCount>4000000-assemblyVertices)return;
                    copy=(Mesh)Object.Instantiate(src);
                    assemblyMeshes.Add(copy);
                    localCopies.Add(src.GetInstanceID(),copy);
                    assemblyVertices+=src.vertexCount;
                    copy.hideFlags=HideFlags.HideAndDontSave;
                    TrimBounds(copy);
                }
                var go=Replica(mr.transform,p.root.transform,map,origin).gameObject;
                go.AddComponent<MeshFilter>().sharedMesh=copy;
                var r=go.AddComponent<MeshRenderer>();
                Paint(r,contextTint);
                p.renderers.Add(r);
            }
            if(p.renderers.Count==0)return;
            p.root.SetActive(true);
            var boxes=new List<Bounds>();
            foreach(var r in p.renderers)boxes.Add(r.bounds);
            boxes.Sort((a,b)=>(a.center-Stage).sqrMagnitude.CompareTo((b.center-Stage).sqrMagnitude));
            p.bounds=boxes[0];
            foreach(var b in boxes)
            {
                if(boxes.Count>2 && (b.center-Stage).magnitude>Mathf.Max(120f,(boxes[boxes.Count/2].center-Stage).magnitude*30f))continue;
                p.bounds.Encapsulate(b);
            }
            float size=p.bounds.extents.magnitude;
            ready=size>.0001f && size<100000 && (p.bounds.center-Stage).sqrMagnitude<1e11f;
        }
        finally
        {
            p.root.SetActive(false);
            localCopies.Clear();
            if(!ready){assembly.Remove(p);Object.DestroyImmediate(p.root);}
        }
    }
    static void Paint(MeshRenderer r,Material m)
    {
        int n=r.GetComponent<MeshFilter>().sharedMesh.subMeshCount;
        var all=new Material[n];
        for(int i=0;i<n;i++)all[i]=m;
        r.sharedMaterials=all;
    }
    internal void WriteAssembly(string folder,bool compare)
    {
        if(assembly.Count<2 || sheet!=null || modelActive)return;
        try
        {
            var whole=assembly[0].bounds;
            float largest=0f,delta=0f;
            foreach(var p in assembly)
            {
                whole.Encapsulate(p.bounds);
                largest=Mathf.Max(largest,p.bounds.extents.magnitude);
                delta=Mathf.Max(delta,(p.bounds.center-assembly[0].bounds.center).magnitude);
            }
            // Identical pivots and extreme separations do not establish a shared world.
            if(delta<largest*.025f || whole.extents.magnitude>largest*16f)compare=true;
            // Exclude a single huge distant shell from the overall framing.
            if(!compare && assembly.Count>=3)
            {
                var list=new List<Member>(assembly);
                list.Sort((a,b)=>a.bounds.extents.sqrMagnitude.CompareTo(b.bounds.extents.sqrMagnitude));
                var inner=list[0].bounds;
                for(int k=1;k<list.Count-1;k++)inner.Encapsulate(list[k].bounds);
                if(whole.extents.magnitude>inner.extents.magnitude*7f)whole=inner;
            }
            string layout=compare?"lineup":"assembly";
            var origins=new List<string>();
            int cols=Mathf.CeilToInt(Mathf.Sqrt(assembly.Count));
            int index=0;
            foreach(var p in assembly)
            {
                origins.Add(p.id+"\t"+(p.bounds.center-Stage).ToString("F4")+"\t"+p.bounds.size.ToString("F4"));
                if(compare)
                {
                    float scale=1f/p.bounds.extents.magnitude;
                    p.root.transform.localScale=Vector3.one*scale;
                    p.root.transform.position=Stage+new Vector3((index%cols)*2.3f,-(index/cols)*2.3f,0)-(p.bounds.center-Stage)*scale;
                }
                p.root.SetActive(true);
                if(compare)
                {
                    p.bounds=new Bounds(Stage+new Vector3((index%cols)*2.3f,-(index/cols)*2.3f,0),p.bounds.size*p.root.transform.localScale.x);
                    if(index==0)whole=p.bounds;else whole.Encapsulate(p.bounds);
                }
                index++;
            }
            sheet=new Texture2D(DetailSize,DetailSize,TextureFormat.RGB24,false,true){hideFlags=HideFlags.HideAndDontSave};
            foreach(var p in assembly)
            {
                if(!p.target)continue;
                foreach(var r in p.renderers)Paint(r,targetTint);
                var close=p.bounds;
                close.Expand(Mathf.Max(close.extents.magnitude*.6f,whole.extents.magnitude*.035f));
                for(panel=0;panel<4;panel++)
                {
                    if(panel==3)foreach(var other in assembly)other.root.SetActive(other==p);
                    var angle=panel==0?new Vector2(35,-6):panel==1?new Vector2(117,31):panel==2?new Vector2(9,8):new Vector2(64,18);
                    if(compare && panel<2)angle=panel==0?new Vector2(36,-21):new Vector2(58,-8);
                    if(panel==1 || panel==3)angle.x+=180f;
                    if(panel==2 && !compare)overlay=p;
                    try { DrawStage(panel<2?whole:panel==2?close:p.bounds,angle,Mode.Detail,null,1,Vector2.zero); }
                    finally { overlay=null; }
                }
                foreach(var other in assembly)other.root.SetActive(true);
                foreach(var r in p.renderers)Paint(r,contextTint);
                File.WriteAllBytes(Path.Combine(folder,p.id+"."+layout+".jpg"),sheet.EncodeToJPG(90));
                File.WriteAllLines(Path.Combine(folder,p.id+".group.txt"),origins.ToArray());
            }
        }
        finally
        {
            if(sheet!=null)Object.DestroyImmediate(sheet);
            sheet=null;
            foreach(var p in assembly)p.root.SetActive(false);
        }
    }
}
