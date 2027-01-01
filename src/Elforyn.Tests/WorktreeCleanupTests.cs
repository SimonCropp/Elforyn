// Every instance that starts in this process looks for deleted worktrees, so the databases in these tests
// can also be dropped by another test. That is why each waits for them to be gone.
public sealed class WorktreeCleanupTests :
    IDisposable
{
    static DateTime timestamp = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    GitDirectory git = new();

    public void Dispose() =>
        git.Dispose();

    [Fact]
    public async Task WorktreesDoNotShareDatabases()
    {
        // These tests can themselves be running in two worktrees
        var name = $"WorktreesShare{Worktree.Current?.Suffix}";
        var main = git.MainCheckout();
        var first = Create(name, Worktree.Find(git.LinkedWorktree(main, "first")));
        var second = Create(name, Worktree.Find(git.LinkedWorktree(main, "second")));
        var checkout = Create(name, null);

        first.Start(timestamp, _ => Server.Execute(_, "create table of_first (id int)"));
        second.Start(timestamp.AddDays(1), _ => Server.Execute(_, "create table of_second (id int)"));
        checkout.Start(timestamp.AddDays(2), _ => Server.Execute(_, "create table of_checkout (id int)"));

        await using (var ofFirst = await first.CreateDatabaseFromTemplate("test"))
        await using (var ofSecond = await second.CreateDatabaseFromTemplate("test"))
        await using (var ofCheckout = await checkout.CreateDatabaseFromTemplate("test"))
        {
            await Server.Execute(ofFirst, "select * from of_first");
            await Server.Execute(ofSecond, "select * from of_second");
            await Server.Execute(ofCheckout, "select * from of_checkout");
        }

        // leaves those of the others
        await first.DeleteInstance();
        await (await second.OpenExistingDatabase("test")).DisposeAsync();
        await (await checkout.OpenExistingDatabase("test")).DisposeAsync();

        await second.DeleteInstance();
        await checkout.DeleteInstance();
    }

    [Fact]
    public async Task TemplateIsReused()
    {
        var worktree = Worktree.Find(git.LinkedWorktree(git.MainCheckout()));
        var builds = 0;

        for (var i = 0; i < 2; i++)
        {
            var wrapper = Create("WorktreeReuse", worktree);
            wrapper.Start(
                timestamp,
                _ =>
                {
                    builds++;
                    return Task.CompletedTask;
                });
            await wrapper.AwaitStart();
        }

        Assert.Equal(1, builds);
        await Create("WorktreeReuse", worktree, start: true).DeleteInstance();
    }

    [Fact]
    public async Task DeletedWorktree()
    {
        // A quote has to be escaped in the comment
        var root = git.LinkedWorktree(git.MainCheckout(), "it's deleted");
        var worktree = Worktree.Find(root)!;
        var prefix = $"elforyn_worktreedeleted{worktree.Suffix}";
        var wrapper = Create("WorktreeDeleted", worktree, start: true);
        await (await wrapper.CreateDatabaseFromTemplate("test")).DisposeAsync();
        await (await wrapper.OpenSharedDatabase()).DisposeAsync();

        // the template, and the two created from it
        await StartAnother();
        Assert.Equal(3, (await Server.DatabasesStartingWith(prefix)).Count);

        Directory.Delete(root, recursive: true);

        await StartAnother();
        await Server.AssertNoDatabases(prefix);
    }

    [Fact]
    public async Task DeletedWorktreeWithFailedBuild()
    {
        var root = git.LinkedWorktree(git.MainCheckout());
        var worktree = Worktree.Find(root)!;
        var prefix = $"elforyn_worktreefailed{worktree.Suffix}";
        var wrapper = Create("WorktreeFailed", worktree);
        wrapper.Start(timestamp, _ => throw new("Failed build"));
        await Assert.ThrowsAsync<Exception>(() => wrapper.AwaitStart());
        Assert.Equal([prefix], await Server.DatabasesStartingWith(prefix));

        Directory.Delete(root, recursive: true);

        await StartAnother();
        await Server.AssertNoDatabases(prefix);
    }

    // The path of a worktree of another machine says nothing about it here
    [Fact]
    public async Task WorktreeOfAnotherMachine()
    {
        var root = git.LinkedWorktree(git.MainCheckout());
        var template = $"elforyn_worktreeother{Worktree.Find(root)!.Suffix}";
        Directory.Delete(root, recursive: true);
        var comment = new TemplateComment(timestamp, "AnotherMachine", root);
        await Server.Execute($"create database {template}");
        await Server.Execute($"comment on database {template} is '{comment}'");

        await StartAnother();

        Assert.Equal([template], await Server.DatabasesStartingWith(template));
        await Server.Execute($"drop database {template}");
    }

    // If a run can not get the lock, something else is using or dropping the template
    [Fact]
    public async Task LockedTemplateIsSkipped()
    {
        var root = git.LinkedWorktree(git.MainCheckout());
        var worktree = Worktree.Find(root)!;
        var prefix = $"elforyn_worktreelocked{worktree.Suffix}";
        var building = new TaskCompletionSource();
        var finishBuild = new TaskCompletionSource();
        var wrapper = Create("WorktreeLocked", worktree);
        wrapper.Start(
            timestamp,
            _ =>
            {
                building.SetResult();
                return finishBuild.Task;
            });
        await building.Task;
        Directory.Delete(root, recursive: true);

        await StartAnother();
        Assert.Equal([prefix], await Server.DatabasesStartingWith(prefix));

        finishBuild.SetResult();
        await wrapper.AwaitStart();
        await StartAnother();
        await Server.AssertNoDatabases(prefix);
    }

    static Wrapper Create(string name, Worktree? worktree, bool start = false)
    {
        var wrapper = new Wrapper(ConnectionSettings.ConnectionString, name, worktree: worktree);
        if (start)
        {
            wrapper.Start(timestamp, _ => Task.CompletedTask);
        }

        return wrapper;
    }

    // Any instance cleans up after every deleted worktree, and not only its own
    static async Task StartAnother([CallerMemberName] string name = "")
    {
        var wrapper = Create($"Another{name}", Worktree.Current, start: true);
        await wrapper.WorktreeCleanup;
        await wrapper.DeleteInstance();
    }
}
