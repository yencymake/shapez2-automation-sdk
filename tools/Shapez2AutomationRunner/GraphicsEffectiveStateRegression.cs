namespace Shapez2AutomationRunner;

internal static class GraphicsEffectiveStateRegression
{
    internal static void Run()
    {
        static void Expect(string id,string value,Dictionary<string,object> evidence,bool expected)
        { if(GraphicsEffectiveState.Matches(id,value,evidence)!=expected) throw new InvalidOperationException($"Graphics effective-state regression failed: {id}/{value}/{expected}"); }
        var post=new Dictionary<string,object>{["presentTargets"]=new Dictionary<string,object>{["Bloom"]=false,["FogAndOutline"]=false},["outlineOverride"]=true,["absentOptionalTargets"]=new[]{"FilmGrain"}};
        Expect("post-processing","false",post,true);
        post["outlineOverride"]=false; Expect("post-processing","false",post,false);
        post["outlineOverride"]=true;
        ((Dictionary<string,object>)post["presentTargets"])["Bloom"]=true; Expect("post-processing","false",post,false);
        post["presentTargets"]=new Dictionary<string,object>(); Expect("post-processing","false",post,false);
        var aa=new Dictionary<string,object>{["mode"]="SubpixelMorphologicalAntiAliasing",["quality"]="High",["msaa"]=1,["allowMSAA"]=false};
        Expect("antialiasing","Smaa",aa,true); aa["quality"]="Low"; Expect("antialiasing","Smaa",aa,false);
        var flags=new[]{"multiBounceInfluence","useMultiBounce","colorBleedingEnabled","resolution","bias","maxDistance","intensity","quality","radius","maxRadiusPixels","blurType"}.ToDictionary(k=>k,k=>(object)true);
        var ao=new Dictionary<string,object>{["active"]=true,["featuresActive"]=true,["quality"]="Low",["intensity"]=0.9f,["maxRadiusPixels"]=30,["radius"]=4,["blurType"]="Medium",["multiBounceInfluence"]=0.2f,["useMultiBounce"]=true,["colorBleedingEnabled"]=false,["resolution"]="Full",["bias"]=0.03f,["maxDistance"]=1000,["overrideStates"]=flags};
        Expect("ambient-occlusion","Medium",ao,true);
        flags["intensity"]=false; Expect("ambient-occlusion","Medium",ao,false);
        flags["intensity"]=true; ao["radius"]=5; Expect("ambient-occlusion","Medium",ao,false);
        ao["active"]=false; ao["featuresActive"]=false; ao["intensity"]=0f; Expect("ambient-occlusion","Off",ao,true);
        var building=new Dictionary<string,object>{["minLod"]=2,["offset"]=1};
        Expect("building-details","Minimum",building,true); building["minLod"]=0; Expect("building-details","Minimum",building,false);
    }
}
