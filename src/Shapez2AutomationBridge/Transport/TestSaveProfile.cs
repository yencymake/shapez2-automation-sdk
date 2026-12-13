using System;
using System.IO;
using System.Text;

namespace Shapez2AutomationBridge;

// Local explicit authorization, independent of any feature mod or save naming convention.
internal sealed class TestSaveProfile
{
    internal const string FileName = "test-save.txt";
    internal string Name { get; }
    internal TestSaveProfile(string name) { Name=name; }
    internal static TestSaveProfile Load(string root)
    {
        string path=Path.Combine(root,FileName);
        if(!File.Exists(path)) return new TestSaveProfile(string.Empty); // Read-only until explicitly configured.
        return Parse(File.ReadAllText(path,Encoding.UTF8));
    }
    internal static TestSaveProfile Parse(string value)
    {
        string name=value.Trim();
        if(name.Length==0 || name.IndexOfAny(new[] {'\r','\n','\0'})>=0)
            throw new InvalidOperationException("test-save-profile-invalid: expected one nonempty save name");
        return new TestSaveProfile(name);
    }
    internal bool Matches(string name)=>Name.Length>0 && string.Equals(Name,name,StringComparison.Ordinal);
}
