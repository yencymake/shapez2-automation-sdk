using System.Reflection;

internal static class InternalBlueprintBehaviorChecks
{
    internal static void Run()
    {
        Require(ProbeResponseExpectation.Matches(0, true, false), "transported command success");
        Require(ProbeResponseExpectation.Matches(0, false, true), "transported expected command rejection");
        Require(!ProbeResponseExpectation.Matches(1, false, true), "transport error must not prove expected rejection");
        Require(!ProbeResponseExpectation.Matches(0, true, true), "unexpected command success must fail rejection check");
        Require(!ProbeResponseExpectation.Matches(0, false, false), "unexpected command rejection must fail success check");
        var buffer = new SessionBlueprintBuffer();
        object session = new();
        var first = buffer.Store(session, "native-code", 8, 24);
        Require(ReferenceEquals(first, buffer.Get(session, first.Token)), "same-session retrieval");
        Throws(() => buffer.Get(session, ""));
        Throws(() => buffer.Get(session, "wrong-token"));
        var second = buffer.Store(session, "replacement-code", 2, 3);
        Throws(() => buffer.Get(session, first.Token));
        Require(buffer.Get(session, second.Token).Code == "replacement-code", "replacement contents");
        // Even a rejected request from another session invalidates the old token.
        Throws(() => buffer.Get(new object(), second.Token));
        Throws(() => buffer.Get(session, second.Token));
        second = buffer.Store(session, "native-code", 1, 0);
        buffer.ObserveSession(null!);
        Throws(() => buffer.Get(session, second.Token));
        second = buffer.Store(session, "native-code", 1, 0);
        buffer.Clear();
        Throws(() => buffer.Get(session, second.Token));
        Throws(() => buffer.Store(null!, "code", 1, 0));
        Throws(() => buffer.Store(session, "", 1, 0));
        Throws(() => buffer.Store(session, "code", 0, 0));

        FieldInfo field = typeof(TestSetting).GetField("_Value", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (bool original in new[] { true, false })
        {
            var setting = new TestSetting(original);
            TransientBooleanOverride.Run(setting, field, () => setting.Value, () =>
            {
                Require(!setting.Value, "auto-copy disabled inside native callback");
            });
            Require(setting.Value == original && setting.SaveCount == 0 && setting.ChangeCount == 0, "no persistence or notifications");
            // Model the unchanged HUD handler for a later player copy. Suppression
            // affects only the bridge callback; the player's configured behavior resumes.
            int playerClipboardWrites = 0;
            Action playerCopy = () => { if (setting.Value) playerClipboardWrites++; };
            TransientBooleanOverride.Run(setting, field, () => setting.Value, playerCopy);
            Require(playerClipboardWrites == 0, "bridge callback suppresses automatic copy");
            playerCopy();
            Require(playerClipboardWrites == (original ? 1 : 0), "later player copy respects original preference");
            var nativeFailure = new InvalidOperationException("native callback failed");
            Exception returned = Throws(() => TransientBooleanOverride.Run(setting, field, () => setting.Value, () => throw nativeFailure));
            Require(ReferenceEquals(returned, nativeFailure) && setting.Value == original, "callback failure restoration");
            Throws(() => TransientBooleanOverride.Run(setting, field, () => setting.Value, () => field.SetValue(setting, true)));
            Require(setting.Value == original && setting.SaveCount == 0, "reentrant mutation rejected and restored");
        }
        var mismatched = new TestSetting(true);
        bool invoked = false;
        Throws(() => TransientBooleanOverride.Run(mismatched, field, () => false, () => invoked = true));
        Require(!invoked && mismatched.Value, "getter mismatch fails before native event");
        Throws(() => TransientBooleanOverride.Run(mismatched, null!, () => true, () => invoked = true));
        Require(!invoked, "missing field fails before native event");

        // A failed observer after restoration must not hide the native error.
        int reads = 0;
        Exception dual = Throws(() => TransientBooleanOverride.Run(mismatched, field,
            () => ++reads >= 3 ? throw new Exception("restore observer failed") : mismatched.Value,
            () => throw new InvalidOperationException("native failed")));
        Require(dual is AggregateException aggregate && aggregate.InnerExceptions.Count == 2 && mismatched.Value,
            "dual failure retained and raw value restored");
    }

    private static void Require(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("Internal blueprint behavior check failed: " + name);
    }

    private static Exception Throws(Action action)
    {
        try { action(); }
        catch (Exception error) { return error; }
        throw new InvalidOperationException("Internal blueprint behavior check expected a failure.");
    }

    private sealed class TestSetting
    {
        private bool _Value;
        internal int SaveCount;
        internal int ChangeCount;
        internal TestSetting(bool value) { _Value = value; }
        internal bool Value
        {
            get => _Value;
            set { _Value = value; SaveCount++; ChangeCount++; }
        }
    }
}
