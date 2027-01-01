namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Gemeinsamer Hilfsbaukasten der Orchestrierungstests für eindeutige, je Testlauf
/// frische Temporärverzeichnisse mit best-effort Bereinigung im Dispose.</summary>
internal sealed class TemporaryTestDirectories : IDisposable
{
    internal TemporaryTestDirectories()
    {
        Root = Path.Combine(Path.GetTempPath(), "sws-devin-orchestration-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    internal string Root { get; }

    internal string CreateDirectory(string name)
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
        catch (Exception)
        {
        }
    }
}
