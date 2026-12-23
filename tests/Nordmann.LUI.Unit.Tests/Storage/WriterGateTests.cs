using Nordmann.LUI.Storage;
using Shouldly;

namespace Nordmann.LUI.Unit.Tests.Storage;

/// <summary>
/// The lock of the writes of a catalog (issue #340, ADR-0092): it is handed on in the order in which the threads asked, so that a
/// write with a limit waits only for the writes that asked before it. The lock of the runtime lets a thread that asks again at once
/// overtake a thread that waits; with a limit, that write would give up behind writes that each took a moment.
/// </summary>
public sealed class WriterGateTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    [Fact]
    public void A_thread_that_asks_again_at_once_does_not_overtake_the_one_that_waits()
    {
        var gate = new WriterGate();
        gate.TryEnter(Long).ShouldBeTrue();

        var got = false;
        using var mayLeave = new ManualResetEventSlim();
        var waiting = new Thread(() =>
        {
            got = gate.TryEnter(Long);
            mayLeave.Wait(Long);
            if (got)
            {
                gate.Exit();
            }
        })
        { IsBackground = true };
        waiting.Start();
        Queued(gate, 1);

        // given back and asked for again without a pause: the lock went to the thread that waited
        gate.Exit();
        gate.TryEnter(TimeSpan.Zero).ShouldBeFalse("the lock was handed to the thread that waited");
        gate.IsHeldByCurrentThread.ShouldBeFalse();

        mayLeave.Set();
        waiting.Join(Long).ShouldBeTrue();
        got.ShouldBeTrue();
        gate.TryEnter(TimeSpan.Zero).ShouldBeTrue("and it is free again");
        gate.Exit();
    }

    [Fact]
    public void The_lock_goes_to_the_threads_in_the_order_they_asked()
    {
        var gate = new WriterGate();
        gate.TryEnter(Long).ShouldBeTrue();

        var order = new List<int>();
        var threads = new List<Thread>();
        for (var i = 0; i < 5; i++)
        {
            var number = i;
            var thread = new Thread(() =>
            {
                // a thread that does not get the lock is missing in the order: the assertion is the one of the test's thread
                if (gate.TryEnter(Long))
                {
                    order.Add(number);
                    gate.Exit();
                }
            })
            { IsBackground = true };
            thread.Start();
            threads.Add(thread);
            Queued(gate, i + 1);
        }

        gate.Exit();
        threads.ShouldAllBe(thread => thread.Join(Long));
        order.ShouldBe([0, 1, 2, 3, 4]);
    }

    [Fact]
    public void A_thread_that_gives_up_leaves_the_queue_and_the_next_one_gets_the_lock()
    {
        var gate = new WriterGate();
        gate.TryEnter(Long).ShouldBeTrue();

        var gaveUp = false;
        // nothing waits for the moment in which the first thread is in the queue: this thread holds the lock, so it queues and gives up
        var first = new Thread(() => gaveUp = !gate.TryEnter(TimeSpan.FromMilliseconds(200))) { IsBackground = true };
        first.Start();

        var got = false;
        var second = new Thread(() =>
        {
            got = gate.TryEnter(Long);
            if (got)
            {
                gate.Exit();
            }
        })
        { IsBackground = true };
        second.Start();

        // the second thread joins the queue behind the first, or, on a slow machine, after the first has left: either way the
        // first is gone and the second is the one that waits
        first.Join(Long).ShouldBeTrue();
        gaveUp.ShouldBeTrue("the lock was held longer than it waited");
        Queued(gate, 1);

        gate.Exit();
        second.Join(Long).ShouldBeTrue();
        got.ShouldBeTrue("the lock was not handed to the thread that had left");
    }

    [Fact]
    public void A_thread_that_is_interrupted_while_it_waits_leaves_the_queue()
    {
        // a thread that left with an exception and stayed in the queue would be handed the lock, and nobody would ever give it back
        var gate = new WriterGate();
        gate.TryEnter(Long).ShouldBeTrue();

        Exception? thrown = null;
        var waiting = new Thread(() =>
        {
            try
            {
                gate.TryEnter(Long);
            }
            catch (ThreadInterruptedException exception)
            {
                thrown = exception;
            }
        })
        { IsBackground = true };
        waiting.Start();
        Queued(gate, 1);

        waiting.Interrupt();
        waiting.Join(Long).ShouldBeTrue();
        thrown.ShouldNotBeNull("the interrupt ended the wait");
        gate.Waiting.ShouldBe(0, "the thread does not wait any more");

        gate.Exit();
        var got = false;
        var next = new Thread(() =>
        {
            got = gate.TryEnter(TimeSpan.Zero);
            if (got)
            {
                gate.Exit();
            }
        })
        { IsBackground = true };
        next.Start();
        next.Join(Long).ShouldBeTrue();
        got.ShouldBeTrue("the lock is free: it was not handed to the thread that had left");
    }

    [Fact]
    public void The_thread_that_holds_the_lock_takes_it_again_and_gives_it_back_as_often()
    {
        var gate = new WriterGate();
        gate.TryEnter(TimeSpan.Zero).ShouldBeTrue();
        gate.TryEnter(TimeSpan.Zero).ShouldBeTrue();
        gate.Exit();
        gate.IsHeldByCurrentThread.ShouldBeTrue("taken twice, given back once");

        var other = false;
        var thread = new Thread(() => other = gate.TryEnter(TimeSpan.Zero)) { IsBackground = true };
        thread.Start();
        thread.Join(Long).ShouldBeTrue();
        other.ShouldBeFalse();

        gate.Exit();
        gate.IsHeldByCurrentThread.ShouldBeFalse();
        Should.Throw<SynchronizationLockException>(gate.Exit);
    }

    /// <summary>Waits until <paramref name="count"/> threads wait for the lock.</summary>
    private static void Queued(WriterGate gate, int count) =>
        SpinWait.SpinUntil(() => gate.Waiting == count, Long).ShouldBeTrue($"{count} thread(s) wait for the lock");
}
