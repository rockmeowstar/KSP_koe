using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KerbalOverEngineering.Portraits
{
    internal sealed class PortraitRenderBudget
    {
        private const int MaxUpdatesPerFrame = 4;

        internal sealed class Ticket
        {
            internal readonly LinkedListNode<Ticket> Node;
            internal int LastAttemptFrame;
            internal long LastCost;

            internal Ticket()
            {
                Node = new LinkedListNode<Ticket>(this);
            }
        }

        private readonly LinkedList<Ticket> deferred = new LinkedList<Ticket>();
        private readonly long tickFrequency;
        private int frame = -1;
        private long budget;
        private long spent;
        private int updates;
        private bool rendering;

        internal PortraitRenderBudget() : this(Stopwatch.Frequency) { }

        internal PortraitRenderBudget(long tickFrequency)
        {
            this.tickFrequency = tickFrequency;
        }

        internal bool TryBegin(Ticket ticket, int frameNumber, float frameSeconds)
        {
            if (frame != frameNumber)
                BeginFrame(frameNumber, frameSeconds);

            int remaining = MaxUpdatesPerFrame - updates;
            if (!rendering && remaining > 0 && spent < budget && FitsBehindOlderRequests(ticket, remaining))
            {
                Cancel(ticket);
                updates++;
                rendering = true;
                return true;
            }

            ticket.LastAttemptFrame = frameNumber;
            if (ticket.Node.List == null)
                deferred.AddLast(ticket.Node);
            return false;
        }

        private void BeginFrame(int frameNumber, float frameSeconds)
        {
            frame = frameNumber;
            spent = 0;
            updates = 0;
            double seconds = frameSeconds > 0 ? Math.Min(0.0015, Math.Max(0.00045, frameSeconds * 0.06)) : 0.001;
            budget = Math.Max(1, (long)(seconds * tickFrequency));

            // A stopped Unity coroutine can disappear without disposing its iterator.
            var node = deferred.First;
            while (node != null)
            {
                var next = node.Next;
                if (unchecked(frameNumber - node.Value.LastAttemptFrame) > 1)
                    deferred.Remove(node);
                node = next;
            }
        }

        private bool FitsBehindOlderRequests(Ticket ticket, int remaining)
        {
            long reservation = 0;
            int older = 0;
            for (var node = deferred.First; node != null && node != ticket.Node; node = node.Next)
            {
                older++;
                if (older >= remaining)
                    return false;
                reservation += Estimate(node.Value);
            }

            // Let the oldest request make progress even if its render costs an entire frame budget.
            return older == 0 || Estimate(ticket) <= budget - spent - reservation;
        }

        private long Estimate(Ticket ticket)
        {
            return Math.Max(budget / MaxUpdatesPerFrame, ticket.LastCost);
        }

        internal void End(Ticket ticket, long elapsedTicks)
        {
            ticket.LastCost = Math.Max(0, elapsedTicks);
            spent += ticket.LastCost;
            rendering = false;
        }

        internal void Cancel(Ticket ticket)
        {
            if (ticket.Node.List != null)
                deferred.Remove(ticket.Node);
        }
    }
}
