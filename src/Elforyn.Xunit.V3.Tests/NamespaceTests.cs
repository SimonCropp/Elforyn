namespace SameNamespace;

// Two classes that differ only by class name, which has to be part of the database name.
// Otherwise they use the same database, and each drops the one the other is using.
public class FirstTests :
    PgTestBase<TheDbContext>
{
    [Fact]
    public void DatabaseName() =>
        Assert.Equal("SameNamespace.FirstTests_DatabaseName", Database.Name);
}

public class SecondTests :
    PgTestBase<TheDbContext>
{
    [Fact]
    public void DatabaseName() =>
        Assert.Equal("SameNamespace.SecondTests_DatabaseName", Database.Name);
}
