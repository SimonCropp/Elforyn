namespace ElforynXunitV3;

public abstract partial class PgTestBase<T> :
    ILocalDbTestBase,
    IAsyncLifetime
    where T : DbContext
{
    Phase phase = Phase.Arrange;
    static PgInstance<T> pgInstance = null!;
    T actData = null!;
    T arrangeData = null!;

    bool isSharedDb;
    bool isPooledDb;
    bool isNoDb;

    public static void Initialize(
        string connectionString,
        ConstructInstance<T>? constructInstance = null,
        TemplateFromContext<T>? buildTemplate = null,
        Callback<T>? callback = null,
        DateTime? timestamp = null)
    {
        var callingAssembly = Assembly.GetCallingAssembly();
        ThrowIfInitialized();
        pgInstance = new(
            connectionString: connectionString,
            buildTemplate: buildTemplate,
            constructInstance: builder =>
            {
                builder.EnableRecording();
                return constructInstance == null ? BuildDbContext(builder) : constructInstance(builder);
            },
            storage: GetStorage(callingAssembly),
            callback: callback,
            timestamp: timestamp);
    }

    public virtual async ValueTask InitializeAsync()
    {
        if (pgInstance == null)
        {
            throw new("Call PgTestBase<T>.Initialize in a [ModuleInitializer] or in a static constructor.");
        }

        var methodInfo = GetCurrentMethodInfo();
        var mode = DbAttributeReader.Read<SharedDbAttribute, PooledDbAttribute, NewDbAttribute, NoDbAttribute>(methodInfo, GetType());
        isSharedDb = mode == DbMode.Shared;
        isPooledDb = mode == DbMode.Pooled;
        isNoDb = mode == DbMode.None;

        QueryFilter.Enable();
        if (isNoDb)
        {
            // ActData is what resumes recording, and a [NoDb] test has none,
            // so resume here to still record other activity such as sent messages
            Recording.Resume();
            return;
        }

        await Reset();
    }

    MethodInfo GetCurrentMethodInfo()
    {
        var testMethodName = TestContext.Current.TestMethod!.MethodName;
        return GetType()
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .First(_ => _.Name == testMethodName && !_.IsGenericMethod);
    }

    // Called before each combination. A [NoDb] test has nothing to reset, and can still use combinations.
    Task ILocalDbTestBase.Reset()
    {
        if (isNoDb)
        {
            return Task.CompletedTask;
        }

        return Reset();
    }

    public async Task Reset()
    {
        ThrowIfNoDb();
        phase = Phase.Arrange;
        var type = GetType().FullName!;
        var member = GetMemberName();
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if(Database != null)
        {
            if (isSharedDb || isPooledDb)
            {
                await Database.DisposeAsync();
            }
            else
            {
                await Database.Delete();
            }
        }

        if (isPooledDb)
        {
            Database = await pgInstance.BuildPooled();
        }
        else if (isSharedDb)
        {
            Database = await pgInstance.BuildShared();
        }
        else
        {
            // Not the overload that takes a file path, since that removes what follows the last dot,
            // which in the full name of a type is the class
            Database = await pgInstance.Build($"{type}_{member}");
        }

        Database.NoTrackingContext.DisableRecording();
        arrangeData = Database.Context;
        arrangeData.DisableRecording();
        actData = Database.NewDbContext();
    }

    public static async Task Shutdown()
    {
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (pgInstance != null)
        {
            await pgInstance.Cleanup();
        }

        pgInstance = null!;
    }

    static void ThrowIfInitialized()
    {
        if (pgInstance != null)
        {
            throw new("Already initialized.");
        }
    }

    static T BuildDbContext(DbContextOptionsBuilder<T> builder)
    {
        var type = typeof(T);
        try
        {
            return (T)Activator.CreateInstance(type, builder.Options)!;
        }
        catch (Exception exception)
        {
            throw new($"Could not construct instance of T ({type.Name}). Either provide a constructInstance delegate or ensure T has a constructor that accepts DbContextOptions.", exception);
        }
    }

    static Storage GetStorage(Assembly callingAssembly) =>
        Storage.FromSuffix<T>($"{AttributeReader.GetSolutionName(callingAssembly)}_{AttributeReader.GetProjectName(callingAssembly)}");

    public PgDatabase<T> Database { get; private set; } = null!;

    void ThrowIfNoDb()
    {
        if (isNoDb)
        {
            throw new("The test is marked [NoDb], so it has no database. Remove [NoDb] to use ActData, AssertData, or Reset.");
        }
    }

    public virtual T ArrangeData
    {
        get
        {
            // Code under test often takes a context it never uses in a [NoDb] test,
            // so return null rather than throw
            if (isNoDb)
            {
                return null!;
            }

            if (phase == Phase.Act)
            {
                throw new("Phase has already moved to Act. Check for a ActData usage in the preceding code.");
            }

            if (phase == Phase.Assert)
            {
                throw new("Phase has already moved to Assert. Check for a AssertData usage in the preceding code.");
            }

            return arrangeData;
        }
    }

    public virtual T ActData
    {
        get
        {
            ThrowIfNoDb();
            if (phase == Phase.Act)
            {
                return actData;
            }

            if (phase == Phase.Assert)
            {
                throw new("Phase has already moved to Assert. Check for a AssertData usage in the preceding code.");
            }

            Recording.Resume();
            phase = Phase.Act;
            arrangeData.Dispose();
            return actData;
        }
    }

    public virtual T AssertData
    {
        get
        {
            ThrowIfNoDb();
            if (phase == Phase.Assert)
            {
                return Database.NoTrackingContext;
            }

            phase = Phase.Assert;
            arrangeData.Dispose();
            actData.Dispose();

            QueryFilter.Disable();
            if (Recording.IsRecording())
            {
                Recording.Pause();
            }

            return Database.NoTrackingContext;
        }
    }

    protected PgTestBase()
    {
        CombinationCallback.SetInstance(this);
        // Enable and Recording needs to be at the top of the AsyncLocal stack
        QueryFilter.Enable();
        Recording.Start();
        Recording.Pause();
        instance.Value = this;
    }

    static AsyncLocal<PgTestBase<T>?> instance = new();

    public static PgTestBase<T> Instance
    {
        get
        {
            var value = instance.Value;
            if (value == null)
            {
                throw new("No current value");
            }

            return value;
        }
    }

    static string GetMemberName()
    {
        var method = TestContext.Current.TestMethod!.MethodName;
        var test = TestContext.Current.Test;
        object?[]? arguments = null;
        if (test is IXunitTest xunitTest)
        {
            arguments = xunitTest.TestMethodArguments;
        }

        if (arguments == null || arguments.Length == 0)
        {
            return method;
        }

        var args = string.Join(
            ' ',
            arguments.Select(VerifierSettings.GetNameForParameter));
        return $"{method}_{args}";
    }

    public virtual async ValueTask DisposeAsync()
    {
        // ReSharper disable ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract

        if (actData != null)
        {
            await actData.DisposeAsync();
        }

        if (Database != null)
        {
            if (!isSharedDb && !isPooledDb && BuildServerDetector.Detected)
            {
                ElforynLogging.LogIfVerbose($"Purging {Database.Name}");
                await Database.Delete();
            }
            else
            {
                await Database.DisposeAsync();
            }
        }

        // ReSharper restore ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        instance.Value = null;
    }
}
