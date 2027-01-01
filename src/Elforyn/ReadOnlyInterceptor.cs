// The connection is read-only, so PostgreSQL would also block these writes.
// This gives the most common way to write a message that says what to do instead.
class ReadOnlyInterceptor :
    SaveChangesInterceptor
{
    public static readonly ReadOnlyInterceptor Instance = new();

    const string message = "Writes are not supported on shared databases. Use [PooledDb] for tests that write, or BuildPooled when building a database directly.";

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result) =>
        throw new(message);

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, Cancel cancellationToken = default) =>
        throw new(message);
}
