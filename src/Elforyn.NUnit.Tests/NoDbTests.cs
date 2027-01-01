[TestFixture]
public class NoDbTests :
    PgTestBase<TheDbContext>
{
    [Test]
    [NoDb]
    public void HasNoDatabase() =>
        IsNull(Database);

    [Test]
    [NoDb]
    public void ArrangeDataIsNull() =>
        IsNull(ArrangeData);

    [Test]
    [NoDb]
    public void ActDataThrows()
    {
        var exception = Throws<Exception>(() => _ = ActData)!;
        That(exception.Message, Does.Contain("[NoDb]"));
    }

    [Test]
    [NoDb]
    public void IsRecording() =>
        That(Recording.IsRecording(), Is.True);

    [Test]
    [NoDb]
    public void ResetThrows() =>
        ThrowsAsync<Exception>(Reset);

    [Test]
    [NoDb]
    public Task Combinations()
    {
        string[] inputs = ["a", "bb"];
        return Combination()
            .Verify(_ => _.Length, inputs);
    }

    [Test]
    public void UnmarkedMethodHasDatabase() =>
        IsNotNull(Database);
}

[TestFixture]
[NoDb]
public class ClassLevelNoDbTests :
    PgTestBase<TheDbContext>
{
    [Test]
    public void HasNoDatabase() =>
        IsNull(Database);

    [Test]
    [PooledDb]
    public void MethodOverridesClass() =>
        IsNotNull(Database.Transaction);
}
