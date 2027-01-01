// A temporary directory, in which checkouts are laid out as git lays them out
public sealed class GitDirectory :
    IDisposable
{
    public GitDirectory() =>
        Root = Directory.CreateTempSubdirectory("Elforyn").FullName;

    public string Root { get; }

    public string MainCheckout(string name = "main")
    {
        var root = Path.Combine(Root, name);
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        return root;
    }

    public string LinkedWorktree(string main, string name = "feature", string? parent = null)
    {
        var gitDirectory = Path.Combine(main, ".git", "worktrees", name);
        Directory.CreateDirectory(gitDirectory);
        File.WriteAllText(Path.Combine(gitDirectory, "commondir"), "../..\n");

        var root = Path.Combine(parent ?? Root, name);
        Directory.CreateDirectory(root);
        PointTo(root, gitDirectory.Replace('\\', '/'));
        return root;
    }

    public static string Submodule(string parent, string parentGitDirectory)
    {
        var gitDirectory = Path.Combine(parentGitDirectory, "modules", "library");
        Directory.CreateDirectory(gitDirectory);

        var root = Path.Combine(parent, "library");
        Directory.CreateDirectory(root);
        PointTo(root, Path.GetRelativePath(root, gitDirectory).Replace('\\', '/'));
        return root;
    }

    public static void PointTo(string root, string gitDirectory) =>
        File.WriteAllText(Path.Combine(root, ".git"), $"gitdir: {gitDirectory}\n");

    // Tests are run from a directory some way below the root of the checkout
    public static string Output(string root)
    {
        var output = Path.Combine(root, "src", "Tests", "bin", "Debug");
        Directory.CreateDirectory(output);
        return output;
    }

    public void Dispose() =>
        Directory.Delete(Root, recursive: true);
}
