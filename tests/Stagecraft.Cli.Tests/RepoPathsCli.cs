/// <summary>Locates files in the repository from the test output folder.</summary>
internal static class RepoPathsCli
{
    public static string Root { get; } = FindRoot();

    public static string Example(string fileName) => Path.Combine(Root, "docs", "examples", fileName);

    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Stagecraft.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Stagecraft.sln not found above " + AppContext.BaseDirectory);
    }
}
