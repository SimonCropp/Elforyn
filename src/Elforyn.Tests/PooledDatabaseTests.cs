// In one class, so they do not run at the same time, since they change PoolSize
public class PooledDatabaseTests :
    IDisposable
{
    ushort originalSize = ElforynSettings.PoolSize;

    public void Dispose() =>
        ElforynSettings.PoolSize = originalSize;

    [Fact]
    public async Task WritesAreRolledBack()
    {
        ElforynSettings.PoolSize = 1;
        var instance = InstanceFixture.Create("PooledRolledBack");

        for (var i = 0; i < 3; i++)
        {
            await using var database = await instance.BuildPooled();
            Assert.Equal("Pooled1", database.Name);
            Assert.Equal(0, await database.Count<TestEntity>());
            await database.AddData(new TestEntity {Name = "one"});
            await database.AddDataUntracked(new TestEntity {Name = "two"}, new TestEntity {Name = "three"});
            await database.Context.TestEntities.ExecuteUpdateAsync(
                _ => _.SetProperty(entity => entity.Name, "changed"),
                TestContext.Current.CancellationToken);
            Assert.Equal(3, await database.Count<TestEntity>(_ => _.Name == "changed"));
        }

        await instance.Cleanup();
    }

    [Fact]
    public async Task ConcurrentLeasesAreIsolated()
    {
        ElforynSettings.PoolSize = 3;
        var instance = InstanceFixture.Create("PooledConcurrent");
        var leased = new ConcurrentDictionary<string, bool>();
        var active = 0;
        var mostActive = 0;

        await Task.WhenAll(Enumerable.Range(0, 20).Select(Use));

        Assert.InRange(mostActive, 1, 3);
        Assert.Subset(new HashSet<string> {"Pooled1", "Pooled2", "Pooled3"}, leased.Keys.ToHashSet());
        await instance.Cleanup();

        async Task Use(int index)
        {
            await using var database = await instance.BuildPooled();
            leased[database.Name] = true;
            InterlockedMax(ref mostActive, Interlocked.Increment(ref active));
            await database.AddData(new TestEntity {Name = index.ToString()});
            await Task.Delay(20, TestContext.Current.CancellationToken);
            var entity = await database.Single<TestEntity>();
            Assert.Equal(index.ToString(), entity.Name);
            Interlocked.Decrement(ref active);
        }
    }

    static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)))
        {
            Interlocked.CompareExchange(ref target, value, current);
        }
    }

    [Fact]
    public async Task WaitsForRelease()
    {
        ElforynSettings.PoolSize = 1;
        var instance = InstanceFixture.Create("PooledWaits");
        var first = await instance.BuildPooled();

        var waiting = instance.BuildPooled();
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.False(waiting.IsCompleted);

        // twice, which must not release it twice
        await first.DisposeAsync();
        await first.DisposeAsync();

        await using (await waiting)
        {
            var blocked = instance.BuildPooled();
            await Task.Delay(200, TestContext.Current.CancellationToken);
            Assert.False(blocked.IsCompleted);
            await (await waiting).DisposeAsync();
            await (await blocked).DisposeAsync();
        }

        await instance.Cleanup();
    }

    // Once the test has ended the transaction, a write would be seen by the next test
    [Fact]
    public async Task WriteAfterTransactionThrows()
    {
        ElforynSettings.PoolSize = 1;
        var instance = InstanceFixture.Create("PooledAfterTransaction");

        await using (var database = await instance.BuildPooled())
        {
            await database.Transaction!.RollbackAsync(TestContext.Current.CancellationToken);
            await AssertReadOnly(database.Connection);
            await using var connection = await database.OpenNewConnection();
            await AssertReadOnly(connection);
        }

        await using (var database = await instance.BuildPooled())
        {
            Assert.Equal(0, await database.Count<TestEntity>());
        }

        await instance.Cleanup();
    }

    static async Task AssertReadOnly(NpgsqlConnection connection)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => Server.Execute(connection, """insert into "TestEntities" ("Name") values ('value')"""));
        Assert.Equal("25006", exception.SqlState);
    }

    // PostgreSQL rejects every command after an error in a transaction.
    // EF avoids that by making a savepoint before it saves.
    [Fact]
    public async Task CanContinueAfterFailedSave()
    {
        ElforynSettings.PoolSize = 1;
        var instance = InstanceFixture.Create("PooledFailedSave");

        await using (var database = await instance.BuildPooled())
        {
            await database.AddData(new TestEntity {Name = "value"});
            await using var context = database.NewDbContext();
            context.Add(new TestEntity {Name = null!});
            await Assert.ThrowsAsync<DbUpdateException>(
                () => context.SaveChangesAsync(TestContext.Current.CancellationToken));
            Assert.Equal(1, await database.Count<TestEntity>());
        }

        await instance.Cleanup();
    }

    [Fact]
    public async Task CleanupDropsPoolThatIsStillFilling()
    {
        ElforynSettings.PoolSize = 5;
        var instance = InstanceFixture.Create("PooledCleanup");
        await (await instance.BuildPooled()).DisposeAsync();
        await instance.Cleanup();

        Assert.Empty(await Server.DatabasesOf("PooledCleanup"));
    }

    // The connections of the first pool were closed by the server when its databases were dropped
    [Fact]
    public async Task CanStartAgainAfterCleanup()
    {
        ElforynSettings.PoolSize = 1;
        for (var i = 0; i < 2; i++)
        {
            var instance = InstanceFixture.Create("PooledAgain");
            await using (var database = await instance.BuildPooled())
            {
                Assert.Equal(0, await database.Count<TestEntity>());
            }

            await instance.Cleanup();
        }
    }

    [Fact]
    public async Task FailedFillIsReported()
    {
        // A template can not be dropped, so the second database of the pool can not be replaced
        var second = $"{InstanceFixture.TemplateName("PooledFailedFill")}_pooled2";
        await Server.Execute($"create database {second}");
        await Server.Execute($"alter database {second} is_template true");

        ElforynSettings.PoolSize = 3;
        var instance = InstanceFixture.Create("PooledFailedFill");
        var first = await instance.BuildPooled();

        // nothing will ever be available for this one, so it must fail rather than wait
        var exception = await Assert.ThrowsAsync<Exception>(
            () => instance.BuildPooled().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        Assert.Equal("Failed to build the pooled databases in the background.", exception.Message);
        Assert.IsType<PostgresException>(exception.InnerException);

        await first.DisposeAsync();
        await Server.Execute($"alter database {second} is_template false");
        await Server.Execute($"drop database {second}");
        await instance.Cleanup();
    }

    [Fact]
    public void PoolSizeMustNotBeZero() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ElforynSettings.PoolSize = 0);

    [Fact]
    public void PoolSizeFromEnvironment()
    {
        Assert.Equal(Environment.ProcessorCount, ElforynSettings.ResolvePoolSize(null));
        Assert.Equal(7, ElforynSettings.ResolvePoolSize("7"));
        Assert.Throws<ArgumentException>(() => ElforynSettings.ResolvePoolSize("0"));
        Assert.Throws<ArgumentException>(() => ElforynSettings.ResolvePoolSize("many"));
    }
}
