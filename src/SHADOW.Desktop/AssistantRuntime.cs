namespace SHADOW.Desktop;

internal enum AssistantRuntimeState
{
    Idle,
    Listening,
    Thinking,
    Speaking,
    Working,
    Error
}

internal static class AssistantRuntime
{
    private static readonly object Sync = new();
    private static AssistantRuntimeState _current = AssistantRuntimeState.Idle;

    public static event Action<AssistantRuntimeState>? StateChanged;

    public static AssistantRuntimeState Current
    {
        get { lock (Sync) return _current; }
    }

    public static void SetState(AssistantRuntimeState state)
    {
        lock (Sync)
        {
            if (_current == state)
                return;
            _current = state;
        }

        StateChanged?.Invoke(state);
    }
}
