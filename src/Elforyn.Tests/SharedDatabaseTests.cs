public class SharedDatabaseTests(SharedDatabaseTests.Fixture fixture) :
    IClassFixture<SharedDatabaseTests.Fixture>
{
    public class Fixture() :
        InstanceFixture("SharedDatabaseTests");

    // read_only_sql_transaction
    const string readOnlyError = "25006";

    PgInstance<TestDbContext> instance = fixture.Instance;

    [Fact]
    public async Task SaveChangesThrows()
    {
        await using var database = await instance.BuildShared();
        database.Context.Add(new TestEntity {Name = "blocked"});
        var exception = await Assert.ThrowsAsync<Exception>(
            () => database.Context.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Contains("Writes are not supported on shared databases", exception.Message);
    }

    // ExecuteUpdate, ExecuteDelete and raw SQL bypass SaveChanges
    [Fact]
    public async Task ExecuteUpdateThrows()
    {
        await using var database = await instance.BuildShared();
        await AssertReadOnly(
            () => database.Context.TestEntities.ExecuteUpdateAsync(
                _ => _.SetProperty(entity => entity.Name, "blocked")));
    }

    [Fact]
    public async Task ExecuteDeleteThrows()
    {
        await using var database = await instance.BuildShared();
        await AssertReadOnly(() => database.NoTrackingContext.TestEntities.ExecuteDeleteAsync());
    }

    [Fact]
    public async Task ExecuteSqlThrows()
    {
        await using var database = await instance.BuildShared();
        await AssertReadOnly(
            () => database.Context.Database.ExecuteSqlRawAsync("""delete from "TestEntities" """));
    }

    [Fact]
    public async Task ConnectionThrows()
    {
        await using var database = await instance.BuildShared();
        await AssertReadOnly(() => Insert(database.Connection));
    }

    [Fact]
    public async Task NewConnectionThrows()
    {
        await using var database = await instance.BuildShared();
        await using var connection = await database.OpenNewConnection();
        await AssertReadOnly(() => Insert(connection));
    }

    [Fact]
    public async Task ScopeThrows()
    {
        await using var database = await instance.BuildShared();
        await using var scope = database.CreateAsyncScope();
        await AssertReadOnly(() => Insert(scope.ServiceProvider.GetRequiredService<NpgsqlConnection>()));
    }

    [Fact]
    public async Task QueriesAreAllowed()
    {
        await using var database = await instance.BuildShared();
        await database.Context.TestEntities.CountAsync(TestContext.Current.CancellationToken);
        await database.Context.Database
            .SqlQueryRaw<int>("select 1")
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TransactionWritesAreRolledBack()
    {
        await using (var database = await instance.BuildShared(useTransaction: true))
        {
            await database.AddData(new TestEntity {Name = "one"});
            await database.AddDataUntracked(new TestEntity {Name = "two"}, new TestEntity {Name = "three"});
            await Insert(database.Connection);
            Assert.Equal(4, await database.Count<TestEntity>());
        }

        await using var next = await instance.BuildShared();
        Assert.Equal(0, await next.Count<TestEntity>());
    }

    // A second connection is outside the transaction, so what it wrote would not be rolled back
    [Fact]
    public async Task TransactionNewConnectionThrows()
    {
        await using var database = await instance.BuildShared(useTransaction: true);
        await using var connection = await database.OpenNewConnection();
        await AssertReadOnly(() => Insert(connection));
    }

    [Fact]
    public async Task TransactionScopeSeesData()
    {
        await using var database = await instance.BuildShared(useTransaction: true);
        await database.AddData(new TestEntity {Name = "value"});

        await using (var scope = database.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
            Assert.Equal(1, await context.TestEntities.CountAsync(TestContext.Current.CancellationToken));
        }

        // and the scope has not closed the connection it shared
        Assert.Equal(1, await database.Count<TestEntity>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TransactionFinishedByTest(bool commit)
    {
        var database = await instance.BuildShared(useTransaction: true);
        if (commit)
        {
            await database.Transaction!.CommitAsync(TestContext.Current.CancellationToken);
        }
        else
        {
            await database.Transaction!.RollbackAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, await database.Count<TestEntity>());
        await using (var context = database.NewDbContext())
        {
            Assert.Equal(0, await context.TestEntities.CountAsync(TestContext.Current.CancellationToken));
        }

        await database.DisposeAsync();
        Assert.Equal(System.Data.ConnectionState.Closed, database.Connection.State);
    }

    static Task Insert(NpgsqlConnection connection) =>
        Server.Execute(connection, """insert into "TestEntities" ("Name") values ('value')""");

    static async Task AssertReadOnly(Func<Task> action)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(action);
        Assert.Equal(readOnlyError, exception.SqlState);
    }
}
