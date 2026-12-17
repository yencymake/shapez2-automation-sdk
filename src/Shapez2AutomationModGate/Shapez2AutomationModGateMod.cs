using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Game.Core.Modding;
using Game.Core.Modding.Loading;
using MonoMod.RuntimeDetour;
using Shapez2AutomationModGate;
using UnityEngine;
using ILogger = Core.Logging.ILogger;

public sealed class Shapez2AutomationModGateMod : IMod
{
    private delegate bool TryLoadingModAssembliesOriginal(
        ModAssemblyLoader self,
        ModDefinition mod,
        ICollection<Assembly> assemblies,
        out string culpritAssembly,
        out Exception culpritException);

    private delegate bool TryLoadingModAssembliesDetour(
        TryLoadingModAssembliesOriginal original,
        ModAssemblyLoader self,
        ModDefinition mod,
        ICollection<Assembly> assemblies,
        out string culpritAssembly,
        out Exception culpritException);

    private static ILogger activeLogger;
    private static HashSet<string> activeDisabledSet;

    private readonly ILogger logger;
    private readonly Hook hook;
    private readonly ModGateMenuUi menuUi;
    private bool disposed;

    public Shapez2AutomationModGateMod(ILogger logger)
    {
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));

        string configPath = Path.Combine(
            Application.persistentDataPath,
            "Shapez2AutomationModGate",
            "disabled-mods.txt");

        string[] fileLines = File.Exists(configPath)
            ? File.ReadAllLines(configPath)
            : Array.Empty<string>();

        HashSet<string> persistedSet = ModGatePolicy.BuildDisabledSet(fileLines, null);
        HashSet<string> disabledSet = ModGatePolicy.BuildDisabledSet(
            fileLines,
            Environment.GetCommandLineArgs());

        menuUi = new ModGateMenuUi(logger, configPath, disabledSet, persistedSet);

        if (disabledSet.Count == 0)
        {
            logger.Info?.Log("Shapez2AutomationModGate: active (0 disabled targets)");
            return;
        }

        MethodInfo target = typeof(ModAssemblyLoader).GetMethod(
            "TryLoadingModAssemblies",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException("Shapez2AutomationModGate: ModAssemblyLoader.TryLoadingModAssemblies not found");

        activeLogger = logger;
        activeDisabledSet = disabledSet;

        MethodInfo detour = typeof(Shapez2AutomationModGateMod).GetMethod(
            nameof(Detour_TryLoadingModAssemblies),
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Shapez2AutomationModGate: detour method not found");

        hook = new Hook(target, detour);

        string summary = string.Join(", ", disabledSet.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        logger.Info?.Log($"Shapez2AutomationModGate: active (disabled=[{summary}])");
    }

    private static bool Detour_TryLoadingModAssemblies(
        TryLoadingModAssembliesOriginal original,
        ModAssemblyLoader self,
        ModDefinition mod,
        ICollection<Assembly> assemblies,
        out string culpritAssembly,
        out Exception culpritException)
    {
        HashSet<string> disabledSet = activeDisabledSet;
        if (disabledSet != null && disabledSet.Count > 0 && mod.Descriptor != null)
        {
            IModDescriptor descriptor = mod.Descriptor;
            string rawId = descriptor.ModId?.ToString() ?? string.Empty;
            string typeName = descriptor.ModId?.GetType().Name ?? string.Empty;
            string canonicalId = ModGatePolicy.BuildCanonicalId(typeName, rawId);
            string title = descriptor.ModTitle ?? string.Empty;

            if (ModGatePolicy.IsDisabled(disabledSet, canonicalId, rawId, title))
            {
                culpritAssembly = null;
                culpritException = null;
                activeLogger?.Info?.Log(
                    $"Shapez2AutomationModGate: skipped disabled mod before assembly load: {canonicalId} ({title})");
                return true;
            }
        }

        return original(self, mod, assemblies, out culpritAssembly, out culpritException);
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        menuUi?.Dispose();
        hook?.Dispose();
        activeDisabledSet = null;
        activeLogger = null;
        logger.Info?.Log("Shapez2AutomationModGate: disposed");
    }
}
