#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Shapez2AutomationBridge;

// Shared pure oracle: live reads supply evidence; offline regression rejects
// unapplied/overridden states without loading Unity or duplicating the policy.
internal static class GraphicsEffectiveState
{
    private static string Text(object value) => value is bool b ? (b ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture);
    internal static bool Matches(string id, string value, Dictionary<string, object> e)
    {
        Func<string,string> t = key => Text(e[key]); Func<string,float> n = key => Convert.ToSingle(e[key], CultureInfo.InvariantCulture);
        Func<string,float,bool> close = (key, expected) => Math.Abs(n(key)-expected) < 0.001f;
        bool enabled = value == "true";
        switch(id)
        {
            case "antialiasing": return t("mode") == (value == "Smaa" ? "SubpixelMorphologicalAntiAliasing" : "None") && n("msaa") == (value == "MSAA4" ? 4 : value == "MSAA2" ? 2 : 1) && t("allowMSAA") == Text(value.StartsWith("MSAA")) && (value=="Off" || t("quality")=="High");
            case "shadow-quality":
                if (t("quality") != value) return false;
                if(value == "Off") return close("distance",0) && n("resolution")==256 && t("enabled")=="false" && t("soft")=="false";
                int tier = Array.IndexOf(new[]{"Low","Medium","High","Extreme"},value);
                float distance = new[]{50f,70f,140f,170f}[tier] - (float)Math.Sqrt(9.5f*9.5f*2+16) - (tier >= 2 ? 10 : 2);
                return close("distance",distance) && n("resolution")==new[]{512,2048,2048,4096}[tier] && n("cascades")==tier+1 && t("enabled")=="true" && t("soft")=="true";
            case "shader-quality": return t("quality")==value && n("minMaterialLod")==4-Array.IndexOf(new[]{"Minimum","Low","Medium","High","Extreme"},value);
            case "island-details": return n("minLod")==3-Array.IndexOf(new[]{"Minimum","Low","Medium","High"},value);
            case "building-details": return n("minLod")== (value=="Minimum"?2:value=="High"?0:1) && n("offset")== (value=="Minimum"||value=="Low"?1:0);
            case "background-details": return t("perDrawValue")==value;
            case "ambient-occlusion":
                var flags=(Dictionary<string,object>)e["overrideStates"];
                string[] required=value=="Off"?new[]{"multiBounceInfluence","useMultiBounce","colorBleedingEnabled","resolution","bias","maxDistance","intensity"}:flags.Keys.ToArray();
                if(!required.All(key=>Text(flags[key])=="true") || !close("multiBounceInfluence",0.2f) || t("useMultiBounce")!="true" || t("colorBleedingEnabled")!="false" || t("resolution")!="Full" || !close("bias",0.03f) || !close("maxDistance",1000)) return false;
                return t("active")==Text(value!="Off") && t("featuresActive")==Text(value!="Off") && (value=="Off"?close("intensity",0): t("quality")==new[]{"Lowest","Low","Medium","Highest"}[Array.IndexOf(new[]{"Low","Medium","High","Extreme"},value)] && close("intensity",0.9f) && close("radius",value=="Low"||value=="Medium"?4:5) && t("blurType")=="Medium" && n("maxRadiusPixels")==new[]{20,30,35,50}[Array.IndexOf(new[]{"Low","Medium","High","Extreme"},value)]);
            case "post-processing":
                var targets=(Dictionary<string,object>)e["presentTargets"];
                return targets.Count>0 && targets.Values.All(v=>Text(v)==value) && (!targets.ContainsKey("FogAndOutline") || t("outlineOverride")=="true");
            case "anisotropic-filtering": return t("mode")== (enabled?"Enable":"Disable");
            case "interface-effects": return t(enabled?"allEnabled":"allDisabled")=="true";
            case "chromatic-aberration": return close("strength",enabled?1:0);
            case "vignette": return close("strength",enabled?0.9f:0.6f);
            default: return false;
        }
    }
}
