using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Core.Dependency;
using UnityEngine;

namespace Shapez2AutomationBridge;

// Native setters/events are the only mutation path. Reflection below only reads
// the audited consumers; it never writes Unity rendering state or preferences.
internal sealed class NativeGraphicsSettingsAdapter
{
    private static readonly Guid SettingsModule = new Guid("e28180c4-b9eb-451f-9843-74884d821060");
    private static readonly Guid SessionModule = new Guid("abc00d58-e794-4590-86eb-7a4007737c67");
    private static readonly Guid UrpModule = new Guid("1c26cbb5-d17e-49db-bd9a-cb180acad299");
    private static readonly Guid RenderCoreModule = new Guid("3159f9ec-9393-4df3-b348-3058efc20b27");
    private static readonly Guid HbaoModule = new Guid("fb39215d-e66c-4080-9f9f-eb2ce2ee081a");
    private readonly Dictionary<string, Saved> snapshots = new Dictionary<string, Saved>();
    private sealed class Saved
    {
        public GameSessionOrchestrator Session;
        public Dictionary<string, string> Values;
        public Dictionary<string, string> Preserved;
        public Dictionary<string, string> Topology;
    }
    private static readonly string[] QualityIds = { "antialiasing", "shader-quality", "ambient-occlusion", "shadow-quality", "background-details", "island-details", "building-details", "chromatic-aberration", "vignette", "anisotropic-filtering", "post-processing", "interface-effects" };
    private static readonly string[] PresetIds = { "antialiasing", "ambient-occlusion", "shadow-quality", "background-details", "island-details", "shader-quality", "building-details", "anisotropic-filtering", "post-processing", "interface-effects" };
    private static readonly string[] PresetFields = { "AntialiasingQuality", "AmbientOcclusion", "ShadowQuality", "BackgroundDetails", "IslandDetails", "ShaderQuality", "BuildingDetails", "AnisotropicFiltering", "PostProcessing", "InterfaceEffects" };

