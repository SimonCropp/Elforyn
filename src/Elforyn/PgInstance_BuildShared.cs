namespace Elforyn;

public partial class PgInstance<TDbContext>
    where TDbContext : DbContext
{
    public Task<PgDatabase<TDbContext>> BuildShared(bool useTransaction = false) =>
        BuildShared(null, useTransaction);

    public async Task<PgDatabase<TDbContext>> BuildShared(
        IEnumerable<object>? data,
        bool useTransaction = false)
    {
        Func<NpgsqlConnection, Task>? initialize = null;
        if (data != null)
        {
            initialize = async initConnection =>
            {
                var builder = DefaultOptionsBuilder.Build<TDbContext>();
                builder.UseNpgsql(initConnection, npgsqlOptionsBuilder);
                await using var context = constructInstance(builder);
                await context.AddData(data, EntityTypes);
            };
        }

        var connection = await Wrapper.OpenSharedDatabase(initialize);
        return await BuildReused(connection, "Shared", useTransaction);
    }

    // For a database that outlives the test. The connection is read-only, other than in the transaction
    // that is rolled back when the test ends, so a test can not leave anything for the next.
    async Task<PgDatabase<TDbContext>> BuildReused(
        NpgsqlConnection connection,
        string name,
        bool useTransaction,
        Action<bool>? released = null)
    {
        NpgsqlTransaction? transaction = null;
        if (useTransaction)
        {
            try
            {
                transaction = await connection.BeginTransactionAsync();
                await connection.ExecuteCommandAsync($"SET TRANSACTION READ WRITE; {TransactionMarker.Sql}");
            }
            catch
            {
                await connection.DisposeAsync();
                released?.Invoke(false);
                throw;
            }
        }

        var database = new PgDatabase<TDbContext>(
            this,
            connection,
            name,
            constructInstance,
            () => Task.CompletedTask,
            null,
            npgsqlOptionsBuilder,
            readOnly: !useTransaction,
            transaction: transaction,
            released: released);
        await database.Start();
        return database;
    }
}
