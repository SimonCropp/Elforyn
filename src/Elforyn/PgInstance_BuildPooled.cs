namespace Elforyn;

public partial class PgInstance<TDbContext>
    where TDbContext : DbContext
{
    /// <summary>
    /// Leases a database from a pool that is built once from the template. Everything written to it is in
    /// a transaction that is rolled back when the returned <see cref="PgDatabase{TDbContext}" /> is disposed,
    /// which also returns the database to the pool.
    /// If the test commits, the database is created again from the template before it is next leased.
    /// The size of the pool is <see cref="ElforynSettings.PoolSize" />. When every database is leased this
    /// waits for one to be returned.
    /// </summary>
    public async Task<PgDatabase<TDbContext>> BuildPooled()
    {
        var (connection, name) = await Wrapper.OpenPooledDatabase();
        return await BuildReused(connection, name, useTransaction: true, _ => Wrapper.ReleasePooled(name, replace: _));
    }
}
