// Finds out if the transaction a test was given has been committed. The state of the NpgsqlTransaction is not
// enough, since a test can commit with SQL, or commit and then start another transaction.
//
// PostgreSQL keeps what SET did in a transaction only if that transaction is committed. So the setting still has a
// value once the transaction has ended only if it was.
static class TransactionMarker
{
    public const string Sql = "SET elforyn.committed = 'true'";

    // To be called once the transaction has ended
    public static async Task<bool> WasCommitted(NpgsqlConnection connection)
    {
        try
        {
            await using var command = connection.CreateCommand();
            // The second argument stops it throwing when there is no such setting
            command.CommandText = "SELECT current_setting('elforyn.committed', true)";
            return await command.ExecuteScalarAsync() is "true";
        }
        catch (Exception exception)
        {
            // For example, the test closed the connection. So it is not known, and has to be assumed.
            ElforynLogging.LogIfVerbose($"Could not check if the transaction was committed: {exception.Message}");
            return true;
        }
    }
}
