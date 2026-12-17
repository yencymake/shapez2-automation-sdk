using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Game.Core.Research;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private string SetResearchLevelFixture(GameSessionOrchestrator session, string id, string op,
        IReadOnlyDictionary<string, string> command)
    {
        if (!GetBool(command, "confirmResearchFixture", false))
            throw new InvalidOperationException("Research fixture requires confirmResearchFixture=true.");
        string key = GetString(command, "researchId", string.Empty).Trim();
        int level = GetInt(command, "level", -1);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var researchField = typeof(GameSessionOrchestrator).GetField("Research", flags);
        var finalize = typeof(GameSessionOrchestrator).GetMethod("FinalizeLogicUpdate", flags | BindingFlags.Public, null, Type.EmptyTypes, null);
        var set = typeof(ResearchLinearUpgradeManager).GetMethod("SetLevel", flags, null,
            new[] { typeof(ResearchLinearUpgradeId), typeof(int) }, null);
        if (typeof(GameSessionOrchestrator).Module.ModuleVersionId.ToString("D") != "b3e944d8-9aba-4add-bf51-cc2b1dd5fbfd" ||
            typeof(ResearchLinearUpgradeManager).Module.ModuleVersionId.ToString("D") != "8fde1957-1b7d-40de-bb7f-3c181443af26" ||
            researchField?.FieldType != typeof(ResearchManager) || finalize == null || set?.ReturnType != typeof(void))
            throw new InvalidOperationException("Research fixture native API/build mismatch.");
        if (key.Length == 0 || !(researchField.GetValue(session) is ResearchManager research))
            throw new InvalidOperationException("Research fixture requires current native research and a nonempty id.");
        var manager = research.LinearUpgradeManager;
        var upgradeId = new ResearchLinearUpgradeId(key);
        if (!manager.TryGetUpgrade(upgradeId, out var upgrade) || !manager.Levels.TryGetValue(upgradeId, out int before))
            throw new InvalidOperationException("Research fixture requires an existing native research level.");
        if (manager.IsLocked(upgradeId) || level < 0 || level > upgrade.MaxLevel)
            throw new InvalidOperationException("Research fixture level invalid: before=" + before + ", requested=" + level +
                ", max=" + upgrade.MaxLevel + ", locked=" + manager.IsLocked(upgradeId));
        // This is the exact setter registered by the game's debug console. It
        // raises native OnChanged, letting the owning upgrade orchestrator buff
        // all current definitions. No duplicated rate formula or field writes.
        finalize.Invoke(session, null);
        set.Invoke(manager, new object[] { upgradeId, level });
        if (!manager.Levels.TryGetValue(upgradeId, out int after) || after != level)
            throw new InvalidOperationException("Research fixture native level readback mismatch.");
        var data = new StringBuilder("{");
        AppendJsonProperty(data, "researchId", key, trailingComma: true);
        AppendJsonProperty(data, "levelBefore", before, trailingComma: true);
        AppendJsonProperty(data, "levelAfter", after, trailingComma: true);
        AppendJsonProperty(data, "maxLevel", upgrade.MaxLevel, trailingComma: true);
        AppendJsonProperty(data, "controlPath", "fixture-only", trailingComma: true);
        AppendJsonProperty(data, "pointsSpent", false, trailingComma: true);
        AppendJsonProperty(data, "saveInvoked", false, trailingComma: false);
        data.Append('}');
        return BuildResponseJson(id, op, ok: true, message: "native research fixture level applied; not saved", dataJson: data.ToString());
    }
}
