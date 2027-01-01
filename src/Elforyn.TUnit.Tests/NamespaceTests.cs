namespace SameNamespace;

// Two classes that differ only by class name, which has to be part of the database name.
// Otherwise they use the same database, and each drops the one the other is using.
public class FirstTests :
    PgTestBase<TheDbContext>
{
    [Test]
    public async Task DatabaseName() =>
        await Assert.That(Database.Name).IsEqualTo("SameNamespace.FirstTests_DatabaseName");
}

public class SecondTests :
    PgTestBase<TheDbContext>
{
    [Test]
    public async Task DatabaseName() =>
        await Assert.That(Database.Name).IsEqualTo("SameNamespace.SecondTests_DatabaseName");
}
