namespace SHADOW.Desktop;

internal static class MicrophoneFailurePolicy
{
    public static Exception? PreserveFirst(Exception? existing, Exception? incoming) =>
        existing ?? incoming;

    public static void NotifySafely(Action<Exception>? handlers, Exception exception)
    {
        if (handlers is null) return;

        foreach (Action<Exception> handler in handlers.GetInvocationList())
        {
            try { handler(exception); }
            catch (Exception observerError)
            {
                // Device callback threads must not be terminated by UI or diagnostic subscribers.
                AppLog.Warning("voice.microphone.failure_observer_failed", observerError);
            }
        }
    }
}
