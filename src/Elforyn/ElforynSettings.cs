namespace Elforyn;

public static class ElforynSettings
{
    internal static Action<NpgsqlConnectionStringBuilder>? connectionBuilder;

    public static void ConnectionBuilder(Action<NpgsqlConnectionStringBuilder> builder) =>
        connectionBuilder = builder;

    /// <summary>
    /// The number of databases built for <see cref="PgInstance{TDbContext}.BuildPooled" />, and so how many
    /// pooled tests can run at the same time. Read when the first pooled database is requested.
    /// Defaults to the <c>Elforyn_PoolSize</c> environment variable, or <see cref="Environment.ProcessorCount" />.
    /// </summary>
    public static ushort PoolSize
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfZero(value, nameof(PoolSize));
            field = value;
        }
    } = ResolvePoolSize(Environment.GetEnvironmentVariable("Elforyn_PoolSize"));

    internal static ushort ResolvePoolSize(string? value)
    {
        if (value is null)
        {
            return (ushort) Math.Clamp(Environment.ProcessorCount, 1, ushort.MaxValue);
        }

        if (ushort.TryParse(value, out var size) &&
            size > 0)
        {
            return size;
        }

        throw new ArgumentException($"Failed to parse Elforyn_PoolSize environment variable: {value}");
    }

    internal static string BuildConnectionString(string connectionString, string database, bool readOnly = false, bool pool = false)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Database = database,
            Pooling = pool,
            IncludeErrorDetail = true,
            // Otherwise Npgsql removes the password from the connection string once a connection is opened,
            // and no more connections can be made from it
            PersistSecurityInfo = true
        };
        if (readOnly)
        {
            // Enforced by PostgreSQL, so it covers every way to write, and not only those EF knows about
            builder.Options = $"{builder.Options} -c default_transaction_read_only=on".TrimStart();
        }

        connectionBuilder?.Invoke(builder);
        return builder.ConnectionString;
    }
}
