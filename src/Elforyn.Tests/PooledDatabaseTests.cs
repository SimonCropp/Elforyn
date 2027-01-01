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

    // Npgsql uses the same object for the transaction of both tests
    [Fact]
    public async Task DisposingAgainDoesNotEndNextTransaction()
    {
        ElforynSettings.PoolSize = 1;
        var instance = InstanceFixture.Create("PooledDisposedAgain");
        var first = await Lease(instance);
        await first.DisposeAsync();

        await using (var second = await Lease(instance))
        {
            Assert.Same(first.Transaction, second.Transaction);
            await second.AddData(new TestEntity {Name = "one"});

            await first.DisposeAsync();
            await first.Delete();

            await second.AddData(new TestEntity {Name = "two"});
            Assert.Equal(2, await second.Count<TestEntity>());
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

    [Fact]
    public Task CommitIsNotSeenByNextTest() =>
        AssertReplaced(_ => _.Transaction!.CommitAsync(TestContext.Current.CancellationToken));

    // The last two are still in a transaction when the test ends, but not the one that is rolled back for it
    [Theory]
    [InlineData("commit")]
    [InlineData("commit and chain")]
    [InlineData("commit; begin")]
    public Task CommitSqlIsNotSeenByNextTest(string sql) =>
        AssertReplaced(_ => Server.Execute(_.Connection, sql));

    // Npgsql uses the same object for both transactions
    [Fact]
    public Task CommitThenNewTransactionIsNotSeenByNextTest() =>
        AssertReplaced(
            async _ =>
            {
                await _.Transaction!.CommitAsync(TestContext.Current.CancellationToken);
                await _.Connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
            });

    [Fact]
    public Task CommitThenCloseIsNotSeenByNextTest() =>
        AssertReplaced(
            async _ =>
            {
                await _.Transaction!.CommitAsync(TestContext.Current.CancellationToken);
                await _.Connection.CloseAsync();
            });

    static async Task AssertReplaced(Func<PgDatabase<TestDbContext>, Task> commit)
    {
        ElforynSettings.PoolSize = 1;
        var instance = InstanceFixture.Create("PooledCommitted");

        uint committed;
        await using (var database = await Lease(instance))
        {
            committed = await DatabaseId(database.Connection);
            await database.AddData(new TestEntity {Name = "value"});
            await commit(database);
        }

        await using (var database = await Lease(instance))
        {
            Assert.Equal(0, await database.Count<TestEntity>());
            Assert.NotEqual(committed, await DatabaseId(database.Connection));
            // and it is usable
            await database.AddData(new TestEntity {Name = "value"});
        }

        await instance.Cleanup();
    }

    // Replacing the database costs as much as a database per test, so it must only happen after a commit
    [Fact]
    public async Task DatabaseIsKeptWhenNothingIsCommitted()
    {
        ElforynSettings.PoolSize = 1;
        var instance = InstanceFixture.Create("PooledKept");
        Func<PgDatabase<TestDbContext>, Task>[] actions =
        [
            _ => Task.CompletedTask,
            _ => _.Transaction!.RollbackAsync(TestContext.Current.CancellationToken),
            _ => _.Transaction!.DisposeAsync().AsTask(),
            _ => Server.Execute(_.Connection, "rollback"),
            _ => Assert.ThrowsAsync<PostgresException>(() => Server.Execute(_.Connection, "select 1/0")),
            async _ =>
            {
                await _.Transaction!.SaveAsync("point", TestContext.Current.CancellationToken);
                await _.Transaction!.RollbackAsync("point", TestContext.Current.CancellationToken);
            }
        ];

        List<uint> ids = [];
        foreach (var action in actions)
        {
            await using var database = await Lease(instance);
            Assert.Equal(0, await database.Count<TestEntity>());
            ids.Add(await DatabaseId(database.Connection));
            await database.AddData(new TestEntity {Name = "value"});
            await action(database);
        }

        await using (var database = await Lease(instance))
        {
            Assert.Equal(0, await database.Count<TestEntity>());
            ids.Add(await DatabaseId(database.Connection));
        }

        Assert.Single(ids.Distinct());
        await instance.Cleanup();
    }

    // Until it can be replaced, no test gets the database that has the committed data
    [Fact]
    public async Task FailedReplaceIsTriedAgain()
    {
        ElforynSettings.PoolSize = 1;
        var instance = InstanceFixture.Create("PooledReplace");
        var name = $"{InstanceFixture.TemplateName("PooledReplace")}_pooled1";

        await using (var database = await Lease(instance))
        {
            await database.AddData(new TestEntity {Name = "value"});
            await database.Transaction!.CommitAsync(TestContext.Current.CancellationToken);
        }

        // A template can not be dropped
        await Server.Execute($"alter database {name} is_template true");
        try
        {
            for (var i = 0; i < 2; i++)
            {
                await Assert.ThrowsAsync<PostgresException>(() => Lease(instance));
            }
        }
        finally
        {
            await Server.Execute($"alter database {name} is_template false");
        }

        await using (var database = await Lease(instance))
        {
            Assert.Equal(0, await database.Count<TestEntity>());
        }

        await instance.Cleanup();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CanReadAfterTransaction(bool commit)
    {
        ElforynSettings.PoolSize = 1;
        var instance = InstanceFixture.Create("PooledRead");

        await using (var database = await Lease(instance))
        {
            await database.AddData(new TestEntity {Name = "value"});
            await using var before = database.NewDbContext();
            var expected = 0;
            if (commit)
            {
                await database.Transaction!.CommitAsync(TestContext.Current.CancellationToken);
                expected = 1;
            }
            else
            {
                await database.Transaction!.RollbackAsync(TestContext.Current.CancellationToken);
            }

            // The contexts from before the transaction ended
            foreach (var context in (TestDbContext[]) [database.Context, database.NoTrackingContext, before])
            {
                Assert.Equal(expected, await context.TestEntities.CountAsync(TestContext.Current.CancellationToken));
                // ReSharper disable once MethodHasAsyncOverload
                Assert.Equal(expected, context.TestEntities.Count());
            }

            await using (var context = database.NewDbContext())
            {
                Assert.Equal(expected, await context.TestEntities.CountAsync(TestContext.Current.CancellationToken));
                context.Add(new TestEntity {Name = "another"});
                var exception = await Assert.ThrowsAsync<DbUpdateException>(
                    () => context.SaveChangesAsync(TestContext.Current.CancellationToken));
                Assert.Equal("25006", Assert.IsType<PostgresException>(exception.InnerException).SqlState);
            }

            await using var scope = database.CreateAsyncScope();
            var scoped = scope.ServiceProvider.GetRequiredService<TestDbContext>();
            Assert.Equal(expected, await scoped.TestEntities.CountAsync(TestContext.Current.CancellationToken));
        }

        await instance.Cleanup();
    }

    // So a database that is never returned to the pool fails the test, rather than hangs it
    static Task<PgDatabase<TestDbContext>> Lease(PgInstance<TestDbContext> instance) =>
        instance.BuildPooled().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

    // Differs once the database has been dropped and created again
    static async Task<uint> DatabaseId(NpgsqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "select oid from pg_database where datname = current_database()";
        return (uint) (await command.ExecuteScalarAsync())!;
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
