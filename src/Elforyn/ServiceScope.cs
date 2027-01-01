class ServiceScope(DbContext context, NpgsqlConnection connection, bool ownsConnection) :
    IServiceScope,
    IServiceProvider,
    IAsyncDisposable
{
    public void Dispose()
    {
        context.Dispose();
        if (ownsConnection)
        {
            connection.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await context.DisposeAsync();
        if (ownsConnection)
        {
            await connection.DisposeAsync();
        }
    }

    public IServiceProvider ServiceProvider => this;

    public object? GetService(Type type)
    {
        if (type == typeof(NpgsqlConnection))
        {
            return connection;
        }

        if (type == context.GetType())
        {
            return context;
        }

        return null;
    }
}
