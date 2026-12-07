#pragma warning disable MA0048 // the delegate and the collector of the hits of a handle belong together (issue #280)
namespace Nordmann.LUI;

/// <summary>
/// Makes the hit of a handle from a hit of the query (issue #280).
/// </summary>
/// <typeparam name="THit">The hit of the handle.</typeparam>
/// <param name="hit">The hit as the query read it.</param>
/// <param name="indexName">The name of the index, for the message of a key or a payload that cannot be read.</param>
/// <returns>The hit of the handle.</returns>
internal delegate THit HitMaker<out THit>(in RawHit hit, string indexName);

/// <summary>
/// The sink of a handle (issue #280): it makes the handle's typed hit of each hit the query adds, into the array the result carries.
/// </summary>
/// <typeparam name="THit">The hit of the handle.</typeparam>
internal sealed class HitCollector<THit>(HitMaker<THit> makeHit, string indexName) : HitSink
{
    private THit[] _hits = [];
    private int _count;

    /// <summary>The hits, best first: an entry removed between the candidates and the hits leaves no empty place.</summary>
    internal THit[] Hits => _count == _hits.Length ? _hits : _hits[.._count];

    internal override void Start(int capacity)
    {
        _hits = capacity == 0 ? [] : new THit[capacity];
        _count = 0;
    }

    internal override void Add(in RawHit hit) => _hits[_count++] = makeHit(in hit, indexName);
}
#pragma warning restore MA0048
