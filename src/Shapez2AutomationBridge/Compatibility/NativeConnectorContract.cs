namespace Shapez2AutomationBridge;

internal sealed record NativeConnectorMethodContract(string Name, int ParameterCount, string IlSha256);

internal sealed record NativeConnectorTypeContract(string Assembly, string FullName, string ModuleVersionId, NativeConnectorMethodContract[] Methods);

internal static class NativeConnectorContract
{
    internal static readonly NativeConnectorTypeContract[] Types =
    {
        new("Game.Content.Features.dll", "Game.Content.Features.Fluids.FluidReceiverConnector", "cff473b1-1ee1-4e3b-a6db-6ed381800dd4", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "bb878175eae8e8cd80f884308cb36958a1e91d08eb396538be33dd31d36cee46"),
            new NativeConnectorMethodContract("TryConnect", 1, "2eba146c2b71908c35509f8937ff0906434621c0c30f7e7c5589b82acd8c1aa8") }),
        new("Game.Content.Features.dll", "Game.Content.Features.Fluids.FluidProviderConnector", "cff473b1-1ee1-4e3b-a6db-6ed381800dd4", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "c98b3afcd7886d1fba57e6512c4c122cacc84fee6c2db51205aabefa9228ae6f"),
            new NativeConnectorMethodContract("TryConnect", 1, "a2fcf01b0c9156a4fd084a628db674629ee4181dc23396fbdbfa62e4c77f7db5") }),
        new("Game.Content.Features.dll", "Game.Content.Features.Signals.Connections.SignalReceiverConnector", "cff473b1-1ee1-4e3b-a6db-6ed381800dd4", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "fd0255a0fb708c15c4ef8943a21d8f24d4b5dc68694441fe84009e026255860a"),
            new NativeConnectorMethodContract("TryConnect", 1, "6fcb63dbdda9cd3b0a24ab967504f97e0939e58de193392b5f38bfacab0660c9") }),
        new("Game.Content.Features.dll", "Game.Content.Features.Signals.Connections.SignalProviderConnector", "cff473b1-1ee1-4e3b-a6db-6ed381800dd4", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "004f2f259eadb000bd03e3aa79c837db7726d050473077ac0bcdf41ab5ea71e1"),
            new NativeConnectorMethodContract("TryConnect", 1, "3b6be604cb475e993cacbf58ce99c67926a3ef3d7a652d5309ef1c664d31c928") }),
        new("Game.Content.Features.dll", "ConnectableBuildingSimulation", "cff473b1-1ee1-4e3b-a6db-6ed381800dd4", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "fa84150b7b3740168dc8ac8dba57eb938e8ae5af4fc26d7fd716d7083983c9e2"),
            new NativeConnectorMethodContract("GetConnector", 1, "a7974079409b3fc3182cbf248f8912f172fa9a41a731f6c821c9394e4692b34d") }),
        new("Game.Content.Features.dll", "ItemReceiverConnector", "cff473b1-1ee1-4e3b-a6db-6ed381800dd4", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "43de452449f3bf796c32bfca202d5e140b0a67f4f3249dfb9873394047a11e94"),
            new NativeConnectorMethodContract("TryConnect", 1, "2331e69ee8c66885d5bc69fe2955836ab7ed0b834a70333699b0798b8b7264b4") }),
        new("Game.Content.Features.dll", "ItemProviderConnector", "cff473b1-1ee1-4e3b-a6db-6ed381800dd4", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "c2e4db56b0a52ad652663162a5db615395fd3a59ff3f137118a7b8500512cb04"),
            new NativeConnectorMethodContract("TryConnect", 1, "f6854d5b8ef3db486a36f8e763e4ddf3fe907fbf440376021b32429bee30da3d") }),
        new("Game.Content.dll", "Game.Content.BuildingPath.ConnectablePathSimulation", "5f628619-12c5-4b3f-a02f-bb266ad3bc91", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "678c0caa3f90ec2670d3d0fdfea3253e7a317c7574385a979f23a6b6c34e34f5"),
            new NativeConnectorMethodContract("GetConnector", 1, "60a3ae7906efced3505e37210c663384a0cc4e4b0b366cd462d6d000f67d5453"),
            new NativeConnectorMethodContract("IndexOf", 1, "a661ae713e54e61f92392f24ea2c3f36f0769a069758e60bd2276faf88640a10") }),
        new("Game.Content.dll", "Game.Content.BuildingPath.Simulation.ConnectableConveyorSimulation", "5f628619-12c5-4b3f-a02f-bb266ad3bc91", new[] {
            new NativeConnectorMethodContract(".ctor", 2, "0b194ba01dbd34aa4958484924c9a2a35cfbcfb74cb5a7c53799674ebaf102a6"),
            new NativeConnectorMethodContract("CreateReceiverConnector", 1, "7ea6683e93cae2d440e0b2bf3f736872d07393112014295ada0d4a3e2629bc7f"),
            new NativeConnectorMethodContract("CreateProviderConnector", 1, "521af031a2dc84a2981c8ec6189af9f88c7b3cec1fc899d150e8c6302efc779d") })
    };
}
