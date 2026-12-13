using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Game.Content.Features.Signals;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

// Adapts the setters used by the native building side panels. No simulation,
// definition-wide speed, serialized-state injection or generated production rules.
internal static class NativeBuildingConfigurationEditor
{
    // Native LabelBuildingModuleDataProvider.ProcessInputString limit (characters).
    internal const int LabelMaximumCharacters = 512;
    internal static readonly Type[] ConfigurationTypes = {
        typeof(ItemProducerConfiguration), typeof(FluidProducerConfiguration),
        typeof(LabelConfiguration), typeof(ButtonConfiguration),
        typeof(ConstantSignalConfiguration), typeof(LogicGateCompareConfiguration),
        typeof(GlobalSignalReceiverConfiguration)
    };

    internal sealed class Context
    {
        internal Func<string, ShapeItem> ResolveShape;
        internal IReadOnlyList<IShapeColor> Colors;
        internal int RandomGoalLineCount;
    }

    internal static string Property(IBuildingConfiguration configuration)
    {
        if (configuration == null) return null;
        Type type = configuration.GetType();
        if (!ConfigurationTypes.Contains(type)) return null;
        if (type == typeof(ItemProducerConfiguration)) return "shapeCode";
        if (type == typeof(FluidProducerConfiguration)) return "fluidColor";
        if (type == typeof(LabelConfiguration)) return "text";
        if (type == typeof(ButtonConfiguration)) return "toggleState";
        if (type == typeof(ConstantSignalConfiguration)) return "signal";
        if (type == typeof(LogicGateCompareConfiguration)) return "comparison";
        return "randomGoalIndex";
    }

    internal static string Read(IBuildingConfiguration configuration, Context context)
    {
        if (Property(configuration) == null) throw new ArgumentException("building-configuration-not-supported");
        switch (configuration)
        {
            case ItemProducerConfiguration item:
                if (item.ResourceItem == null) return "";
                if (item.ResourceItem is ShapeItem shape) return shape.Definition.Hash;
                throw new InvalidOperationException("producer-item-is-not-a-shape");
            case FluidProducerConfiguration fluid:
                if (fluid.Fluid == null) return "";
                if (fluid.Fluid is ColorFluid color) return color.Color.Code.ToString();
                throw new InvalidOperationException("producer-fluid-is-not-a-color");
            case LabelConfiguration label: return label.Text;
            case ButtonConfiguration button: return button.ToggleState ? "true" : "false";
            case LogicGateCompareConfiguration compare: return compare.Comparison.ToString();
            case ConstantSignalConfiguration constant: return FormatSignal(constant.Value);
            case GlobalSignalReceiverConfiguration receiver:
                for (int i = 0; i < context.RandomGoalLineCount; i++)
                    if (receiver.ChannelId == SignalChannelIdGenerator.FromRandomOperatorShape(i)) return i.ToString(CultureInfo.InvariantCulture);
                return "native-channel:" + receiver.ChannelId.Uid.ToString(CultureInfo.InvariantCulture);
            default: throw new ArgumentException("building-configuration-not-supported");
        }
    }

    internal static JObject Snapshot(IBuildingConfiguration configuration, Context context)
    {
        string property = Property(configuration);
        var result = new JObject {
            ["configurationType"] = configuration?.GetType().FullName ?? "",
            ["supported"] = property != null,
            ["reason"] = property != null ? "" : configuration == null ? "building-has-no-configuration" : "unknown-configuration-type",
            ["properties"] = new JArray(),
            ["productionRateEditable"] = false,
            ["outputQuotaSupported"] = configuration != null && (configuration.GetType() == typeof(ItemProducerConfiguration) || configuration.GetType() == typeof(FluidProducerConfiguration))
        };
        if (property == null) return result;
        var field = new JObject { ["name"] = property, ["value"] = Read(configuration, context) };
        if (configuration is FluidProducerConfiguration)
            field["allowedValues"] = new JArray(context.Colors.Select(c => c.Code.ToString()));
        if (configuration is LogicGateCompareConfiguration)
            field["allowedValues"] = new JArray(Enum.GetNames(typeof(LogicGateComparisonType)));
        if (configuration is ButtonConfiguration) field["allowedValues"] = new JArray("false", "true");
        if (configuration is LabelConfiguration) field["maximumCharacters"] = LabelMaximumCharacters;
        if (configuration is GlobalSignalReceiverConfiguration) {
            field["minimum"] = 0; field["exclusiveMaximum"] = context.RandomGoalLineCount;
        }
        ((JArray)result["properties"]).Add(field);
        return result;
    }

