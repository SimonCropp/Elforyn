public class NoDbTests :
    PgTestBase<TheDbContext>
{
    [Fact]
    [NoDb]
    public void HasNoDatabase() =>
        Assert.Null(Database);

    [Fact]
    [NoDb]
    public void ArrangeDataIsNull() =>
        Assert.Null(ArrangeData);

    [Fact]
    [NoDb]
    public void ActDataThrows()
    {
        var exception = Assert.Throws<Exception>(() => _ = ActData);
        Assert.Contains("[NoDb]", exception.Message);
    }

    [Fact]
    [NoDb]
    public void IsRecording() =>
        Assert.True(Recording.IsRecording());

    [Fact]
    [NoDb]
    public Task ResetThrows() =>
        Assert.ThrowsAsync<Exception>(Reset);

    [Fact]
    [NoDb]
    public Task Combinations()
    {
        string[] inputs = ["a", "bb"];
        return Combination()
            .Verify(_ => _.Length, inputs);
    }

    [Fact]
    public void UnmarkedMethodHasDatabase() =>
        Assert.NotNull(Database);
}

[NoDb]
public class ClassLevelNoDbTests :
    PgTestBase<TheDbContext>
{
    [Fact]
    public void HasNoDatabase() =>
        Assert.Null(Database);

    [Fact]
    [PooledDb]
    public void MethodOverridesClass() =>
        Assert.NotNull(Database.Transaction);
}
