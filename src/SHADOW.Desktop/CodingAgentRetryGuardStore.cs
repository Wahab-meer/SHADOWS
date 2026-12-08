namespace SHADOW.Desktop;

/// <summary>
/// Keeps coding-repair limits attached to a conversation instead of an individual
/// AgentToolEngine instance, which is recreated for each user message.
/// </summary>
internal sealed class CodingAgentRetryGuardStore
{
    private readonly Dictionary<string, CodingAgentRetryGuard> _guards = new(StringComparer.Ordinal);

    public CodingAgentRetryGuard GetOrCreate(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
            throw new ArgumentException("Conversation ID is required.", nameof(conversationId));

        if (!_guards.TryGetValue(conversationId, out var guard))
        {
            guard = new CodingAgentRetryGuard();
            _guards.Add(conversationId, guard);
        }

        return guard;
    }

    public bool Remove(string conversationId) => _guards.Remove(conversationId);
}