    // Resolve and validate everything before returning a setter. Dry-run never mutates.
    internal static Action Prepare(IBuildingConfiguration configuration, string property, string value, Context context)
    {
        string supported = Property(configuration);
        if (supported == null || property != supported) throw new ArgumentException("unsupported-building-property:" + property);
        if (value == null) throw new ArgumentException("value-is-required");
        switch (configuration)
        {
            case ItemProducerConfiguration item:
                // Empty shape matches the native dialog; it clears the selected item.
                ShapeItem shape = value.Trim().Length == 0 ? null : context.ResolveShape(value.Trim());
                return () => item.ResourceItem = shape;
            case FluidProducerConfiguration fluid:
                IShapeColor color = ResolveColor(value, context);
                ColorFluid nativeFluid = ColorFluid.ForColor(color);
                return () => fluid.Fluid = nativeFluid;
            case LabelConfiguration label:
                if (value.Length > LabelMaximumCharacters) throw new ArgumentException("label-text-exceeds-512-characters");
                return () => label.Text = value;
            case ButtonConfiguration button:
                if (value != "true" && value != "false") throw new ArgumentException("toggleState-must-be-true-or-false");
                return () => button.ToggleState = value == "true";
            case LogicGateCompareConfiguration compare:
                if (!Enum.GetNames(typeof(LogicGateComparisonType)).Contains(value)) throw new ArgumentException("invalid-comparison-name");
                var comparison = (LogicGateComparisonType)Enum.Parse(typeof(LogicGateComparisonType), value);
                return () => compare.Comparison = comparison;
            case ConstantSignalConfiguration constant:
                ISignal signal = ParseSignal(value, context);
                return () => constant.Value = signal;
            case GlobalSignalReceiverConfiguration receiver:
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 0 || index >= context.RandomGoalLineCount)
                    throw new ArgumentException("randomGoalIndex-out-of-range");
                var channel = SignalChannelIdGenerator.FromRandomOperatorShape(index);
                return () => receiver.ChannelId = channel;
            default: throw new ArgumentException("building-configuration-not-supported");
        }
    }

    private static IShapeColor ResolveColor(string value, Context context)
    {
        if (value.Length != 1) throw new ArgumentException("fluidColor-must-be-one-active-color-code");
        return context.Colors.SingleOrDefault(c => c.Code == value[0]) ?? throw new ArgumentException("unknown-fluid-color:" + value);
    }

    private static ISignal ParseSignal(string text, Context context)
    {
        text = text.Trim();
        string keyword = text.ToLowerInvariant();
        if (text.Length == 0 || keyword == "null") return NullSignal.Instance;
        if (keyword == "conflict") return ConflictSignal.Instance;
        if (keyword.StartsWith("color-", StringComparison.Ordinal)) return FluidSignal.From(ColorFluid.ForColor(ResolveColor(keyword.Substring(6), context)));
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)) return IntegerSignal.Get(number);
        return BeltItemSignal.From(context.ResolveShape(text));
    }

    internal static string FormatSignal(ISignal signal)
    {
        if (signal is NullSignal) return "null";
        if (signal is ConflictSignal) return "conflict";
        if (signal is IntegerSignal number) return number.Value.ToString(CultureInfo.InvariantCulture);
        if (signal is BeltItemSignal belt && belt.Value is ShapeItem shape) return shape.Definition.Hash;
        if (signal is FluidSignal fluid && fluid.Value is ColorFluid color) return "color-" + color.Color.Code;
        throw new InvalidOperationException("unsupported-native-signal-value");
    }
}
