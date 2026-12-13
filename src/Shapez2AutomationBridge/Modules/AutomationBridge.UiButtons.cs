using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Button = UnityEngine.UI.Button;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private string UiButtons(string id, string op, IReadOnlyDictionary<string, string> command)
    {
        string filter = GetString(command, "filter", "");
        bool inactive = GetBool(command, "includeInactive", false);
        int limit = GetInt(command, "limit", 100);
        if (limit <= 0 || limit > 1000) throw new ArgumentException("limit must be 1..1000");
        var buttons = Resources.FindObjectsOfTypeAll<Button>().Where(button => button != null && button.gameObject != null &&
            button.gameObject.scene.IsValid() && (inactive || button.gameObject.activeInHierarchy) &&
            GetGameObjectPath(button.gameObject).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(button => GetGameObjectPath(button.gameObject), StringComparer.Ordinal).ToArray();
        var items = new JArray(buttons.Take(limit).Select(button => new JObject {
            ["buttonPath"] = GetGameObjectPath(button.gameObject), ["instanceId"] = button.GetInstanceID(),
            ["activeInHierarchy"] = button.gameObject.activeInHierarchy, ["interactable"] = button.IsInteractable(),
            ["ready"] = button.isActiveAndEnabled && button.IsInteractable(),
            ["texts"] = new JArray(CollectComponentTexts(button.GetComponentsInChildren<Component>(true)))
        }));
        return BuildResponseJson(id, op, true, "native buttons", new JObject {
            ["total"] = buttons.Length, ["truncated"] = buttons.Length > limit, ["items"] = items
        }.ToString(Formatting.None));
    }

    private static bool TryFindUiButtonByCommand(IReadOnlyDictionary<string, string> command, out Button button, out string path)
    {
        string requestedPath = GetString(command, "buttonPath", "");
        string text = GetString(command, "text", "");
        if (requestedPath.Length == 0) {
            if (command.ContainsKey("expectedInstanceId")) throw new ArgumentException("expectedInstanceId requires buttonPath");
            if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("text or buttonPath is required");
            return TryFindUiButton(text.Trim(), out button, out path);
        }
        if (!string.IsNullOrWhiteSpace(text)) throw new ArgumentException("choose text or buttonPath");
        var matches = Resources.FindObjectsOfTypeAll<Button>().Where(candidate => candidate != null && candidate.gameObject != null &&
            candidate.gameObject.scene.IsValid() && GetGameObjectPath(candidate.gameObject) == requestedPath).ToArray();
        if (matches.Length > 1) throw new InvalidOperationException("ui/ambiguous-button-path");
        button = matches.SingleOrDefault(); path = requestedPath;
        if (button != null && command.ContainsKey("expectedInstanceId") && button.GetInstanceID() != GetInt(command, "expectedInstanceId", 0))
            throw new InvalidOperationException("ui/button-instance-changed");
        return button != null && button.isActiveAndEnabled && button.IsInteractable();
    }
}
