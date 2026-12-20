using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

// Only selected by the offline survey job. No changes to the source materials or scene.
sealed partial class ItemPreviews
{
    bool focusMode, fitPanel, inactiveProxy, outlineOnly, recoverShading, rescueMode;
    Mesh rescueMesh;
    bool bindingMode;
    PreviewSource companion;
    AssetBundle companionBundle;
    // One pack was rebuilt with a different CAB id. Material PPtrs in the props
    // still match the Texture2D object IDs in the original costume archive.
    void RestoreSiblingMaps()
    {
        if(companion==null || companion.FileName==null || preparation==null || companion.Archive!=preparation.Archive)return;
        companionBundle=AssetBundle.LoadFromFile(companion.FileName);
        if(companionBundle==null)return;
        try
        {
            companionBundle.name=System.IO.Path.GetFileName(companion.FileName);
            var albedo=companionBundle.LoadAsset<Texture2D>("assets/mods/newitems/mesh/++commision/fbm/brightc.png");
            var mask=companionBundle.LoadAsset<Texture2D>("assets/mods/newitems/mesh/r2048.png");
            foreach(var mr in parts)
            {
                var slots=mr.sharedMaterials;
                for(int k=0;k<slots.Length;k++)
                {
                    Material src=slots[k];
                    if(src==null)continue;
                    var n=src.name.Replace(" (Instance)","");
                    if(n!="tailstd" && n!="tail")continue;
                    var copy=new Material(src){hideFlags=HideFlags.HideAndDontSave};
                    temporaryLooks.Add(copy);
                    if(albedo!=null && copy.HasProperty("_MainTex") && copy.GetTexture("_MainTex")==null)
                    { copy.SetTexture("_MainTex",albedo); Note("restored",albedo.name); }
                    if(mask!=null && n=="tail" && copy.HasProperty("_ColorMask") && copy.GetTexture("_ColorMask")==null)
                    { copy.SetTexture("_ColorMask",mask); Note("restored",mask.name); }
                    slots[k]=copy;
                }
                mr.sharedMaterials=slots;
            }
        }
        catch(Exception e){Note("companionError",e.GetType().Name);}
    }
    readonly System.Text.StringBuilder bindingLog=new System.Text.StringBuilder();
    internal string BindingInfo { get { return bindingLog.ToString(); } }
    void Note(string channel,string value)
    {
        if(bindingLog.Length>10000 || String.IsNullOrEmpty(value))return;
        bindingLog.Append(channel).Append('\t').AppendLine(value.Replace('\r',' ').Replace('\n',' ').Replace('\t',' '));
    }
    GameObject ResolvePrefab(AssetBundle bundle,Studio.Info.ItemLoadInfo asset)
    {
        // Explicit aliases verified against the asset container. Never match by number proximity.
        var stem=System.IO.Path.GetFileNameWithoutExtension(asset.bundlePath);
        string alias=null;
        if(asset.fileName=="p_acs_hand_mhw_code_red" && (stem.StartsWith("shiliugu_") || stem.StartsWith("mhw_nailin")))
            alias=stem.StartsWith("mhw_")?stem.Substring(4):stem;
        else if(asset.fileName=="G36ANIME_STOCK")alias="g36anme_stock";
        else if(asset.fileName=="heavyBuster" && stem.ToLowerInvariant()=="heavybuster")alias="heavyblaster";
        string exact=null;
        foreach(var key in bundle.GetAllAssetNames())
        {
            string n=System.IO.Path.GetFileNameWithoutExtension(key);
            if(!String.Equals(n,asset.fileName,StringComparison.OrdinalIgnoreCase) &&
               !String.Equals(n,alias,StringComparison.OrdinalIgnoreCase))continue;
            if(exact!=null)return null;
            exact=key;
        }
        if(exact==null)return null;
        var result=bundle.LoadAsset<GameObject>(exact);
        if(result!=null)Note("alias",result.name);
        return result;
    }
    void InspectBindings(GameObject prefab)
    {
        Note("prefab",prefab.name);
        foreach(var a in prefab.GetComponentsInChildren<AudioSource>(true))Note("audio",a.clip==null?"source":a.clip.name);
        if(prefab.GetComponentInChildren<Camera>(true)!=null)Note("type","Camera");
        if(prefab.GetComponentInChildren<Projector>(true)!=null)Note("type","Projector");
        if(prefab.GetComponentInChildren<Light>(true)!=null)Note("type","Light");
        if(prefab.GetComponentInChildren<ParticleSystem>(true)!=null)Note("type","ParticleSystem");
        var visited=new HashSet<Material>();
        foreach(var r in parts)
        {
            Note("mesh",r.GetComponent<MeshFilter>().sharedMesh.name);
            foreach(var m in r.sharedMaterials)
            {
                if(m==null || !visited.Add(m))continue;
                Note("mat",m.name);
                Note("shader",m.shader==null?"missing":m.shader.name);
                foreach(var key in diffuseNames)
                {
                    if(!m.HasProperty(key))continue;
                    var tex=m.GetTexture(key) as Texture2D;
                    if(tex!=null && tex.width>4 && tex.height>4){Note("map",tex.name);break;}
                }
            }
        }
    }
    // Keep the authored pass first. Rebind only private copies for a second exposure.
    void NativePass()
    {
        var seen=new Dictionary<Material,Material>();
        foreach(var r in parts)
        {
            var mats=r.sharedMaterials;
            for(int j=0;j<mats.Length;j++)
            {
                var src=mats[j];
                if(src==null || src.shader==null)continue;
                Material tmp;
                if(!seen.TryGetValue(src,out tmp))
                {
                    tmp=new Material(src){hideFlags=HideFlags.HideAndDontSave};
                    temporaryLooks.Add(tmp);
                    var shader=Shader.Find(src.shader.name);
                    if(shader!=null && shader!=src.shader && shader.isSupported)
                    {
                        tmp.shader=shader;
                        tmp.CopyPropertiesFromMaterial(src);
                        Note("rebind",shader.name);
                    }
                    if(tmp.HasProperty("_Color") && recoverShading)
                    {
                        var col=tmp.color;
                        tmp.color=new Color(col.r*.66f,col.g*.66f,col.b*.66f,col.a);
                    }
                    seen[src]=tmp;
                }
                mats[j]=tmp;
            }
            r.sharedMaterials=mats;
        }
    }
    Texture2D meter;
    readonly List<Material> temporaryLooks = new List<Material>();
    static readonly Color darkBackdrop = new Color(.16f,.20f,.26f);
    static readonly Color paleBackdrop = new Color(.76f,.80f,.84f);
    static readonly string[] diffuseNames = { "_MainTex","_BaseMap","_Diffuse","_BaseTex","_ColorTex","_Albedo","_Texture" };
    static bool HasActiveMesh(List<Renderer> input)
    {
        foreach (var r in input)
        {
            if (!r.enabled) continue;
            var skin=r as SkinnedMeshRenderer;
            if (skin!=null && skin.sharedMesh!=null) return true;
            var f=r.GetComponent<MeshFilter>();
            if (f!=null && f.sharedMesh!=null) return true;
        }
        return false;
    }
    void EndFocus()
    {
        bindingMode=fitPanel=inactiveProxy=focusMode=outlineOnly=recoverShading=rescueMode=false;
        if(rescueMesh!=null)Object.DestroyImmediate(rescueMesh);
        rescueMesh=null;
        foreach (var m in temporaryLooks) Object.DestroyImmediate(m);
        temporaryLooks.Clear();
        if(companionBundle!=null)companionBundle.Unload(true);
        companionBundle=null;
        if (meter!=null) Object.DestroyImmediate(meter);
        meter=null;
    }
    void ShadeProxies(bool flat)
    {
        var shader=flat ? Shader.Find("Unlit/Color") :
            (Shader.Find("Legacy Shaders/Diffuse") ?? Shader.Find("Diffuse") ?? Shader.Find("Standard"));
        if (shader==null || !shader.isSupported)
        {
            if(flat)throw new InvalidOperationException("Outline shader unavailable");
            return;
        }
        var copies=new Dictionary<Material,Material>();
        Material neutral=null;
        foreach(var r in parts)
        {
            var mats=r.sharedMaterials;
            if(mats.Length==0)mats=new Material[1];
            for(int k=0;k<mats.Length;k++)
            {
                Material src=mats[k],dst;
                if(src!=null && copies.TryGetValue(src,out dst)){mats[k]=dst;continue;}
                if(src==null && neutral!=null){mats[k]=neutral;continue;}
                dst=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                temporaryLooks.Add(dst);
                if(src!=null)copies[src]=dst;else neutral=dst;
                dst.color=flat?new Color(.54f,.69f,.79f):new Color(.68f,.70f,.74f);
                if(!flat && src!=null)
                {
                    Color baseColor=Color.white;
                    if(bindingMode && src.HasProperty("_Color"))
                    {
                        var c=src.color;
                        if(c.maxColorComponent>.02f)
                        {
                            float gain=.84f/Mathf.Max(c.maxColorComponent,1f);
                            baseColor=new Color(c.r*gain,c.g*gain,c.b*gain,1f);
                            dst.color=baseColor;
                            Note("tint",src.name);
                        }
                    }
                    foreach(var name in diffuseNames)
                    {
                        if(!src.HasProperty(name))continue;
                        var tex=src.GetTexture(name) as Texture2D;
                        if(tex==null || tex.width<=4 || tex.height<=4)continue;
                        dst.mainTexture=tex;
                        dst.mainTextureScale=src.GetTextureScale(name);
                        dst.mainTextureOffset=src.GetTextureOffset(name);
                        dst.color=bindingMode?baseColor:new Color(.89f,.89f,.89f);
                        if(bindingMode)Note("bound",tex.name);
                        break;
                    }
                }
                mats[k]=dst;
            }
            r.SetPropertyBlock(null);
            r.sharedMaterials=mats;
        }
    }
    // Last resort for collapsed transforms or corrupt authored bounds. The top
    // row still depicts the unmodified assembly and the lower row is marked proxy.
    bool RecoverMesh(ref Bounds bounds)
    {
        Renderer chosen=null;
        int count=0;
        foreach(var mr in parts)
        {
            var m=mr.GetComponent<MeshFilter>().sharedMesh;
            if(m!=null && m.vertexCount>count && m.subMeshCount>0)
            { chosen=mr;count=m.vertexCount; }
        }
        if(chosen==null)return false;
        var filter=chosen.GetComponent<MeshFilter>();
        var mesh=filter.sharedMesh;
        if(mesh.isReadable && mesh.vertexCount<400000)
        {
            rescueMesh=(Mesh)Object.Instantiate(mesh);
            rescueMesh.hideFlags=HideFlags.HideAndDontSave;
            rescueMesh.RecalculateBounds();
            mesh=rescueMesh;
        }
        float radius=mesh.bounds.extents.magnitude;
        if(!(radius>1e-7f && radius<1e7f))return false;
        foreach(var mr in parts)mr.enabled=false;
        filter.sharedMesh=mesh;
        chosen.transform.SetParent(stageRoot,false);
        chosen.transform.localRotation=Quaternion.identity;
        chosen.transform.localScale=Vector3.one*(2f/radius);
        chosen.transform.localPosition=-mesh.bounds.center*(2f/radius);
        chosen.enabled=true;
        bounds=chosen.bounds;
        SurveyLayout="proxy";
        return true;
    }
    Texture FocusFrames(Bounds bounds,bool isolate)
    {
        SurveyLayout=inactiveProxy || outlineOnly ? "proxy" : "focus";
        if(outlineOnly)ShadeProxies(true);
        fitPanel=true;
        for(panel=0;panel<4;panel++)
        {
            if(bindingMode && panel==1)NativePass();
            if(panel==2)
            {
                if(isolate)
                {
                    foreach(var mr in parts)mr.enabled=false;
                    foreach(var cut in skinParts)cut.Key.GetComponent<MeshFilter>().sharedMesh=cut.Value;
                    bounds=selectedParts[0].bounds;
                    foreach(var mr in selectedParts){mr.enabled=true;bounds.Encapsulate(mr.bounds);}
                    if(!inactiveProxy && !outlineOnly)SurveyLayout=skinParts.Count>0?"skin":"parts";
                }
                if(rescueMode && !outlineOnly && !isolate)
                    RecoverMesh(ref bounds);
                if(!outlineOnly && (bindingMode || recoverShading || inactiveProxy || rescueMode))ShadeProxies(false);
            }
            var angle=panel==0 ? new Vector2(37,-21) : panel==1 ? new Vector2(121,-11) :
                panel==2 ? new Vector2(3,6) : new Vector2(53,18);
            DrawStage(bounds,angle,Mode.Detail,null,1,Vector2.zero);
        }
        return sheet;
    }
    const int ProbeSide=96;
    void FrameAndRender(int side)
    {
        var target=rigCamera.targetTexture;
        var saved=RenderTexture.active;
        var background=rigCamera.backgroundColor;
        float power=rigLight.intensity;
        RenderTexture probe=null;
        try
        {
            if(meter==null)meter=new Texture2D(ProbeSide,ProbeSide,TextureFormat.RGB24,false,true){hideFlags=HideFlags.HideAndDontSave};
            probe=RenderTexture.GetTemporary(ProbeSide,ProbeSide,24,RenderTextureFormat.ARGB32);
            rigCamera.targetTexture=probe;
            rigCamera.backgroundColor=darkBackdrop;
            if(bindingMode && panel>0)rigLight.intensity=panel==1?.55f:.85f;
            else if(panel>=2 && recoverShading)rigLight.intensity=.96f;
            rigCamera.Render();
            RenderTexture.active=probe;
            meter.ReadPixels(new Rect(0,0,ProbeSide,ProbeSide),0,0,false);
            Color32[] px=meter.GetPixels32();
            var bg=px[0];
            int lowX=ProbeSide,lowY=ProbeSide,highX=-1,highY=-1;
            int count=0,clipped=0,energy=0;
            var density=new int[36];
            for(int i=0;i<px.Length;i++)
            {
                var c=px[i];
                if(Math.Abs(c.r-bg.r)+Math.Abs(c.g-bg.g)+Math.Abs(c.b-bg.b)<30)continue;
                int x=i%ProbeSide,y=i/ProbeSide;
                lowX=Math.Min(lowX,x);highX=Math.Max(highX,x);
                lowY=Math.Min(lowY,y);highY=Math.Max(highY,y);
                int light=(c.r*3+c.g*6+c.b)/10;
                if(light<17 || light>240)clipped++;
                count++;energy+=light;
                density[(y/16)*6+x/16]++;
            }
            if(panel<2 && (count<16 || clipped>count*.74f))recoverShading=true;
            rigCamera.backgroundColor=count>0 && energy<113*count ? paleBackdrop : darkBackdrop;
            // Zoom around the detected subject, without moving either clipping plane.
            if(count>0 && lowX>0 && lowY>0 && highX<95 && highY<95)
            {
                float width=highX-lowX+1,height=highY-lowY+1;
                float size=Mathf.Min(1f,(Mathf.Max(width,height)+3)*1.07f/ProbeSide);
                float cx=(lowX+highX+1)*.5f,cy=(lowY+highY+1)*.5f;
                if(panel==3 && !outlineOnly)
                {
                    int best=0;
                    for(int k=1;k<density.Length;k++)if(density[k]>density[best])best=k;
                    float goalX=(best%6)*16+8,goalY=(best/6)*16+8;
                    cx=Mathf.Lerp(cx,Mathf.Clamp(goalX,lowX,highX),.65f);
                    cy=Mathf.Lerp(cy,Mathf.Clamp(goalY,lowY,highY),.65f);
                    size*=.55f;
                }
                var offset=new Vector3(cx-48f,cy-48f,0)*(rigCamera.orthographicSize/48f);
                rigCameraObj.transform.position+=rigCameraObj.transform.rotation*offset;
                rigCamera.orthographicSize=Mathf.Max(.002f,rigCamera.orthographicSize*size);
            }
            rigCamera.targetTexture=target;
            rigCamera.Render();
        }
        finally
        {
            rigCamera.targetTexture=target;
            rigCamera.backgroundColor=background;
            rigLight.intensity=power;
            RenderTexture.active=saved;
            if(probe!=null) RenderTexture.ReleaseTemporary(probe);
        }
    }
}
