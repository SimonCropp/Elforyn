[TestClass]
public class NoDbTests :
    PgTestBase<TheDbContext>
{
    [TestMethod]
    [NoDb]
    public void HasNoDatabase() =>
        Assert.IsNull(Database);

    [TestMethod]
    [NoDb]
    public void ArrangeDataIsNull() =>
        Assert.IsNull(ArrangeData);

    [TestMethod]
    [NoDb]
    public void ActDataThrows()
    {
        var exception = Assert.ThrowsExactly<Exception>(() => _ = ActData);
        Assert.Contains("[NoDb]", exception.Message);
    }

    [TestMethod]
    [NoDb]
    public void IsRecording() =>
        Assert.IsTrue(Recording.IsRecording());

    [TestMethod]
    [NoDb]
    public async Task ResetThrows() =>
        await Assert.ThrowsExactlyAsync<Exception>(Reset);

    [TestMethod]
    [NoDb]
    public Task Combinations()
    {
        string[] inputs = ["a", "bb"];
        return Combination()
            .Verify(_ => _.Length, inputs);
    }

    [TestMethod]
    public void UnmarkedMethodHasDatabase() =>
        Assert.IsNotNull(Database);
}

[TestClass]
[NoDb]
public class ClassLevelNoDbTests :
    PgTestBase<TheDbContext>
{
    [TestMethod]
    public void HasNoDatabase() =>
        Assert.IsNull(Database);

    [TestMethod]
    [PooledDb]
    public void MethodOverridesClass() =>
        Assert.IsNotNull(Database.Transaction);
}
