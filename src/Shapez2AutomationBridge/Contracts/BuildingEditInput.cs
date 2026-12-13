#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Shapez2AutomationBridge;

internal static class BuildingEditInput
{
    internal static int Integer(IReadOnlyDictionary<string, string> command, string key)
    {
        if (!command.TryGetValue(key, out string value) || !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result))
            throw new ArgumentException(key + "-must-be-an-integer");
        return result;
    }
    internal static int Identifier(IReadOnlyDictionary<string, string> command, string key)
    {
        int value = Integer(command, key);
        if (value < 0) throw new ArgumentException(key + "-must-be-nonnegative");
        return value;
    }
    internal static bool Boolean(IReadOnlyDictionary<string, string> command, string key, bool fallback = false)
    {
        if (!command.TryGetValue(key, out string value)) return fallback;
        if (value == "true") return true;
        if (value == "false") return false;
        throw new ArgumentException(key + "-must-be-true-or-false");
    }
    internal static uint IslandIdentifier(IReadOnlyDictionary<string, string> command, string key)
    {
        if (!command.TryGetValue(key, out string value) || !uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out uint result)) throw new ArgumentException(key + "-must-be-an-unsigned-integer");
        return result;
    }
    internal static void ValidateGeometry(IReadOnlyDictionary<string, string> command)
    {
        if (!command.TryGetValue("action", out string action)) throw new ArgumentException("action-is-required");
        if (action != "add" && action != "move" && action != "rotate" && action != "replace" && action != "delete") throw new ArgumentException("unknown-building-edit-action");
        if (action == "add") {
            if (command.ContainsKey("buildingId") || command.ContainsKey("expectedEditToken")) throw new ArgumentException("add-cannot-target-an-existing-building");
            IslandIdentifier(command, "islandId");
        }
        else {
            Identifier(command, "buildingId");
            if (!command.TryGetValue("expectedEditToken", out string token) || token.Length == 0) throw new ArgumentException("expectedEditToken-is-required");
        }
        if (action == "add" || action == "move") {
            checked { _ = (short)Integer(command, "x"); _ = (short)Integer(command, "y"); _ = (short)Integer(command, "z"); }
        }
        else if (command.ContainsKey("x") || command.ContainsKey("y") || command.ContainsKey("z")) throw new ArgumentException("coordinates-are-only-valid-for-add-or-move");
        if (command.ContainsKey("islandId")) {
            if (action != "add" && action != "move") throw new ArgumentException("target-island-is-only-valid-for-add-or-move");
            IslandIdentifier(command, "islandId");
        }
        if (action == "add" || action == "replace") {
            if (!command.TryGetValue("definition", out string definition) || string.IsNullOrWhiteSpace(definition)) throw new ArgumentException("definition-is-required");
        }
        else if (command.ContainsKey("definition")) throw new ArgumentException("definition-is-only-valid-for-add-or-replace");
        if (action == "rotate" && !command.ContainsKey("rotation")) throw new ArgumentException("rotation-is-required");
        if (command.ContainsKey("rotation")) {
            if (action == "delete") throw new ArgumentException("delete-does-not-accept-rotation");
            int rotation = Integer(command, "rotation");
            if (rotation < 0 || rotation > 3) throw new ArgumentException("rotation-must-be-0-1-2-or-3");
        }
        Boolean(command, "dryRun"); Boolean(command, "confirmEdit"); Boolean(command, "allowWrite");
    }
}
