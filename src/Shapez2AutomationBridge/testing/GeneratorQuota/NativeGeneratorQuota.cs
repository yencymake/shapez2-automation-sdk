using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Game.Core.Simulation;
using Game.Content.Features.Fluids;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

// Fixed-save automation service. The quota is transient and counts only new
// successful production after arming. It never changes a definition-wide rate.
internal sealed class NativeGeneratorQuota
{
    internal readonly object Sync = new object();
    internal readonly long Limit;
    internal readonly bool Fluid;
    internal long Produced;
    internal long Remaining => checked(Limit - Produced);

    internal NativeGeneratorQuota(long limit, bool fluid)
    {
        if (limit < 0) throw new ArgumentOutOfRangeException(nameof(limit));
        Limit = limit;
        Fluid = fluid;
    }

    internal static long ParseQuantity(string quantity, string unit, bool fluid)
    {
        if (!fluid && unit == "items" || fluid && unit == "fluid-units") {
            if (!long.TryParse(quantity, NumberStyles.None, CultureInfo.InvariantCulture, out long raw))
                throw new ArgumentException("quantity-must-be-a-nonnegative-integer");
            return raw;
        }
        if (fluid && unit == "liters") {
            // Parse a decimal rational exactly; decimal multiplication can round
            // a tiny fractional native unit away before an integer check.
            string[] parts = quantity.Split('.');
            if (parts.Length > 2 || quantity.Length == 0 || parts.All(p => p.Length == 0) || parts.Any(p => p.Any(c => c < '0' || c > '9')))
                throw new ArgumentException("quantity-must-be-nonnegative-liters");
            string whole = parts[0].TrimStart('0');
            string fraction = parts.Length == 2 ? parts[1].TrimEnd('0') : "";
            BigInteger numerator = BigInteger.Parse("0" + whole + fraction, CultureInfo.InvariantCulture) * FluidUnit.UnitsPerLiter;
            BigInteger units = BigInteger.DivRem(numerator, BigInteger.Pow(10, fraction.Length), out BigInteger remainder);
            if (!remainder.IsZero || units > long.MaxValue) throw new ArgumentException("liters-not-exactly-representable-as-native-fluid-units");
            return (long)units;
        }
        throw new ArgumentException("quota-unit-does-not-match-generator");
    }

    internal void Consume(long amount)
    {
        if (amount < 0 || amount > Remaining) throw new InvalidOperationException("generator-quota-overrun");
        Produced = checked(Produced + amount);
    }

    internal void UpdateItem(ItemProducerSimulation simulation, IItemProducerConfiguration configuration, Ticks delta)
    {
        lock (Sync) {
            // Preserve native output movement even when the quota is exhausted.
            simulation.OutputLane.Update(delta);
            IBeltItem item = configuration.ResourceItem;
            if (item == null) return;
            while (Remaining > 0 && simulation.OutputLane.CanAcceptItem(item)) {
                simulation.OutputLane.HandOverItem(item, delta);
                Consume(1);
            }
        }
    }

    internal void UpdateFluid(FluidProducerSimulation simulation, Ticks delta)
    {
        lock (Sync) {
            if (simulation.Fluid == null || simulation.Next == null || Remaining == 0) return;
            FluidUnit nativeSupply = simulation.CurrentSupply(simulation.Fluid, delta, out _);
            FluidUnit offered = FluidUnit.Min(nativeSupply, new FluidUnit(Remaining));
            FluidUnit accepted = simulation.Next.TryGive(simulation.Fluid, offered, delta);
            Consume(accepted.Units);
        }
    }

    internal JObject Snapshot()
    {
        lock (Sync) return new JObject {
            ["unit"] = Fluid ? "fluid-units" : "items", ["limit"] = Limit,
            ["produced"] = Produced, ["remaining"] = Remaining, ["completed"] = Remaining == 0,
            ["limitLiters"] = Fluid ? (JToken)((decimal)Limit / FluidUnit.UnitsPerLiter) : JValue.CreateNull(),
            ["producedLiters"] = Fluid ? (JToken)((decimal)Produced / FluidUnit.UnitsPerLiter) : JValue.CreateNull(),
            ["persistent"] = false,
            ["countingBoundary"] = Fluid ? "accepted-fluid-transfer" : "new-item-created-in-output-lane"
        };
    }
}
