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

    public async ValueTask DisposeAsync() =>
        await Instance.Cleanup();
}
