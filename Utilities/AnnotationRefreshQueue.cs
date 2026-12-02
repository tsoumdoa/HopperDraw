using System;

namespace hopperdraw
{
    /// <summary>One pending GH schedule per component, even for a large paste or edit burst.</summary>
    internal sealed class AnnotationRefreshQueue : IDisposable
    {
        private readonly Action<Action> _schedule;
        private readonly Action _expire;
        private bool _pending, _disposed;

        internal AnnotationRefreshQueue(Action<Action> schedule, Action expire)
        { _schedule = schedule; _expire = expire; }

        internal void Request()
        {
            if (_pending || _disposed) return;
            _pending = true;
            _schedule(() =>
            {
                _pending = false;
                if (!_disposed) _expire();
            });
        }

        public void Dispose() => _disposed = true;
    }
}
