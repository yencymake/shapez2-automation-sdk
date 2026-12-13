namespace Shapez2Automation.Sdk.Tests;

internal static class BuildingEditInputFixtures
{
    internal static void Verify()
    {
        int assertions = 0;
        Dictionary<string, string> Request(string action) => new() { ["action"] = action, ["buildingId"] = "7", ["expectedEditToken"] = "known-revision" };
        void Accept(Dictionary<string, string> value) { BuildingEditInput.ValidateGeometry(value); assertions++; }
        void Reject(Dictionary<string, string> value) {
            bool rejected = false;
            try { BuildingEditInput.ValidateGeometry(value); } catch (ArgumentException) { rejected = true; } catch (OverflowException) { rejected = true; }
            if (!rejected) throw new InvalidOperationException("building edit invalid request accepted");
            assertions++;
        }
        Accept(new() { ["action"] = "add", ["islandId"] = "9", ["definition"] = "registered", ["x"] = "0", ["y"] = "1", ["z"] = "0" });
        var move = Request("move"); move["x"] = "0"; move["y"] = "1"; move["z"] = "0"; Accept(move);
        var rotate = Request("rotate"); rotate["rotation"] = "3"; Accept(rotate);
        var replace = Request("replace"); replace["definition"] = "registered"; Accept(replace);
        Accept(Request("delete"));
        foreach (string action in new[] { "move", "rotate", "replace", "delete" }) Reject(new() { ["action"] = action });
        foreach (string value in new[] { "not-an-int", "32768", "-32769", "2147483648" }) { var request = new Dictionary<string, string>(move); request["x"] = value; Reject(request); }
        foreach (string value in new[] { "4", "-1", "bad" }) { var request = new Dictionary<string, string>(rotate); request["rotation"] = value; Reject(request); }
        foreach (string key in new[] { "dryRun", "allowWrite", "confirmEdit" }) { var request = Request("delete"); request[key] = "tru"; Reject(request); }
        foreach (string action in new[] { "rotate", "replace", "delete" }) { var request = action == "rotate" ? new Dictionary<string, string>(rotate) : action == "replace" ? new Dictionary<string, string>(replace) : Request(action); request["islandId"] = "8"; Reject(request); }
        var deletion = Request("delete"); deletion["definition"] = "ignored"; Reject(deletion);
        var conflict = new Dictionary<string, string>(move); conflict["expectedEditToken"] = ""; Reject(conflict);
        Console.WriteLine($"PASS building edit requests: {assertions} assertions across all five operations and invalid inputs");
    }
}
