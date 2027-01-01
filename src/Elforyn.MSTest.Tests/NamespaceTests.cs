namespace SameNamespace;

// Two classes that differ only by class name, which has to be part of the database name.
// Otherwise they use the same database, and each drops the one the other is using.
[TestClass]
public class FirstTests :
    PgTestBase<TheDbContext>
{
    [TestMethod]
    public void DatabaseName() =>
        Assert.AreEqual("SameNamespace.FirstTests_DatabaseName", Database.Name);
}

[TestClass]
public class SecondTests :
    PgTestBase<TheDbContext>
{
    [TestMethod]
    public void DatabaseName() =>
        Assert.AreEqual("SameNamespace.SecondTests_DatabaseName", Database.Name);
}
