namespace Orbital.Core
{
    /// <summary>
    /// Fixed-size ring buffer of <see cref="SimEvent"/>s with a monotonically increasing sequence number.
    /// Multiple readers each keep their own cursor (last sequence read); no allocations after construction.
    /// If a reader falls more than Capacity behind, the oldest events are skipped.
    /// </summary>
    public sealed class SimEventBuffer
    {
        private readonly SimEvent[] _items;

        /// <summary>Sequence number the next pushed event will get. Events [Head - Capacity, Head) are readable.</summary>
        public long Head { get; private set; }
        public int Capacity => _items.Length;
        /// <summary>When false, Push is ignored (used during offline catch-up).</summary>
        public bool Enabled { get; set; } = true;

        public SimEventBuffer(int capacity) { _items = new SimEvent[capacity]; }

        public void Push(in SimEvent e)
        {
            if (!Enabled) return;
            _items[Head % _items.Length] = e;
            Head++;
        }

        /// <summary>Clamps a reader cursor so it never points at overwritten events.</summary>
        public long ClampCursor(long cursor)
        {
            long oldest = Head - _items.Length;
            return cursor < oldest ? oldest : cursor;
        }

        public ref readonly SimEvent Get(long sequence) => ref _items[sequence % _items.Length];
    }
}
