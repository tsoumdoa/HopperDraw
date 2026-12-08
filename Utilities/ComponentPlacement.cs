namespace hopperdraw
{
    // Only an object's first, unread addition is a new placement. File/clipboard
    // reads and undo restores must never queue a drawing session.
    internal sealed class ComponentPlacement
    {
        private bool _fresh = true;
        internal int Version { get; private set; }
        internal bool TakeFresh()
        {
            bool fresh = _fresh;
            Invalidate();
            return fresh;
        }
        internal void Invalidate() { _fresh = false; Version++; }
    }
}
