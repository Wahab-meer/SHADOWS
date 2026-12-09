namespace SHADOW.Desktop;

internal static class CourseSkillCapturePolicy
{
    internal static string FormatSource(CourseLesson lesson)
    {
        ArgumentNullException.ThrowIfNull(lesson);
        var section = string.IsNullOrWhiteSpace(lesson.Section) ? "" : " | Section: " + lesson.Section;
        var source = "Course lesson: " + lesson.Title + " | Platform: " + lesson.Platform +
            " | Source: " + lesson.SourceUrl + " | Time: " +
            lesson.StartSeconds + "-" + lesson.EndSeconds + " seconds" + section;
        if (source.Length > 500)
            throw new ArgumentException("The lesson attribution exceeds the skill library limit; shorten its title or section without removing the source URL or time range.", nameof(lesson));
        return source;
    }
}