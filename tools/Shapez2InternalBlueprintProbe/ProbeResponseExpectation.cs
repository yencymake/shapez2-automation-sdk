internal static class ProbeResponseExpectation
{
    // CLI exit zero means the response was transported. Command success is ok.
    internal static bool Matches(int cliExitCode, bool commandOk, bool expectedFailure) =>
        cliExitCode == 0 && commandOk != expectedFailure;
}
