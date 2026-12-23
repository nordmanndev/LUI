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

        // the signal has no handle of the system (nobody asks for one), so disposing it only marks it: a thread that is still
        // setting it in Exit is not disturbed
        using (waiter)
        {
            try
            {
                if (waiter.Handed.Wait(timeout))
                {
                    return true;
                }
            }
            catch
            {
                // the wait ended with an exception (the thread was interrupted): this thread leaves the queue, or gives back the lock
                // that was handed to it in that moment — a thread that has left is never handed the lock, nobody would give it back
                if (LeaveTheQueue(waiter, place))
                {
                    Exit();
                }

                throw;
            }

            // handed over between the end of the wait and this line: the lock is this thread's
            return LeaveTheQueue(waiter, place);
        }
    }

    /// <summary>Takes a thread that stops waiting out of the queue; whether the lock was handed to it before that.</summary>
    private bool LeaveTheQueue(Waiter waiter, LinkedListNode<Waiter> place)
    {
        var interrupted = EnterState();
        try
        {
            if (waiter.Handed.IsSet)
            {
                return true;
            }

            _waiting.Remove(place);
            return false;
        }
        finally
        {
            ExitState(interrupted);
        }
    }

    /// <summary>
    /// Takes the lock of the state where a thread must not be thrown out: an interrupt of the thread that arrives here is kept and
    /// delivered again by <see cref="ExitState"/>. A thread that left here would leave the lock of the writes held, or itself in the queue.
    /// The same holds for the signal to the next thread in <see cref="Exit"/>.
    /// </summary>
    private bool EnterState()
    {
        var interrupted = false;
        while (true)
        {
            try
            {
                _state.Enter();
                return interrupted;
            }
            catch (ThreadInterruptedException)
            {
                interrupted = true;
            }
        }
    }

    private void ExitState(bool interrupted)
    {
        _state.Exit();
        if (interrupted)
        {
            Thread.CurrentThread.Interrupt();
        }
    }

    /// <summary>Gives the lock back, and hands it to the thread that has waited longest.</summary>
    internal void Exit()
    {
        var interrupted = EnterState();
        try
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

            // the signal takes a lock of its own to wake the thread, and an interrupt that is pending for this thread can throw it
            // out there: the signal would be set and the thread never woken — it would hold the lock asleep until its wait ran out.
            // Setting it again is harmless and wakes the thread; the interrupt is delivered afterwards.
            while (true)
            {
                try
                {
                    next.Value.Handed.Set();
                    break;
                }
                catch (ThreadInterruptedException)
                {
                    interrupted = true;
                }
            }
        }
        finally
        {
            ExitState(interrupted);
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
