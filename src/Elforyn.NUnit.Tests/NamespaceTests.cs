namespace SameNamespace;

// Two classes that differ only by class name, which has to be part of the database name.
// Otherwise they use the same database, and each drops the one the other is using.
[TestFixture]
public class FirstTests :
    PgTestBase<TheDbContext>
{
    [Test]
    public void DatabaseName() =>
        AreEqual("SameNamespace.FirstTests_DatabaseName", Database.Name);
}

[TestFixture]
public class SecondTests :
    PgTestBase<TheDbContext>
{
    [Test]
    public void DatabaseName() =>
        AreEqual("SameNamespace.SecondTests_DatabaseName", Database.Name);
}
