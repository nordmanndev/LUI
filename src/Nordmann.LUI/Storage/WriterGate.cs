namespace Nordmann.LUI.Storage;

/// <summary>
/// The lock of the writes of a catalog (ADR-0092): one thread at a time, in the order in which the threads asked, and a thread waits
/// for it no longer than it says.
/// <para>
/// <b>Why not a <see cref="Lock"/>:</b> the lock of the runtime is not fair. A thread that gives it back and asks again at once gets it
/// before a thread that waits already, again and again. Without a limit that is only a longer wait; with one, a write would give up
/// although no other write held the lock for long. Here the thread that gives the lock back hands it to the one that has waited
/// longest, so a write waits for the writes that asked before it, and for nothing else.
/// </para>
/// <para>
/// The thread that holds it may take it again; it gives it back as often as it took it.
/// </para>
/// </summary>
internal sealed class WriterGate
{
    private readonly Lock _state = new();
    private readonly LinkedList<Waiter> _waiting = new();
    private int _owner;
    private int _depth;

    /// <summary>Whether the calling thread holds the lock.</summary>
    internal bool IsHeldByCurrentThread => Volatile.Read(ref _owner) == Environment.CurrentManagedThreadId;

    /// <summary>How many threads wait for the lock. For the tests: they see that a thread has queued.</summary>
    internal int Waiting
    {
        get
        {
            lock (_state)
            {
                return _waiting.Count;
            }
        }
    }

    /// <summary>Takes the lock, or gives up after <paramref name="timeout"/>.</summary>
    /// <param name="timeout">The longest wait.</param>
    /// <returns>Whether the calling thread holds the lock now.</returns>
    internal bool TryEnter(TimeSpan timeout)
    {
        var thread = Environment.CurrentManagedThreadId;
        Waiter waiter;
        LinkedListNode<Waiter> place;
        lock (_state)
        {
            if (_owner == thread)
            {
                _depth++;
                return true;
            }

            // the lock is never free while a thread waits: the one that gives it back hands it on
            if (_owner == 0)
            {
                _owner = thread;
                _depth = 1;
                return true;
            }

            waiter = new Waiter(thread);
            place = _waiting.AddLast(waiter);
        }

        using (waiter)
        {
            if (waiter.Handed.Wait(timeout))
            {
                return true;
            }

            lock (_state)
            {
                // handed over between the end of the wait and this line: the lock is this thread's
                if (waiter.Handed.IsSet)
                {
                    return true;
                }

                _waiting.Remove(place);
                return false;
            }
        }
    }

    /// <summary>Gives the lock back, and hands it to the thread that has waited longest.</summary>
    internal void Exit()
    {
        lock (_state)
        {
            if (_owner != Environment.CurrentManagedThreadId)
            {
                throw new SynchronizationLockException("The write lock of the catalog is given back by a thread that does not hold it.");
            }

            if (--_depth > 0)
            {
                return;
            }

            if (_waiting.First is not { } next)
            {
                _owner = 0;
                return;
            }

            _waiting.RemoveFirst();
            _owner = next.Value.Thread;
            _depth = 1;
            next.Value.Handed.Set();
        }
    }

    /// <summary>A thread that waits, and the signal that the lock is its own.</summary>
    private sealed class Waiter(int thread) : IDisposable
    {
        internal int Thread => thread;

        internal ManualResetEventSlim Handed { get; } = new();

        public void Dispose() => Handed.Dispose();
    }
}
