namespace Shapez2AutomationBridge;

internal sealed record NativeConnectorMethodContract(string Name, int ParameterCount, string IlSha256);

internal sealed record NativeConnectorTypeContract(string Assembly, string FullName, string ModuleVersionId, NativeConnectorMethodContract[] Methods);

internal static class NativeConnectorContract
{
    internal static readonly NativeConnectorTypeContract[] Types =
    {
        new("Game.Content.Features.dll", "Game.Content.Features.Fluids.FluidReceiverConnector", "620d9886-07b7-4052-af05-21327d681c30", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "7cbc8475b6e29fa1155b2f9bc3c94af7bd646d8a9c61e21789c56cc571d41597"),
            new NativeConnectorMethodContract("TryConnect", 1, "8eadd01eb54ff9d19358fc4217a3d7756e3a0a988940b94aca1687af7c36bc42") }),
        new("Game.Content.Features.dll", "Game.Content.Features.Fluids.FluidProviderConnector", "620d9886-07b7-4052-af05-21327d681c30", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "1e8b756c4e0d3e51452148c60c3e7437dc5074dc62972576edeee6480f73129f"),
            new NativeConnectorMethodContract("TryConnect", 1, "01b46f941e3398f73e2b1612f5dab54ccced7b1027d0e2f815a65280f0812a06") }),
        new("Game.Content.Features.dll", "Game.Content.Features.Signals.Connections.SignalReceiverConnector", "620d9886-07b7-4052-af05-21327d681c30", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "b64aa6bb67eae205fd6a295bb5ba8d5017a21c07c79e22680e63fad871f67a6e"),
            new NativeConnectorMethodContract("TryConnect", 1, "ff1651cd01bb26ba0498b6a04d4b3531a5f655e8fda1a93ef925707dd7b9cddb") }),
        new("Game.Content.Features.dll", "Game.Content.Features.Signals.Connections.SignalProviderConnector", "620d9886-07b7-4052-af05-21327d681c30", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "c652d3c8b93ab90dcb5fe9081493357cc47d019f275dbf88434fdc8e53736710"),
            new NativeConnectorMethodContract("TryConnect", 1, "2efe425d9a006c3925fa8f26191d8299aa54d17d26b773276b2a7a4fb239c15b") }),
        new("Game.Content.Features.dll", "ConnectableBuildingSimulation", "620d9886-07b7-4052-af05-21327d681c30", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "b51425c2294079859e13431ddcb8a52ab0cd7fd28a7380b0d4d7cb41acc2b2c7"),
            new NativeConnectorMethodContract("GetConnector", 1, "ff801b2ef61bc74c3e0107edbd2e71cf8d7b68fddb79d6fec809d46a29d04cf0") }),
        new("Game.Content.Features.dll", "ItemReceiverConnector", "620d9886-07b7-4052-af05-21327d681c30", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "98af2fd8cfdc9b93541d9dfcadaf240b2fe9396493ab975d842a77d5261fe81c"),
            new NativeConnectorMethodContract("TryConnect", 1, "c9e2bfb0e1c91759c2082e7f47cdd2f878d01899d6e8a05d46b8b7c04b97bb43") }),
        new("Game.Content.Features.dll", "ItemProviderConnector", "620d9886-07b7-4052-af05-21327d681c30", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "ea4ba408f7ec3687aa8d96813e18962087839c2567477ddf084f271ed113b27f"),
            new NativeConnectorMethodContract("TryConnect", 1, "d4b04556528020927d2035043fcd232d173aadb507d46652a4e8266633f3adc0") }),
        new("Game.Content.dll", "Game.Content.BuildingPath.ConnectablePathSimulation", "bf489bf4-be05-445d-812a-5dae97f7b832", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "34a67fdf235577617dc87b4df0c2a4afeab33ff60683a6d0a714933e30d3ed20"),
            new NativeConnectorMethodContract("GetConnector", 1, "b8aaff1676d50a1e4beab6f55b19a4c36de9696e667e9f710167f22e788f542b"),
            new NativeConnectorMethodContract("IndexOf", 1, "3f426a0d4b61568d2cb4e34ed287111173202c5a8ffa430cd2dee7551ff6274b") }),
        new("Game.Content.dll", "Game.Content.BuildingPath.Simulation.ConnectableConveyorSimulation", "bf489bf4-be05-445d-812a-5dae97f7b832", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "3a59814f0a3c1926ef31249e75d3cf869289bea02aa596bfb23db232bba2d0d1"),
            new NativeConnectorMethodContract("CreateReceiverConnector", 1, "fbdbd8a9db1e21cf669e151c94d7fffdee92e1c2263f68f700e6255534c0d34c"),
            new NativeConnectorMethodContract("CreateProviderConnector", 1, "adbdede3856fd03bd1efa51bd860c3eb2b724656f74e7f9473b045ae958691ba") })
    };
}
