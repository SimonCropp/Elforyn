using System.Reflection;
using System.Reflection.Emit;

public class DbAttributeReaderTests
{
    [AttributeUsage(AttributeTargets.All)]
    public sealed class SharedAttribute : Attribute;

    [AttributeUsage(AttributeTargets.All)]
    public sealed class PooledAttribute : Attribute;

    [AttributeUsage(AttributeTargets.All)]
    public sealed class NewAttribute : Attribute;

    [AttributeUsage(AttributeTargets.All)]
    public sealed class NoAttribute : Attribute;

    public class Plain
    {
        public static void None()
        {
        }

        [Shared]
        public static void Shared()
        {
        }

        [Pooled]
        public static void Pooled()
        {
        }

        [Shared, Pooled]
        public static void SharedAndPooled()
        {
        }

        [Pooled, New]
        public static void PooledAndNew()
        {
        }

        [No]
        public static void No()
        {
        }

        [No, New]
        public static void NoAndNew()
        {
        }
    }

    [No]
    public class NoClass
    {
        public static void None()
        {
        }

        [Pooled]
        public static void Pooled()
        {
        }
    }

    [Shared]
    public class SharedClass
    {
        public static void None()
        {
        }

        [Pooled]
        public static void Pooled()
        {
        }

        [New]
        public static void New()
        {
        }
    }

    [New]
    public class NewClass
    {
        public static void None()
        {
        }

        [Pooled]
        public static void Pooled()
        {
        }
    }

    [Shared, Pooled]
    public class BothClass
    {
        [Pooled]
        public static void Pooled()
        {
        }
    }

    public class DerivedFromSharedClass : SharedClass;

    static Assembly noneAssembly = typeof(DbAttributeReaderTests).Assembly;
    static Assembly pooledAssembly = BuildAssembly(typeof(PooledAttribute));
    static Assembly bothAssembly = BuildAssembly(typeof(SharedAttribute), typeof(PooledAttribute));

    static Assembly BuildAssembly(params Type[] attributes) =>
        AssemblyBuilder.DefineDynamicAssembly(
            new($"DbAttributeReaderTests_{Guid.NewGuid():N}"),
            AssemblyBuilderAccess.Run,
            attributes.Select(_ => new CustomAttributeBuilder(_.GetConstructor(Type.EmptyTypes)!, [])));

    static DbMode Read<T>(string method, Assembly assembly) =>
        DbAttributeReader.Read<SharedAttribute, PooledAttribute, NewAttribute, NoAttribute>(
            typeof(T).GetMethod(method, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)!,
            typeof(T),
            assembly);

    [Fact]
    public void NoAttributes() =>
        Assert.Equal(DbMode.New, Read<Plain>("None", noneAssembly));

    [Fact]
    public void MethodLevel()
    {
        Assert.Equal(DbMode.Shared, Read<Plain>("Shared", noneAssembly));
        Assert.Equal(DbMode.Pooled, Read<Plain>("Pooled", noneAssembly));
    }

    [Fact]
    public void ClassLevel() =>
        Assert.Equal(DbMode.Shared, Read<SharedClass>("None", noneAssembly));

    [Fact]
    public void ClassLevelIsInherited() =>
        Assert.Equal(DbMode.Shared, Read<DerivedFromSharedClass>("None", noneAssembly));

    [Fact]
    public void AssemblyLevel() =>
        Assert.Equal(DbMode.Pooled, Read<Plain>("None", pooledAssembly));

    [Fact]
    public void MethodOverridesClass() =>
        Assert.Equal(DbMode.Pooled, Read<SharedClass>("Pooled", noneAssembly));

    [Fact]
    public void MethodOverridesAssembly() =>
        Assert.Equal(DbMode.Shared, Read<Plain>("Shared", pooledAssembly));

    [Fact]
    public void ClassOverridesAssembly() =>
        Assert.Equal(DbMode.Shared, Read<SharedClass>("None", pooledAssembly));

    [Fact]
    public void NewMethodOptsOutOfClass() =>
        Assert.Equal(DbMode.New, Read<SharedClass>("New", noneAssembly));

    [Fact]
    public void NewClassOptsOutOfAssembly() =>
        Assert.Equal(DbMode.New, Read<NewClass>("None", pooledAssembly));

    [Fact]
    public void MethodOverridesNewClass() =>
        Assert.Equal(DbMode.Pooled, Read<NewClass>("Pooled", noneAssembly));

    [Fact]
    public void NoMethod() =>
        Assert.Equal(DbMode.None, Read<Plain>("No", pooledAssembly));

    [Fact]
    public void NoClassLevel() =>
        Assert.Equal(DbMode.None, Read<NoClass>("None", pooledAssembly));

    [Fact]
    public void MethodOverridesNoClass() =>
        Assert.Equal(DbMode.Pooled, Read<NoClass>("Pooled", noneAssembly));

    [Fact]
    public void NoAndNewOnMethodThrows()
    {
        var exception = Assert.Throws<Exception>(() => Read<Plain>("NoAndNew", noneAssembly));
        Assert.Equal("[PooledDb], [SharedDb], [NewDb] and [NoDb] are mutually exclusive. Use only one on a test method.", exception.Message);
    }

    [Fact]
    public void SharedAndPooledOnMethodThrows()
    {
        var exception = Assert.Throws<Exception>(() => Read<Plain>("SharedAndPooled", noneAssembly));
        Assert.Equal("[PooledDb], [SharedDb], [NewDb] and [NoDb] are mutually exclusive. Use only one on a test method.", exception.Message);
    }

    [Fact]
    public void PooledAndNewOnMethodThrows()
    {
        var exception = Assert.Throws<Exception>(() => Read<Plain>("PooledAndNew", noneAssembly));
        Assert.Equal("[PooledDb], [SharedDb], [NewDb] and [NoDb] are mutually exclusive. Use only one on a test method.", exception.Message);
    }

    [Fact]
    public void BothOnClassThrows()
    {
        var exception = Assert.Throws<Exception>(() => Read<BothClass>("Pooled", noneAssembly));
        Assert.Equal("[PooledDb], [SharedDb], [NewDb] and [NoDb] are mutually exclusive. Use only one on a test class.", exception.Message);
    }

    [Fact]
    public void BothOnAssemblyThrows()
    {
        var exception = Assert.Throws<Exception>(() => Read<Plain>("Pooled", bothAssembly));
        Assert.Equal("[PooledDb], [SharedDb], [NewDb] and [NoDb] are mutually exclusive. Use only one on an assembly.", exception.Message);
    }
}
