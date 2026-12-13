using Shapez2Automation.Cli;

namespace Shapez2Automation;

/// <summary>In-process entry point for C# probes sharing the exact canonical CLI parser and bridge transport.</summary>
public static class AutomationCliHost
{
    public static int Execute(string[] args, string? repoRootOverride, out string stdout, out string stderr)
    {
        using var outBuf = new StringWriter();
        using var errBuf = new StringWriter();
        int code = new AutomationCli(args, outBuf, errBuf, repoRootOverride).Run();
        stdout = outBuf.ToString();
        stderr = errBuf.ToString();
        return code;
    }
}
