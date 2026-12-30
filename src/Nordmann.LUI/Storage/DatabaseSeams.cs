namespace Nordmann.LUI.Storage;

/// <summary>
/// The seams of the tests of a <see cref="Database"/>, in one place (issue #354): what a test hangs into the database to
/// count its commands, to step in between two steps of an operation or to make a step small. No member is set in
/// production — every one is <see langword="null"/> there, and the code asks with one comparison before it goes on.
/// </summary>
internal sealed class DatabaseSeams
{
    /// <summary>
    /// The count of the commands LUI creates, and the watch on them (ADR-0075, issue #330);
    /// <see langword="null"/> in production, where the connections are plain ones.
    /// </summary>
    internal CommandCounter? CommandCounter { get; set; }

    /// <summary>
    /// Runs right after an operation read the schema counter — the place between the check and the work (ADR-0075). A seam of
    /// the tests: they swap the index there, from another catalog, to see that the check and the work are one step.
    /// </summary>
    internal Action? AfterSchemaCheck { get; set; }

    /// <summary>
    /// The pages of FTS5 that one step of a merge in steps merges — at the end of a linked sync (ADR-0077), at the end of an embedded
    /// sync and in <c>Optimize()</c> of an embedded index (ADR-0093); <see langword="null"/> is the default of each. A seam of the
    /// tests: they make the steps small to see the merge in steps.
    /// </summary>
    internal int? MergePages { get; set; }

    /// <summary>
    /// Runs after each transaction of a linked sync has committed, with the phase it was — <c>lease</c>, <c>batch</c>, <c>removal</c>,
    /// <c>merge</c> — outside the write lock, on the thread of the sync; and after each step of the merge of an embedded index
    /// (ADR-0093), with <c>merge</c>. A seam of the tests (ADR-0077); <see langword="null"/> in production.
    /// </summary>
    internal Action<string>? AfterSyncTransaction { get; set; }

    /// <summary>
    /// Runs with <see langword="true"/> when the build of a typo dictionary begins to read the texts of its index and with <see langword="false"/> when it is done —
    /// on the thread of the build. A seam of the tests (ADR-0076): they see that two builds never run at once; <see langword="null"/> in production.
    /// </summary>
    internal Action<bool>? TypoTextsReading { get; set; }
}
