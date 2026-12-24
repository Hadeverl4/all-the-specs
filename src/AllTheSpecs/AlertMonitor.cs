namespace AllTheSpecs;

/// <summary>Decides when a high temperature deserves a notification: not for a spike, and not over and over.</summary>
public sealed class AlertMonitor
{
    private const float CoolMargin = 5;
    private static readonly TimeSpan Repeat = TimeSpan.FromMinutes(10);

    private sealed class State { public DateTime? HotSince, LastAlert; }

    private readonly Dictionary<string, State> _states = [];

    /// <summary>True when the part has been at or over its limit for <paramref name="hold"/>.</summary>
    public bool Check(string part, float? temperature, int limit, TimeSpan hold, DateTime now)
    {
        if (!_states.TryGetValue(part, out var state)) _states[part] = state = new();
        if (temperature is not float t || t < limit)
        {
            state.HotSince = null;
            // Hovering around the limit is one event; only real cooling starts a new one.
            if (temperature < limit - CoolMargin) state.LastAlert = null;
            return false;
        }
        state.HotSince ??= now;
        if (now - state.HotSince < hold || now - state.LastAlert < Repeat) return false;
        state.LastAlert = now;
        return true;
    }
}
