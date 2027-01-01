/// <summary>
/// A linked git worktree.
/// <para>
/// The databases of an instance are named after the DbContext and the project, and are on a server that every
/// checkout shares. So two worktrees of one repository would each rebuild the template, and replace databases,
/// while the other was using them. <see cref="Suffix" /> gives each worktree databases of its own.
/// </para>
/// <para>
/// The main checkout of a repository is not a linked worktree, so names there are left alone.
/// </para>
/// </summary>
class Worktree
{
    Worktree(string root)
    {
        Root = root;
        Suffix = BuildSuffix(root);
    }

    /// <summary>
    /// The worktree the running code is in. Null when it is not in one.
    /// </summary>
    public static Worktree? Current { get; } = Find(AppContext.BaseDirectory);

    public string Root { get; }

    /// <summary>
    /// What is appended to the name of an instance, for example <c>_wt_1a2b3c4d</c>.
    /// </summary>
    public string Suffix { get; }

    /// <summary>
    /// Looks for the nearest <c>.git</c> at or above <paramref name="start" />. It is a directory in the main
    /// checkout, and a file that points at the real git directory in both a linked worktree and a submodule.
    /// </summary>
    public static Worktree? Find(string start)
    {
        try
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                var git = Path.Combine(directory.FullName, ".git");
                if (Directory.Exists(git))
                {
                    return null;
                }

                if (!File.Exists(git))
                {
                    continue;
                }

                if (IsLinkedWorktree(directory.FullName, git))
                {
                    return new(Path.TrimEndingDirectorySeparator(directory.FullName));
                }

                return null;
            }
        }
        catch (Exception exception)
        {
            // Only costs the isolation between worktrees, so not worth failing a test run over
            ElforynLogging.LogIfVerbose($"Failed to detect a git worktree from: {start}. {exception.Message}");
        }

        return null;
    }

    /// <summary>
    /// If there is no longer a worktree at <paramref name="root" />. Its databases are dropped when there is not,
    /// so anything that leaves doubt, such as a path that can not be read, counts as the worktree still being there.
    /// </summary>
    public static bool IsDeleted(string root)
    {
        // A path from another operating system, for example of a worktree in WSL, which has the same machine name.
        // The drive is checked since one that is mapped, or removable, can be missing while the worktree is not.
        if (!Path.IsPathFullyQualified(root) ||
            !Directory.Exists(Path.GetPathRoot(root)))
        {
            return false;
        }

        try
        {
            // Not File.Exists, since that is also false for a file that this user is not allowed to see.
            // A directory means a full clone has taken the place of the worktree.
            return File.GetAttributes(Path.Combine(root, ".git")).HasFlag(FileAttributes.Directory);
        }
        catch (Exception exception)
            when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Git keeps the state of each linked worktree in <c>worktrees/NAME</c> inside the git directory of the
    /// repository, with a <c>commondir</c> file that points back at the repository. That file is what tells a
    /// worktree from a submodule, and from a path that happens to contain a directory named worktrees.
    /// The parents are included since a submodule of a linked worktree is kept under that worktree's directory.
    /// </summary>
    static bool IsLinkedWorktree(string root, string gitFile)
    {
        const string marker = "gitdir:";
        var content = File.ReadAllText(gitFile).Trim();
        if (!content.StartsWith(marker, StringComparison.Ordinal))
        {
            return false;
        }

        // Can be relative to the worktree: git worktree add --relative-paths
        var gitDirectory = Path.GetFullPath(Path.Combine(root, content[marker.Length..].Trim()));
        for (var directory = new DirectoryInfo(gitDirectory); directory.Parent is not null; directory = directory.Parent)
        {
            if (directory.Parent.Name == "worktrees" &&
                File.Exists(Path.Combine(directory.FullName, "commondir")))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A hash, and not the name of the worktree, since PostgreSQL limits the name of a database to 63 bytes.
    /// </summary>
    static string BuildSuffix(string root)
    {
        // Casing depends on how the process was started
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant()));
        return $"_wt_{Convert.ToHexStringLower(hash)[..8]}";
    }
}
