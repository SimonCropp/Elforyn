namespace Elforyn;

public partial class PgInstance<TDbContext>
    where TDbContext : DbContext
{
    /// <summary>
    /// Leases a database from a pool that is built once from the template. Everything written to it is in
    /// a transaction that is rolled back when the returned <see cref="PgDatabase{TDbContext}" /> is disposed,
    /// which also returns the database to the pool.
    /// The size of the pool is <see cref="ElforynSettings.PoolSize" />. When every database is leased this
    /// waits for one to be returned.
    /// </summary>
    public async Task<PgDatabase<TDbContext>> BuildPooled()
    {
        var (connection, name) = await Wrapper.OpenPooledDatabase();
        return await BuildReused(connection, name, useTransaction: true, () => Wrapper.ReleasePooled(name));
    }
}
