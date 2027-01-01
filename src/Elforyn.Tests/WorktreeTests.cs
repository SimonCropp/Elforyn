public sealed class WorktreeTests :
    IDisposable
{
    GitDirectory git = new();

    public void Dispose() =>
        git.Dispose();

    [Fact]
    public void MainCheckout() =>
        Assert.Null(Worktree.Find(GitDirectory.Output(git.MainCheckout())));

    [Fact]
    public void LinkedWorktree()
    {
        var root = git.LinkedWorktree(git.MainCheckout());

        var worktree = Worktree.Find(GitDirectory.Output(root));

        Assert.NotNull(worktree);
        Assert.Equal(root, worktree.Root);
        Assert.Matches("^_wt_[0-9a-f]{8}$", worktree.Suffix);
    }

    // git worktree add --relative-paths
    [Fact]
    public void RelativePath()
    {
        var root = git.LinkedWorktree(git.MainCheckout());
        GitDirectory.PointTo(root, "../main/.git/worktrees/feature");

        Assert.NotNull(Worktree.Find(GitDirectory.Output(root)));
    }

    // A worktree is often kept inside the main checkout, so the nearest .git is the one that counts
    [Fact]
    public void InsideMainCheckout()
    {
        var main = git.MainCheckout();
        var root = git.LinkedWorktree(main, parent: main);

        Assert.NotNull(Worktree.Find(GitDirectory.Output(root)));
        Assert.Null(Worktree.Find(GitDirectory.Output(main)));
    }

    [Fact]
    public void DifferFromEachOther()
    {
        var main = git.MainCheckout();
        var first = Worktree.Find(GitDirectory.Output(git.LinkedWorktree(main, "first")));
        var second = Worktree.Find(GitDirectory.Output(git.LinkedWorktree(main, "second")));

        Assert.NotEqual(first!.Suffix, second!.Suffix);
    }

    // Every project in a worktree, and every process it starts, has to come to the same name
    [Fact]
    public void SameFromAnywhereInIt()
    {
        var root = git.LinkedWorktree(git.MainCheckout());
        var output = GitDirectory.Output(root);
        List<string> starts = [root, root + Path.DirectorySeparatorChar, output, output + Path.DirectorySeparatorChar];
        if (OperatingSystem.IsWindows())
        {
            starts.Add(output.ToUpperInvariant());
            starts.Add(output.ToLowerInvariant());
        }

        Assert.Single(starts.Select(_ => Worktree.Find(_)!.Suffix).Distinct());
    }

    // A submodule has a .git file too, but a repository has only the one copy of it
    [Fact]
    public void Submodule()
    {
        var main = git.MainCheckout();
        var submodule = GitDirectory.Submodule(main, Path.Combine(main, ".git"));

        Assert.Null(Worktree.Find(GitDirectory.Output(submodule)));
    }

    [Fact]
    public void SubmoduleOfLinkedWorktree()
    {
        var main = git.MainCheckout();
        var root = git.LinkedWorktree(main);
        var submodule = GitDirectory.Submodule(root, Path.Combine(main, ".git", "worktrees", "feature"));

        Assert.NotNull(Worktree.Find(GitDirectory.Output(submodule)));
    }

    [Fact]
    public void SubmoduleBelowDirectoryNamedWorktrees()
    {
        var main = git.MainCheckout(Path.Combine("worktrees", "main"));
        var submodule = GitDirectory.Submodule(main, Path.Combine(main, ".git"));

        Assert.Null(Worktree.Find(GitDirectory.Output(submodule)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a git file")]
    [InlineData("gitdir:")]
    [InlineData("gitdir: ../gone/.git/worktrees/gone")]
    [InlineData("gitdir: \0")]
    public void UnusableGitFile(string content)
    {
        var root = Directory.CreateDirectory(Path.Combine(git.Root, "checkout")).FullName;
        File.WriteAllText(Path.Combine(root, ".git"), content);

        Assert.Null(Worktree.Find(GitDirectory.Output(root)));
    }

    [Fact]
    public void NoRepository() =>
        Assert.Null(Worktree.Find(GitDirectory.Output(git.Root)));

    [Fact]
    public void IsDeleted()
    {
        var root = git.LinkedWorktree(git.MainCheckout());
        Assert.False(Worktree.IsDeleted(root));

        Directory.Delete(root, recursive: true);
        Assert.True(Worktree.IsDeleted(root));
    }

    // git worktree remove leaves files that are in use, for example in an output directory
    [Fact]
    public void IsDeletedWhenFilesAreLeftBehind()
    {
        var root = git.LinkedWorktree(git.MainCheckout());
        GitDirectory.Output(root);
        File.Delete(Path.Combine(root, ".git"));

        Assert.True(Worktree.IsDeleted(root));
    }

    [Fact]
    public void IsDeletedWhenReplacedByClone() =>
        Assert.True(Worktree.IsDeleted(git.MainCheckout()));

    // A worktree in WSL has the machine name of the Windows it runs on
    [Fact]
    public void IsNotDeletedWhenFromAnotherOperatingSystem() =>
        Assert.False(Worktree.IsDeleted(OperatingSystem.IsWindows() ? "/home/user/gone" : @"C:\Code\gone"));

    [Fact]
    public void IsNotDeletedWhenDriveIsMissing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has drives");

        var used = DriveInfo.GetDrives().Select(_ => _.Name[0]).ToHashSet();
        var unused = "ZYXWVUTSRQPONMLKJIHGFED".First(_ => !used.Contains(_));

        Assert.False(Worktree.IsDeleted($@"{unused}:\Code\gone"));
    }

    [Fact]
    public void CommentOfMainCheckoutIsOnlyTheTimestamp()
    {
        var timestamp = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local).AddTicks(6);

        var text = TemplateComment.For(timestamp, null).ToString();

        Assert.Equal(timestamp.ToString("O"), text);
        Assert.Equal(new(timestamp), TemplateComment.Parse(text));
    }

    [Fact]
    public void CommentOfWorktree()
    {
        var root = git.LinkedWorktree(git.MainCheckout());
        var timestamp = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local).AddTicks(6);

        foreach (var expected in new[] {timestamp, (DateTime?) null})
        {
            var comment = TemplateComment.For(expected, Worktree.Find(root));

            Assert.Equal(new(expected, Environment.MachineName, root), comment);
            Assert.Equal(comment, TemplateComment.Parse(comment.ToString()));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("other")]
    [InlineData("other|comment")]
    public void CommentThatIsNotFromElforyn(string text) =>
        Assert.Equal(new(null), TemplateComment.Parse(text));
}