    private static T Resolve<T>(GameSessionOrchestrator session) where T : class
    {
        var container = Read(session, "DependencyContainer") as IDependencyContainer;
        if (container == null || !container.TryResolve(out T value) || value == null)
            throw new InvalidOperationException("graphics/unsupported: native service " + typeof(T).Name + " unavailable");
        return value;
    }
    private static GraphicSettings Graphics(GameSessionOrchestrator session)
    {
        if (typeof(GraphicSettings).Module.ModuleVersionId != SettingsModule)
            throw new InvalidOperationException("graphics/unsupported: settings module differs from audited installation");
        if (typeof(GameSessionOrchestrator).Module.ModuleVersionId != SessionModule)
            throw new InvalidOperationException("graphics/unsupported: session consumer module differs from audited installation");
        var graphics = Resolve<GraphicSettings>(session);
        if (!graphics.Settings.Select(s => s.Id).OrderBy(s => s).SequenceEqual(QualityIds.OrderBy(s => s)))
            throw new InvalidOperationException("graphics/unsupported: quality option set changed");
        return graphics;
    }
    internal static object Read(object instance, string member)
    {
        if (instance == null) throw new InvalidOperationException("graphics/unsupported: null consumer for " + member);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        for (Type type = instance.GetType(); type != null; type = type.BaseType)
        {
            var field = type.GetField(member, flags | BindingFlags.DeclaredOnly);
            if (field != null) return field.GetValue(instance);
            var property = type.GetProperty(member, flags | BindingFlags.DeclaredOnly);
            if (property != null) return property.GetValue(instance);
        }
        throw new InvalidOperationException("graphics/unsupported: missing consumer " + instance.GetType().Name + "." + member);
    }
    private static string Text(object value) => value is bool b ? (b ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture);
    private static string Value(GameSetting setting) => Text(Read(setting, "Value"));
    private static string[] Allowed(GameSetting setting) => setting is BoolGameSetting ? new[] { "false", "true" } : ((IValueListGameSetting)setting).AvailableValueIds;
    private static Dictionary<string, string> Values(GraphicSettings graphics) => graphics.Settings.ToDictionary(s => s.Id, Value);
    private static Component Component(Camera camera, string typeName)
    {
        if(camera==null) throw new InvalidOperationException("graphics/unsupported: missing native main camera");
        var matches=camera.GetComponents<Component>().Where(c=>c!=null && c.GetType().FullName==typeName).ToArray();
        if(matches.Length!=1) throw new InvalidOperationException("graphics/unsupported: camera component "+typeName+" count="+matches.Length);
        Guid expected=typeName=="UnityEngine.Rendering.Volume"?RenderCoreModule:UrpModule;
        if(matches[0].GetType().Module.ModuleVersionId!=expected) throw new InvalidOperationException("graphics/unsupported: camera component module "+typeName);
        return matches[0];
    }
    private static object[] VolumeComponents(Camera camera)
    {
        var components=((IEnumerable)Read(Read(Component(camera,"UnityEngine.Rendering.Volume"),"profile"),"components")).Cast<object>().ToArray();
        if(components.Any(c=>c==null)) throw new InvalidOperationException("graphics/unsupported: null volume component");
        return components;
    }
    private static object OptionalVolume(Camera camera,string typeName)
    {
        string fullName=typeName=="HBAO"?"HorizonBasedAmbientOcclusion.Universal.HBAO":typeName=="FogAndOutline"?"FogAndOutline":"UnityEngine.Rendering.Universal."+typeName;
        var matches=VolumeComponents(camera).Where(c=>c.GetType().FullName==fullName).ToArray();
        if(matches.Length>1) throw new InvalidOperationException("graphics/unsupported: duplicate volume component "+typeName);
        Guid expected=typeName=="HBAO"?HbaoModule:typeName=="FogAndOutline"?SettingsModule:UrpModule;
        if(matches.Length==1 && matches[0].GetType().Module.ModuleVersionId!=expected) throw new InvalidOperationException("graphics/unsupported: volume component module "+fullName);
        return matches.SingleOrDefault();
    }
    private static object Volume(Camera camera, string typeName) => OptionalVolume(camera,typeName) ?? throw new InvalidOperationException("graphics/unsupported: required volume component "+typeName+" absent");
    private static Dictionary<string,string> Topology(GameSessionOrchestrator session)
    {
        var camera=session.Viewport.MainCamera;
        if(!ReferenceEquals(camera,Read(Read(session,"CaptureRig"),"MainCamera"))) throw new InvalidOperationException("graphics/unsupported: camera differs from native Apply target");
        var profile=Read(Component(camera,"UnityEngine.Rendering.Volume"),"profile");
        var result=new Dictionary<string,string>{["camera"]=Text(camera.GetInstanceID()),["profile"]=Text(((UnityEngine.Object)profile).GetInstanceID())};
        foreach(var component in VolumeComponents(camera))
        {
            string name=component.GetType().FullName;
            if(result.ContainsKey(name)) throw new InvalidOperationException("graphics/unsupported: duplicate profile component "+name);
            result.Add(name,Text(((UnityEngine.Object)component).GetInstanceID()));
        }
        return result;
    }
    private static object Parameter(object owner, string name) => Read(Read(owner, name), "value");
    private static Dictionary<string, string> Preserved(GameSessionOrchestrator session)
    {
        var result = Resolve<DisplaySettings>(session).Settings.ToDictionary(s => "display/" + s.Id, Value);
        foreach (var setting in Resolve<SimulationGameSettings>(session).Settings) result.Add("simulation/" + setting.Id, Value(setting));
        result.Add("actual/width", Text(Screen.width)); result.Add("actual/height", Text(Screen.height));
        result.Add("actual/window-mode", Text(Screen.fullScreenMode));
        result.Add("actual/vsync", Text(QualitySettings.vSyncCount));
        result.Add("actual/fps-limit", Text(Application.targetFrameRate));
        result.Add("actual/game-speed", Text(Read(Read(session, "SimulationSpeed"), "Speed")));
        return result;
    }
    private static Dictionary<string, object> Evidence(GameSessionOrchestrator session, string id)
    {
        var camera = session.Viewport.MainCamera;
        var asset = Read(Read(session, "AssetRefs"), "RenderPipelineAsset");
        if(asset.GetType().Module.ModuleVersionId != UrpModule)
            throw new InvalidOperationException("graphics/unsupported: URP module differs from audited installation");
        var lod = Read(Read(Read(session, "Draw"), "DrawOptions"), "LODComputation");
        var ui = Read(Globals.Resources, "UIMaterials");
        var evidence = new Dictionary<string, object>();
        Action<string, object> add = (key, value) => evidence.Add(key, value);
        switch (id)
        {
            case "antialiasing":
                var data = Component(camera, "UnityEngine.Rendering.Universal.UniversalAdditionalCameraData");
                add("mode", Read(data, "antialiasing")); add("quality",Read(data,"antialiasingQuality")); add("msaa", Read(asset, "msaaSampleCount")); add("allowMSAA", camera.allowMSAA); break;
            case "shadow-quality": add("quality", Read(lod, "ShadowQuality")); add("distance", Read(asset, "shadowDistance")); add("resolution", Read(asset, "mainLightShadowmapResolution")); add("enabled", Read(asset, "supportsMainLightShadows")); add("soft", Read(asset, "supportsSoftShadows")); add("cascades", Read(asset, "shadowCascadeCount")); break;
            case "shader-quality": add("quality", Read(lod, "ShaderQuality")); add("minMaterialLod", Read(lod, "MinMaterialLod")); break;
            case "island-details": add("minLod", Read(lod, "IslandMinLOD")); break;
            case "building-details": add("offset", Read(lod, "BuildingLodOffset")); add("minLod", Read(lod, "BuildingMinimumLod")); break;
            case "background-details":
                // SpaceTheme reads its injected setting each draw, without a cache.
                var theme = Read(session, "Theme"); var injected = (GraphicSettings)Read(theme, "GraphicSettings");
                if (!ReferenceEquals(injected, Graphics(session))) throw new InvalidOperationException("graphics/unsupported: background consumer instance differs");
                add("perDrawValue", injected.BackgroundDetails.Value); break;
            case "ambient-occlusion":
                var hbao = Volume(camera, "HBAO"); add("active", Read(hbao, "active")); add("quality", Parameter(hbao, "quality")); add("intensity", Parameter(hbao, "intensity")); add("maxRadiusPixels", Parameter(hbao, "maxRadiusPixels"));
                foreach(string parameter in new[]{"radius","blurType","multiBounceInfluence","useMultiBounce","colorBleedingEnabled","resolution","bias","maxDistance"}) add(parameter,Parameter(hbao,parameter));
                var overrides=new Dictionary<string,object>();
                foreach(string parameter in new[]{"multiBounceInfluence","useMultiBounce","colorBleedingEnabled","resolution","bias","maxDistance","intensity","quality","radius","maxRadiusPixels","blurType"}) overrides.Add(parameter,Read(Read(hbao,parameter),"overrideState"));
                add("overrideStates",overrides);
                // Audited URP getter returns ReadOnlySpan over this exact array;
                // spans cannot be boxed by reflection. Read the backing array.
                var features = ((IEnumerable)Read(asset, "m_RendererDataList")).Cast<object>().SelectMany(r => ((IEnumerable)Read(r, "rendererFeatures")).Cast<object>()).Where(f => f.GetType().Name == "HBAORendererFeature").ToArray();
                if (features.Length == 0) throw new InvalidOperationException("graphics/unsupported: missing AO renderer feature");
                add("featuresActive", features.All(f => (bool)Read(f, "isActive"))); break;
            case "post-processing":
                var absent=new List<string>(); var active=new Dictionary<string,object>();
                foreach (string name in new[] { "Bloom", "ShadowsMidtonesHighlights", "ColorAdjustments", "FilmGrain", "FogAndOutline" })
                {
                    var component=OptionalVolume(camera,name);
                    if(component==null) absent.Add(name);
                    else
                    {
                        active.Add(name,name=="FogAndOutline"?Parameter(component,"OutlineEnabled"):Read(component,"active"));
                        if(name=="FogAndOutline") add("outlineOverride",Read(Read(component,"OutlineEnabled"),"overrideState"));
                    }
                }
                if(active.Count==0) throw new InvalidOperationException("graphics/unsupported: all native post-processing targets absent");
                add("presentTargets",active); add("absentOptionalTargets",absent.ToArray()); break;
            case "anisotropic-filtering": add("mode", QualitySettings.anisotropicFiltering); break;
            case "interface-effects":
                var materials = ((IEnumerable)Read(ui, "UIMaterialsWithEffects")).Cast<object>().Select(Material).ToArray();
                if (materials.Length == 0) throw new InvalidOperationException("graphics/unsupported: UI materials unavailable");
                add("allEnabled", materials.All(m => m.IsKeywordEnabled("INTERFACE_EFFECTS_ON"))); add("allDisabled", materials.All(m => !m.IsKeywordEnabled("INTERFACE_EFFECTS_ON"))); break;
            case "chromatic-aberration": case "vignette":
                add("strength", Material(Read(ui, "PostFXVignetteAndChromaticAberrationMaterial")).GetFloat(id == "vignette" ? "_VignetteStrength" : "_ChromaticAberrationStrength")); break;
            default: throw new InvalidOperationException("graphics/unsupported: no actual-state reader for " + id);
        }
        return evidence;
    }
    private static Material Material(object reference) => (Material)reference.GetType().GetMethod("GetMaterialInternal", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(reference, null);
    internal Dictionary<string, object> Snapshot(GameSessionOrchestrator session, bool capture = true)
    {
        var graphics = Graphics(session); var values = Values(graphics);
        var options = graphics.Settings.Select(setting => {
            var actual = Evidence(session,setting.Id); string value = values[setting.Id];
            return new Dictionary<string, object> { ["id"]=setting.Id, ["currentValue"]=value, ["allowedValues"]=Allowed(setting), ["requiresRestart"]=setting.RequiresRestart, ["actualValue"]=GraphicsEffectiveState.Matches(setting.Id,value,actual)?value:null, ["effective"]=GraphicsEffectiveState.Matches(setting.Id,value,actual), ["appliedMatchesRequested"]=GraphicsEffectiveState.Matches(setting.Id,value,actual), ["evidence"]=actual };
        }).ToArray();
        string token=capture?Guid.NewGuid().ToString("N"):null;
        foreach(var stale in snapshots.Where(p=>!ReferenceEquals(p.Value.Session,session)).Select(p=>p.Key).ToArray()) snapshots.Remove(stale);
        if(capture && snapshots.Count>=32) throw new InvalidOperationException("graphics/snapshot_limit: release a snapshot using restore before creating another");
        var preserved=Preserved(session); var topology=Topology(session);
        if(capture) snapshots.Add(token,new Saved { Session=session, Values=values, Preserved=preserved,Topology=topology });
        return new Dictionary<string,object> { ["snapshotToken"]=token, ["options"]=options, ["preserved"]=preserved, ["consumerTopology"]=topology, ["controlPath"]="read-only", ["settingsModule"]=SettingsModule.ToString(), ["nativePreset"]="minimal", ["presetChangesPreservedItems"]=false };
    }
    internal Dictionary<string,object> Apply(GameSessionOrchestrator session,string token,string option,string value,bool minimal,bool restore)
    {
        var graphics=Graphics(session);
        if(!snapshots.TryGetValue(token??"",out var saved) || !ReferenceEquals(saved.Session,session)) throw new InvalidOperationException("graphics/invalid_snapshot: token is not from this session");
        if(!Equal(Topology(session),saved.Topology)) throw new InvalidOperationException("graphics/unsupported: camera/profile/component membership changed since snapshot");
        var desired=Values(graphics);
        if(restore) desired=new Dictionary<string,string>(saved.Values);
        else if(minimal)
        {
            var preset=GraphicSettings.Presets.Single(p=>p.Id=="minimal");
            for(int i=0;i<PresetIds.Length;i++) desired[PresetIds[i]]=Text(Read(preset,PresetFields[i]));
        }
        else
        {
            if(!desired.ContainsKey(option??"")) throw new InvalidOperationException("graphics/unknown_option: "+option);
            desired[option]=value;
        }
        foreach(var setting in graphics.Settings)
            if(setting.RequiresRestart || !Allowed(setting).Contains(desired[setting.Id])) throw new InvalidOperationException("graphics/invalid_value_or_restart: "+setting.Id);
        var before=Preserved(session);
        if(!restore && !Equal(before,saved.Preserved)) throw new InvalidOperationException("graphics/preserved_state_changed: baseline no longer matches");
        // Preflight all consumer readers before changing a setting.
        foreach(var setting in graphics.Settings) Evidence(session,setting.Id);
        // Retain token after any failure for caller finally/recovery.
        if(minimal) graphics.ApplyGraphicPreset(GraphicSettings.Presets.Single(p=>p.Id=="minimal"));
        else foreach(var setting in graphics.Settings)
            if(!setting.TrySetFromString(desired[setting.Id])) throw new InvalidOperationException("graphics/set_rejected: "+setting.Id);
        var actuals=new Dictionary<string,object>(); var failures=new List<string>();
        foreach(var setting in graphics.Settings)
        {
            var evidence=Evidence(session,setting.Id); actuals.Add(setting.Id,evidence);
            if(Value(setting)!=desired[setting.Id] || !GraphicsEffectiveState.Matches(setting.Id,desired[setting.Id],evidence)) failures.Add(setting.Id);
        }
        var after=Preserved(session);
        if(!Equal(after,saved.Preserved)) failures.Add("preserved-items");
        if(!Equal(Topology(session),saved.Topology)) failures.Add("consumer-topology");
        if(failures.Count>0) throw new InvalidOperationException("graphics/not_effective: "+string.Join(",",failures));
        if(restore) snapshots.Remove(token);
        return new Dictionary<string,object> { ["snapshotToken"]=token,["verified"]=true,["restored"]=restore,["values"]=desired,["actual"]=actuals,["preserved"]=after,["controlPath"]="game-controller" };
    }
    private static bool Equal(Dictionary<string,string> a,Dictionary<string,string> b) => a.Count==b.Count && a.All(p=>b.TryGetValue(p.Key,out var v)&&v==p.Value);
}
