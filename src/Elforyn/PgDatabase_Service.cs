namespace Elforyn;

public partial class PgDatabase<TDbContext> :
    IServiceScopeFactory,
    IServiceProvider
{
    public object? GetService(Type type)
    {
        if (type == typeof(NpgsqlConnection))
        {
            return Connection;
        }

        if (type == typeof(TDbContext))
        {
            return Context;
        }

        if (type == typeof(IServiceScopeFactory))
        {
            return this;
        }

        return null;
    }

    public IServiceScope CreateScope()
    {
        // What a test writes in a transaction can only be seen through the connection that has the transaction
        if (Transaction is not null)
        {
            return new ServiceScope(NewDbContext(), Connection, ownsConnection: false);
        }

        var connection = new NpgsqlConnection(ConnectionString);
        try
        {
            connection.Open();
            return new ServiceScope(NewDbContext(connection, null), connection, ownsConnection: true);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public AsyncServiceScope CreateAsyncScope() =>
        new(CreateScope());
}
