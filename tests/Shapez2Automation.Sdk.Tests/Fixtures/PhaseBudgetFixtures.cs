namespace Shapez2Automation.Sdk.Tests;

internal static class PhaseBudgetFixtures
{
    internal static void Verify()
    {
        long now = 0;
        var budget = new MonotonicPhaseBudget(TimeSpan.FromSeconds(30), () => now, frequency: 1);
        now = 45;
        if (now >= 60 || budget.Remaining >= TimeSpan.Zero) throw new InvalidOperationException("phase fixture must model launch longer than action budget but below launch budget");
        if (!budget.StartFreshPhase(TimeSpan.FromSeconds(30)) || budget.Remaining != TimeSpan.FromSeconds(30))
            throw new InvalidOperationException("successful launch did not start a fresh action budget");
        now = 54;
        if (budget.Remaining != TimeSpan.FromSeconds(21)) throw new InvalidOperationException("action phase did not consume its shared monotonic budget");
        if (budget.StartFreshPhase(TimeSpan.FromSeconds(30)) || budget.Remaining != TimeSpan.FromSeconds(21))
            throw new InvalidOperationException("a later request silently restarted the action deadline");
        now = 76;
        if (budget.Remaining > TimeSpan.Zero) throw new InvalidOperationException("action deadline did not expire");
        Console.WriteLine("PASS session phase budget: 5 deterministic assertions");
    }
}
