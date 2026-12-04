namespace ED.Assistant.Plugins.Explorer.Journal;

internal enum JournalBatchAction
{
    /// <summary>Already read: an older file, or bytes before the cursor.</summary>
    Skip,

    /// <summary>Starts exactly at the cursor: apply its lines and move the cursor to its end.</summary>
    Apply,

    /// <summary>Lines may be missing in between: read the journal files from the cursor instead.</summary>
    CatchUp
}

/// <summary>Where a live batch from the host sits relative to the saved journal cursor.</summary>
internal static class JournalBatchPosition
{
    public static JournalBatchAction Decide(string? cursorFile, long cursorPosition, PluginJournalBatch batch)
    {
        if (cursorFile is null)
            return JournalBatchAction.CatchUp;

        // Journal file names sort by time (the host's and JournalFiles' order)
        var order = string.CompareOrdinal(batch.FileName, cursorFile);
        if (order < 0)
            return JournalBatchAction.Skip;

        // A newer file: the end of the cursor's file may still be unread
        if (order > 0)
            return JournalBatchAction.CatchUp;

        if (batch.EndPosition <= cursorPosition)
            return JournalBatchAction.Skip;

        return batch.StartPosition == cursorPosition ? JournalBatchAction.Apply : JournalBatchAction.CatchUp;
    }
}
