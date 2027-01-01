public class ConnectionTests(ConnectionTests.Fixture fixture) :
    IClassFixture<ConnectionTests.Fixture>
{
    public class Fixture() :
        InstanceFixture("ConnectionTests");

    PgInstance<TestDbContext> instance = fixture.Instance;

    // Npgsql removes the password from the connection string of an opened connection,
    // so each of these would fail to authenticate
    [Fact]
    public async Task OpenNewConnection()
    {
        await using var database = await instance.Build();
        await using var connection = await database.OpenNewConnection();
        Assert.Equal(database.Connection.Database, connection.Database);
    }

    [Fact]
    public async Task NewConnectionOwnedDbContext()
    {
        await using var database = await instance.Build();
        await database.AddData(new TestEntity {Name = "value"});
        await using var context = database.NewConnectionOwnedDbContext();
        Assert.Equal(1, await context.TestEntities.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DbContextFactory()
    {
        await using var database = await instance.Build();
        IDbContextFactory<TestDbContext> factory = database;
        await using var context = factory.CreateDbContext();
        Assert.Equal(0, await context.TestEntities.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ScopeHasItsOwnConnection()
    {
        await using var database = await instance.Build();
        await using var scope = database.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        var connection = scope.ServiceProvider.GetRequiredService<NpgsqlConnection>();
        Assert.Same(connection, context.Database.GetDbConnection());
        Assert.NotSame(database.Connection, connection);
    }

    [Fact]
    public async Task ParallelScopes()
    {
        await using var database = await instance.Build();

        await Task.WhenAll(Query(), Query(), Query());

        async Task Query()
        {
            await using var scope = database.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
            for (var i = 0; i < 20; i++)
            {
                await context.TestEntities.CountAsync(TestContext.Current.CancellationToken);
            }
        }
    }

    [Fact]
    public async Task FailedSeedClosesConnection()
    {
        await Assert.ThrowsAsync<DbUpdateException>(
            () => instance.Build("FailedSeed", [new TestEntity {Name = null!}]));

        await Server.AssertNoConnections($"{InstanceFixture.TemplateName("ConnectionTests")}_failedseed");
    }
}
