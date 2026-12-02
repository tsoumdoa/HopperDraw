using System;

namespace hopperdraw
{
    /// <summary>One observed document; also used when GH merges a temporary paste document.</summary>
    internal sealed class AnnotationDocumentBinding<T> where T : class
    {
        private readonly Action<T> _observe, _unobserve;
        internal T Document { get; private set; }

        internal AnnotationDocumentBinding(Action<T> observe, Action<T> unobserve)
        { _observe = observe; _unobserve = unobserve; }

        internal void Bind(T document)
        {
            if (ReferenceEquals(document, Document)) return;
            if (Document != null) _unobserve(Document);
            Document = document;
            if (document != null) _observe(document);
        }

        // A discarded clipboard document can still deliver a removal/close for
        // objects already merged elsewhere. It must not detach the new binding.
        internal void Unbind(T document)
        {
            if (ReferenceEquals(document, Document)) Bind(null);
        }
    }
}
