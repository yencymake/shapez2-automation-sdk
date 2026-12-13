using System.Diagnostics;
using Newtonsoft.Json.Linq;

internal sealed class NativeCommandClient
{
    private readonly string root, evidence;
    private readonly Action published;
    private int sequence;
    internal NativeCommandClient(string root, string evidence, Action published)
    { this.root = Path.GetFullPath(root); this.evidence = Path.GetFullPath(evidence); this.published = published; Directory.CreateDirectory(evidence); }

    internal JObject Send(string op, Dictionary<string, string> values, bool? expectedSuccess = true)
    {
        string id = "building-acceptance-" + Guid.NewGuid().ToString("N"); string label = (++sequence).ToString("D4");
        var fields = new Dictionary<string, string>(values) { ["id"] = id, ["op"] = op, ["issuedUnixMs"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString() };
        foreach (var field in fields) if (field.Key.Contains('\n') || field.Value.Contains('\n') || field.Value.Contains('\r')) throw new ArgumentException("raw command field must be single-line JSON encoded");
        string inbox = Path.Combine(root, "inbox"), outbox = Path.Combine(root, "outbox"); Directory.CreateDirectory(inbox); Directory.CreateDirectory(outbox);
        File.WriteAllText(Path.Combine(evidence, label + ".request.json"), JObject.FromObject(fields).ToString());
        using var watcher = new FileSystemWatcher(outbox, id + ".json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite, EnableRaisingEvents = true };
        string temporary = Path.Combine(inbox, id + ".cmd.tmp"); File.WriteAllLines(temporary, fields.Select(p => p.Key + "=" + p.Value)); File.Move(temporary, Path.Combine(inbox, id + ".cmd"));
        published?.Invoke();
        string path = Path.Combine(outbox, id + ".json");
        var elapsed = Stopwatch.StartNew();
        while (!File.Exists(path) && elapsed.Elapsed < TimeSpan.FromSeconds(12)) watcher.WaitForChanged(WatcherChangeTypes.All, Math.Max(1, (int)(12000 - elapsed.ElapsedMilliseconds)));
        if (!File.Exists(path)) throw new TimeoutException("native bridge response missing for " + op);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream); JObject response = JObject.Parse(reader.ReadToEnd());
        File.WriteAllText(Path.Combine(evidence, label + ".response.json"), response.ToString());
        if (expectedSuccess.HasValue && (bool)response["ok"] != expectedSuccess.Value) throw new InvalidOperationException(op + " unexpected response: " + response);
        return response;
    }
}
