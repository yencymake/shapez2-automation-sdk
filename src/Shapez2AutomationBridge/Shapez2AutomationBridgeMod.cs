using System;
using MonoMod.RuntimeDetour;
using ShapezShifter.SharpDetour;
using ILogger = Core.Logging.ILogger;

namespace Shapez2AutomationBridge;

public sealed class Shapez2AutomationBridgeMod : IMod
{
    private readonly ILogger logger;
    private readonly AutomationBridge automationBridge;
    private readonly Hook gameSessionTickHook;
    private readonly Hook mainMenuTickHook;
    private readonly DirectTestSaveBoot directTestSaveBoot;
    private bool disposed;

    private static AutomationBridge instanceAutomationBridge;

    public Shapez2AutomationBridgeMod(ILogger logger)
    {
        this.logger = logger;
        automationBridge = new AutomationBridge(logger);
        instanceAutomationBridge = automationBridge;

        var originalMethod = typeof(GameSessionOrchestrator).GetMethod("Tick", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        var detourMethod = typeof(Shapez2AutomationBridgeMod).GetMethod("Prefix_Tick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        gameSessionTickHook = new Hook(originalMethod, detourMethod);

        mainMenuTickHook = DetourHelper.CreatePostfixHook<MainMenuOrchestrator, float>(
            original: (menu, deltaTime) => menu.Tick(deltaTime),
            postfix: (menu, deltaTime) => automationBridge.Tick(menu, deltaTime));

        directTestSaveBoot = DirectTestSaveBoot.CreateIfRequested(logger, automationBridge, Environment.GetCommandLineArgs());

        logger.Info?.Log("Shapez2AutomationBridge: loaded features=file-command-automation-bridge");
    }

    private static void Prefix_Tick(Action<GameSessionOrchestrator, float> orig, GameSessionOrchestrator self, float deltaTime)
    {
        if (instanceAutomationBridge != null)
        {
            instanceAutomationBridge.Tick(self, deltaTime);
            PlatformChunkCoordinateOverlay.Tick(self, deltaTime);
        }
        orig(self, deltaTime);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        directTestSaveBoot?.Dispose();
        gameSessionTickHook?.Dispose();
        mainMenuTickHook?.Dispose();
        automationBridge.Dispose();
        PlatformChunkCoordinateOverlay.DisposeInstance();
        instanceAutomationBridge = null;
        logger.Info?.Log("Shapez2AutomationBridge: disposed");
    }
}
