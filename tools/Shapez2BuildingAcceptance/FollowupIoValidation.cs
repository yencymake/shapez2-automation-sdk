using Newtonsoft.Json.Linq;

internal static class FollowupIoValidation
{
    private const string ConfirmedPrefix = "confirmed-";
    private const string NoSignalWitness = "null-signal-or-not-emitted; no-emission-witness";

    internal static JObject Validate(
        JObject islandBatch,
        JObject io,
        IReadOnlyDictionary<string, string> definitions,
        Action<bool, string> check)
    {
        void Check(bool condition, string message)
        {
            check(condition, message);
            if (!condition) throw new InvalidDataException(message);
        }

        JArray items = islandBatch["items"] as JArray;
        JArray buildings = io["buildings"] as JArray;
        JArray endpoints = io["endpoints"] as JArray;
        Check(items != null, "island batch response contains items");
        Check(buildings != null, "building I/O response contains buildings");
        Check(endpoints != null, "building I/O response contains endpoints");
        Check(items!.Count == 2, "native island batch contains exactly two fixture platforms");
        Check(buildings!.Count == 16, "flat native I/O response contains 16 building rows");
        Check(endpoints!.Count == 34, "flat native I/O response contains 34 endpoints");

        Check(io["endpointReadComplete"]?.Type == JTokenType.Boolean && (bool)io["endpointReadComplete"],
            "native endpoint reads are complete");
        Check(io["geometryComplete"]?.Type == JTokenType.Boolean && (bool)io["geometryComplete"],
            "native connector geometry is complete");
        Check(io["topologyComplete"]?.Type == JTokenType.Boolean && io["valueReadComplete"]?.Type == JTokenType.Boolean,
            "topology and value completeness remain separately reported");
        Check(io["topologyScope"]?.Type == JTokenType.String && io["completeScope"]?.Type == JTokenType.String,
            "incomplete topology/value reports retain native scope explanations");

        string[] localHashes = new string[items.Count];
        var islandSummaries = new JArray();
        string[] baseDefinitions = { "SandboxItemProducerDefaultInternalVariant", "BeltDefaultForwardInternalVariant", "TrashDefaultInternalVariant" };
        string[] equipmentDefinitions = { "RotatorOneQuadInternalVariant", "Splitter1To2LInternalVariant", "Merger2To1LInternalVariant" };

        for (int index = 0; index < items.Count; index++) {
            JObject item = items[index] as JObject ?? throw new InvalidDataException("island batch item is not an object");
            JObject island = item["island"] as JObject ?? throw new InvalidDataException("island batch item has no island identity");
            JToken islandId = island["id"] ?? throw new InvalidDataException("island batch item has no island ID");
            string platformDefinition = (string)island["definition"];
            Check(platformDefinition == "Foundation_1x1", "fixture island is the registered Foundation_1x1 platform");
            localHashes[index] = (string)item["localLayoutSha256"];
            Check(!string.IsNullOrWhiteSpace(localHashes[index]), "fixture island has a native local layout hash");

            JObject[] islandBuildings = buildings.OfType<JObject>()
                .Where(row => JToken.DeepEquals(row["islandId"], islandId)).ToArray();
            JObject[] islandEndpoints = endpoints.OfType<JObject>()
                .Where(row => JToken.DeepEquals(row["islandId"], islandId)).ToArray();
            Check(islandBuildings.Length == 8, "each platform has exactly eight native building rows");

            foreach (string required in baseDefinitions) {
                Check(islandBuildings.Count(row => (string)row["definition"] == required) == 1,
                    required + " occurs exactly once on each platform");
            }
            JObject[] baseRows = islandBuildings.Where(row => baseDefinitions.Contains((string)row["definition"], StringComparer.Ordinal)).ToArray();
            uint[] baseBuildingIds = baseRows.Select(row => (uint)row["buildingId"]).ToArray();
            Check(islandEndpoints.Count(row => (string)row["medium"] == "item" && baseBuildingIds.Contains((uint)row["buildingId"])) == 7,
                "producer/belt/Trash fixture has exactly seven native item endpoints per platform");

            foreach (string required in equipmentDefinitions) {
                JObject[] rows = islandBuildings.Where(row => (string)row["definition"] == required).ToArray();
                Check(rows.Length == 1, required + " occurs exactly once on each platform");
                JObject[] rowsForBuilding = islandEndpoints.Where(row => (string)row["medium"] == "item" &&
                    JToken.DeepEquals(row["buildingId"], rows[0]["buildingId"])).ToArray();
                Check(rowsForBuilding.Length > 0 && rowsForBuilding.All(IsConfirmed),
                    required + " native item connector mapping is confirmed");
            }

            JObject[] mediumSummaries = new JObject[2];
            string[] mediumKeys = { "fluid", "signal" };
            string[] media = { "fluid", "signal" };
            for (int mediumIndex = 0; mediumIndex < mediumKeys.Length; mediumIndex++) {
                string definition = definitions[mediumKeys[mediumIndex]];
                string medium = media[mediumIndex];
                JObject[] rows = islandBuildings.Where(row => (string)row["definition"] == definition).ToArray();
                Check(rows.Length == 1, definition + " occurs exactly once on each platform");
                JObject[] mediumEndpoints = islandEndpoints.Where(row => (string)row["medium"] == medium &&
                    JToken.DeepEquals(row["buildingId"], rows[0]["buildingId"])).ToArray();
                Check(mediumEndpoints.Length > 0 && mediumEndpoints.All(row => IsConfirmed(row) &&
                    row["globalPivot"] is JObject && row["islandPivot"] is JObject),
                    medium + " native connector reference and physical pivots are confirmed");

                if (medium == "signal") {
                    foreach (JObject endpoint in mediumEndpoints) {
                        bool signalAvailable = (bool?)endpoint["signalValueAvailable"] == true;
                        bool hasNoEmissionWitness = (string)endpoint["valueReadStatus"] == NoSignalWitness;
                        Check(!(signalAvailable && hasNoEmissionWitness),
                            "signal availability cannot contradict the native no-emission witness");
                        if (!signalAvailable && hasNoEmissionWitness) {
                            Check(endpoint["signalValue"] == null,
                                "unavailable native signal is not fabricated as numeric zero");
                        }
                    }
                }
                mediumSummaries[mediumIndex] = new JObject {
                    ["medium"] = medium,
                    ["definition"] = definition,
                    ["endpointCount"] = mediumEndpoints.Length,
                    ["endpoints"] = new JArray(mediumEndpoints.Select(EndpointSummary))
                };
            }

            islandSummaries.Add(new JObject {
                ["islandId"] = islandId.DeepClone(),
                ["platformDefinition"] = platformDefinition,
                ["rotation"] = island["rotation"]?.DeepClone(),
                ["localLayoutSha256"] = localHashes[index],
                ["buildingCount"] = islandBuildings.Length,
                ["endpointCount"] = islandEndpoints.Length,
                ["fluidAndSignal"] = new JArray(mediumSummaries)
            });
        }

        Check(localHashes.Distinct(StringComparer.Ordinal).Count() == 1,
            "native local layout hashes are identical across zero and clockwise platform rotations");
        Check(items.Select(item => (string)item["island"]?["rotation"]).Distinct(StringComparer.Ordinal).Count() == 2,
            "native fixture includes two distinct platform rotations");

        return new JObject {
            ["complete"] = io["complete"]?.DeepClone(),
            ["endpointReadComplete"] = io["endpointReadComplete"].DeepClone(),
            ["geometryComplete"] = io["geometryComplete"].DeepClone(),
            ["topologyComplete"] = io["topologyComplete"].DeepClone(),
            ["valueReadComplete"] = io["valueReadComplete"].DeepClone(),
            ["topologyScope"] = io["topologyScope"]?.DeepClone(),
            ["completeScope"] = io["completeScope"]?.DeepClone(),
            ["buildingCount"] = buildings.Count,
            ["endpointCount"] = endpoints.Count,
            ["islands"] = islandSummaries
        };
    }

    private static bool IsConfirmed(JObject endpoint)
        => ((string)endpoint["connectorMappingStatus"] ?? string.Empty).StartsWith(ConfirmedPrefix, StringComparison.Ordinal);

    private static JObject EndpointSummary(JObject endpoint)
        => new() {
            ["buildingId"] = endpoint["buildingId"]?.DeepClone(),
            ["medium"] = endpoint["medium"]?.DeepClone(),
            ["role"] = endpoint["role"]?.DeepClone(),
            ["connectorMappingStatus"] = endpoint["connectorMappingStatus"]?.DeepClone(),
            ["globalPivot"] = endpoint["globalPivot"]?.DeepClone(),
            ["islandPivot"] = endpoint["islandPivot"]?.DeepClone(),
            ["valueReadStatus"] = endpoint["valueReadStatus"]?.DeepClone(),
            ["signalValueAvailable"] = endpoint["signalValueAvailable"]?.DeepClone(),
            ["signalValue"] = endpoint["signalValue"]?.DeepClone(),
            ["connectionReadStatus"] = endpoint["connectionReadStatus"]?.DeepClone(),
            ["connectedEndpointKeys"] = endpoint["connectedEndpointKeys"]?.DeepClone()
        };
}
