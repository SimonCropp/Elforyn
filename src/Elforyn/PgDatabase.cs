namespace Elforyn;

public partial class PgDatabase<TDbContext> :
    IAsyncDisposable,
    IDbContextFactory<TDbContext>
    where TDbContext : DbContext
{
    PgInstance<TDbContext> instance;
    ConstructInstance<TDbContext> constructInstance;
    Func<Task> delete;
    IEnumerable<object>? data;
    Action<NpgsqlDbContextOptionsBuilder>? npgsqlOptionsBuilder;
    bool readOnly;
    Action<bool>? released;
    bool disposed;

    internal PgDatabase(
        PgInstance<TDbContext> instance,
        NpgsqlConnection connection,
        string name,
        ConstructInstance<TDbContext> constructInstance,
        Func<Task> delete,
        IEnumerable<object>? data,
        Action<NpgsqlDbContextOptionsBuilder>? npgsqlOptionsBuilder,
        bool readOnly = false,
        NpgsqlTransaction? transaction = null,
        Action<bool>? released = null)
    {
        Name = name;
        this.instance = instance;
        this.constructInstance = constructInstance;
        this.delete = delete;
        this.data = data;
        this.npgsqlOptionsBuilder = npgsqlOptionsBuilder;
        this.readOnly = readOnly;
        this.released = released;
        ConnectionString = connection.ConnectionString;
        Connection = connection;
        Transaction = transaction;
    }

    public NpgsqlTransaction? Transaction { get; }

    // False once the test has committed or rolled back
    bool HasActiveTransaction => Transaction?.IsActive() == true;

    public string Name { get; }

    public NpgsqlConnection Connection { get; }

    public string ConnectionString { get; }

    public async Task<NpgsqlConnection> OpenNewConnection()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    public static implicit operator TDbContext(PgDatabase<TDbContext> instance) => instance.Context;

    public static implicit operator NpgsqlConnection(PgDatabase<TDbContext> instance) => instance.Connection;

    internal async Task Start()
    {
        try
        {
            Context = NewDbContext();
            NoTrackingContext = NewDbContext(QueryTrackingBehavior.NoTracking);

            if (data is not null)
            {
                await AddData(data);
            }
        }
        catch
        {
            // The caller never gets this instance, so can not dispose it
            await DisposeAsync();
            throw;
        }
    }

    public TDbContext Context { get; private set; } = null!;

    public TDbContext NoTrackingContext { get; private set; } = null!;

    TDbContext IDbContextFactory<TDbContext>.CreateDbContext() => NewConnectionOwnedDbContext();

    public TDbContext NewDbContext(QueryTrackingBehavior? tracking = null)
    {
        var context = NewDbContext(Connection, tracking);
        if (HasActiveTransaction)
        {
            context.Database.UseTransaction(Transaction);
        }

        return context;
    }

    TDbContext NewDbContext(NpgsqlConnection connection, QueryTrackingBehavior? tracking)
    {
        var builder = DefaultOptionsBuilder.Build<TDbContext>();
        builder.UseNpgsql(connection, npgsqlOptionsBuilder);
        builder.ApplyQueryTracking(tracking);
        if (readOnly)
        {
            builder.AddInterceptors(ReadOnlyInterceptor.Instance);
        }

        if (Transaction is not null)
        {
            builder.AddInterceptors(EndedTransactionInterceptor.Instance);
        }

        return constructInstance(builder);
    }

    public TDbContext NewConnectionOwnedDbContext(QueryTrackingBehavior? tracking = null)
    {
        var builder = DefaultOptionsBuilder.Build<TDbContext>();
        builder.UseNpgsql(ConnectionString, npgsqlOptionsBuilder);
        builder.ApplyQueryTracking(tracking);
        if (readOnly)
        {
            builder.AddInterceptors(ReadOnlyInterceptor.Instance);
        }

        return constructInstance(builder);
    }

    public async ValueTask DisposeAsync()
    {
        // Npgsql uses the same NpgsqlTransaction again for the next test that gets the connection from the
        // connection pool. So disposing it a second time would end the transaction of that test.
        if (disposed)
        {
            return;
        }

        disposed = true;

        // Assumed until it is known that nothing was, so an exception can not hide it
        var committed = true;
        try
        {
            // ReSharper disable ConditionIsAlwaysTrueOrFalse
            // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
            if (Context is not null)
            {
                await Context.DisposeAsync();
            }

            // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
            if (NoTrackingContext is not null)
            {
                await NoTrackingContext.DisposeAsync();
            }
            // ReSharper restore ConditionIsAlwaysTrueOrFalse

            if (Transaction != null)
            {
                // Rolls back, unless the test has already committed or rolled back
                await Transaction.DisposeAsync();

                if (released != null)
                {
                    committed = await TransactionMarker.WasCommitted(Connection);
                }
            }
        }
        finally
        {
            await Connection.DisposeAsync();

            // Last, since another test can lease the database as soon as it is released
            released?.Invoke(committed);
        }
    }

    public async Task Delete()
    {
        await DisposeAsync();
        await delete();
    }

    public DbSet<T> Set<T>()
        where T : class => NoTrackingContext.Set<T>();

    IEnumerable<object> ExpandEnumerable(IEnumerable<object> entities) =>
        DbContextExtensions.ExpandEnumerable(entities, instance.EntityTypes);
}
