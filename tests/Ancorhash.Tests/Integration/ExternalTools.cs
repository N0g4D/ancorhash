namespace Ancorhash.Tests.Integration;

/// <summary>
/// Gli strumenti esterni di cui hanno bisogno i test di integrazione (anvil, forge,
/// python3) e i percorsi del repository da cui li usano.
/// </summary>
internal static class ExternalTools
{
    private static readonly Lazy<string> Root = new(FindRepositoryRoot);

    /// <summary>La radice del repository: la cartella di Ancorhash.slnx.</summary>
    public static string RepositoryRoot => Root.Value;

    /// <summary>True se l'eseguibile è in una delle cartelle del PATH.</summary>
    public static bool IsOnPath(string tool)
    {
        var names = OperatingSystem.IsWindows() ? [tool + ".exe", tool] : new[] { tool };
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(directory => names.Any(name => File.Exists(Path.Combine(directory, name))));
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Ancorhash.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Radice del repository (Ancorhash.slnx) non trovata.");
    }
}
