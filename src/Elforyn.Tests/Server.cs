// Looks at the PostgreSQL server directly, rather than through the code being tested
static class Server
{
    // The template and everything created from it. Not those of a linked worktree, which has the same name
    // with a suffix, and can be running the same tests at the same time.
    public static async Task<List<string>> DatabasesOf(string storage)
    {
        var template = InstanceFixture.TemplateName(storage);
        var names = await DatabasesStartingWith(template);
        return names
            .Where(_ => !_[template.Length..].StartsWith("_wt_"))
            .ToList();
    }

    public static async Task<List<string>> DatabasesStartingWith(string prefix)
    {
        await using var connection = await Open();
        await using var command = connection.CreateCommand();
        command.CommandText = "select datname from pg_database where starts_with(datname, @prefix) order by datname";
        command.Parameters.AddWithValue("prefix", prefix);
        await using var reader = await command.ExecuteReaderAsync();
        List<string> names = [];
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    public static async Task<long> ConnectionCount(string database)
    {
        await using var connection = await Open();
        await using var command = connection.CreateCommand();
        command.CommandText = "select count(*) from pg_stat_activity where datname = @database";
        command.Parameters.AddWithValue("database", database);
        return (long) (await command.ExecuteScalarAsync())!;
    }

    // The server notices a closed connection slightly after the client closes it
    public static async Task AssertNoConnections(string database)
    {
        for (var i = 0; i < 50; i++)
        {
            if (await ConnectionCount(database) == 0)
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"There are still connections to {database}");
    }

    // For databases that something other than the test can be in the middle of dropping
    public static async Task AssertNoDatabases(string prefix)
    {
        for (var i = 0; i < 300; i++)
        {
            if ((await DatabasesStartingWith(prefix)).Count == 0)
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"There are still databases that start with {prefix}");
    }

    public static async Task Execute(string sql)
    {
        await using var connection = await Open();
        await Execute(connection, sql);
    }

    public static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    public static async Task<NpgsqlConnection> Open()
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionSettings.ConnectionString)
        {
            Database = "postgres",
            Pooling = false
        };
        var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }
}
