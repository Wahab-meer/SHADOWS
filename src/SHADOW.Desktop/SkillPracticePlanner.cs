namespace SHADOW.Desktop;

internal sealed record SkillPracticePlan(long SkillId, string SkillName, string Task,
    IReadOnlyList<string> SuccessCriteria, string ReviewGuidance);

/// <summary>Creates bounded, transparent practice plans from saved skill notes; it does not execute tasks.</summary>
internal static class SkillPracticePlanner
{
    internal static SkillPracticePlan Create(LearnedSkill skill)
    {
        ArgumentNullException.ThrowIfNull(skill);
        var techniques = (skill.Techniques ?? "")
            .Split(new[] { '\\n', '\\r', ';', '.', '•' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(item => item.Trim().Trim('-', '*', ' '))
            .Where(item => item.Length >= 8)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToArray();
        if (techniques.Length == 0)
            throw new ArgumentException("This skill has no usable techniques yet. Add clear steps before creating a practice plan.", nameof(skill));

        var criteria = techniques.Take(3)
            .Select((item, index) => $"Apply step {index + 1}: {item}")
            .ToArray();
        var task = $"Practice \"{skill.Name}\": complete a small, reversible example using the saved techniques. Keep the original project unchanged and work on a copy.";
        return new SkillPracticePlan(skill.Id, skill.Name, task, criteria,
            "Review each criterion as met, partly met, or not met. Record evidence, outcome, and a 1–5 rating. Do not rewrite the saved skill until the user reviews and approves a proposed revision.");
    }
}
