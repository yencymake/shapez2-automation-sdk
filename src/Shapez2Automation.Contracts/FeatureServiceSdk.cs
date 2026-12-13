using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Shapez2Automation.Contracts
{
    /// <summary>
    /// Zero-dependency, source-linked Provider SDK built on top of <see cref="FeatureServiceRegistry"/>.
    /// Uses BCL types only so any Shapez 2 Mod can link this file without referencing bridge or JSON assemblies.
    /// </summary>
    internal sealed class FeatureActionDescriptor
    {
        public FeatureActionDescriptor(string id, bool requiresWrite, bool destructive, bool supportsDryRun = false, string summary = null)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("feature-service/action-id-required", nameof(id));
            Id = id;
            RequiresWrite = requiresWrite;
            Destructive = destructive;
            SupportsDryRun = supportsDryRun;
            Summary = summary;
        }

        public string Id { get; }
        public bool RequiresWrite { get; }
        public bool Destructive { get; }
        public bool SupportsDryRun { get; }
        public string Summary { get; }
    }

    internal sealed class FeatureServiceDescriptorBuilder
    {
        private readonly List<FeatureActionDescriptor> actions = new List<FeatureActionDescriptor>();
        private readonly HashSet<string> actionIds = new HashSet<string>(StringComparer.Ordinal);

        public FeatureServiceDescriptorBuilder AddAction(FeatureActionDescriptor action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (actions.Count >= 32) throw new InvalidOperationException("feature-service/too-many-actions");
            if (!actionIds.Add(action.Id)) throw new InvalidOperationException("feature-service/duplicate-action:" + action.Id);
            actions.Add(action);
            return this;
        }

        public string BuildJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\"protocolVersion\":1,\"controlPath\":\"mod-service\",\"actions\":[");
            for (int i = 0; i < actions.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var a = actions[i];
                sb.Append("{\"id\":").Append(FeatureSdkJson.Quote(a.Id));
                sb.Append(",\"requiresWrite\":").Append(a.RequiresWrite ? "true" : "false");
                sb.Append(",\"destructive\":").Append(a.Destructive ? "true" : "false");
                sb.Append(",\"supportsDryRun\":").Append(a.SupportsDryRun ? "true" : "false");
                if (!string.IsNullOrWhiteSpace(a.Summary))
                    sb.Append(",\"summary\":").Append(FeatureSdkJson.Quote(a.Summary));
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }
    }

    /// <summary>Zero-dependency fluent JSON object builder with safe escaping for Mod service payloads.</summary>
    internal sealed class FeatureJsonObject
    {
        private readonly Dictionary<string, string> encodedFields = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<string> orderedKeys = new List<string>();

        public bool IsEmpty => orderedKeys.Count == 0;

        public FeatureJsonObject Set(string key, string value)
            => value == null ? SetNull(key) : SetRawJson(key, FeatureSdkJson.Quote(value));

        public FeatureJsonObject Set(string key, long value)
            => SetRawJson(key, value.ToString(CultureInfo.InvariantCulture));

        public FeatureJsonObject Set(string key, int value)
            => SetRawJson(key, value.ToString(CultureInfo.InvariantCulture));

        public FeatureJsonObject Set(string key, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value), "JSON numbers must be finite.");
            return SetRawJson(key, value.ToString("R", CultureInfo.InvariantCulture));
        }

        public FeatureJsonObject Set(string key, bool value)
            => SetRawJson(key, value ? "true" : "false");

        public FeatureJsonObject SetNull(string key)
            => SetRawJson(key, "null");

        public FeatureJsonObject SetStringArray(string key, IEnumerable<string> values)
        {
            if (values == null) return SetNull(key);
            var sb = new StringBuilder();
            sb.Append('[');
            bool first = true;
            foreach (string item in values)
            {
                if (!first) sb.Append(',');
                sb.Append(FeatureSdkJson.Quote(item));
                first = false;
            }
            sb.Append(']');
            return SetRawJson(key, sb.ToString());
        }

        public FeatureJsonObject SetLongArray(string key, IEnumerable<long> values)
        {
            if (values == null) return SetNull(key);
            var sb = new StringBuilder();
            sb.Append('[');
            bool first = true;
            foreach (long item in values)
            {
                if (!first) sb.Append(',');
                sb.Append(item.ToString(CultureInfo.InvariantCulture));
                first = false;
            }
            sb.Append(']');
            return SetRawJson(key, sb.ToString());
        }

        public FeatureJsonObject SetRawJson(string key, string rawJson)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("JSON field key is required.", nameof(key));
            if (string.IsNullOrWhiteSpace(rawJson)) throw new ArgumentException("JSON raw value is required.", nameof(rawJson));
            if (!encodedFields.ContainsKey(key)) orderedKeys.Add(key);
            encodedFields[key] = rawJson;
            return this;
        }

        public bool ContainsKey(string key) => !string.IsNullOrEmpty(key) && encodedFields.ContainsKey(key);

        internal FeatureJsonObject Clone()
        {
            var copy = new FeatureJsonObject();
            foreach (string key in orderedKeys) copy.SetRawJson(key, encodedFields[key]);
            return copy;
        }

        internal void AppendFieldsInto(StringBuilder sb, bool leadingComma, HashSet<string> excludeKeys = null)
        {
            bool emitted = leadingComma;
            foreach (string key in orderedKeys)
            {
                if (excludeKeys != null && excludeKeys.Contains(key)) continue;
                if (emitted) sb.Append(',');
                sb.Append(FeatureSdkJson.Quote(key)).Append(':').Append(encodedFields[key]);
                emitted = true;
            }
        }

        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append('{');
            AppendFieldsInto(sb, leadingComma: false);
            sb.Append('}');
            return sb.ToString();
        }
    }

    /// <summary>Strongly typed virtual port endpoint descriptor for <see cref="FeatureIoSnapshotBuilder"/>.</summary>
    internal sealed class FeatureIoEndpoint
    {
        public FeatureIoEndpoint(
            string key,
            string medium = null,
            string role = null,
            long? islandId = null,
            long? buildingId = null,
            int? x = null,
            int? y = null,
            int? z = null,
            string readStatus = null,
            FeatureJsonObject extra = null)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Endpoint key is required.", nameof(key));
            Key = key;
            Medium = medium;
            Role = role;
            IslandId = islandId;
            BuildingId = buildingId;
            X = x;
            Y = y;
            Z = z;
            ReadStatus = readStatus;
            Extra = extra;
        }

        public string Key { get; }
        public string Medium { get; }
        public string Role { get; }
        public long? IslandId { get; }
        public long? BuildingId { get; }
        public int? X { get; }
        public int? Y { get; }
        public int? Z { get; }
        public string ReadStatus { get; }
        public FeatureJsonObject Extra { get; }

        public string ToJson()
        {
            var obj = new FeatureJsonObject().Set("key", Key);
            if (!string.IsNullOrWhiteSpace(Medium)) obj.Set("medium", Medium);
            if (!string.IsNullOrWhiteSpace(Role)) obj.Set("role", Role);
            if (IslandId.HasValue) obj.Set("islandId", IslandId.Value);
            if (BuildingId.HasValue) obj.Set("buildingId", BuildingId.Value);
            if (X.HasValue) obj.Set("x", X.Value);
            if (Y.HasValue) obj.Set("y", Y.Value);
            if (Z.HasValue) obj.Set("z", Z.Value);
            if (!string.IsNullOrWhiteSpace(ReadStatus)) obj.Set("readStatus", ReadStatus);
            if (Extra == null || Extra.IsEmpty) return obj.ToJson();

            var sb = new StringBuilder();
            sb.Append('{');
            obj.AppendFieldsInto(sb, leadingComma: false);
            Extra.AppendFieldsInto(sb, leadingComma: true, new HashSet<string>(new[] { "key", "medium", "role", "islandId", "buildingId", "x", "y", "z", "readStatus" }, StringComparer.Ordinal));
            sb.Append('}');
            return sb.ToString();
        }
    }

    /// <summary>Fluent builder for Mod logical I/O snapshot responses.</summary>
    internal sealed class FeatureIoSnapshotBuilder
    {
        private readonly List<FeatureIoEndpoint> endpoints = new List<FeatureIoEndpoint>();

        public FeatureIoSnapshotBuilder AddEndpoint(FeatureIoEndpoint endpoint)
        {
            if (endpoint == null) throw new ArgumentNullException(nameof(endpoint));
            endpoints.Add(endpoint);
            return this;
        }

        public FeatureInvocationResponse Build(bool complete, FeatureJsonObject extra = null)
        {
            var sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < endpoints.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(endpoints[i].ToJson());
            }
            sb.Append(']');
            return FeatureInvocationResponse.IoSnapshot(complete, sb.ToString(), extra);
        }
    }

    internal sealed class FeatureInvocationRequest
    {
        private Dictionary<string, object> fields;

        public string Kind { get; private set; }
        public int ProtocolVersion { get; private set; }
        public int GameProcessId { get; private set; }
        public string BridgeInstanceId { get; private set; }
        public string SavegameInternalUuid { get; private set; }
        public string ExpectedServiceInstanceId { get; private set; }
        public string Action { get; private set; }
        public string OperationId { get; private set; }
        public bool AllowWrite { get; private set; }
        public bool ConfirmAction { get; private set; }
        public long[] IslandIds { get; private set; }
        public string RawJson { get; private set; }

        public bool IsPreflight => string.Equals(Kind, "preflight", StringComparison.Ordinal);

        public bool TryGetString(string key, out string value)
        {
            if (fields != null && key != null && fields.TryGetValue(key, out object raw) && raw is string s)
            {
                value = s;
                return true;
            }
            value = null;
            return false;
        }

        public bool TryGetLong(string key, out long value)
        {
            if (fields != null && key != null && fields.TryGetValue(key, out object raw) && raw is long l)
            {
                value = l;
                return true;
            }
            value = 0;
            return false;
        }

        public bool TryGetBool(string key, out bool value)
        {
            if (fields != null && key != null && fields.TryGetValue(key, out object raw) && raw is bool b)
            {
                value = b;
                return true;
            }
            value = false;
            return false;
        }

        public bool TryGetDouble(string key, out double value)
        {
            if (fields != null && key != null && fields.TryGetValue(key, out object raw))
            {
                if (raw is double d) { value = d; return true; }
                if (raw is long l) { value = l; return true; }
            }
            value = 0d;
            return false;
        }

        public static FeatureInvocationRequest Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("feature-service/empty-request", nameof(json));

            Dictionary<string, object> root = FeatureSdkJson.ParseObject(json);
            long protocolVersion = FeatureSdkJson.GetLong(root, "protocolVersion", 0);
            if (protocolVersion < int.MinValue || protocolVersion > int.MaxValue)
                throw new FormatException("feature-service/invalid-int32:protocolVersion");
            long gameProcessId = FeatureSdkJson.GetLong(root, "gameProcessId", 0);
            if (gameProcessId < int.MinValue || gameProcessId > int.MaxValue)
                throw new FormatException("feature-service/invalid-int32:gameProcessId");

            return new FeatureInvocationRequest
            {
                fields = root,
                RawJson = json,
                Kind = FeatureSdkJson.GetString(root, "kind"),
                ProtocolVersion = (int)protocolVersion,
                GameProcessId = (int)gameProcessId,
                BridgeInstanceId = FeatureSdkJson.GetString(root, "bridgeInstanceId"),
                SavegameInternalUuid = FeatureSdkJson.GetString(root, "savegameInternalUuid"),
                ExpectedServiceInstanceId = FeatureSdkJson.GetString(root, "expectedServiceInstanceId"),
                Action = FeatureSdkJson.GetString(root, "action"),
                OperationId = FeatureSdkJson.GetString(root, "operationId"),
                AllowWrite = FeatureSdkJson.GetBool(root, "allowWrite", false),
                ConfirmAction = FeatureSdkJson.GetBool(root, "confirmAction", false),
                IslandIds = FeatureSdkJson.GetLongArray(root, "islandIds"),
            };
        }
    }

    internal sealed class FeatureInvocationResponse
    {
        private FeatureInvocationResponse(bool ok, string errorCode, string message, string dataJson)
        {
            Ok = ok;
            ErrorCode = errorCode;
            Message = message;
            DataJson = string.IsNullOrWhiteSpace(dataJson) ? "{}" : dataJson;
        }

        public bool Ok { get; }
        public string ErrorCode { get; }
        public string Message { get; }
        public string DataJson { get; }

        public static FeatureInvocationResponse Accepted(string operationId, string state = "pending", string message = null, IReadOnlyDictionary<string, string> extraRawJsonFields = null)
        {
            if (string.IsNullOrWhiteSpace(operationId)) throw new ArgumentException("operationId is required", nameof(operationId));
            if (state != "pending" && state != "succeeded") throw new ArgumentException("accepted state must be pending or succeeded", nameof(state));
            var sb = new StringBuilder();
            sb.Append("{\"accepted\":true,\"operationId\":").Append(FeatureSdkJson.Quote(operationId));
            sb.Append(",\"state\":").Append(FeatureSdkJson.Quote(state));
            AppendExtraFields(sb, extraRawJsonFields);
            sb.Append('}');
            return new FeatureInvocationResponse(true, null, message ?? "accepted", sb.ToString());
        }

        public static FeatureInvocationResponse Accepted(string operationId, string state, string message, FeatureJsonObject extra)
        {
            if (string.IsNullOrWhiteSpace(operationId)) throw new ArgumentException("operationId is required", nameof(operationId));
            string resolvedState = string.IsNullOrWhiteSpace(state) ? "pending" : state;
            if (resolvedState != "pending" && resolvedState != "succeeded") throw new ArgumentException("accepted state must be pending or succeeded", nameof(state));
            var sb = new StringBuilder();
            sb.Append("{\"accepted\":true,\"operationId\":").Append(FeatureSdkJson.Quote(operationId));
            sb.Append(",\"state\":").Append(FeatureSdkJson.Quote(resolvedState));
            extra?.AppendFieldsInto(sb, leadingComma: true, new HashSet<string>(new[] { "accepted", "operationId", "state" }, StringComparer.Ordinal));
            sb.Append('}');
            return new FeatureInvocationResponse(true, null, message ?? "accepted", sb.ToString());
        }

        public static FeatureInvocationResponse OperationStatus(string operationId, string state, string message = null, IReadOnlyDictionary<string, string> extraRawJsonFields = null)
        {
            if (string.IsNullOrWhiteSpace(operationId)) throw new ArgumentException("operationId is required", nameof(operationId));
            var sb = new StringBuilder();
            sb.Append("{\"operationId\":").Append(FeatureSdkJson.Quote(operationId));
            sb.Append(",\"state\":").Append(FeatureSdkJson.Quote(state ?? "unknown"));
            AppendExtraFields(sb, extraRawJsonFields);
            sb.Append('}');
            return new FeatureInvocationResponse(true, null, message ?? "operation status", sb.ToString());
        }

        public static FeatureInvocationResponse OperationStatus(string operationId, string state, string message, FeatureJsonObject extra)
        {
            if (string.IsNullOrWhiteSpace(operationId)) throw new ArgumentException("operationId is required", nameof(operationId));
            var sb = new StringBuilder();
            sb.Append("{\"operationId\":").Append(FeatureSdkJson.Quote(operationId));
            sb.Append(",\"state\":").Append(FeatureSdkJson.Quote(state ?? "unknown"));
            extra?.AppendFieldsInto(sb, leadingComma: true, new HashSet<string>(new[] { "operationId", "state" }, StringComparer.Ordinal));
            sb.Append('}');
            return new FeatureInvocationResponse(true, null, message ?? "operation status", sb.ToString());
        }

        public static FeatureInvocationResponse IoSnapshot(bool complete, string endpointsArrayJson = "[]", IReadOnlyDictionary<string, string> extraRawJsonFields = null)
        {
            var sb = new StringBuilder();
            sb.Append("{\"complete\":").Append(complete ? "true" : "false");
            sb.Append(",\"endpoints\":").Append(string.IsNullOrWhiteSpace(endpointsArrayJson) ? "[]" : endpointsArrayJson);
            AppendExtraFields(sb, extraRawJsonFields);
            sb.Append('}');
            return new FeatureInvocationResponse(true, null, "io snapshot", sb.ToString());
        }

        public static FeatureInvocationResponse IoSnapshot(bool complete, string endpointsArrayJson, FeatureJsonObject extra)
        {
            var sb = new StringBuilder();
            sb.Append("{\"complete\":").Append(complete ? "true" : "false");
            sb.Append(",\"endpoints\":").Append(string.IsNullOrWhiteSpace(endpointsArrayJson) ? "[]" : endpointsArrayJson);
            extra?.AppendFieldsInto(sb, leadingComma: true, new HashSet<string>(new[] { "complete", "endpoints" }, StringComparer.Ordinal));
            sb.Append('}');
            return new FeatureInvocationResponse(true, null, "io snapshot", sb.ToString());
        }

        public static FeatureInvocationResponse OkData(string dataJson, string message = "ok")
            => new FeatureInvocationResponse(true, null, message, dataJson);

        public static FeatureInvocationResponse OkData(FeatureJsonObject data, string message = "ok")
            => new FeatureInvocationResponse(true, null, message, data == null ? "{}" : data.ToJson());

        public static FeatureInvocationResponse Rejected(string errorCode, string message, string nextAction, IReadOnlyDictionary<string, string> extraRawJsonFields = null)
        {
            var sb = new StringBuilder();
            sb.Append("{\"nextAction\":").Append(FeatureSdkJson.Quote(nextAction ?? "Inspect the owning Mod rejection before retrying."));
            AppendExtraFields(sb, extraRawJsonFields);
            sb.Append('}');
            return new FeatureInvocationResponse(
                false,
                string.IsNullOrWhiteSpace(errorCode) ? "service/rejected" : errorCode,
                string.IsNullOrWhiteSpace(message) ? "Owning Mod rejected the request." : message,
                sb.ToString());
        }

        public static FeatureInvocationResponse Rejected(string errorCode, string message, string nextAction, FeatureJsonObject extra)
        {
            var sb = new StringBuilder();
            sb.Append("{\"nextAction\":").Append(FeatureSdkJson.Quote(nextAction ?? "Inspect the owning Mod rejection before retrying."));
            extra?.AppendFieldsInto(sb, leadingComma: true, new HashSet<string>(new[] { "nextAction" }, StringComparer.Ordinal));
            sb.Append('}');
            return new FeatureInvocationResponse(
                false,
                string.IsNullOrWhiteSpace(errorCode) ? "service/rejected" : errorCode,
                string.IsNullOrWhiteSpace(message) ? "Owning Mod rejected the request." : message,
                sb.ToString());
        }

        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\"ok\":").Append(Ok ? "true" : "false");
            if (!Ok && !string.IsNullOrWhiteSpace(ErrorCode))
                sb.Append(",\"errorCode\":").Append(FeatureSdkJson.Quote(ErrorCode));
            if (!string.IsNullOrWhiteSpace(Message))
                sb.Append(",\"message\":").Append(FeatureSdkJson.Quote(Message));
            sb.Append(",\"data\":").Append(DataJson).Append('}');
            return sb.ToString();
        }

        private static void AppendExtraFields(StringBuilder sb, IReadOnlyDictionary<string, string> extra)
        {
            if (extra == null) return;
            foreach (var pair in extra)
                sb.Append(',').Append(FeatureSdkJson.Quote(pair.Key)).Append(':').Append(pair.Value);
        }
    }

    /// <summary>
    /// Declarative host for a Mod-owned feature service: validates descriptors, enforces bounded per-operationId idempotency,
    /// routes <c>action</c> / <c>preflight</c> / <c>operation-status</c> / <c>io-snapshot</c>, and registers cleanly.
    /// </summary>
    internal sealed class FeatureServiceHost
    {
        private sealed class ActionEntry
        {
            public FeatureActionDescriptor Descriptor;
            public Func<FeatureInvocationRequest, FeatureInvocationResponse> Execute;
            public Func<FeatureInvocationRequest, FeatureInvocationResponse> Preflight;
        }

        private sealed class RecordedOperation
        {
            public string Action;
            public string TargetKey;
            public string SaveUuid;
            public string State;
            public string StatusMessage;
            public string ErrorCode;
            public FeatureJsonObject StatusExtra;
            public FeatureInvocationResponse InitialResponse;
        }

        private readonly string serviceId;
        private readonly int maxTrackedOperations;
        private readonly FeatureServiceDescriptorBuilder descriptorBuilder = new FeatureServiceDescriptorBuilder();
        private readonly Dictionary<string, ActionEntry> actions = new Dictionary<string, ActionEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, RecordedOperation> operations = new Dictionary<string, RecordedOperation>(StringComparer.Ordinal);
        private readonly Queue<string> operationOrder = new Queue<string>();
        private readonly object gate = new object();
        private Func<FeatureInvocationRequest, FeatureInvocationResponse> statusHandler;
        private Func<FeatureInvocationRequest, FeatureInvocationResponse> ioSnapshotHandler;

        private FeatureServiceHost(string serviceId, int maxTrackedOperations)
        {
            if (string.IsNullOrWhiteSpace(serviceId)) throw new ArgumentException("feature-service/invalid-id", nameof(serviceId));
            if (maxTrackedOperations < 1) throw new ArgumentOutOfRangeException(nameof(maxTrackedOperations), "maxTrackedOperations must be at least 1.");
            this.serviceId = serviceId;
            this.maxTrackedOperations = maxTrackedOperations;
        }

        public static FeatureServiceHost Create(string serviceId, int maxTrackedOperations = 512)
            => new FeatureServiceHost(serviceId, maxTrackedOperations);

        public FeatureServiceHost AddAction(
            string actionId,
            bool requiresWrite,
            bool destructive,
            Func<FeatureInvocationRequest, FeatureInvocationResponse> execute,
            Func<FeatureInvocationRequest, FeatureInvocationResponse> preflight = null,
            string summary = null)
        {
            if (execute == null) throw new ArgumentNullException(nameof(execute));
            var descriptor = new FeatureActionDescriptor(actionId, requiresWrite, destructive, preflight != null, summary);
            descriptorBuilder.AddAction(descriptor);
            actions[actionId] = new ActionEntry { Descriptor = descriptor, Execute = execute, Preflight = preflight };
            return this;
        }

        public FeatureServiceHost OnOperationStatus(Func<FeatureInvocationRequest, FeatureInvocationResponse> handler)
        {
            statusHandler = handler ?? throw new ArgumentNullException(nameof(handler));
            return this;
        }

        /// <summary>Bind <c>operation-status</c> queries to the host's built-in bounded operation ledger.</summary>
        public FeatureServiceHost UseBuiltInOperationStatus()
        {
            statusHandler = HandleBuiltInOperationStatus;
            return this;
        }

        public FeatureServiceHost OnIoSnapshot(Func<FeatureInvocationRequest, FeatureInvocationResponse> handler)
        {
            ioSnapshotHandler = handler ?? throw new ArgumentNullException(nameof(handler));
            return this;
        }

        public void MarkOperationSucceeded(string operationId, string message = "succeeded", FeatureJsonObject extra = null)
        {
            if (string.IsNullOrWhiteSpace(operationId)) throw new ArgumentException("operationId is required", nameof(operationId));
            lock (gate)
            {
                if (!operations.TryGetValue(operationId, out var existing))
                    throw new InvalidOperationException("feature-service/operation-not-found:" + operationId);
                existing.State = "succeeded";
                existing.StatusMessage = string.IsNullOrWhiteSpace(message) ? "succeeded" : message;
                existing.ErrorCode = null;
                existing.StatusExtra = extra == null ? null : extra.Clone();
            }
        }

        public void MarkOperationFailed(string operationId, string errorCode, string message, FeatureJsonObject extra = null)
        {
            if (string.IsNullOrWhiteSpace(operationId)) throw new ArgumentException("operationId is required", nameof(operationId));
            lock (gate)
            {
                if (!operations.TryGetValue(operationId, out var existing))
                    throw new InvalidOperationException("feature-service/operation-not-found:" + operationId);
                existing.State = "failed";
                existing.ErrorCode = string.IsNullOrWhiteSpace(errorCode) ? "service/rejected" : errorCode;
                existing.StatusMessage = string.IsNullOrWhiteSpace(message) ? "operation failed" : message;
                existing.StatusExtra = extra == null ? null : extra.Clone();
            }
        }

        public string BuildDescriptorJson() => descriptorBuilder.BuildJson();

        public IDisposable Register() => FeatureServiceRegistry.Register(serviceId, BuildDescriptorJson(), HandleRequestJson);

        public string HandleRequestJson(string requestJson)
        {
            FeatureInvocationRequest request = FeatureInvocationRequest.Parse(requestJson);
            switch (request.Kind)
            {
                case "preflight":
                    if (!actions.TryGetValue(request.Action ?? string.Empty, out var preflightEntry) || preflightEntry.Preflight == null)
                        return FeatureInvocationResponse.Rejected("service/preflight-unsupported", "Action does not implement preflight.", "Dispatch without dryRun or implement a preflight handler.").ToJson();
                    return preflightEntry.Preflight(request).ToJson();

                case "action":
                    return HandleIdempotentAction(request).ToJson();

                case "operation-status":
                    if (statusHandler == null)
                        return FeatureInvocationResponse.Rejected("service/status-unsupported", "Service does not expose operation status.", "Register OnOperationStatus on the owning Mod service.").ToJson();
                    return statusHandler(request).ToJson();

                case "io-snapshot":
                    if (ioSnapshotHandler == null)
                        return FeatureInvocationResponse.Rejected("service/io-unsupported", "Service does not expose logical I/O snapshots.", "Register OnIoSnapshot on the owning Mod service.").ToJson();
                    return ioSnapshotHandler(request).ToJson();

                default:
                    return FeatureInvocationResponse.Rejected("service/unknown-kind", "Unsupported invocation kind: " + request.Kind, "Use a supported feature service command.").ToJson();
            }
        }

        private FeatureInvocationResponse HandleBuiltInOperationStatus(FeatureInvocationRequest request)
        {
            string opId = request.OperationId ?? string.Empty;
            if (opId.Length == 0)
            {
                return FeatureInvocationResponse.Rejected(
                    "service/operation-id-required",
                    "The original operation ID is required.",
                    "Supply the operationId returned by feature-action.");
            }

            RecordedOperation snapshot;
            lock (gate)
            {
                if (!operations.TryGetValue(opId, out snapshot))
                {
                    return FeatureInvocationResponse.Rejected(
                        "service/operation-not-found",
                        "Operation ID was not found in host ledger: " + opId,
                        "Verify the operationId or inspect Mod logs if the bounded ledger evicted old entries.");
                }
            }

            if (!string.Equals(snapshot.SaveUuid ?? string.Empty, request.SavegameInternalUuid ?? string.Empty, StringComparison.Ordinal))
            {
                return FeatureInvocationResponse.Rejected(
                    "service/savegame-mismatch",
                    "Operation ID belongs to a different savegame.",
                    "Do not resume or query operations across savegames.");
            }

            FeatureJsonObject extra = snapshot.StatusExtra == null ? new FeatureJsonObject() : snapshot.StatusExtra.Clone();
            if (!string.IsNullOrWhiteSpace(snapshot.ErrorCode) && !extra.ContainsKey("errorCode"))
                extra.Set("errorCode", snapshot.ErrorCode);
            return FeatureInvocationResponse.OperationStatus(opId, snapshot.State, snapshot.StatusMessage, extra);
        }

        private FeatureInvocationResponse HandleIdempotentAction(FeatureInvocationRequest request)
        {
            if (!actions.TryGetValue(request.Action ?? string.Empty, out var entry))
                return FeatureInvocationResponse.Rejected("service/action-unsupported", "Action is not registered: " + request.Action, "Refresh feature-services.");

            string opId = request.OperationId ?? string.Empty;
            string targetKey = string.Join(",", (request.IslandIds ?? Array.Empty<long>()).Select(id => id.ToString(CultureInfo.InvariantCulture)));
            if (opId.Length > 0)
            {
                lock (gate)
                {
                    if (operations.TryGetValue(opId, out var existing))
                    {
                        if (existing.Action == request.Action &&
                            existing.TargetKey == targetKey &&
                            string.Equals(existing.SaveUuid ?? string.Empty, request.SavegameInternalUuid ?? string.Empty, StringComparison.Ordinal))
                        {
                            return existing.InitialResponse;
                        }
                        return FeatureInvocationResponse.Rejected(
                            "service/operation-id-conflict",
                            "Operation ID was already used for a different action, target, or savegame.",
                            "Generate a new command ID or query operation-status for the original operation.");
                    }
                }
            }

            FeatureInvocationResponse response;
            try
            {
                response = entry.Execute(request);
            }
            catch
            {
                if (opId.Length > 0)
                {
                    lock (gate)
                    {
                        RecordOperationLocked(opId, new RecordedOperation
                        {
                            Action = request.Action,
                            TargetKey = targetKey,
                            SaveUuid = request.SavegameInternalUuid,
                            State = "unknown",
                            ErrorCode = "service/invocation-outcome-unknown",
                            StatusMessage = "Previous action execution threw an unhandled exception; inspect state before retrying.",
                            InitialResponse = FeatureInvocationResponse.Rejected(
                                "service/invocation-outcome-unknown",
                                "Previous action execution threw an unhandled exception; inspect state before retrying.",
                                "Query operation-status for this operationId before any retry."),
                        });
                    }
                }
                throw;
            }

            if (opId.Length > 0 && response.Ok)
            {
                string initialState = ExtractInitialState(response.DataJson);
                lock (gate)
                {
                    RecordOperationLocked(opId, new RecordedOperation
                    {
                        Action = request.Action,
                        TargetKey = targetKey,
                        SaveUuid = request.SavegameInternalUuid,
                        State = initialState,
                        StatusMessage = response.Message ?? initialState,
                        InitialResponse = response,
                    });
                }
            }
            return response;
        }

        private void RecordOperationLocked(string opId, RecordedOperation entry)
        {
            if (!operations.ContainsKey(opId))
            {
                while (operations.Count >= maxTrackedOperations && operationOrder.Count > 0)
                {
                    string oldest = operationOrder.Dequeue();
                    operations.Remove(oldest);
                }
                operationOrder.Enqueue(opId);
            }
            operations[opId] = entry;
        }

        private static string ExtractInitialState(string dataJson)
        {
            try
            {
                Dictionary<string, object> parsed = FeatureSdkJson.ParseObject(dataJson);
                string state = FeatureSdkJson.GetString(parsed, "state");
                return string.IsNullOrWhiteSpace(state) ? "pending" : state;
            }
            catch
            {
                return "pending";
            }
        }
    }

    internal static class FeatureSdkJson
    {
        public static string Quote(string value)
        {
            if (value == null) return "null";
            var sb = new StringBuilder(value.Length + 2);
            sb.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static string GetString(Dictionary<string, object> obj, string key)
        {
            if (!obj.TryGetValue(key, out object v) || v == null) return string.Empty;
            if (!(v is string s))
                throw new FormatException("feature-service/invalid-string:" + key);
            return s;
        }

        public static long GetLong(Dictionary<string, object> obj, string key, long fallback)
        {
            if (!obj.TryGetValue(key, out object v) || v == null) return fallback;
            if (!(v is long l))
                throw new FormatException("feature-service/invalid-long:" + key);
            return l;
        }

        public static bool GetBool(Dictionary<string, object> obj, string key, bool fallback)
        {
            if (!obj.TryGetValue(key, out object v) || v == null) return fallback;
            if (!(v is bool b))
                throw new FormatException("feature-service/invalid-bool:" + key);
            return b;
        }

        public static long[] GetLongArray(Dictionary<string, object> obj, string key)
        {
            if (!obj.TryGetValue(key, out object v) || v == null) return Array.Empty<long>();
            if (!(v is List<object> list))
                throw new FormatException("feature-service/invalid-long-array:" + key);
            var result = new List<long>(list.Count);
            foreach (object item in list)
            {
                if (!(item is long l))
                    throw new FormatException("feature-service/invalid-long-array-element:" + key);
                result.Add(l);
            }
            return result.ToArray();
        }

        public static Dictionary<string, object> ParseObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new FormatException("Expected JSON object.");
            int index = 0;
            SkipWs(json, ref index);
            object value = ParseValue(json, ref index);
            if (!(value is Dictionary<string, object> obj))
                throw new FormatException("Expected JSON object.");
            SkipWs(json, ref index);
            if (index != json.Length)
                throw new FormatException("Unexpected trailing JSON content at index " + index);
            return obj;
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON.");
            char c = s[i];
            if (c == '{') return ParseObj(s, ref i);
            if (c == '[') return ParseArr(s, ref i);
            if (c == '"') return ParseStr(s, ref i);
            if (c == 't') { Expect(s, ref i, "true"); return true; }
            if (c == 'f') { Expect(s, ref i, "false"); return false; }
            if (c == 'n') { Expect(s, ref i, "null"); return null; }
            if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber(s, ref i);
            throw new FormatException("Unexpected JSON token at index " + i);
        }

        private static Dictionary<string, object> ParseObj(string s, ref int i)
        {
            i++; // '{'
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return result; }
            while (true)
            {
                SkipWs(s, ref i);
                string key = ParseStr(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("Expected ':' in JSON object.");
                i++;
                result[key] = ParseValue(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length) throw new FormatException("Unterminated JSON object.");
                if (s[i] == '}') { i++; return result; }
                if (s[i] != ',') throw new FormatException("Expected ',' or '}' in JSON object.");
                i++;
            }
        }

        private static List<object> ParseArr(string s, ref int i)
        {
            i++; // '['
            var result = new List<object>();
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return result; }
            while (true)
            {
                result.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i >= s.Length) throw new FormatException("Unterminated JSON array.");
                if (s[i] == ']') { i++; return result; }
                if (s[i] != ',') throw new FormatException("Expected ',' or ']' in JSON array.");
                i++;
            }
        }

        private static string ParseStr(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') throw new FormatException("Expected '\"'.");
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (i >= s.Length) throw new FormatException("Incomplete escape.");
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw new FormatException("Incomplete unicode escape.");
                            sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            i += 4;
                            break;
                        default: throw new FormatException("Unknown escape: \\" + e);
                    }
                }
                else sb.Append(c);
            }
            throw new FormatException("Unterminated JSON string.");
        }

        private static object ParseNumber(string s, ref int i)
        {
            int start = i;
            if (s[i] == '-') i++;
            int intStart = i;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            if (i == intStart)
                throw new FormatException("Invalid JSON number.");
            bool isFloat = false;
            if (i < s.Length && s[i] == '.')
            {
                isFloat = true;
                i++;
                int fracStart = i;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
                if (i == fracStart)
                    throw new FormatException("Invalid JSON number.");
            }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                isFloat = true;
                i++;
                if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
                int expStart = i;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
                if (i == expStart)
                    throw new FormatException("Invalid JSON number.");
            }
            string token = s.Substring(start, i - start);
            if (isFloat)
            {
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ||
                    double.IsNaN(d) || double.IsInfinity(d))
                    throw new FormatException("Invalid JSON number: " + token);
                return d;
            }
            if (!long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
                throw new FormatException("Invalid JSON number: " + token);
            return l;
        }

        private static void Expect(string s, ref int i, string literal)
        {
            if (i + literal.Length > s.Length || string.CompareOrdinal(s, i, literal, 0, literal.Length) != 0)
                throw new FormatException("Expected " + literal);
            i += literal.Length;
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }
    }
}
