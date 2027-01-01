partial class Wrapper : IDisposable
{
    string connectionString;
    string templateName;
    string sharedDbName;
    string cloneComment;
    Func<NpgsqlConnection, Task>? callback;
    SemaphoreSlim semaphoreSlim = new(1, 1);
    SemaphoreSlim sharedLock = new(1, 1);
    bool sharedCreated;
    Task startupTask = null!;

    public Wrapper(
        string connectionString,
        string name,
        Func<NpgsqlConnection, Task>? callback = null)
    {
        ElforynLogging.WrapperCreated = true;
        this.connectionString = connectionString;
        var lowerName = name.ToLowerInvariant();
        templateName = TruncateIdentifier($"elforyn_{lowerName}");
        sharedDbName = $"shared_{lowerName}";
        cloneComment = $"Elforyn clone of {templateName}";
        this.callback = callback;
    }

    [Time("Name: '{name}'")]
    public async Task<NpgsqlConnection> CreateDatabaseFromTemplate(string name)
    {
        if (string.Equals(name, "template", StringComparison.OrdinalIgnoreCase))
        {
            throw new("The database name 'template' is reserved.");
        }

        var dbName = BuildDbName(name);

        await startupTask;

        await using (var masterConnection = await OpenMasterConnection())
        {
            // The comment is how DeleteInstance finds the databases that belong to this template
            await masterConnection.ExecuteCommandAsync($"""DROP DATABASE IF EXISTS "{dbName}" WITH (FORCE); CREATE DATABASE "{dbName}" TEMPLATE "{templateName}"; COMMENT ON DATABASE "{dbName}" IS '{cloneComment.Replace("'", "''")}'""");
        }

        var dbConnectionString = ElforynSettings.BuildConnectionString(connectionString, dbName);
        var resultConnection = new NpgsqlConnection(dbConnectionString);
        await resultConnection.OpenAsync();
        return resultConnection;
    }

    public void Start(DateTime timestamp, Func<NpgsqlConnection, Task> buildTemplate)
    {
        var stopwatch = Stopwatch.StartNew();
        InnerStart(timestamp, buildTemplate);
        var message = $"Start `{templateName}` {stopwatch.ElapsedMilliseconds}ms.";
        ElforynLogging.Log(message);
    }

    public Task AwaitStart() => startupTask;

    public async Task<NpgsqlConnection> OpenExistingDatabase(string name, bool readOnly = false, bool pool = false)
    {
        await startupTask;
        var dbConnectionString = ElforynSettings.BuildConnectionString(connectionString, BuildDbName(name), readOnly, pool);
        var connection = new NpgsqlConnection(dbConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    public async Task<NpgsqlConnection> OpenSharedDatabase(
        Func<NpgsqlConnection, Task>? initialize = null)
    {
        await sharedLock.WaitAsync();
        try
        {
            if (!sharedCreated)
            {
                await using var initConnection = await CreateDatabaseFromTemplate(sharedDbName);
                if (initialize != null)
                {
                    await initialize(initConnection);
                }

                sharedCreated = true;
            }
        }
        finally
        {
            sharedLock.Release();
        }

        return await OpenExistingDatabase(sharedDbName, readOnly: true);
    }

    void InnerStart(DateTime timestamp, Func<NpgsqlConnection, Task> buildTemplate) =>
        startupTask = CreateTemplate(timestamp, buildTemplate);

    [Time("Timestamp: '{timestamp}'")]
    async Task CreateTemplate(
        DateTime timestamp,
        Func<NpgsqlConnection, Task> buildTemplate)
    {
        await using var masterConnection = await OpenMasterConnection();

        ElforynLogging.LogIfVerbose($"ServerVersion: {masterConnection.ServerVersion}");

        await LockTemplate(masterConnection);
        try
        {
            await EnsureTemplate(masterConnection, timestamp, buildTemplate);
        }
        finally
        {
            await UnlockTemplate(masterConnection);
        }
    }

    async Task EnsureTemplate(
        NpgsqlConnection masterConnection,
        DateTime timestamp,
        Func<NpgsqlConnection, Task> buildTemplate)
    {
        // Check if template database exists
        var templateExists = await DatabaseExists(masterConnection, templateName);

        if (templateExists)
        {
            // Check stored timestamp via database comment
            var storedTimestamp = await GetDatabaseTimestamp(masterConnection, templateName);
            if (storedTimestamp == timestamp)
            {
                ElforynLogging.LogIfVerbose("Not modified so skipping rebuild");

                if (callback != null)
                {
                    var templateConnectionString = ElforynSettings.BuildConnectionString(connectionString, templateName);
                    // Need to allow connections to template temporarily
                    await masterConnection.ExecuteCommandAsync($"""ALTER DATABASE "{templateName}" WITH ALLOW_CONNECTIONS true""");
                    await using (var templateConnection = new NpgsqlConnection(templateConnectionString))
                    {
                        await templateConnection.OpenAsync();
                        await callback(templateConnection);
                    }
                    await masterConnection.ExecuteCommandAsync($"""ALTER DATABASE "{templateName}" WITH ALLOW_CONNECTIONS false IS_TEMPLATE true""");
                }

                return;
            }

            // Timestamp mismatch - rebuild
            await DropTemplateDatabase(masterConnection);
        }

        // Create new template database
        await masterConnection.ExecuteCommandAsync($"""CREATE DATABASE "{templateName}" """);

        var connStr = ElforynSettings.BuildConnectionString(connectionString, templateName);
        await using (var templateConnection = new NpgsqlConnection(connStr))
        {
            await templateConnection.OpenAsync();
            await buildTemplate(templateConnection);
            if (callback != null)
            {
                await callback(templateConnection);
            }
            // Compact the template database to minimize file-level copy size
            await templateConnection.ExecuteCommandAsync("VACUUM FULL");
        }

        // Store timestamp as a database comment
        var timestampStr = timestamp.ToString("O");
        await masterConnection.ExecuteCommandAsync($"""COMMENT ON DATABASE "{templateName}" IS '{timestampStr}'""");

        // Mark as template and disallow connections
        await masterConnection.ExecuteCommandAsync($"""ALTER DATABASE "{templateName}" WITH ALLOW_CONNECTIONS false IS_TEMPLATE true""");
    }

    // Several processes can start against the same template: a test run with --report-trx starts the
    // test executable twice, and the same tests can be run from the command line and an IDE at once.
    // An advisory lock lets the first build the template, and the rest wait and then use it.
    // If a process dies, the server closes its connection, which releases the lock.
    async Task LockTemplate(NpgsqlConnection masterConnection)
    {
        await using var command = masterConnection.CreateCommand();
        command.CommandText = "SELECT pg_advisory_lock(@key)";
        command.Parameters.AddWithValue("key", TemplateLockKey());
        // The process holding the lock can take as long as it needs to build the template
        command.CommandTimeout = 0;
        await command.ExecuteNonQueryAsync();
    }

    // Closing the connection is not enough, since ConnectionBuilder can turn on connection pooling
    async Task UnlockTemplate(NpgsqlConnection masterConnection)
    {
        // A broken connection has already released the lock. Unlocking would hide the original exception.
        if (masterConnection.State != System.Data.ConnectionState.Open)
        {
            return;
        }

        await using var command = masterConnection.CreateCommand();
        command.CommandText = "SELECT pg_advisory_unlock(@key)";
        command.Parameters.AddWithValue("key", TemplateLockKey());
        await command.ExecuteNonQueryAsync();
    }

    long TemplateLockKey() =>
        BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes(templateName)));

    static async Task<bool> DatabaseExists(NpgsqlConnection connection, string dbName)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM pg_database WHERE datname = @name";
        cmd.Parameters.AddWithValue("name", dbName);
        var result = await cmd.ExecuteScalarAsync();
        return result is not null;
    }

    static async Task<DateTime?> GetDatabaseTimestamp(NpgsqlConnection connection, string dbName)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT pg_catalog.shobj_description(d.oid, 'pg_database') FROM pg_database d WHERE d.datname = @name";
        cmd.Parameters.AddWithValue("name", dbName);
        var result = await cmd.ExecuteScalarAsync();
        if (result is string comment && DateTime.TryParse(comment, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
        {
            return dt;
        }

        return null;
    }

    async Task<NpgsqlConnection> OpenMasterConnection()
    {
        var masterConnectionString = ElforynSettings.BuildConnectionString(connectionString, "postgres");
        var connection = new NpgsqlConnection(masterConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    [Time("dbName: '{dbName}'")]
    public async Task DeleteDatabase(string dbName)
    {
        var fullName = BuildDbName(dbName);
        await using var connection = await OpenMasterConnection();
        await connection.ExecuteCommandAsync($"""DROP DATABASE IF EXISTS "{fullName}" WITH (FORCE)""");
    }

    [Time]
    public async Task DeleteInstance()
    {
        // Otherwise a template or pool that is still being built would be left behind.
        // If the start failed there can still be databases from an earlier run to drop.
        await startupTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await WaitForPoolFill();

        await using var connection = await OpenMasterConnection();
        await LockTemplate(connection);
        try
        {
            foreach (var clone in await GetClones(connection))
            {
                await connection.ExecuteCommandAsync($"""DROP DATABASE IF EXISTS "{clone}" WITH (FORCE)""");
            }

            await DropTemplateDatabase(connection);
        }
        finally
        {
            await UnlockTemplate(connection);
        }

        Dispose();
    }

    // Includes those from earlier runs. Matching on the name would not be enough to tell them from
    // another instance, since the name of one template can start with the name of another.
    async Task<List<string>> GetClones(NpgsqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT datname FROM pg_database WHERE pg_catalog.shobj_description(oid, 'pg_database') = @comment";
        command.Parameters.AddWithValue("comment", cloneComment);
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    async Task DropTemplateDatabase(NpgsqlConnection connection)
    {
        if (!await DatabaseExists(connection, templateName))
        {
            return;
        }

        if (await IsTemplate(connection, templateName))
        {
            await connection.ExecuteCommandAsync($"""ALTER DATABASE "{templateName}" IS_TEMPLATE false""");
        }

        await connection.ExecuteCommandAsync($"""DROP DATABASE IF EXISTS "{templateName}" WITH (FORCE)""");
    }

    static async Task<bool> IsTemplate(NpgsqlConnection connection, string dbName)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT datistemplate FROM pg_database WHERE datname = @name";
        command.Parameters.AddWithValue("name", dbName);
        var result = await command.ExecuteScalarAsync();
        return result is true;
    }

    string BuildDbName(string name) =>
        TruncateIdentifier($"{templateName}_{name}".ToLowerInvariant());

    // PostgreSQL limits an identifier to 63 bytes, and cuts off the rest
    static string TruncateIdentifier(string name)
    {
        const int maxIdentifierLength = 63;
        var bytes = Encoding.UTF8.GetBytes(name);
        if (bytes.Length <= maxIdentifierLength)
        {
            return name;
        }

        var length = maxIdentifierLength - 9;
        // Step back to the start of a character, so as not to keep part of one
        while ((bytes[length] & 0b1100_0000) == 0b1000_0000)
        {
            length--;
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes))[..8];
        return $"{Encoding.UTF8.GetString(bytes, 0, length)}_{hash}";
    }

    public void Dispose() => semaphoreSlim.Dispose();
}
