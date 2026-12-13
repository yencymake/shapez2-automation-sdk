using System;
using System.Collections.Generic;
using System.Linq;

namespace Shapez2Automation.Contracts
{
    // Linked source: the AppDomain boundary contains BCL objects only, so optional
    // Mods do not need a bridge DLL reference or another installed dependency.
    internal static class FeatureServiceRegistry
    {
        private const string Slot = "Shapez2Automation.FeatureServices.v1";

        private static Dictionary<string, Dictionary<string, object>> Services()
        {
            lock (AppDomain.CurrentDomain) {
                object value = AppDomain.CurrentDomain.GetData(Slot);
                if (value == null) {
                    value = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
                    AppDomain.CurrentDomain.SetData(Slot, value);
                }
                return value as Dictionary<string, Dictionary<string, object>> ??
                    throw new InvalidOperationException("feature-service/registry-version-conflict");
            }
        }

        public static IDisposable Register(string id, string descriptorJson, Func<string, string> invoke)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 100 || id.Any(c => !(char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_')))
                throw new ArgumentException("feature-service/invalid-id");
            if (string.IsNullOrWhiteSpace(descriptorJson)) throw new ArgumentException("feature-service/descriptor-required");
            if (invoke == null) throw new ArgumentNullException(nameof(invoke));
            var entry = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["id"] = id, ["descriptor"] = descriptorJson, ["invoke"] = invoke,
                ["instanceId"] = Guid.NewGuid().ToString("N"), ["protocolVersion"] = 1,
                ["assembly"] = invoke.Method.Module.Assembly.GetName().Name,
                ["moduleVersionId"] = invoke.Method.Module.ModuleVersionId.ToString("D")
            };
            var services = Services();
            lock (services) {
                if (services.ContainsKey(id)) throw new InvalidOperationException("feature-service/already-registered:" + id);
                services.Add(id, entry);
            }
            return new Registration(services, id, entry);
        }

        public static IReadOnlyList<Service> Snapshot()
        {
            var services = Services();
            lock (services) return services.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new Service(pair.Value)).ToArray();
        }

        public static Service Resolve(string id)
        {
            var services = Services();
            lock (services) {
                if (!services.TryGetValue(id ?? "", out var entry)) throw new InvalidOperationException("feature-service/not-found:" + id);
                return new Service(entry);
            }
        }

        public sealed class Service
        {
            private readonly Dictionary<string, object> entry;
            internal Service(Dictionary<string, object> entry) { this.entry = entry; }
            public string Id => (string)entry["id"];
            public string InstanceId => (string)entry["instanceId"];
            public string Assembly => (string)entry["assembly"];
            public string ModuleVersionId => (string)entry["moduleVersionId"];
            public string DescriptorJson => (string)entry["descriptor"];
            public string Invoke(string requestJson)
            {
                var services = Services();
                lock (services) {
                    if (!services.TryGetValue(Id, out var current) || !ReferenceEquals(current, entry))
                        throw new InvalidOperationException("feature-service/registration-replaced");
                }
                return ((Func<string, string>)entry["invoke"])(requestJson);
            }
        }

        private sealed class Registration : IDisposable
        {
            private readonly Dictionary<string, Dictionary<string, object>> services;
            private readonly string id;
            private readonly Dictionary<string, object> entry;
            internal Registration(Dictionary<string, Dictionary<string, object>> services, string id, Dictionary<string, object> entry)
            { this.services = services; this.id = id; this.entry = entry; }
            public void Dispose()
            {
                lock (services) if (services.TryGetValue(id, out var current) && ReferenceEquals(current, entry)) services.Remove(id);
            }
        }
    }
}
