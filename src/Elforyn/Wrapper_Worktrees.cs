partial class Wrapper
{
    /// <summary>
    /// Completes once the databases that deleted worktrees left behind have been dropped. Nothing has to wait
    /// for it: it never fails, and what it does not get to before the process ends is left for the next run.
    /// </summary>
    public Task WorktreeCleanup { get; private set; } = Task.CompletedTask;

    async Task DropDeletedWorktrees()
    {
        // Tests are waiting for the template, so it goes first
        await startupTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!startupTask.IsCompletedSuccessfully)
        {
            return;
        }

        try
        {
            await using var connection = await OpenMasterConnection();
            foreach (var (template, comment) in await GetTemplateComments(connection))
            {
                if (comment.IsForDeletedWorktree())
                {
                    await DropDeletedWorktree(connection, template, comment);
                }
            }
        }
        catch (Exception exception)
        {
            ElforynLogging.LogIfVerbose($"Failed to look for the databases of deleted worktrees. {exception.Message}");
        }
    }

    static async Task DropDeletedWorktree(NpgsqlConnection connection, string template, TemplateComment comment)
    {
        try
        {
            // If it is locked then another instance is dropping it, or the worktree has been added again
            if (!await TryLockTemplate(connection, template))
            {
                return;
            }

            try
            {
                // The worktree can have been added again, and its template built, before the lock was taken
                if (!comment.IsForDeletedWorktree())
                {
                    return;
                }

                await DropInstance(connection, template);
                ElforynLogging.LogIfVerbose($"Dropped `{template}`, since its worktree is deleted: {comment.WorktreeRoot}");
            }
            finally
            {
                await UnlockTemplate(connection, template);
            }
        }
        catch (Exception exception)
        {
            // Caught for each template, so one that can not be dropped does not keep the rest from being
            ElforynLogging.LogIfVerbose($"Failed to drop `{template}` of a deleted worktree. {exception.Message}");
        }
    }

    static async Task<List<(string Template, TemplateComment Comment)>> GetTemplateComments(NpgsqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT datname, pg_catalog.shobj_description(oid, 'pg_database')
            FROM pg_database
            WHERE starts_with(datname, 'elforyn_') AND
                  pg_catalog.shobj_description(oid, 'pg_database') IS NOT NULL
            """;
        await using var reader = await command.ExecuteReaderAsync();
        var comments = new List<(string, TemplateComment)>();
        while (await reader.ReadAsync())
        {
            comments.Add((reader.GetString(0), TemplateComment.Parse(reader.GetString(1))));
        }

        return comments;
    }

    static async Task<bool> TryLockTemplate(NpgsqlConnection connection, string template)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT pg_try_advisory_lock(@key)";
        command.Parameters.AddWithValue("key", TemplateLockKey(template));
        return (bool) (await command.ExecuteScalarAsync())!;
    }
}
