#nullable disable
using System;
using System.Reflection;

namespace Shapez2AutomationBridge;

// The caller must audit the field and its getter before using this scope.
// Avoids a preference setter, its notifications, and its persistence side effects.
internal static class TransientBooleanOverride
{
    internal static void Run(object target, FieldInfo field, Func<bool> read, Action action)
    {
        if (target == null || field == null || field.FieldType != typeof(bool) || field.IsStatic || field.IsInitOnly ||
            !field.DeclaringType.IsInstanceOfType(target))
            throw new InvalidOperationException("Transient setting field is incompatible.");
        bool original = (bool)field.GetValue(target);
        if (read() != original) throw new InvalidOperationException("Transient setting getter does not match its audited field.");
        Exception operationFailure = null;
        Exception restoreFailure = null;
        try
        {
            field.SetValue(target, false);
            if (read()) throw new InvalidOperationException("Native clipboard auto-copy suppression did not take effect.");
            action();
            if (read()) throw new InvalidOperationException("Native clipboard auto-copy setting changed during the operation.");
        }
        catch (Exception error)
        {
            operationFailure = error;
        }
        finally
        {
            try
            {
                field.SetValue(target, original);
                if (read() != original || (bool)field.GetValue(target) != original)
                    throw new InvalidOperationException("Native clipboard auto-copy setting restoration failed.");
            }
            catch (Exception error)
            {
                restoreFailure = error;
            }
        }
        if (operationFailure != null && restoreFailure != null)
            throw new AggregateException("Native blueprint operation and setting restoration both failed.", operationFailure, restoreFailure);
        if (restoreFailure != null) throw restoreFailure;
        if (operationFailure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(operationFailure).Throw();
    }
}
