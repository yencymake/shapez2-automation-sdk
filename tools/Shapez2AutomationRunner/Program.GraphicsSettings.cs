using System.Text.Json.Nodes;

namespace Shapez2AutomationRunner;

internal partial class Program
{
    private static void CloseGraphicsSmokeWithoutSaving(System.Diagnostics.Process? game)
    {
        if(game==null) throw new InvalidOperationException("Graphics smoke has no tracked game owner to close.");
        if(!game.HasExited)
        {
            // Do not invoke application quit handlers which may save the test map.
            game.Kill(entireProcessTree:true);
            if(!game.WaitForExit(5000)) throw new InvalidOperationException("Graphics smoke game owner did not exit.");
        }
        File.WriteAllText(Path.Combine(s_artifactsDir!,"graphics-game-cleanup.json"),
            System.Text.Json.JsonSerializer.Serialize(new{owner_pid=game.Id,exited=game.HasExited,termination_source="runner-graphics-no-save"}));
        Console.WriteLine($"Graphics smoke closed tracked game pid={game.Id} without invoking save/quit handlers.");
    }
    private static GraphicsSettingsScope CreateGraphicsScope(string bridgeRoot)
    {
        return new GraphicsSettingsScope((op,values)=> {
            string commandId=WriteCommand(bridgeRoot,op,values);
            using var response=WaitResponse(bridgeRoot,commandId,20);
            return JsonNode.Parse(response.RootElement.GetRawText())!.AsObject();
        },Path.GetFullPath(s_artifactsDir!));
    }
}
