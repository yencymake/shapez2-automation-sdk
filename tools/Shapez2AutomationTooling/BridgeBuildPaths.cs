public static class BridgeBuildPaths
{
    public const string CandidateRelativeDirectory = "artifacts/build-candidate/Shapez2AutomationBridge";
    public const string ModGateCandidateRelativeDirectory = "artifacts/build-candidate/Shapez2AutomationModGate";

    public static string CandidateDirectory(string repositoryRoot) =>
        Path.GetFullPath(Path.Combine(repositoryRoot, CandidateRelativeDirectory));

    public static string CandidateDll(string repositoryRoot) =>
        Path.Combine(CandidateDirectory(repositoryRoot), "Shapez2AutomationBridge.dll");

    public static string ModGateCandidateDirectory(string repositoryRoot) =>
        Path.GetFullPath(Path.Combine(repositoryRoot, ModGateCandidateRelativeDirectory));

    public static string ModGateCandidateDll(string repositoryRoot) =>
        Path.Combine(ModGateCandidateDirectory(repositoryRoot), "Shapez2AutomationModGate.dll");
}
