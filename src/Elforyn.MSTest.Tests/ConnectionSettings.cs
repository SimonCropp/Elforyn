public static class ConnectionSettings
{
    [ModuleInitializer]
    public static void Initialize()
    {
        ConnectionString = Environment.GetEnvironmentVariable("Elforyn_ConnectionString") ??
                           "Username=postgres;Password=postgres;Host=localhost";

        ElforynSettings.ConnectionBuilder(_ => _.Timeout = 300);
        PgTestBase<TheDbContext>.Initialize(ConnectionString);
    }

    public static string ConnectionString { get; set; } = null!;
}
