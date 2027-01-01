public class InstanceTests
{
    static DateTime timestamp = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // Each instance has its own connections and no knowledge of the others, the same as one per process
    [Fact]
    public async Task ConcurrentStarts()
    {
        var instances = Enumerable.Range(0, 5)
            .Select(_ => InstanceFixture.Create("ConcurrentStarts", timestamp))
            .ToList();

        var databases = await Task.WhenAll(instances.Select((instance, index) => instance.Build($"database{index}")));

        foreach (var database in databases)
        {
            Assert.Equal(0, await database.Count<TestEntity>());
            await database.DisposeAsync();
        }

        await instances[0].Cleanup();
    }

    // Opening a connection, and building a template, read the catalogs that are shared by every database on the
    // server. If a build also locked them, then it would deadlock with others that run at the same time.
    [Fact]
    public async Task BuildDoesNotLockSharedCatalogs()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var connection = await Server.Open();
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        // what was read stays locked against a rewrite until the transaction ends
        await Server.Execute(connection, "select from pg_authid, pg_tablespace, pg_database limit 1");

        var instance = InstanceFixture.Create("SharedCatalogs", timestamp);
        var database = await instance.Build("database").WaitAsync(TimeSpan.FromSeconds(20), cancellation);

        await database.DisposeAsync();
        await instance.Cleanup();
    }

    [Fact]
    public async Task CleanupDropsEverything()
    {
        // left by an earlier run, for example by a test that has since been renamed
        var previous = InstanceFixture.Create("CleanupDropsEverything", timestamp);
        await (await previous.Build("Renamed")).DisposeAsync();

        var instance = InstanceFixture.Create("CleanupDropsEverything", timestamp);
        await (await instance.Build("Disposed")).DisposeAsync();
        await (await instance.BuildShared()).DisposeAsync();
        await using var open = await instance.Build("Open");

        await instance.Cleanup();

        Assert.Empty(await Server.DatabasesOf("CleanupDropsEverything"));
    }

    [Fact]
    public async Task CleanupWhileStarting()
    {
        var instance = InstanceFixture.Create("CleanupWhileStarting", timestamp);
        await instance.Cleanup();

        Assert.Empty(await Server.DatabasesOf("CleanupWhileStarting"));
    }

    // Storage.FromSuffix gives one instance a name that starts with the name of another
    [Fact]
    public async Task CleanupKeepsOtherInstances()
    {
        var instance = InstanceFixture.Create("CleanupKeeps", timestamp);
        var other = InstanceFixture.Create("CleanupKeeps_Other", timestamp);
        await using var database = await other.Build("database");

        await instance.Cleanup();

        Assert.Equal(0, await database.Count<TestEntity>());
        await (await other.Build("another")).DisposeAsync();
        await other.Cleanup();
    }

    // PostgreSQL limits a name to 63 bytes, not characters
    [Theory]
    [InlineData("é")]
    [InlineData("名")]
    [InlineData("😀")]
    public async Task LongNonAsciiNames(string text)
    {
        var instance = InstanceFixture.Create($"LongNames{char.ConvertToUtf32(text, 0)}", timestamp);
        var name = string.Concat(Enumerable.Repeat(text, 40));

        await using var first = await instance.Build($"{name}1");
        await first.AddData(new TestEntity {Name = "value"});
        await using var second = await instance.Build($"{name}2");

        Assert.Equal(1, await first.Count<TestEntity>());
        Assert.Equal(0, await second.Count<TestEntity>());
        await instance.Cleanup();
    }

    [Fact]
    public async Task EntityThatIsEnumerable()
    {
        var instance = new PgInstance<EnumerableDbContext>(
            ConnectionSettings.ConnectionString,
            _ => new(_.Options));

        await using var database = await instance.Build();
        await database.AddData(
            new EnumerableEntity {Name = "single"},
            new List<object> {new EnumerableEntity {Name = "nested"}, new TestEntity {Name = "nested"}});
        // binds to AddData(IEnumerable<object>)
        var alone = new EnumerableEntity {Name = "alone"};
        await database.AddData(alone);

        Assert.Equal(3, await database.Count<EnumerableEntity>());
        Assert.Equal(1, await database.Count<TestEntity>());

        await database.RemoveData(alone);
        Assert.Equal(2, await database.Count<EnumerableEntity>());
        await instance.Cleanup();
    }

    public class EnumerableDbContext(DbContextOptions options) :
        DbContext(options)
    {
        public DbSet<TestEntity> TestEntities => Set<TestEntity>();
        public DbSet<EnumerableEntity> EnumerableEntities => Set<EnumerableEntity>();
    }

    public class EnumerableEntity :
        IEnumerable<string>
    {
        public int Id { get; set; }
        public string Name { get; set; } = null!;
        public IEnumerator<string> GetEnumerator() => Enumerable.Repeat(Name, 1).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
