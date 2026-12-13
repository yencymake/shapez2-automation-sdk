#nullable enable
using System.Diagnostics;
using System.Text.Json.Nodes;

// Shared source for deterministic development subprocesses. No shell evaluation.
internal static class LoggedProcess
{
    // A separate collector owns live pipes. A controller deadline must not close
    // the Runner's stdout/stderr or kill its owner while returning to the caller.
    internal static int Collect(string[] args)
    {
        if(args.Length<4) throw new ArgumentException("Internal collector arguments invalid");
        if (args.Length >= 6 && args[2] == "--stderr-log")
            return Run(args[0], args[1], 0, args[4], args.Skip(5), quiet: true, stderrLog: args[3]);
        return Run(args[0],args[1],0,args[2],args.Skip(3),quiet:true);
    }
    internal static int ProcessChild(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("fixture stdout"); Console.WriteLine("savegameName=测试存档"); Console.Error.WriteLine("fixture stderr");
        Thread.Sleep(int.Parse(args[1])); // Deliberate test workload, never a readiness wait.
        File.WriteAllText(args[0], "completed"); Console.WriteLine("fixture completed"); return int.Parse(args[2]);
    }
    internal static int Command(string[] args)
    {
        int separator = Array.IndexOf(args, "--");
        if (separator != 6 || args[0] != "--cwd" || args[2] != "--timeout" || args[4] != "--log" || args.Length < 8)
            throw new ArgumentException("exec --cwd ABSOLUTE --timeout SECONDS --log ABSOLUTE -- EXE [ARGS]");
        return Run(args[1], args[5], int.Parse(args[3]), args[7], args.Skip(8));
    }

    internal static int Run(string cwd, string log, int timeoutSeconds, string executable,
        IEnumerable<string> arguments, IDictionary<string,string?>? environment = null,
        Action<int>? started = null, bool preserveOnTimeout = false, bool quiet = false, string? stderrLog = null)
    {
        if (!Path.IsPathFullyQualified(cwd) || !Path.IsPathFullyQualified(log) || timeoutSeconds < 0 || timeoutSeconds>int.MaxValue/1000 || timeoutSeconds==0 && !quiet)
            throw new ArgumentException("Absolute cwd/log and positive timeout required");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        string[] argv = arguments.ToArray();
        if(preserveOnTimeout) {
            var collector=new ProcessStartInfo("dotnet") { WorkingDirectory=cwd,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true };
            foreach(string arg in new[]{typeof(LoggedProcess).Assembly.Location,"collect",cwd,log,executable}.Concat(argv)) collector.ArgumentList.Add(arg);
            if(environment!=null) foreach(var pair in environment) collector.Environment[pair.Key]=pair.Value;
            using var owner=Process.Start(collector) ?? throw new InvalidOperationException("Collector did not start");
            owner.StandardInput.Close();
            started?.Invoke(owner.Id);
            string controller=log+".controller.json";
            var state=new JsonObject { ["wrapper_pid"]=Environment.ProcessId,["collector_pid"]=owner.Id,["timeoutSeconds"]=timeoutSeconds };
            File.WriteAllText(controller,state.ToJsonString());
            if(!owner.WaitForExit(checked(timeoutSeconds*1000))) {
                state["termination_source"]="controller deadline; collector and Runner preserved";
                File.WriteAllText(controller,state.ToJsonString());
                throw new TimeoutException("Canonical Runner deadline; log collector and owner preserved: "+log);
            }
            state["exit"]=owner.ExitCode;state["termination_source"]="collector exited after owner";File.WriteAllText(controller,state.ToJsonString());
            return owner.ExitCode;
        }
        var manifest = new JsonObject { ["wrapper_pid"] = Environment.ProcessId, ["cwd"] = cwd,
            ["executable"] = executable, ["arguments"] = new JsonArray(argv.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
            ["timeoutSeconds"] = timeoutSeconds, ["log"] = log };
        if (stderrLog != null) manifest["stderr_log"] = Path.GetFullPath(stderrLog);
        void Save() => File.WriteAllText(log + ".process.json", manifest.ToJsonString(new() { WriteIndented = true }));
        Save();
        var info = new ProcessStartInfo(executable) { WorkingDirectory = cwd, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8 };
        foreach (string arg in argv) info.ArgumentList.Add(arg);
        if (environment != null) foreach (var pair in environment) info.Environment[pair.Key] = pair.Value;
        using var output = new StreamWriter(log, false, new System.Text.UTF8Encoding(false));
        using var errorOutput = stderrLog == null ? null : new StreamWriter(stderrLog, false, new System.Text.UTF8Encoding(false));
        object sync = new();
        using var process = new Process { StartInfo = info };
        void Write(StreamWriter writer, DataReceivedEventArgs e) { if (e.Data != null) lock(sync) { writer.WriteLine(e.Data); writer.Flush(); } }
        process.OutputDataReceived += (_, e) => Write(output, e);
        process.ErrorDataReceived += (_, e) => Write(errorOutput ?? output, e);
        var elapsed = Stopwatch.StartNew();
        process.Start(); process.StandardInput.Close();
        manifest["owner_pid"] = process.Id; Save(); started?.Invoke(process.Id);
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
        bool exited;
        if(timeoutSeconds==0) {process.WaitForExit();exited=true;}
        else exited=process.WaitForExit(checked(timeoutSeconds * 1000));
        if (!exited)
        {
            manifest["termination_source"] = preserveOnTimeout ? "deadline; owner preserved" : "deadline; process tree terminated";
            if (!preserveOnTimeout) { process.Kill(true); process.WaitForExit(); }
            manifest["seconds"] = elapsed.Elapsed.TotalSeconds; Save();
            throw new TimeoutException($"Deadline exceeded; {manifest["termination_source"]}; see {log}");
        }
        process.WaitForExit();
        manifest["exit"] = process.ExitCode; manifest["seconds"] = elapsed.Elapsed.TotalSeconds;
        manifest["termination_source"] = "owner exited"; Save();
        if(!quiet) Console.WriteLine($"{Path.GetFileName(log)}: exit={process.ExitCode}, seconds={elapsed.Elapsed.TotalSeconds:F3}, log={log}");
        return process.ExitCode;
    }
}
#nullable restore
