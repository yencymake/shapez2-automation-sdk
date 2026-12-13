using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Shapez2Automation.Sdk.Tests;

internal static class LoggedProcessFixtures
{
    internal static void Verify(string root)
    {
        string run=Path.Combine(root,"artifacts","logged-process-fixtures",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(run);
        bool passed=false;
        try {
        string assembly=typeof(LoggedProcess).Assembly.Location;
        string[] ChildArgs(string name,int milliseconds,int exit)=>new[]{assembly,"process-child",Path.Combine(run,name+".done"),milliseconds.ToString(),exit.ToString()};
        void Require(bool condition,string error) {if(!condition) throw new Exception(error);}
        string log=Path.Combine(run,"nonzero.log");
        Require(LoggedProcess.Run(root,log,30,"dotnet",ChildArgs("nonzero",0,7))==7,"Child exit lost");
        Require(File.ReadAllText(log).Contains("fixture stdout") && File.ReadAllText(log).Contains("fixture stderr") &&
            File.ReadAllText(log).Contains("savegameName=测试存档"),"Child streams or Unicode save name lost");
        log=Path.Combine(run,"preserved.log");bool timeout=false;
        try {LoggedProcess.Run(root,log,1,"dotnet",ChildArgs("preserved",2500,0),preserveOnTimeout:true);}
        catch(TimeoutException) {timeout=true;}
        Require(timeout,"Controller deadline not enforced");
        var state=JsonNode.Parse(File.ReadAllText(log+".controller.json"))!;
        using var collector=Process.GetProcessById((int)state["collector_pid"]!);
        Require(!collector.HasExited,"Collector was killed at controller deadline");
        Require(collector.WaitForExit(10000),"Preserved collector did not release after child");
        Require(File.Exists(Path.Combine(run,"preserved.done")) && File.ReadAllText(log).Contains("fixture completed"),"Owner/logs did not survive controller deadline");
        var child=JsonNode.Parse(File.ReadAllText(log+".process.json"))!;
        Require((int?)child["exit"]==0 && (string?)child["termination_source"]=="owner exited","Owner completion not recorded");
        Console.WriteLine("PASS logged subprocess exit/streams and live-owner preservation contracts");
        passed=true;
        } finally { if (passed && Directory.Exists(run)) Directory.Delete(run, recursive: true); }
    }
}
