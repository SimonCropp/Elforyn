// An instance with its own storage, so a test class can not affect another that runs at the same time
public abstract class InstanceFixture(string storage) :
    IAsyncDisposable
{
    public PgInstance<TestDbContext> Instance { get; } = Create(storage);

    public static PgInstance<TestDbContext> Create(string storage, DateTime? timestamp = null) =>
        new(
            ConnectionSettings.ConnectionString,
            _ => new(_.Options),
            storage: new Storage(storage),
            timestamp: timestamp);

    // Has a suffix when these tests are run from a linked git worktree
    public static string TemplateName(string storage) =>
        $"elforyn_{storage}{Worktree.Current?.Suffix}".ToLowerInvariant();

    public async ValueTask DisposeAsync() =>
        await Instance.Cleanup();
}
