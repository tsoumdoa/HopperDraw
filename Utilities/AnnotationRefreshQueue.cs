using System;
using System.Windows.Forms;

namespace hopperdraw
{
    /// <summary>Debounce on the UI thread before deciding whether GH needs a solution.</summary>
    internal sealed class AnnotationRefreshQueue : IDisposable
    {
        private readonly Action<Action> _defer;
        private readonly Action _cancel;
        private readonly Timer _timer;
        private Func<AnnotationStatistics> _compute;
        private Action _expire;
        private Action _tick;
        private AnnotationStatistics _outputs;
        private bool _pending, _disposed;

        internal AnnotationRefreshQueue(Func<AnnotationStatistics> compute, Action expire,
            Action<Action> defer = null, Action cancel = null)
        {
            _compute = compute; _expire = expire;
            if (defer != null) { _defer = defer; _cancel = cancel ?? (() => { }); }
            else
            {
                _timer = new Timer { Interval = 20 };
                _timer.Tick += Tick;
                _defer = callback => { _tick = callback; _timer.Start(); };
                _cancel = () => { _timer.Stop(); _tick = null; };
            }
        }

        // Only successful output writes establish the baseline. In particular, an
        // edit while the solver is disabled must remain different until GH solves.
        internal void SetOutputs(AnnotationStatistics outputs) => _outputs = outputs;

        private void Tick(object sender, EventArgs args)
        {
            var callback = _tick;
            _cancel();
            callback?.Invoke();
        }

        internal void Request()
        {
            if (_pending || _disposed) return;
            _pending = true;
            try
            {
                _defer(() =>
                {
                    _pending = false;
                    if (_disposed) return;
                    var current = _compute();
                    // Computing may discover a closed document and dispose us.
                    if (!_disposed && current != null && !current.SameOutputs(_outputs)) _expire();
                });
            }
            catch
            {
                _pending = false;
                _cancel();
                throw;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true; _pending = false;
            _cancel();
            if (_timer != null) { _timer.Tick -= Tick; _timer.Dispose(); }
            // Even an external scheduler retaining a stale callback cannot keep
            // the component/document alive or block a new document binding.
            _compute = null; _expire = null; _outputs = null;
        }
    }
}
