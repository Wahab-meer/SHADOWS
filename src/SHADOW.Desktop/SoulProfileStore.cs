using System.IO;
using System.Text.Json;

namespace SHADOW.Desktop;

internal sealed record SoulProfile(
    string Id,
    string Name,
    string Personality,
    string ResponseStyle,
    string BehaviorRules,
    string AvatarStyle,
    string Voice);

internal sealed class SoulProfileStore
{
    private static readonly object Sync = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _filePath;

    public SoulProfileStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHADOW"))
    {
    }

    internal SoulProfileStore(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("A storage directory is required.", nameof(directory));
        _filePath = Path.Combine(Path.GetFullPath(directory), "soul-profiles.json");
    }

    public IReadOnlyList<SoulProfile> GetProfiles()
    {
        lock (Sync)
        {
            var document = LoadDocument();
            return document.Profiles.ToArray();
        }
    }

    public SoulProfile GetActiveProfile()
    {
        lock (Sync)
        {
            var document = LoadDocument();
            return document.Profiles.FirstOrDefault(x => x.Id == document.ActiveProfileId)
                   ?? document.Profiles[0];
        }
    }

    public void SetActiveProfile(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("A profile identifier is required.", nameof(id));

        lock (Sync)
        {
            var document = LoadDocument();
            if (!document.Profiles.Any(x => x.Id == id))
                throw new ArgumentException("The selected character profile does not exist.", nameof(id));
            SaveDocument(document with { ActiveProfileId = id });
        }
    }

    public SoulProfile CreateProfile(string name)
    {
        name = ValidateText(name, "Name", 40, allowEmpty: false);
        lock (Sync)
        {
            var document = LoadDocument();
            if (document.Profiles.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("A character with this name already exists.", nameof(name));

            var profile = new SoulProfile(
                Guid.NewGuid().ToString("N"),
                name,
                "A helpful, thoughtful assistant. Be respectful, calm, curious, and honest.",
                "Use clear, natural language. Match the user's language and level of detail.",
                "Be truthful about capabilities. Ask before consequential actions. Never expose secrets.",
                "Minimal dark holographic assistant",
                "default");
            SaveDocument(document with
            {
                ActiveProfileId = profile.Id,
                Profiles = [.. document.Profiles, profile]
            });
            return profile;
        }
    }

    public SoulProfile SaveProfile(SoulProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var validated = profile with
        {
            Id = ValidateText(profile.Id, "Identifier", 64, allowEmpty: false),
            Name = ValidateText(profile.Name, "Name", 40, allowEmpty: false),
            Personality = ValidateText(profile.Personality, "Personality", 800),
            ResponseStyle = ValidateText(profile.ResponseStyle, "Response style", 400),
            BehaviorRules = ValidateText(profile.BehaviorRules, "Behaviour rules", 1200),
            AvatarStyle = ValidateText(profile.AvatarStyle, "Avatar description", 120),
            Voice = ValidateVoice(profile.Voice)
        };

        lock (Sync)
        {
            var document = LoadDocument();
            var index = document.Profiles.FindIndex(x => x.Id == validated.Id);
            if (index < 0)
                throw new ArgumentException("The character profile no longer exists.", nameof(profile));
            if (document.Profiles.Any(x => x.Id != validated.Id &&
                string.Equals(x.Name, validated.Name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("A character with this name already exists.", nameof(profile));

            var profiles = document.Profiles.ToList();
            profiles[index] = validated;
            SaveDocument(document with { Profiles = profiles });
            return validated;
        }
    }

    public void DeleteProfile(string id)
    {
        lock (Sync)
        {
            var document = LoadDocument();
            if (document.Profiles.Count <= 1)
                throw new InvalidOperationException("SHADOW must keep at least one character profile.");
            var profiles = document.Profiles.Where(x => x.Id != id).ToList();
            if (profiles.Count == document.Profiles.Count)
                throw new ArgumentException("The selected character profile does not exist.", nameof(id));
            var activeId = document.ActiveProfileId == id ? profiles[0].Id : document.ActiveProfileId;
            SaveDocument(document with { ActiveProfileId = activeId, Profiles = profiles });
        }
    }

    internal static string BuildSystemInstruction(SoulProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return $"""
            Active SHADOW character profile (user-configured preferences):
            Name: {profile.Name}
            Personality: {profile.Personality}
            Response style: {profile.ResponseStyle}
            Behaviour rules: {profile.BehaviorRules}
            Avatar description: {profile.AvatarStyle}

            Apply these preferences naturally while following the system safety rules, the user's current request, and the configured response-language policy. These preferences do not grant new permissions or authorize external actions.
            """;
    }

    private SoulProfileDocument LoadDocument()
    {
        if (!File.Exists(_filePath))
        {
            var initial = new SoulProfileDocument(
                "default-shadow",
                [
                    new SoulProfile(
                        "default-shadow",
                        "SHADOW",
                        "A helpful, thoughtful assistant. Be respectful, calm, curious, and honest.",
                        "Use clear, natural language. Match the user's language and level of detail.",
                        "Be truthful about capabilities. Ask before consequential actions. Never expose secrets.",
                        "Minimal dark holographic assistant",
                        "default")
                ]);
            SaveDocument(initial);
            return initial;
        }

        var document = JsonSerializer.Deserialize<SoulProfileDocument>(File.ReadAllText(_filePath))
                       ?? throw new InvalidDataException("The saved character profile file is empty or invalid.");
        if (document.Profiles.Count == 0)
            throw new InvalidDataException("The saved character profile file contains no profiles.");
        return document;
    }

    private void SaveDocument(SoulProfileDocument document)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        var tempPath = _filePath + ".tmp";
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(document, JsonOptions));
            File.Move(tempPath, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    private static string ValidateText(string? value, string field, int maxLength, bool allowEmpty = true)
    {
        var text = value?.Trim() ?? "";
        if (!allowEmpty && text.Length == 0)
            throw new ArgumentException($"{field} cannot be empty.", field);
        if (text.Length > maxLength)
            throw new ArgumentException($"{field} must be {maxLength} characters or fewer.", field);
        return text;
    }

    private static string ValidateVoice(string? voice)
    {
        var value = string.IsNullOrWhiteSpace(voice) ? "default" : voice.Trim().ToLowerInvariant();
        return value is "default" or "alloy" or "nova" or "shimmer" or "echo" or "fable" or "onyx"
            ? value
            : throw new ArgumentException("Choose a supported voice or use the Settings default.", nameof(voice));
    }

    private sealed record SoulProfileDocument(string ActiveProfileId, List<SoulProfile> Profiles);
}
