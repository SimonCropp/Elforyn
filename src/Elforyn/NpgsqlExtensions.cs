static class NpgsqlExtensions
{
    public static async Task ExecuteCommandAsync(this NpgsqlConnection connection, string commandText)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = commandText;
        await command.ExecuteNonQueryAsync();
    }

    // False once it has been committed or rolled back
    public static bool IsActive(this NpgsqlTransaction transaction)
    {
        try
        {
            // Npgsql has no property for this. Connection is still set after a commit, but this throws.
            _ = transaction.IsolationLevel;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
