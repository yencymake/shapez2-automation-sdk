using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Exporter;
using Game.Core.Blueprint.Importer;
using Game.Core.Content.Islands;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;
using Game.Content.Features.SpacePaths.IslandIO;
using Game.Content.Features.Fluids;
using Game.Interaction;
using Game.Interaction.EntitiesPlacement;
using Unity.Mathematics;
using UnityEngine;
using ILogger = Core.Logging.ILogger;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private string UiButtonStatus(
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        bool ready = TryFindUiButtonByCommand(
            command,
            out UnityEngine.UI.Button matchedButton,
            out string matchedButtonPath);
        bool found = matchedButton != null;
        bool active = found && matchedButton.gameObject != null && matchedButton.gameObject.activeInHierarchy;
        bool interactable = found && matchedButton.IsInteractable();

        var dataJsonBuilder = new StringBuilder();
        dataJsonBuilder.Append('{');
        AppendJsonProperty(dataJsonBuilder, "found", found, trailingComma: true);
        AppendJsonProperty(dataJsonBuilder, "activeInHierarchy", active, trailingComma: true);
        AppendJsonProperty(dataJsonBuilder, "interactable", interactable, trailingComma: true);
        AppendJsonProperty(dataJsonBuilder, "ready", ready, trailingComma: true);
        AppendJsonProperty(dataJsonBuilder, "buttonPath", matchedButtonPath, trailingComma: false);
        dataJsonBuilder.Append('}');

        return BuildResponseJson(
            id,
            op,
            ok: true,
            message: ready ? "button ready" : found ? "button not ready" : "button not found",
            dataJson: dataJsonBuilder.ToString());
    }

    private string ClickUiButton(
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        if (!TryFindUiButtonByCommand(command, out UnityEngine.UI.Button matchedButton, out string matchedButtonPath))
        {
            return BuildResponseJson(id, op, ok: false, message: "No active, interactable button matched the requested identity", dataJson: "{}");
        }

        try
        {
            // Execute the onClick event
            matchedButton.onClick.Invoke();

            // Build response data with the path of the button clicked
            var dataJsonBuilder = new StringBuilder();
            dataJsonBuilder.Append('{');
            AppendJsonProperty(dataJsonBuilder, "buttonPath", matchedButtonPath, trailingComma: false);
            dataJsonBuilder.Append('}');

            return BuildResponseJson(id, op, ok: true, message: "Native button event invoked; verify operation completion independently", dataJson: dataJsonBuilder.ToString());
        }
        catch (Exception ex)
        {
            return BuildResponseJson(id, op, ok: false, message: $"Failed to invoke button click: {ex.Message}", dataJson: "{}");
        }
    }

    private static bool TryFindUiButton(
        string targetText,
        out UnityEngine.UI.Button matchedButton,
        out string matchedButtonPath)
    {
        string normalizedTarget = targetText.ToLowerInvariant();
        matchedButton = null;
        matchedButtonPath = string.Empty;

        foreach (UnityEngine.UI.Button button in Resources.FindObjectsOfTypeAll<UnityEngine.UI.Button>())
        {
            if (button == null || button.gameObject == null)
            {
                continue;
            }

            GameObject gameObject = button.gameObject;
            if (!gameObject.scene.IsValid())
            {
                continue;
            }

            Component[] components = button.GetComponentsInChildren<Component>(true);
            bool textMatches = CollectComponentTexts(components).Any(text =>
            {
                string normalizedText = text.ToLowerInvariant();
                return normalizedText.Contains(normalizedTarget) || normalizedTarget.Contains(normalizedText);
            });
            if (!textMatches)
            {
                continue;
            }

            if (matchedButton == null)
            {
                matchedButton = button;
                matchedButtonPath = GetGameObjectPath(gameObject);
            }

            if (gameObject.activeInHierarchy && button.interactable)
            {
                matchedButton = button;
                matchedButtonPath = GetGameObjectPath(gameObject);
                return true;
            }
        }

        return false;
    }


    private static string BuildUiSnapshotJson(IReadOnlyDictionary<string, string> command)
    {
        int safeLimit = Math.Max(1, Math.Min(GetInt(command, "limit", 120), 1000));
        bool includeInactive = GetBool(command, "includeInactive", fallback: false);
        string filter = GetString(command, "filter", string.Empty).Trim();
        string normalizedFilter = filter.ToLowerInvariant();

        int total = 0;
        int matched = 0;
        var items = new List<string>();

        foreach (RectTransform rectTransform in Resources.FindObjectsOfTypeAll<RectTransform>()
                    .OrderBy(value => GetGameObjectPath(value.gameObject), StringComparer.Ordinal))
        {
            if (rectTransform == null || rectTransform.gameObject == null)
            {
                continue;
            }

            GameObject gameObject = rectTransform.gameObject;
            if (!gameObject.scene.IsValid())
            {
                continue;
            }

            if (!includeInactive && !gameObject.activeInHierarchy)
            {
                continue;
            }

            total++;

            string path = GetGameObjectPath(gameObject);
            Component[] components = SafeGetComponents(gameObject);
            string[] componentTypes = components
               .Where(component => component != null)
               .Select(component => component.GetType().FullName ?? component.GetType().Name)
               .Distinct(StringComparer.Ordinal)
               .ToArray();
            string[] texts = CollectComponentTexts(components).ToArray();

            if (!string.IsNullOrWhiteSpace(normalizedFilter) &&
                !MatchesUiFilter(path, componentTypes, texts, normalizedFilter))
            {
                continue;
            }

            matched++;
            if (items.Count < safeLimit)
            {
                items.Add(FormatUiElementJson(gameObject, rectTransform, componentTypes, texts));
            }
        }

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "limit", safeLimit, trailingComma: true);
        AppendJsonProperty(builder, "includeInactive", includeInactive, trailingComma: true);
        AppendJsonProperty(builder, "filter", filter, trailingComma: true);
        AppendJsonProperty(builder, "totalVisibleCandidates", total, trailingComma: true);
        AppendJsonProperty(builder, "matched", matched, trailingComma: true);
        builder.Append("\"items\":[");
        AppendJoined(builder, items);
        builder.Append(']');
        builder.Append('}');
        return builder.ToString();
    }

    private static bool MatchesUiFilter(
        string path,
        IReadOnlyList<string> componentTypes,
        IReadOnlyList<string> texts,
        string normalizedFilter)
    {
        return path.ToLowerInvariant().Contains(normalizedFilter) ||
               componentTypes.Any(value => value.ToLowerInvariant().Contains(normalizedFilter)) ||
               texts.Any(value => value.ToLowerInvariant().Contains(normalizedFilter));
    }

    private static string FormatUiElementJson(
        GameObject gameObject,
        RectTransform rectTransform,
        IReadOnlyList<string> componentTypes,
        IReadOnlyList<string> texts)
    {
        Rect rect = rectTransform.rect;
        Vector2 anchoredPosition = rectTransform.anchoredPosition;
        bool? interactable = TryReadFirstBool(gameObject, "Interactable", "interactable");
        bool? value = TryReadFirstBool(gameObject, "Value", "isOn");

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "instanceId", gameObject.GetInstanceID(), trailingComma: true);
        AppendJsonProperty(builder, "siblingIndex", gameObject.transform.GetSiblingIndex(), trailingComma: true);
        AppendJsonProperty(builder, "path", GetGameObjectPath(gameObject), trailingComma: true);
        AppendJsonProperty(builder, "name", gameObject.name, trailingComma: true);
        AppendJsonProperty(builder, "activeSelf", gameObject.activeSelf, trailingComma: true);
        AppendJsonProperty(builder, "activeInHierarchy", gameObject.activeInHierarchy, trailingComma: true);
        AppendJsonProperty(builder, "x", anchoredPosition.x, trailingComma: true);
        AppendJsonProperty(builder, "y", anchoredPosition.y, trailingComma: true);
        AppendJsonProperty(builder, "width", rect.width, trailingComma: true);
        AppendJsonProperty(builder, "height", rect.height, trailingComma: true);
        AppendJsonProperty(builder, "interactable", interactable, trailingComma: true);
        AppendJsonProperty(builder, "value", value, trailingComma: true);

        builder.Append("\"texts\":[");
        AppendJoined(builder, texts.Select(Quote));
        builder.Append("],");
        builder.Append("\"components\":[");
        AppendJoined(builder, componentTypes.Select(Quote));
        builder.Append(']');
        builder.Append('}');
        return builder.ToString();
    }

    private static Component[] SafeGetComponents(GameObject gameObject)
    {
        try
        {
            return gameObject.GetComponents<Component>();
        }
        catch
        {
            return Array.Empty<Component>();
        }
    }

    private static IEnumerable<string> CollectComponentTexts(IEnumerable<Component> components)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Component component in components)
        {
            if (component == null)
            {
                continue;
            }

            foreach (string propertyName in new[] { "text", "Text", "Value", "Placeholder", "TooltipTitle", "TooltipText", "Title", "Description" })
            {
                if (!TryReadStringLikeProperty(component, propertyName, out string text))
                {
                    continue;
                }

                text = NormalizeUiText(text);
                if (text.Length > 0 && seen.Add(text))
                {
                    yield return text;
                }
            }
        }
    }

    private static bool TryReadStringLikeProperty(Component component, string propertyName, out string value)
    {
        value = string.Empty;
        try
        {
            PropertyInfo property = component.GetType().GetProperty(
                propertyName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (property == null || property.GetIndexParameters().Length != 0)
            {
                return false;
            }

            object raw = property.GetValue(component, null);
            if (raw == null)
            {
                return false;
            }

            value = raw is string rawString ? rawString : raw.ToString();
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    private static string NormalizeUiText(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string normalized = value.Replace("\r", " ").Replace("\n", " ").Trim();
        return normalized.Length <= 240 ? normalized : normalized.Substring(0, 240);
    }

    private static bool? TryReadFirstBool(GameObject gameObject, params string[] propertyNames)
    {
        foreach (Component component in SafeGetComponents(gameObject))
        {
            if (component == null)
            {
                continue;
            }

            foreach (string propertyName in propertyNames)
            {
                if (TryReadBoolProperty(component, propertyName, out bool value))
                {
                    return value;
                }
            }
        }

        return null;
    }

    private static bool TryReadBoolProperty(Component component, string propertyName, out bool value)
    {
        value = false;
        try
        {
            PropertyInfo property = component.GetType().GetProperty(
                propertyName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (property == null || property.PropertyType != typeof(bool) || property.GetIndexParameters().Length != 0)
            {
                return false;
            }

            value = (bool)property.GetValue(component, null);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string GetGameObjectPath(GameObject gameObject)
    {
        var parts = new List<string>();
        Transform current = gameObject.transform;
        while (current != null)
        {
            parts.Add(current.name);
            current = current.parent;
        }

        parts.Reverse();
        return string.Join("/", parts);
    }


}
