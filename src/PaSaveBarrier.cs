using System;

internal sealed class PaSaveBarrier
{
    internal enum Phase
    {
        Open,
        Saving,
        NeedsReload
    }

    private volatile Phase _phase;
    private string _careerPath;
    private string _requestedPath;
    private string _before;

    internal Phase State => _phase;

    // The engine serializes these transitions with the same lock that protects its existing PA writes.
    internal void Begin(string careerPath, string requestedPath, string before)
    {
        if (_phase != Phase.Open)
        {
            _phase = Phase.NeedsReload;
            return;
        }

        _careerPath = careerPath;
        _requestedPath = requestedPath;
        _before = before;
        _phase = Phase.Saving;
    }

    internal void Complete(bool failed, string completedPath, string currentStamp)
    {
        if (_phase != Phase.Saving) return;

        if (_careerPath == null || _before == null || currentStamp == null)
        {
            _phase = Phase.NeedsReload;
            return;
        }

        // Conflicting paths can represent Save As, an automatic slot, or an unrelated callback.
        // Keep the old branch read-only until a native load establishes the new identity.
        if (!failed && (!SameOrUnspecified(_careerPath, _requestedPath)
            || !SameOrUnspecified(_careerPath, completedPath)))
        {
            _phase = Phase.NeedsReload;
            return;
        }

        bool changed = !string.Equals(_before, currentStamp, StringComparison.Ordinal);
        _phase = changed != failed ? Phase.Open : Phase.NeedsReload;
    }

    internal void Reset()
    {
        _careerPath = null;
        _requestedPath = null;
        _before = null;
        _phase = Phase.Open;
    }

    private static bool SameOrUnspecified(string verified, string other)
    {
        return other == null || string.Equals(verified, other, StringComparison.OrdinalIgnoreCase);
    }
}

