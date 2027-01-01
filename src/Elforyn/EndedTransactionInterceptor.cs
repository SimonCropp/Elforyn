// EF is not told when a transaction it was given is committed or rolled back, and keeps adding it to each command.
// Npgsql throws for that, so every context made before the transaction ended could no longer be used.
class EndedTransactionInterceptor :
    DbCommandInterceptor
{
    public static readonly EndedTransactionInterceptor Instance = new();

    // Called before the transaction is added to the command
    public override InterceptionResult<DbCommand> CommandCreating(CommandCorrelatedEventData eventData, InterceptionResult<DbCommand> result)
    {
        var database = eventData.Context?.Database;
        if (database?.CurrentTransaction?.GetDbTransaction() is NpgsqlTransaction transaction &&
            !transaction.IsActive())
        {
            database.UseTransaction(null);
        }

        return result;
    }
}
