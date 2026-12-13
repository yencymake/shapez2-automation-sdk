using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using Game.Core.Simulation;
using Game.Content.Features.Fluids;
using MonoMod.RuntimeDetour;

namespace Shapez2AutomationBridge;

internal sealed class NativeGeneratorQuotaHooks : IDisposable
{
    internal sealed class Entry
    {
        internal int BuildingId;
        internal object Simulation;
        internal IBuildingConfiguration Configuration;
        internal NativeGeneratorQuota Quota;
        internal long ItemCalls, FluidCalls, PublicSupplyCalls, InternalSupplyCalls, TakeCalls;
    }
    internal readonly Dictionary<object, Entry> Entries = new Dictionary<object, Entry>();
    private readonly List<Hook> hooks = new List<Hook>();
    private static NativeGeneratorQuotaHooks owner;
    internal static int ActiveHookCount => owner?.hooks.Count ?? 0;
    private static readonly FieldInfo itemConfiguration = typeof(ItemProducerSimulation).GetField("Config", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo fluidConfiguration = typeof(FluidProducerSimulation).GetField("Config", BindingFlags.Instance | BindingFlags.NonPublic);
    private delegate void ItemOriginal(ItemProducerSimulation self, Ticks start, Ticks delta);
    private delegate void FluidOriginal(FluidProducerSimulation self, Ticks start, Ticks delta);
    private delegate FluidUnit SupplyOriginal(FluidProducerSimulation self, Ticks delta, out Ticks needed);
    private delegate FluidUnit PublicSupplyOriginal(FluidProducerSimulation self, IFluid fluid, Ticks delta, out Ticks needed);
    private delegate void TakeOriginal(FluidProducerSimulation self, IFluid fluid, FluidUnit amount, Ticks delta, out Ticks needed);

    internal NativeGeneratorQuotaHooks()
    {
        if (owner != null) throw new InvalidOperationException("generator-quota-owner-already-exists");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        MethodInfo item = typeof(ItemProducerSimulation).GetMethod("Update");
        MethodInfo fluid = typeof(FluidProducerSimulation).GetMethod("Update");
        MethodInfo supply = typeof(FluidProducerSimulation).GetMethod("CurrentSupply", flags, null, new[] { typeof(Ticks), typeof(Ticks).MakeByRefType() }, null);
        MethodInfo publicSupply = typeof(FluidProducerSimulation).GetMethod("CurrentSupply", flags, null, new[] { typeof(IFluid), typeof(Ticks), typeof(Ticks).MakeByRefType() }, null);
        MethodInfo take = typeof(FluidProducerSimulation).GetMethod("Take");
        foreach (var method in new[] { item, fluid, supply, publicSupply, take }) {
            var contract = NativeGeneratorQuotaContract.Methods.Single(c => c.Type == method?.DeclaringType.Name && c.Method == method.Name && c.ParameterCount == method.GetParameters().Length);
            Validate(method, contract.Sha256);
        }
        owner = this;
        try {
            Install(item, nameof(UpdateItem)); Install(fluid, nameof(UpdateFluid));
            Install(supply, nameof(Supply)); Install(take, nameof(Take));
            Install(publicSupply, nameof(PublicSupply));
        }
        catch { Dispose(); throw; }
    }

    private static void Validate(MethodInfo method, string expectedHash)
    {
        if (method == null || method.Module.ModuleVersionId.ToString("D") != NativeGeneratorQuotaContract.SimulationModule)
            throw new InvalidOperationException("generator-quota-native-module-mismatch");
        using var sha = SHA256.Create();
        string hash = BitConverter.ToString(sha.ComputeHash(method.GetMethodBody().GetILAsByteArray())).Replace("-", "").ToLowerInvariant();
        if (hash != expectedHash) throw new InvalidOperationException("generator-quota-native-IL-mismatch:" + method);
    }

    private void Install(MethodInfo target, string callback) => hooks.Add(new Hook(target, typeof(NativeGeneratorQuotaHooks).GetMethod(callback, BindingFlags.Static | BindingFlags.NonPublic)));

    private static bool Find(object simulation, out Entry entry)
    {
        entry = null;
        var current = owner;
        if (current == null) return false;
        if (current.Entries.TryGetValue(simulation, out entry)) return true;
        // Rebuilding a simulation with the same configuration must never silently
        // turn a quota-controlled source into an unlimited source.
        object configuration = (simulation is ItemProducerSimulation ? itemConfiguration : fluidConfiguration)?.GetValue(simulation);
        if (configuration == null) throw new InvalidOperationException("native-generator-configuration-unavailable");
        if (current.Entries.Values.Any(e => ReferenceEquals(e.Configuration, configuration)))
            throw new InvalidOperationException("generator-quota-simulation-rebuilt; clear-and-rearm-at-a-native-boundary");
        return false;
    }

    private static void UpdateItem(ItemOriginal original, ItemProducerSimulation self, Ticks start, Ticks delta)
    {
        if (Find(self, out Entry entry))
        {
            Interlocked.Increment(ref entry.ItemCalls);
            entry.Quota.UpdateItem(self, (IItemProducerConfiguration)entry.Configuration, delta);
        }
        else original(self, start, delta);
    }

    private static void UpdateFluid(FluidOriginal original, FluidProducerSimulation self, Ticks start, Ticks delta)
    {
        if (Find(self, out Entry entry)) { Interlocked.Increment(ref entry.FluidCalls); entry.Quota.UpdateFluid(self, delta); }
        else original(self, start, delta);
    }

    private static FluidUnit Supply(SupplyOriginal original, FluidProducerSimulation self, Ticks delta, out Ticks needed)
    {
        FluidUnit supply = original(self, delta, out needed);
        if (Find(self, out Entry entry)) {
            Interlocked.Increment(ref entry.InternalSupplyCalls);
            lock (entry.Quota.Sync) return FluidUnit.Min(supply, new FluidUnit(entry.Quota.Remaining));
        }
        return supply;
    }

    private static void Take(TakeOriginal original, FluidProducerSimulation self, IFluid fluid, FluidUnit amount, Ticks delta, out Ticks needed)
    {
        if (Find(self, out Entry entry)) {
            Interlocked.Increment(ref entry.TakeCalls);
            lock (entry.Quota.Sync) {
                if (amount.Units < 0 || amount.Units > entry.Quota.Remaining) throw new InvalidOperationException("generator-quota-take-exceeds-remaining");
                original(self, fluid, amount, delta, out needed);
                entry.Quota.Consume(amount.Units);
            }
        }
        else original(self, fluid, amount, delta, out needed);
    }

    private static FluidUnit PublicSupply(PublicSupplyOriginal original, FluidProducerSimulation self, IFluid fluid, Ticks delta, out Ticks needed)
    {
        FluidUnit supply = original(self, fluid, delta, out needed);
        if (Find(self, out Entry entry)) {
            Interlocked.Increment(ref entry.PublicSupplyCalls);
            lock (entry.Quota.Sync) return FluidUnit.Min(supply, new FluidUnit(entry.Quota.Remaining));
        }
        return supply;
    }

    public void Dispose()
    {
        // If disposal fails, retain ownership rather than pretending the hooks are gone.
        for (int i = hooks.Count - 1; i >= 0; i--) { hooks[i].Dispose(); hooks.RemoveAt(i); }
        Entries.Clear();
        if (ReferenceEquals(owner, this)) owner = null;
    }
}
