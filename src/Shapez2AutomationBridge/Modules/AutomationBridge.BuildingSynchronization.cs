using System;
using System.Reflection;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private static readonly FieldInfo NativeSessionDisposedField = typeof(GameSessionOrchestrator).GetField("IsDisposed", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
        ?? throw new MissingFieldException(typeof(GameSessionOrchestrator).FullName, "IsDisposed");

    private GameSessionOrchestrator NativeBuildingSession(GameSessionOrchestrator session)
        => session != null && IsBuildingAcceptanceSession(session) ? buildingAcceptanceScope.Actual : session;

    private static bool NativeSessionIsDisposed(GameSessionOrchestrator session)
        => (bool)NativeSessionDisposedField.GetValue(session);

    private void FinalizeBuildingEdit(GameSessionOrchestrator session)
    {
        GameSessionOrchestrator actual = NativeBuildingSession(session);
        if (actual == null) throw new ArgumentNullException(nameof(session));
        if (NativeSessionIsDisposed(actual)) throw new ObjectDisposedException(typeof(GameSessionOrchestrator).FullName);
        synchronizeBuildingEdits(actual);
    }
}
