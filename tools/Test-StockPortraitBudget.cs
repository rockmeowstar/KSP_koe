using System;
using System.Linq;
using KerbalOverEngineering.Portraits;

internal static class TestStockPortraitBudget
{
    private const long MicrosecondsPerSecond = 1000000;
    private const float FrameTime = 1f / 60;
    private static int assertions;

    private static void Check(bool condition, string message)
    {
        assertions++;
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static PortraitRenderBudget.Ticket[] Tickets(int count)
    {
        return Enumerable.Range(0, count).Select(i => new PortraitRenderBudget.Ticket()).ToArray();
    }

    private static void CheckCrew(int count, long cost, int maximum, int minimumPerCrew)
    {
        var budget = new PortraitRenderBudget(MicrosecondsPerSecond);
        var tickets = Tickets(count);
        int[] rendered = new int[count];
        for (int frame = 1; frame <= 60; frame++)
        {
            int drawn = 0;
            for (int i = 0; i < count; i++)
            {
                if (!budget.TryBegin(tickets[i], frame, FrameTime))
                    continue;
                drawn++;
                rendered[i]++;
                budget.End(tickets[i], cost);
            }

            Check(drawn > 0 && drawn <= maximum, "Per-frame portrait throughput is outside the expected range");
        }

        Check(rendered.Min() >= minimumPerCrew, "A portrait was starved by its callback order");
    }

    private static void CheckRetiredRequests()
    {
        var budget = new PortraitRenderBudget(MicrosecondsPerSecond);
        var tickets = Tickets(4);
        Check(budget.TryBegin(tickets[0], 1, FrameTime), "The first portrait gets an update");
        Check(!budget.TryBegin(tickets[1], 1, FrameTime), "A nested update defers during a camera render");
        budget.End(tickets[0], 2000);
        Check(!budget.TryBegin(tickets[2], 1, FrameTime), "The CPU budget defers another update");
        Check(!budget.TryBegin(tickets[3], 1, FrameTime), "Two requests may defer in the same frame");

        budget.Cancel(tickets[1]);
        Check(budget.TryBegin(tickets[2], 2, FrameTime), "Hiding a portrait releases its reservation");
        budget.End(tickets[2], 0);
        Check(budget.TryBegin(tickets[0], 4, FrameTime), "A stopped coroutine cannot reserve work indefinitely");
        budget.End(tickets[0], 0);
        Check(tickets[3].Node.List == null, "A stopped coroutine's queue entry expires");
    }

    private static void Main()
    {
        CheckCrew(1, 100, 1, 60);
        CheckCrew(3, 100, 3, 60);
        CheckCrew(5, 100, 4, 25);
        CheckCrew(12, 180, 4, 15);
        CheckCrew(30, 2000, 1, 2);
        CheckRetiredRequests();
        Console.WriteLine("Portrait budget, fairness and cancellation passed ({0} checks).", assertions);
    }
}
