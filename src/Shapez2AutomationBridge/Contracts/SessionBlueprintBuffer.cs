#nullable disable
using System;
using System.Security.Cryptography;
using System.Text;

namespace Shapez2AutomationBridge;

// Stores only code exported by the active game's blueprint service.
internal sealed class SessionBlueprintBuffer
{
    private object owner;
    private Snapshot snapshot;

    internal void ObserveSession(object session)
    {
        if (!ReferenceEquals(owner, session)) Clear();
    }

    internal Snapshot Store(object session, string code, int islandCount, int buildingCount)
    {
        if (session == null || string.IsNullOrWhiteSpace(code) || islandCount <= 0 || buildingCount < 0)
            throw new ArgumentException("An internal blueprint requires a session and a nonempty native platform blueprint.");
        owner = session;
        using SHA256 sha256 = SHA256.Create();
        string codeSha256 = BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(code))).Replace("-", string.Empty);
        return snapshot = new Snapshot(Guid.NewGuid().ToString("N"), code, codeSha256, islandCount, buildingCount);
    }

    internal Snapshot Get(object session, string token)
    {
        ObserveSession(session);
        if (snapshot == null || string.IsNullOrWhiteSpace(token) ||
            !string.Equals(snapshot.Token, token, StringComparison.Ordinal))
            throw new InvalidOperationException("Internal blueprint token is missing, replaced, or belongs to an ended session; copy again.");
        return snapshot;
    }

    internal void Clear()
    {
        snapshot = null;
        owner = null;
    }

    internal sealed class Snapshot
    {
        internal readonly string Token;
        internal readonly string Code;
        internal readonly string CodeSha256;
        internal readonly int IslandCount;
        internal readonly int BuildingCount;

        internal Snapshot(string token, string code, string codeSha256, int islandCount, int buildingCount)
        {
            Token = token;
            Code = code;
            CodeSha256 = codeSha256;
            IslandCount = islandCount;
            BuildingCount = buildingCount;
        }
    }
}
