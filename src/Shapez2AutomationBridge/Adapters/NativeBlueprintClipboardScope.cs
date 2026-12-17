using System;
using System.Linq;
using System.Reflection;

namespace Shapez2AutomationBridge;

internal static class NativeBlueprintClipboardScope
{
    // Audited 1.3.0-rc1: OnPlacementChange is synchronous; Value reads _Value.
    // A game update requires a new audit, not nearest-version or field fallback.
    private static readonly Guid SettingsModule = new Guid("8fde1957-1b7d-40de-bb7f-3c181443af26");
    private static readonly Guid HistoryModule = new Guid("9e2b36d1-241c-406c-87bb-a2ccf49fc065");
    private const string HistoryType = "Game.HUD.BlueprintPlacement.HUDBlueprintHistory";

    internal static Action<Action> Prepare(GameSessionOrchestrator session)
    {
        if (typeof(SimpleGameSetting<bool>).Module.ModuleVersionId != SettingsModule)
            throw new InvalidOperationException("Internal blueprint settings module is not the audited runtime.");
        object[] histories = session.HUD.Parts.Cast<object>().Where(part => part?.GetType().FullName == HistoryType).ToArray();
        if (histories.Length != 1 || histories[0].GetType().Module.ModuleVersionId != HistoryModule)
            throw new InvalidOperationException("Internal blueprint history module or instance is incompatible.");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        FieldInfo settingsField = histories[0].GetType().GetField("InterfaceSettings", flags);
        if (settingsField?.FieldType != typeof(InterfaceGameSettings) ||
            !(settingsField.GetValue(histories[0]) is InterfaceGameSettings settings) ||
            settings.AutoCopyBpToClipboard == null)
            throw new InvalidOperationException("Native blueprint auto-copy setting is unavailable.");
        FieldInfo valueField = typeof(SimpleGameSetting<bool>).GetField("_Value", flags);
        BoolGameSetting setting = settings.AutoCopyBpToClipboard;
        if (valueField?.FieldType != typeof(bool) || setting.GetType() != typeof(BoolGameSetting))
            throw new InvalidOperationException("Native blueprint auto-copy field is incompatible.");
        return action => TransientBooleanOverride.Run(setting, valueField, () => setting.Value, action);
    }
}
