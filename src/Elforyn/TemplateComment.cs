/// <summary>
/// What is stored as the comment of a template database. In a main checkout that is only the timestamp. In a linked
/// git worktree it is <c>timestamp|machine|root</c>, which is how the databases of a deleted worktree are found.
/// </summary>
/// <param name="Timestamp">Null while the template is being built, and after a build that failed.</param>
/// <param name="Machine">A server can be shared by machines, and only this one can tell if the worktree is deleted.</param>
/// <param name="WorktreeRoot">The path of the worktree.</param>
record TemplateComment(DateTime? Timestamp, string? Machine = null, string? WorktreeRoot = null)
{
    public static TemplateComment For(DateTime? timestamp, Worktree? worktree)
    {
        if (worktree is null)
        {
            return new(timestamp);
        }

        return new(timestamp, Environment.MachineName, worktree.Root);
    }

    public static TemplateComment Parse(string comment)
    {
        // The path is last, since on Linux it can contain the separator
        var parts = comment.Split('|', 3);

        DateTime? timestamp = null;
        if (DateTime.TryParse(parts[0], null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
        {
            timestamp = parsed;
        }

        if (parts.Length < 3)
        {
            return new(timestamp);
        }

        return new(timestamp, parts[1], parts[2]);
    }

    public bool IsForDeletedWorktree() =>
        WorktreeRoot is not null &&
        Machine == Environment.MachineName &&
        Worktree.IsDeleted(WorktreeRoot);

    public override string ToString()
    {
        var timestamp = Timestamp?.ToString("O");
        if (WorktreeRoot is null)
        {
            return timestamp ?? "";
        }

        return $"{timestamp}|{Machine}|{WorktreeRoot}";
    }
}
