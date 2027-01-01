partial class Wrapper
{
    SemaphoreSlim poolLock = new(1, 1);
    SemaphoreSlim? poolLease;
    ConcurrentQueue<string> poolAvailable = new();
    bool poolCreated;
    Task? poolFill;
    volatile Exception? poolFillException;

    /// <summary>
    /// Leases one database from the pool. The caller must call <see cref="ReleasePooled" />
    /// with the returned name once finished, otherwise the pool will starve.
    /// </summary>
    public async Task<(NpgsqlConnection Connection, string Name)> OpenPooledDatabase()
    {
        // Once the pool exists the lock is no longer needed
        if (!Volatile.Read(ref poolCreated))
        {
            await poolLock.WaitAsync();
            try
            {
                if (!poolCreated)
                {
                    await CreatePool();
                    Volatile.Write(ref poolCreated, true);
                }
            }
            finally
            {
                poolLock.Release();
            }
        }

        ThrowIfPoolFillFailed();

        // Blocks once every database built so far is leased, which is what bounds pooled
        // concurrency to PoolSize. Early in a run it can also block on a database the
        // background fill has not produced yet.
        await poolLease!.WaitAsync();

        if (!poolAvailable.TryDequeue(out var name))
        {
            // Put the permit back so the next caller reaches the same conclusion rather than
            // waiting on a database that will never arrive.
            poolLease.Release();
            ThrowIfPoolFillFailed();
            throw new("Pooled database lease was acquired but no database was available. This indicates a release was missed.");
        }

        try
        {
            // Connection pooling is on, since each of these databases is opened and closed once per test
            var connection = await OpenExistingDatabase(name, readOnly: true, pool: true);
            return (connection, name);
        }
        catch
        {
            ReleasePooled(name);
            throw;
        }
    }

    /// <summary>
    /// Returns a database leased by <see cref="OpenPooledDatabase" /> to the pool.
    /// </summary>
    public void ReleasePooled(string name)
    {
        poolAvailable.Enqueue(name);
        poolLease!.Release();
    }

    async Task CreatePool()
    {
        var size = ElforynSettings.PoolSize;

        // Starts empty and gains a permit as each database lands, rather than starting full.
        // That is what lets a lease be served off the databases that exist so far, instead of
        // every lease waiting for the whole pool.
        poolLease = new(0, size);

        // Only the first database is awaited, so the first pooled test pays for one clone rather
        // than PoolSize of them. The rest fill in on a background task while that test runs, and a
        // test needing more concurrency than is built yet waits on poolLease until the next lands.
        await AddPooled(1);

        poolFill = Task.Run(() => FillPool(size));
    }

    async Task FillPool(ushort size)
    {
        var index = 2;
        try
        {
            // Deliberately serial: the fill runs alongside tests, and PoolSize concurrent
            // clones would compete with them for the same disk.
            for (; index <= size; index++)
            {
                await AddPooled(index);
            }
        }
        catch (Exception exception)
        {
            // A background failure must not leave leases waiting on databases that will never
            // arrive. Record the cause first, then release one permit per unbuilt database so
            // every waiter wakes, finds nothing to dequeue, and rethrows that cause. This can
            // never exceed the semaphore maximum: index - 1 databases were built, so at most
            // index - 1 permits are outstanding.
            poolFillException = exception;
            poolLease!.Release(size - index + 1);
            return;
        }

        ElforynLogging.LogIfVerbose($"Created pool of {size} databases");
    }

    async Task AddPooled(int index)
    {
        var name = $"Pooled{index}";
        await using (await CreateDatabaseFromTemplate(name))
        {
        }

        // An earlier instance in this process can have left connections to the database this replaced
        var pooledConnectionString = ElforynSettings.BuildConnectionString(connectionString, BuildDbName(name), readOnly: true, pool: true);
        await using (var connection = new NpgsqlConnection(pooledConnectionString))
        {
            NpgsqlConnection.ClearPool(connection);
        }

        // Enqueue before releasing, so a waiter woken by the release always finds a database
        ReleasePooled(name);
    }

    void ThrowIfPoolFillFailed()
    {
        var exception = poolFillException;
        if (exception != null)
        {
            throw new("Failed to build the pooled databases in the background.", exception);
        }
    }

    // FillPool handles its own failure, so this does not throw
    Task WaitForPoolFill() =>
        poolFill ?? Task.CompletedTask;
}
