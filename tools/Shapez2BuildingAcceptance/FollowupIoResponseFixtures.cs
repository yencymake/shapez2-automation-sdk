using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

// Replays the actual public response bodies captured by combined-live-02. This
// checks the same projection logic as the live probe; it is not a new game run.
internal static class FollowupIoResponseFixtures
{
    internal static int Verify(string captureDirectory, string outputDirectory)
    {
        captureDirectory = Path.GetFullPath(captureDirectory);
        outputDirectory = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(outputDirectory) || File.Exists(outputDirectory))
            throw new IOException("response fixture output path must be fresh: " + outputDirectory);
        Directory.CreateDirectory(outputDirectory);

        string commands = Path.Combine(captureDirectory, "followup-native-commands");
        string batchPath = Path.Combine(commands, "0023.response.json");
        string ioPath = Path.Combine(commands, "0025.response.json");
        string proofPath = Path.Combine(captureDirectory, "followup-live-proof.json");
        string batchBytesHash = Sha256(batchPath), ioBytesHash = Sha256(ioPath), sourceProofHash = Sha256(proofPath);
        JObject batchResponse = JObject.Parse(File.ReadAllText(batchPath));
        JObject ioResponse = JObject.Parse(File.ReadAllText(ioPath));
        JObject sourceProof = JObject.Parse(File.ReadAllText(proofPath));
        if ((string)batchResponse["op"] != "island_batch_snapshot" || (bool?)batchResponse["ok"] != true)
            throw new InvalidDataException("captured 0023 response is not a successful island_batch_snapshot");
        if ((string)ioResponse["op"] != "building_io_snapshot" || (bool?)ioResponse["ok"] != true)
            throw new InvalidDataException("captured 0025 response is not a successful building_io_snapshot");
        JObject batch = (JObject)batchResponse["data"];
        JObject io = (JObject)ioResponse["data"];
        var definitions = sourceProof["nativeDefinitions"]?.Children<JProperty>()
            .ToDictionary(property => property.Name, property => (string)property.Value, StringComparer.Ordinal)
            ?? throw new InvalidDataException("captured live proof has no native definition map");

        var checks = new JArray();
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            checks.Add(message);
        }
        JObject positive = FollowupIoValidation.Validate(batch, io, definitions, Check);
        var negativeCases = new JArray();
        void MustReject(string name, JObject testBatch, JObject testIo)
        {
            string reason;
            try {
                FollowupIoValidation.Validate(testBatch, testIo, definitions, (condition, message) => {
                    if (!condition) throw new InvalidDataException(message);
                });
                throw new InvalidOperationException("invalid captured-response mutation was accepted: " + name);
            } catch (InvalidDataException error) { reason = error.Message; }
            negativeCases.Add(new JObject { ["case"] = name, ["rejected"] = true, ["reason"] = reason });
            checks.Add("rejects malformed response: " + name);
        }

        JObject missingBuildings = (JObject)io.DeepClone(); missingBuildings.Remove("buildings");
        MustReject("missing-buildings-array", (JObject)batch.DeepClone(), missingBuildings);
        JObject missingEndpoints = (JObject)io.DeepClone(); missingEndpoints.Remove("endpoints");
        MustReject("missing-endpoints-array", (JObject)batch.DeepClone(), missingEndpoints);

        JObject missingDevice = (JObject)io.DeepClone();
        JArray missingDeviceRows = (JArray)missingDevice["buildings"];
        JObject device = missingDeviceRows.OfType<JObject>().First(row => (string)row["definition"] == "RotatorOneQuadInternalVariant");
        missingDeviceRows.Remove(device);
        MustReject("missing-required-rotator-building", (JObject)batch.DeepClone(), missingDevice);

        JObject missingEndpoint = (JObject)io.DeepClone();
        JArray missingEndpointRows = (JArray)missingEndpoint["endpoints"];
        JObject sourceBuilding = ((JArray)missingEndpoint["buildings"]).OfType<JObject>()
            .First(row => (string)row["definition"] == "SandboxItemProducerDefaultInternalVariant");
        JObject producerEndpoint = missingEndpointRows.OfType<JObject>().First(row => (string)row["medium"] == "item" &&
            JToken.DeepEquals(row["buildingId"], sourceBuilding["buildingId"]));
        missingEndpointRows.Remove(producerEndpoint);
        MustReject("missing-required-producer-endpoint", (JObject)batch.DeepClone(), missingEndpoint);

        JObject unconfirmed = (JObject)io.DeepClone();
        JArray unconfirmedBuildings = (JArray)unconfirmed["buildings"];
        JObject splitter = unconfirmedBuildings.OfType<JObject>().First(row => (string)row["definition"] == "Splitter1To2LInternalVariant");
        JObject splitterEndpoint = ((JArray)unconfirmed["endpoints"]).OfType<JObject>().First(row => (string)row["medium"] == "item" &&
            JToken.DeepEquals(row["buildingId"], splitter["buildingId"]));
        splitterEndpoint["connectorMappingStatus"] = "unconfirmed-fixture-mutation";
        MustReject("unconfirmed-native-equipment-mapping", (JObject)batch.DeepClone(), unconfirmed);

        JObject inventedSignal = (JObject)io.DeepClone();
        JObject signalEndpoint = ((JArray)inventedSignal["endpoints"]).OfType<JObject>().First(row => (string)row["medium"] == "signal");
        signalEndpoint["signalValueAvailable"] = true;
        signalEndpoint["signalValue"] = 0;
        MustReject("signal-zero-contradicts-no-emission-witness", (JObject)batch.DeepClone(), inventedSignal);

        if (Sha256(batchPath) != batchBytesHash || Sha256(ioPath) != ioBytesHash || Sha256(proofPath) != sourceProofHash)
            throw new IOException("captured live evidence changed during read-only response fixture");

        var proof = new JObject {
            ["passed"] = true,
            ["scope"] = "offline replay of captured combined-live-02 public responses; not a new live acceptance",
            ["captureDirectory"] = captureDirectory,
            ["capturedInputs"] = new JObject {
                ["islandBatchResponse"] = new JObject { ["path"] = batchPath, ["sha256"] = batchBytesHash },
                ["buildingIoResponse"] = new JObject { ["path"] = ioPath, ["sha256"] = ioBytesHash },
                ["liveProof"] = new JObject { ["path"] = proofPath, ["sha256"] = sourceProofHash }
            },
            ["positiveProjection"] = positive,
            ["negativeCases"] = negativeCases,
            ["checks"] = checks
        };
        File.WriteAllText(Path.Combine(outputDirectory, "followup-response-proof.json"), proof.ToString());
        Console.WriteLine("PASS captured live I/O response projection: " + checks.Count + " assertions; " +
            (int)positive["buildingCount"] + " buildings, " + (int)positive["endpointCount"] + " endpoints; evidence=" + outputDirectory);
        return 0;
    }

    private static string Sha256(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
}
