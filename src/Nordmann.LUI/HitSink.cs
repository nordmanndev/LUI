namespace Nordmann.LUI;

/// <summary>
/// Where a query puts its hits (ADR-0073, issue #280): the handle passes one in, and the query hands each hit to it while it reads
/// the hits, so the handle builds its typed hits once and converts no list of the query's hits a second time. The sink has no type
/// parameter: the index and the storage layer stay free of the types of the application (ADR-0035).
/// </summary>
internal abstract class HitSink
{
    /// <summary>The query reads its hits: at most <paramref name="capacity"/> follow. A query that reads none, as one of an empty input, does not call it.</summary>
    /// <param name="capacity">How many hits the query can add at most.</param>
    internal abstract void Start(int capacity);

    /// <summary>The next hit, best first.</summary>
    /// <param name="hit">The hit as the query read it.</param>
    internal abstract void Add(in RawHit hit);
}
