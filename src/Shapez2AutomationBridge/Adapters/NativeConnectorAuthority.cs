using System;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Game.Content.BuildingPath;
using Game.Content.BuildingPath.Simulation;
using Game.Content.Features;
using Game.Content.Features.Fluids;
using Game.Content.Features.Signals.Connections;
using Game.Core.Map.Simulation;

namespace Shapez2AutomationBridge;

internal static class NativeConnectorAuthority
{
    private static readonly Lazy<bool> BuildingContract = new(() => VerifyType(typeof(ConnectableBuildingSimulation), "ConnectableBuildingSimulation"));
    private static readonly Lazy<bool> ReceiverContract = new(() => VerifyType(typeof(ItemReceiverConnector), "ItemReceiverConnector"));
    private static readonly Lazy<bool> ProviderContract = new(() => VerifyType(typeof(ItemProviderConnector), "ItemProviderConnector"));
    private static readonly Lazy<bool> FluidReceiverContract = new(() => VerifyType(typeof(FluidReceiverConnector), "Game.Content.Features.Fluids.FluidReceiverConnector"));
    private static readonly Lazy<bool> FluidProviderContract = new(() => VerifyType(typeof(FluidProviderConnector), "Game.Content.Features.Fluids.FluidProviderConnector"));
    private static readonly Lazy<bool> SignalReceiverContract = new(() => VerifyType(typeof(SignalReceiverConnector), "Game.Content.Features.Signals.Connections.SignalReceiverConnector"));
    private static readonly Lazy<bool> SignalProviderContract = new(() => VerifyType(typeof(SignalProviderConnector), "Game.Content.Features.Signals.Connections.SignalProviderConnector"));
    private static readonly Lazy<bool> PathContract = new(() => VerifyType(typeof(ConnectableConveyorSimulation), "Game.Content.BuildingPath.Simulation.ConnectableConveyorSimulation") &&
        VerifyType(typeof(ConnectablePathSimulation<,,>).MakeGenericType(typeof(ConveyorPathSimulation), typeof(BuildingItemInput), typeof(BuildingItemOutput)), "Game.Content.BuildingPath.ConnectablePathSimulation"));

    internal static bool IsAuditedBuildingWrapper(Type type) => type == typeof(ConnectableBuildingSimulation) && BuildingContract.Value && ReceiverContract.Value && ProviderContract.Value;
    internal static bool IsAuditedConveyorWrapper(Type type) => type == typeof(ConnectableConveyorSimulation) && PathContract.Value && ReceiverContract.Value && ProviderContract.Value;
    internal static bool IsAuditedReceiverConnector(object connector) => connector != null && connector.GetType() == typeof(ItemReceiverConnector) && ReceiverContract.Value && connector is IItemReceiverConnector;
    internal static bool IsAuditedProviderConnector(object connector) => connector != null && connector.GetType() == typeof(ItemProviderConnector) && ProviderContract.Value && connector is IItemProviderConnector;
    internal static bool IsAuditedMediumConnector(object connector, string medium, string role) => connector != null &&
        (medium == "fluid" ? role == "receiver"
            ? connector.GetType() == typeof(FluidReceiverConnector) && FluidReceiverContract.Value
            : connector.GetType() == typeof(FluidProviderConnector) && FluidProviderContract.Value
        : medium == "signal" && (role == "receiver"
            ? connector.GetType() == typeof(SignalReceiverConnector) && SignalReceiverContract.Value
            : connector.GetType() == typeof(SignalProviderConnector) && SignalProviderContract.Value));

    private static bool VerifyType(Type runtimeType, string contractType)
    {
        NativeConnectorTypeContract contract = NativeConnectorContract.Types.SingleOrDefault(item => item.FullName == contractType);
        string runtimeName = runtimeType.IsGenericType ? runtimeType.GetGenericTypeDefinition().FullName.Split('`')[0] : runtimeType.FullName;
        if (contract == null || runtimeName != contract.FullName || runtimeType.Module.ModuleVersionId.ToString("D") != contract.ModuleVersionId) return false;
        foreach (NativeConnectorMethodContract method in contract.Methods) {
            MethodBase[] candidates = method.Name == ".ctor"
                ? runtimeType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(item => item.GetParameters().Length == method.ParameterCount).Cast<MethodBase>().ToArray()
                : runtimeType.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(item => item.Name == method.Name && item.GetParameters().Length == method.ParameterCount).Cast<MethodBase>().ToArray();
            if (!candidates.Any(candidate => HasIlHash(candidate, method.IlSha256))) return false;
        }
        return true;
    }

    private static bool HasIlHash(MethodBase method, string expected)
    {
        byte[] body = method.GetMethodBody()?.GetILAsByteArray();
        if (body == null) return false;
        using (SHA256 sha = SHA256.Create()) {
            string actual = BitConverter.ToString(sha.ComputeHash(body)).Replace("-", string.Empty).ToLowerInvariant();
            return actual.Equals(expected, StringComparison.OrdinalIgnoreCase);
        }
    }
}
