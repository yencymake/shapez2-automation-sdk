using System;
using Shapez2Automation.Contracts;

namespace FeatureProviderSample
{
    /// <summary>
    /// Minimal zero-dependency Shapez 2 Mod feature service registration example.
    /// Compiles against netstandard2.1 + C# 9 using only BCL types.
    /// </summary>
    public sealed class SampleModFeatureService : IDisposable
    {
        private readonly FeatureServiceHost host;
        private IDisposable registration;

        public SampleModFeatureService()
        {
            host = FeatureServiceHost.Create("sample.mod-service", maxTrackedOperations: 256)
                .AddAction(
                    actionId: "configure-module",
                    requiresWrite: true,
                    destructive: false,
                    execute: HandleConfigure,
                    preflight: HandlePreflight,
                    summary: "Configure mod-owned module behavior on target islands.")
                .UseBuiltInOperationStatus()
                .OnIoSnapshot(HandleIoSnapshot);
        }

        public void Register()
        {
            if (registration == null)
            {
                registration = host.Register();
            }
        }

        public void Dispose()
        {
            if (registration != null)
            {
                registration.Dispose();
                registration = null;
            }
        }

        private FeatureInvocationResponse HandlePreflight(FeatureInvocationRequest request)
        {
            if (request.IslandIds.Length == 0)
            {
                return FeatureInvocationResponse.Rejected(
                    "sample/island-required",
                    "Provide at least one target island.",
                    "Pass islandIds and retry preflight.");
            }

            return FeatureInvocationResponse.OkData(
                new FeatureJsonObject()
                    .Set("valid", true)
                    .Set("targetCount", request.IslandIds.Length),
                "preflight passed");
        }

        private FeatureInvocationResponse HandleConfigure(FeatureInvocationRequest request)
        {
            if (!request.AllowWrite || !request.ConfirmAction)
            {
                return FeatureInvocationResponse.Rejected(
                    "sample/confirmation-required",
                    "Write and confirmation flags are required.",
                    "Retry with allowWrite=true and confirmAction=true.");
            }

            // Enqueue the native Mod operation here, then later call host.MarkOperationSucceeded(...)
            FeatureInvocationResponse accepted = FeatureInvocationResponse.Accepted(
                request.OperationId,
                "pending",
                "queued in sample mod",
                new FeatureJsonObject().Set("targetCount", request.IslandIds.Length));

            host.MarkOperationSucceeded(request.OperationId, "sample module configured");
            return accepted;
        }

        private FeatureInvocationResponse HandleIoSnapshot(FeatureInvocationRequest request)
        {
            var builder = new FeatureIoSnapshotBuilder();
            foreach (long islandId in request.IslandIds)
            {
                builder.AddEndpoint(new FeatureIoEndpoint(
                    key: "virtual-in-" + islandId,
                    medium: "item",
                    role: "input",
                    islandId: islandId,
                    readStatus: "confirmed"));
            }

            return builder.Build(complete: true);
        }
    }
}
