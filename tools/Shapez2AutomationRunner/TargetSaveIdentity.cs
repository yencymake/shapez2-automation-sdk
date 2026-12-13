using System;
using System.IO;

namespace Shapez2AutomationRunner
{
    internal sealed class TargetSaveIdentity
    {
        public string Name { get; }
        public string Id { get; }
        private TargetSaveIdentity(string name,string id) {Name=name;Id=id;}
        // The successful native open response is the sole identity authority.
        public static TargetSaveIdentity FromOpenResult(string name,string snapshotPath)
        {
            string? directory=Path.GetDirectoryName(snapshotPath);
            if(string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(directory) ||
                !Guid.TryParse(Path.GetFileName(directory),out var id))
                throw new InvalidOperationException("accepted-test-save-identity-invalid");
            return new TargetSaveIdentity(name,id.ToString("D"));
        }
    }
}
