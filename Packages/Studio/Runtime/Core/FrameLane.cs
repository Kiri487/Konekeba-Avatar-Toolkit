using System;

namespace Studio
{
    // One lane per consumer. Dispatch and ReadFinished are serialized on the owner thread.
    public sealed class FrameLane
    {
        public sealed class Lease
        {
            public readonly int Value;
            Action release;
            public Lease(int value, Action release)
            {
                Value = value;
                this.release = release;
            }
            internal void Return()
            {
                var action = release;
                release = null;
                action?.Invoke();
            }
        }

        public Lease Active { get; private set; }
        Lease pending;
        bool stopped;
        public bool Quarantined => stopped && Active != null;

        public void Offer(Lease lease, bool accepted = true)
        {
            if (stopped || !accepted) lease.Return();
            else if (Active == null) Active = lease;
            else
            {
                pending?.Return();
                pending = lease;
            }
        }

        // Only the consumer's input fence can release an active lease, even after Stop.
        public void ReadFinished(Lease lease)
        {
            if (lease == null || Active != lease) return;
            Active = pending;
            pending = null;
            lease.Return();
        }

        public void Stop()
        {
            stopped = true;
            pending?.Return();
            pending = null;
        }
    }
}
