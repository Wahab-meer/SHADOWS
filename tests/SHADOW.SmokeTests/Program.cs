using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SHADOW.Desktop;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + message);
    Console.WriteLine("PASS: " + message);
}

static async Task CheckThrowsAsync<TException>(Func<Task> action, string message)
    where TException : Exception
{
    try { await action(); }
    catch (TException) { Console.WriteLine("PASS: " + message); return; }
    throw new InvalidOperationException("FAIL: " + message);
}

var handoffResult = AgentToolResult.Handoff("Please finish the step yourself.");
Check(handoffResult.IsSuccess && handoffResult.RequiresUserAction,
    "browser handoff result stops the current agent turn for user action");
Check(BrowserHumanHandoffPolicy.NormalizeReason(" CAPTCHA ") == "CAPTCHA or visual verification",
    "browser handoff recognizes CAPTCHA as a human-only step");
Check(BrowserHumanHandoffPolicy.NormalizeReason("OTP") == "one-time verification code",
    "browser handoff recognizes one-time verification as a human-only step");
Check(BrowserHumanHandoffPolicy.NormalizeReason("payment") == "payment or purchase confirmation",
    "browser handoff recognizes payment confirmation as a human-only step");
await CheckThrowsAsync<ArgumentException>(
    () => Task.Run(() => BrowserHumanHandoffPolicy.NormalizeReason("arbitrary")),
    "browser handoff rejects unsupported handoff reasons");

var diagnosticReport = BuildDiagnosticAnalyzer.Analyze("C:\\repo\\App.cs(12,8): error CS0103: The name 'missingValue' does not exist in the current context");
Check(diagnosticReport.Contains("CS0103") && diagnosticReport.Contains("Check spelling, scope"),
    "build diagnostic analyzer parses compiler errors and gives bounded investigation guidance");
var msvcDiagnostic = BuildDiagnosticAnalyzer.Analyze(@"src\native.cpp(42): error C2065: 'unknownName': undeclared identifier");
Check(msvcDiagnostic.Contains("C2065") && msvcDiagnostic.Contains(@"src\native.cpp(42)") &&
      msvcDiagnostic.Contains("identifier is declared"),
    "build diagnostic analyzer recognizes MSVC file-line diagnostics and explains C2065");
Check(BuildDiagnosticAnalyzer.Analyze(@"src\native.cpp(9): error C2143: syntax error: missing ';' before '}'")
      .Contains("missing semicolons"),
    "build diagnostic analyzer provides targeted MSVC syntax-error guidance");
Check(BuildDiagnosticAnalyzer.Analyze(@"src\native.cpp(15): error C2440: cannot convert from 'const char *' to 'int'")
      .Contains("source and destination types"),
    "build diagnostic analyzer provides targeted MSVC conversion-error guidance");
Check(BuildDiagnosticAnalyzer.Analyze(@"src\native.cpp(22): error C2664: cannot convert argument 1")
      .Contains("function argument types"),
    "build diagnostic analyzer provides targeted MSVC function argument guidance");
var fatalMsvcDiagnostic = BuildDiagnosticAnalyzer.Analyze(@"src\native.cpp(3): fatal error C1083: Cannot open include file: 'missing.h'");
Check(fatalMsvcDiagnostic.Contains("include or source path") &&
      fatalMsvcDiagnostic.Contains("errors: 1, warnings: 0"),
    "build diagnostic analyzer counts MSVC fatal errors as errors and provides missing-include guidance");
Check(BuildDiagnosticAnalyzer.Analyze("Build succeeded.").Contains("No structured"),
    "build diagnostic analyzer safely handles logs without structured diagnostics");
Check(BuildDiagnosticAnalyzer.Analyze("src/App.ts(4,9): error TS2304: Cannot find name 'missingValue'.").Contains("TS2304") &&
      BuildDiagnosticAnalyzer.Analyze("src/App.ts(4,9): error TS2304: Cannot find name 'missingValue'.").Contains("TypeScript"),
    "build diagnostic analyzer recognizes TypeScript compiler errors");
Check(BuildDiagnosticAnalyzer.Analyze("src/main.c:7:3: error: expected ';' before '}'").Contains("src/main.c(7,3)") &&
      BuildDiagnosticAnalyzer.Analyze("src/main.c:7:3: error: expected ';' before '}'").Contains("GENERAL"),
    "build diagnostic analyzer recognizes GCC and Clang file-line-column errors");
var rustDiagnostic = BuildDiagnosticAnalyzer.Analyze("""
error[E0308]: mismatched types
 --> rust/main.rs:2:23
  |
2 |     let value: u32 = "text";
""");
Check(rustDiagnostic.Contains("E0308") && rustDiagnostic.Contains("Rust compiler"),
    "build diagnostic analyzer recognizes Rust compiler error codes");
Check(rustDiagnostic.Contains("rust/main.rs(2,23)"),
    "build diagnostic analyzer includes Rust source spans in its diagnostic summary");
Check(BuildDiagnosticAnalyzer.Analyze("lib/main.dart:12:5: Error: Undefined name 'missingValue'.").Contains("lib/main.dart(12,5)"),
    "build diagnostic analyzer recognizes Dart analyzer errors");
try
{
    BuildDiagnosticAnalyzer.Analyze(new string('x', 12001));
    throw new InvalidOperationException("FAIL: oversized build logs must be rejected");
}
catch (ArgumentException)
{
    Check(true, "build diagnostic analyzer enforces its input size limit");
}

var diagnosticWorkspace = Path.Combine(Path.GetTempPath(), "SHADOW-DIAG-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(diagnosticWorkspace);
try
{
    var diagnosticSource = Path.Combine(diagnosticWorkspace, "Sample.cs");
    await File.WriteAllTextAsync(diagnosticSource, "line 1\nline 2\nline 3\nint broken = missingValue;\nline 5\nline 6\nline 7");
    var sourceReport = BuildDiagnosticAnalyzer.AnalyzeWithWorkspace(
        $"{diagnosticSource}(4,13): error CS0103: The name 'missingValue' does not exist in the current context",
        diagnosticWorkspace);
    Check(sourceReport.Contains("Source context from Sample.cs") && sourceReport.Contains("4: int broken = missingValue;"),
        "diagnostic inspection reads a bounded source excerpt at the reported line");
    var nativeSource = Path.Combine(diagnosticWorkspace, "native", "main.cpp");
    Directory.CreateDirectory(Path.GetDirectoryName(nativeSource)!);
    await File.WriteAllTextAsync(nativeSource, "line one\nint value = unknownName;\nline three");
    var nativeReport = BuildDiagnosticAnalyzer.AnalyzeWithWorkspace(
        "native/main.cpp:2:12: error: 'unknownName' was not declared in this scope",
        diagnosticWorkspace);
    Check(nativeReport.Contains("Source context from native" ) && nativeReport.Contains("2: int value = unknownName;"),
        "diagnostic inspection reads C and C++ source excerpts from GCC/Clang locations");
    var msvcSource = Path.Combine(diagnosticWorkspace, "native", "msvc.cpp");
    await File.WriteAllTextAsync(msvcSource, "line one\nint value = unknownName;\nline three");
    var msvcReport = BuildDiagnosticAnalyzer.AnalyzeWithWorkspace(
        "native/msvc.cpp(2): error C2065: 'unknownName': undeclared identifier", diagnosticWorkspace);
    Check(msvcReport.Contains("Source context from native") && msvcReport.Contains("2: int value = unknownName;"),
        "diagnostic inspection reads MSVC source excerpts from file-line diagnostics");
    var rustSource = Path.Combine(diagnosticWorkspace, "rust", "main.rs");
    Directory.CreateDirectory(Path.GetDirectoryName(rustSource)!);
    await File.WriteAllTextAsync(rustSource, "fn main() {\n    let value: u32 = \"text\";\n    println!(\"{}\", value);\n}");
    var rustReport = BuildDiagnosticAnalyzer.AnalyzeWithWorkspace(
        "error[E0308]: mismatched types\n --> rust/main.rs:2:23\n  |\n2 |     let value: u32 = \"text\";\n  |                       ^^^^^^",
        diagnosticWorkspace);
    Check(rustReport.Contains("Source context from rust") && rustReport.Contains("2:     let value: u32 = \"text\";"),
        "diagnostic inspection follows Rust compiler source spans into workspace files");
    var outsideSource = Path.Combine(Path.GetTempPath(), "SHADOW-OUTSIDE-" + Guid.NewGuid().ToString("N") + ".cs");
    await File.WriteAllTextAsync(outsideSource, "secret = true;");
    try
    {
        var outsideReport = BuildDiagnosticAnalyzer.AnalyzeWithWorkspace(
            $"{outsideSource}(1,1): error CS0103: Outside path test",
            diagnosticWorkspace);
        Check(outsideReport.Contains("outside the selected workspace"),
            "diagnostic source inspection refuses paths outside the workspace");
    }
    finally { File.Delete(outsideSource); }
}
finally { Directory.Delete(diagnosticWorkspace, recursive: true); }

var tempDirectory = Path.Combine(Path.GetTempPath(), "SHADOW-SMOKE-" + Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(tempDirectory);

    var chatDirectory = Path.Combine(tempDirectory, "chat-history");
    var chatStore = new ChatHistoryStore(chatDirectory);
    var initialChat = Enumerable.Range(0, 200)
        .Select(i => new ChatMessage("user", $"message-{i}")).ToList();
    await chatStore.SaveAsync("default", initialChat);
    var activeChat = (await chatStore.LoadAsync("default")).ToList();
    activeChat.Add(new ChatMessage("user", "message-200"));
    await chatStore.SaveAsync("default", activeChat);
    await using (var chatDb = new SqliteConnection(new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(chatDirectory, "shadow.db")
    }.ToString()))
    {
        await chatDb.OpenAsync();
        await using var countCommand = chatDb.CreateCommand();
        countCommand.CommandText = "SELECT COUNT(*) FROM ConversationMessages WHERE ConversationId='default';";
        var retainedCount = Convert.ToInt32(await countCommand.ExecuteScalarAsync());
        var latestChat = await chatStore.LoadAsync("default");
        Check(retainedCount == 201 && latestChat.Count == 200 &&
              latestChat[0].Content == "message-1" && latestChat[^1].Content == "message-200",
            "chat history preserves older SQLite archive rows while loading only the latest 200 messages");
    }
    var chatExportPath = Path.Combine(chatDirectory, "full-archive.md");
    var exportedMessages = await chatStore.ExportToFileAsync("default", chatExportPath);
    var exportedText = await File.ReadAllTextAsync(chatExportPath);
    Check(exportedMessages == 201 && exportedText.Contains("message-0") && exportedText.Contains("message-200"),
        "chat export streams the full SQLite archive, including messages outside the active 200-message window");

    activeChat.RemoveAt(activeChat.Count - 1);
    await chatStore.SaveAsync("default", activeChat);
    var afterRollback = await chatStore.LoadAsync("default");
    Check(afterRollback.Count == 200 && afterRollback[^1].Content == "message-199",
        "chat history safely removes a failed final message without duplicating or erasing archived rows");

    await chatStore.SaveAsync("default", Array.Empty<ChatMessage>());
    await using (var chatDb = new SqliteConnection(new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(chatDirectory, "shadow.db")
    }.ToString()))
    {
        await chatDb.OpenAsync();
        await using var countCommand = chatDb.CreateCommand();
        countCommand.CommandText = "SELECT COUNT(*) FROM ConversationMessages WHERE ConversationId='default';";
        Check(Convert.ToInt32(await countCommand.ExecuteScalarAsync()) == 0,
            "clearing a conversation explicitly removes both active messages and its archived history");
    }

    var videoWorkspace = Path.Combine(tempDirectory, "video-edit");
    Directory.CreateDirectory(videoWorkspace);
    var videoInput = Path.Combine(videoWorkspace, "source.mov");
    await File.WriteAllBytesAsync(videoInput, new byte[] { 0, 1, 2, 3 });
    var videoPlan = VideoClipEditor.CreatePlan(tempDirectory, Path.Combine("video-edit", "source.mov"),
        Path.Combine("video-edit", "clip.mp4"), 1.25, 20, @"C:\Tools\ffmpeg.exe");
    Check(videoPlan.StartInfo.FileName == @"C:\Tools\ffmpeg.exe" &&
          videoPlan.StartInfo.ArgumentList.Contains("-ss") &&
          videoPlan.StartInfo.ArgumentList.Contains("1.25") &&
          videoPlan.StartInfo.ArgumentList.Contains("-n") &&
          videoPlan.OutputPath.EndsWith("clip.mp4", StringComparison.OrdinalIgnoreCase),
        "creative video export builds a fixed no-overwrite ffmpeg clip plan inside the workspace");
    await CheckThrowsAsync<ArgumentException>(
        () => Task.Run(() => VideoClipEditor.CreatePlan(tempDirectory, "../outside.mov",
            Path.Combine("video-edit", "clip.mp4"), 0, 10, @"C:\Tools\ffmpeg.exe")),
        "creative video export rejects source paths outside the workspace");
    await CheckThrowsAsync<ArgumentException>(
        () => Task.Run(() => VideoClipEditor.CreatePlan(tempDirectory, Path.Combine("video-edit", "source.mov"),
            Path.Combine("video-edit", "clip.mp4"), 0, 301, @"C:\Tools\ffmpeg.exe")),
        "creative video export bounds each render to five minutes");

    var safeSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" width="160" height="100" viewBox="0 0 160 100">
          <defs><linearGradient id="paint"><stop offset="0" stop-color="#3366ff" /></linearGradient></defs>
          <rect width="160" height="100" fill="url(#paint)" />
          <circle cx="80" cy="50" r="24" fill="#fff" />
        </svg>
        """;
    Check(CreativeAssetPolicy.ValidateSvg(safeSvg).Contains("<circle"),
        "creative SVG policy accepts bounded vector shapes and internal paint references");
    await CheckThrowsAsync<ArgumentException>(
        () => Task.Run(() => CreativeAssetPolicy.ValidateSvg("""
            <svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script></svg>
            """)),
        "creative SVG policy blocks script elements");
    await CheckThrowsAsync<ArgumentException>(
        () => Task.Run(() => CreativeAssetPolicy.ValidateSvg("""
            <svg xmlns="http://www.w3.org/2000/svg"><circle onclick="alert(1)" /></svg>
            """)),
        "creative SVG policy blocks event-handler attributes");
    await CheckThrowsAsync<ArgumentException>(
        () => Task.Run(() => CreativeAssetPolicy.ValidateSvg("""
            <svg xmlns="http://www.w3.org/2000/svg"><a href="https://example.com"><text>link</text></a></svg>
            """)),
        "creative SVG policy blocks external links");
    await CheckThrowsAsync<ArgumentException>(
        () => Task.Run(() => CreativeAssetPolicy.ValidateSvg("""
            <svg xmlns="http://www.w3.org/2000/svg" width="9000" height="100"></svg>
            """)),
        "creative SVG policy caps rendered canvas dimensions");
    var svgPath = AgentWorkspaceService.CreateFile(tempDirectory, Path.Combine("creative", "shadow.svg"), safeSvg);
    Check(File.Exists(svgPath) && svgPath.EndsWith("shadow.svg", StringComparison.OrdinalIgnoreCase),
        "approved workspace file service creates a standalone SVG design");
    await CheckThrowsAsync<IOException>(
        () => Task.Run(() => AgentWorkspaceService.CreateFile(tempDirectory, Path.Combine("creative", "shadow.svg"), safeSvg)),
        "SVG export never overwrites an existing design");

    var skillStore = new SkillLibraryStore(tempDirectory);
    Check((await skillStore.SearchAsync()).Count == 0, "new skill library starts empty");
    var skillId = await skillStore.SaveAsync("DaVinci Resolve basics", "Video Editing",
        "https://example.invalid/lesson", "A short lesson summary",
        "Use a timeline; trim clips; inspect audio levels.", "Practice cut example");
    var relevantSkills = await skillStore.SearchRelevantAsync("Please edit my video timeline in DaVinci Resolve and trim clips");
    Check(relevantSkills.Count == 1 && relevantSkills[0].Id == skillId,
        "task-aware skill retrieval finds matching saved techniques for a later request");
    var savedSkills = await skillStore.SearchAsync("timeline");
    Check(savedSkills.Count == 1 && savedSkills[0].Id == skillId &&
          savedSkills[0].Category == "Video Editing" && savedSkills[0].Source.Contains("lesson"),
        "skill library persists source-attributed procedural notes and searches techniques");
    Check((await skillStore.SearchAsync("", "video editing")).Count == 1,
        "skill library filters by category case-insensitively");
    Check((await skillStore.SearchAsync("missing skill")).Count == 0,
        "skill library safely returns no matches for unknown queries");
    await CheckThrowsAsync<ArgumentException>(
        () => skillStore.SaveAsync("Invalid", "General", "", "summary", new string('x', 8001)),
        "skill library enforces bounded lesson technique storage");

    var practicePlan = SkillPracticePlanner.Create(savedSkills[0]);
    Check(practicePlan.SkillId == skillId && practicePlan.SuccessCriteria.Count == 3 &&
          practicePlan.Task.Contains("reversible example", StringComparison.OrdinalIgnoreCase) &&
          practicePlan.ReviewGuidance.Contains("user", StringComparison.OrdinalIgnoreCase),
        "guided practice planner creates bounded criteria and preserves explicit user review");
    await CheckThrowsAsync<ArgumentException>(() => Task.Run(() => SkillPracticePlanner.Create(
        savedSkills[0] with { Techniques = "" })),
        "guided practice planner rejects skills without actionable techniques");

    var practiceStore = new SkillPracticeStore(tempDirectory);
    var practiceId = await practiceStore.SaveAsync(skillId, "Trim a video timeline", "success", 5,
        "Used ripple delete and checked audio sync.");
    var practiceReviews = await practiceStore.SearchAsync(skillId);
    Check(practiceReviews.Count == 1 && practiceReviews[0].Id == practiceId &&
          practiceReviews[0].Outcome == "success" && practiceReviews[0].Rating == 5,
        "skill practice stores append-only outcome, rating, and actionable feedback");
    await CheckThrowsAsync<ArgumentException>(() => practiceStore.SaveAsync(999999, "Unknown skill", "success", 5, "No skill"),
        "skill practice refuses feedback for a missing skill");
    await CheckThrowsAsync<ArgumentException>(() => practiceStore.SaveAsync(skillId, "Bad rating", "success", 6, "Invalid"),
        "skill practice enforces a one-to-five rating");

    var initialSkillRevision = await skillStore.GetByIdAsync(skillId);
    var initialSkillVersions = await skillStore.ListVersionsAsync(skillId);
    Check(initialSkillRevision is not null && initialSkillVersions.Count == 1 &&
          initialSkillVersions[0].Version == 1 && initialSkillVersions[0].Source == initialSkillRevision.Source,
        "new saved skills start with a source-attributed version-one snapshot");

    var deniedRevisionEngine = new AgentToolEngine((action, target) => false,
        skillLibraryStore: skillStore, auditPath: Path.Combine(tempDirectory, "denied-skill-revision-audit.log"));
    var deniedRevision = deniedRevisionEngine.Execute("revise_learned_skill",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            skill_id = skillId,
            expected_updated_utc = initialSkillRevision!.UpdatedUtc.ToString("O"),
            name = "Unapproved skill change",
            category = "Video Editing",
            summary = "Must not be saved",
            techniques = "This proposed change is not approved.",
            examples = ""
        }));
    Check(!deniedRevision.IsSuccess && (await skillStore.ListVersionsAsync(skillId)).Count == 1 &&
          (await skillStore.GetByIdAsync(skillId))!.Name == "DaVinci Resolve basics",
        "denied skill revisions do not change the current skill or append a version");

    var revisionApprovalCount = 0;
    var revisionPreview = "";
    var revisionEngine = new AgentToolEngine((action, target) =>
        {
            revisionApprovalCount++;
            revisionPreview = target;
            return true;
        },
        skillLibraryStore: skillStore, auditPath: Path.Combine(tempDirectory, "approved-skill-revision-audit.log"));
    var revisionResult = revisionEngine.Execute("revise_learned_skill",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            skill_id = skillId,
            expected_updated_utc = initialSkillRevision.UpdatedUtc.ToString("O"),
            name = "DaVinci Resolve timeline editing",
            category = "Video Editing",
            summary = "Updated reviewed timeline workflow.",
            techniques = "Use a timeline; trim clips; inspect audio levels; save a copy before delivery.",
            examples = "Trim a short sample clip."
        }));
    var revisedSkill = await skillStore.GetByIdAsync(skillId);
    var skillVersions = await skillStore.ListVersionsAsync(skillId);
    Check(revisionResult.IsSuccess && revisedSkill is not null && skillVersions.Count == 2 &&
          skillVersions[0].Version == 2 && skillVersions[0].Name == "DaVinci Resolve timeline editing" &&
          skillVersions[0].Source == initialSkillRevision.Source &&
          revisedSkill.Name == skillVersions[0].Name,
        "approved skill revision updates the current record and appends an attributed version snapshot");
    Check(revisionApprovalCount == 1 && revisionPreview.Contains("Current summary") &&
          revisionPreview.Contains("Proposed summary") && revisionPreview.Contains(initialSkillRevision.Source),
        "skill revision approval preview includes before/after content and preserved source attribution");

    var approvalsBeforeStaleRevision = revisionApprovalCount;
    var staleRevision = revisionEngine.Execute("revise_learned_skill",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            skill_id = skillId,
            expected_updated_utc = initialSkillRevision.UpdatedUtc.ToString("O"),
            name = "Stale revision",
            category = "Video Editing",
            summary = "Must be rejected.",
            techniques = "This stale edit cannot replace the approved revision.",
            examples = ""
        }));
    Check(!staleRevision.IsSuccess && revisionApprovalCount == approvalsBeforeStaleRevision &&
          (await skillStore.ListVersionsAsync(skillId)).Count == 2,
        "stale skill revisions are rejected before approval and cannot overwrite newer versions");

    var versionHistoryResult = revisionEngine.Execute("list_skill_versions",
        System.Text.Json.JsonSerializer.Serialize(new { skill_id = skillId, limit = 10 }));
    Check(versionHistoryResult.IsSuccess && versionHistoryResult.Message.Contains("Version 2") &&
          versionHistoryResult.Message.Contains("Version 1"),
        "chat tools can review the saved skill version history");

    await skillStore.DeleteAsync(skillId);
    Check((await skillStore.SearchAsync()).Count == 0 &&
          (await skillStore.ListVersionsAsync(skillId)).Count == 0,
        "deleting a skill also removes its saved revision history");

    var lessonStore = new CourseLessonStore(tempDirectory);
    var lessonId = await lessonStore.SaveAsync("DaVinci Resolve Color Basics",
        "https://www.youtube.com/watch?v=example", "YouTube", "Color wheels",
        "Adjust lift, gamma, and gain independently.", "Use scopes to check exposure.", 125, 210);
    var lessons = await lessonStore.SearchAsync("gamma");
    Check(lessons.Count == 1 && lessons[0].Id == lessonId &&
          lessons[0].StartSeconds == 125 && lessons[0].EndSeconds == 210 &&
          lessons[0].SourceUrl.Contains("youtube.com"),
        "course notebook stores searchable transcript excerpts with source URL and time range");
    var selectedLesson = await lessonStore.GetByIdAsync(lessonId);
    Check(selectedLesson is not null && selectedLesson.Transcript.Contains("lift, gamma, and gain") &&
          selectedLesson.StartSeconds == 125 && selectedLesson.EndSeconds == 210,
        "course notebook can load the exact reviewed lesson excerpt by ID for skill capture");
    Check(await lessonStore.GetByIdAsync(999999) is null,
        "course notebook returns no lesson for an unknown capture ID");
    var lessonSource = CourseSkillCapturePolicy.FormatSource(selectedLesson!);
    Check(lessonSource.Contains("https://www.youtube.com/watch?v=example") &&
          lessonSource.Contains("125-210 seconds") && lessonSource.Contains("Color wheels"),
        "lesson skill source attribution preserves the exact URL, section, and transcript time range");
    string captureApprovalDetails = "";
    var captureAgent = new AgentToolEngine((_, details) =>
    {
        captureApprovalDetails = details;
        return true;
    }, courseLessonStore: lessonStore, skillLibraryStore: skillStore);
    var captureResult = captureAgent.Execute("capture_skill_from_lesson",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            lesson_id = lessonId,
            name = "Color wheel correction",
            category = "Color Grading",
            summary = "Use separate controls for lift, gamma, and gain.",
            techniques = "Adjust lift, gamma, and gain independently. Verify exposure with scopes.",
            examples = "Compare the result before and after."
        }));
    var capturedSkills = await skillStore.SearchAsync("Color wheel correction");
    Check(captureResult.IsSuccess && capturedSkills.Count == 1 &&
          capturedSkills[0].Source == lessonSource &&
          captureApprovalDetails.Contains("https://www.youtube.com/watch?v=example") &&
          captureApprovalDetails.Contains("Adjust lift, gamma, and gain independently") &&
          captureApprovalDetails.Contains("Adjust lift, gamma, and gain independently. Verify exposure with scopes."),
        "approved lesson skill capture previews evidence and saves the source-attributed reviewed skill");
    var deniedCaptureAgent = new AgentToolEngine((_, _) => false,
        courseLessonStore: lessonStore, skillLibraryStore: skillStore);
    var deniedCapture = deniedCaptureAgent.Execute("capture_skill_from_lesson",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            lesson_id = lessonId,
            name = "Denied lesson skill",
            category = "Color Grading",
            summary = "Not approved",
            techniques = "Do not persist."
        }));
    Check(!deniedCapture.IsSuccess &&
          (await skillStore.SearchAsync("Denied lesson skill")).Count == 0,
        "denied lesson skill capture writes no learned skill");
    var missingCapture = captureAgent.Execute("capture_skill_from_lesson",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            lesson_id = 999999,
            name = "Missing lesson",
            category = "General",
            summary = "Missing",
            techniques = "Missing."
        }));
    Check(!missingCapture.IsSuccess,
        "lesson skill capture rejects unknown lesson IDs before asking for approval");
    await CheckThrowsAsync<ArgumentException>(
        () => lessonStore.SaveAsync("Unsafe source", "http://example.com", "Web", "",
            "Transcript excerpt", "", 0, 10),
        "course notebook rejects non-HTTPS lesson sources");
    await CheckThrowsAsync<ArgumentOutOfRangeException>(
        () => lessonStore.SaveAsync("Invalid time", "https://example.com/lesson", "Web", "",
            "Transcript excerpt", "", 20, 10),
        "course notebook rejects invalid transcript time ranges");

    var study = await lessonStore.StartOrResumeAsync("DaVinci Resolve Complete Course",
        "https://www.youtube.com/playlist?list=example", "YouTube");
    Check(study.LastCompletedSeconds == 0 && study.Status == "active",
        "course study creates an initial resumable checkpoint");
    var progressed = await lessonStore.UpdateProgressAsync(study.Id, 360, "paused", "Completed color correction section");
    Check(progressed.LastCompletedSeconds == 360 && progressed.Status == "paused",
        "course study persists checkpoint time and pause state");
    var resumed = await lessonStore.StartOrResumeAsync("DaVinci Resolve Complete Course",
        "https://www.youtube.com/playlist?list=example", "YouTube");
    Check(resumed.Id == study.Id && resumed.LastCompletedSeconds == 360 && resumed.Status == "active",
        "course study resumes the existing source from its saved position");
    var noRegression = await lessonStore.UpdateProgressAsync(study.Id, 120, "active", "");
    Check(noRegression.LastCompletedSeconds == 360,
        "course progress cannot accidentally move backwards");
    Check((await lessonStore.SearchStudiesAsync("DaVinci")).Count == 1,
        "course progress checkpoints are searchable");
    var restartedLessonStore = new CourseLessonStore(tempDirectory);
    var persistedStudy = (await restartedLessonStore.SearchStudiesAsync("DaVinci")).Single();
    var persistedLesson = (await restartedLessonStore.SearchAsync("gamma")).Single();
    Check(persistedStudy.Id == study.Id && persistedStudy.LastCompletedSeconds == 360 &&
          persistedStudy.Status == "active" && persistedStudy.Notes == "Completed color correction section" &&
          persistedLesson.Id == lessonId && persistedLesson.Transcript.Contains("lift, gamma, and gain"),
        "course lesson excerpts and resumable progress survive reopening the SQLite store after an app restart");

    await CheckThrowsAsync<ArgumentException>(
        () => lessonStore.StartOrResumeAsync("Insecure course", "http://example.com/course", "Web"),
        "course study refuses non-HTTPS source URLs before creating a checkpoint");
    var completedStudy = await lessonStore.UpdateProgressAsync(study.Id, 600, "completed", "Course finished");
    var reopenedCompletedStudy = await restartedLessonStore.StartOrResumeAsync("DaVinci Resolve Complete Course",
        "https://www.youtube.com/playlist?list=example", "YouTube");
    Check(completedStudy.LastCompletedSeconds == 600 && reopenedCompletedStudy.Id == study.Id &&
          reopenedCompletedStudy.LastCompletedSeconds == 600 && reopenedCompletedStudy.Status == "completed" &&
          reopenedCompletedStudy.Notes == "Course finished",
        "reopening a completed course preserves its final checkpoint and does not silently reactivate it");

    var srtSample = "1\n00:00:01,200 --> 00:00:03,400\n<b>Hello</b> &amp; welcome\n\n2\n00:00:04,000 --> 00:00:06,000\nSecond caption\n";
    var parsedSrt = TranscriptImportService.Parse(srtSample);
    Check(parsedSrt.Count == 1 && parsedSrt[0].StartSeconds == 1 && parsedSrt[0].EndSeconds == 6 &&
          parsedSrt[0].Text.Contains("Hello & welcome") && parsedSrt[0].Text.Contains("Second caption"),
        "SRT import parses timestamps, strips markup, and decodes caption entities");
    var srtLessonId = await lessonStore.SaveAsync("Imported SRT lesson",
        "https://example.com/course/srt-video", "SRT", parsedSrt[0].Section, parsedSrt[0].Text,
        "Imported from a user-provided SRT caption file.", parsedSrt[0].StartSeconds, parsedSrt[0].EndSeconds);
    var storedSrtLesson = await lessonStore.GetByIdAsync(srtLessonId);
    Check(storedSrtLesson is not null && storedSrtLesson.Transcript.Contains("Hello & welcome") &&
          storedSrtLesson.Transcript.Contains("Second caption") && storedSrtLesson.StartSeconds == 1 &&
          storedSrtLesson.EndSeconds == 6 && storedSrtLesson.SourceUrl == "https://example.com/course/srt-video",
        "SRT captions can be saved and reopened with their original source and timestamp range");
    await CheckThrowsAsync<ArgumentException>(
        () => Task.Run(() => TranscriptImportService.Parse(new string('x', 2_000_001))),
        "caption parser rejects files larger than its 2 MB safety limit");
    await CheckThrowsAsync<FormatException>(
        () => Task.Run(() => TranscriptImportService.Parse("This file has no caption timestamps")),
        "caption parser rejects files with no valid timestamped cues");
    await CheckThrowsAsync<FormatException>(() => Task.Run(() => TranscriptImportService.Parse(
        "1\n00:75:00.000 --> 00:75:02.000\nInvalid minutes")),
        "caption parser rejects out-of-range minute fields in hour timestamps");
    await CheckThrowsAsync<FormatException>(() => Task.Run(() => TranscriptImportService.Parse(
        "1\n00:00:80.000 --> 00:00:82.000\nInvalid seconds")),
        "caption parser rejects out-of-range seconds in timestamps");
    await CheckThrowsAsync<FormatException>(() => Task.Run(() => TranscriptImportService.Parse(
        "1\n12:80.000 --> 12:82.000\nInvalid seconds without hour field")),
        "caption parser rejects out-of-range seconds in minute timestamps");
    var vttSample = "WEBVTT\n\n00:00:02.000 --> 00:00:04.500 align:start\nFirst line\n\n00:00:05.000 --> 00:00:07.000\nSecond line\n";
    var parsedVtt = TranscriptImportService.Parse(vttSample);
    Check(parsedVtt.Count == 1 && parsedVtt[0].StartSeconds == 2 && parsedVtt[0].EndSeconds == 7,
        "WebVTT import accepts cue settings and preserves timestamp ranges");
    var importedCaptionIds = new List<long>();
    foreach (var chunk in parsedVtt)
        importedCaptionIds.Add(await lessonStore.SaveAsync("Imported WebVTT lesson",
            "https://example.com/course/video", "WebVTT", chunk.Section, chunk.Text,
            "Imported from a user-provided caption file.", chunk.StartSeconds, chunk.EndSeconds));
    var storedCaption = await lessonStore.GetByIdAsync(importedCaptionIds.Single());
    Check(storedCaption is not null && storedCaption.Section == parsedVtt[0].Section &&
          storedCaption.Transcript == parsedVtt[0].Text && storedCaption.StartSeconds == 2 &&
          storedCaption.EndSeconds == 7 && storedCaption.SourceUrl == "https://example.com/course/video",
        "WebVTT caption import can be saved as a searchable lesson excerpt without losing source or time attribution");
    var manyCues = string.Join("\n\n", Enumerable.Range(0, 15).Select(i =>
        $"{i + 1}\n00:00:{i:00}.000 --> 00:00:{i + 1:00}.000\nCaption number {i}"));
    var chunkedCaptions = TranscriptImportService.Parse(manyCues, maxCuesPerChunk: 5);
    Check(chunkedCaptions.Count == 3 && chunkedCaptions.All(x => x.Text.Length <= 6000) &&
          chunkedCaptions[0].StartSeconds == 0 && chunkedCaptions[^1].EndSeconds == 15,
        "caption parser chunks long transcripts with bounded cue counts and continuous time references");
    await CheckThrowsAsync<FormatException>(() => Task.Run(() => TranscriptImportService.Parse("not a caption file")),
        "caption parser rejects files without valid timestamp cues");
    await CheckThrowsAsync<ArgumentException>(() => Task.Run(() => TranscriptImportService.Parse(new string('x', 2_000_001))),
        "caption parser rejects oversized transcript files");

    var attributedLesson = new CourseLesson(42, "Editing fundamentals",
        "https://example.com/course/lesson-1", "Web", "Color grading",
        "Lift, gamma, gain", "", 125, 240, DateTime.UtcNow);
    var skillSource = CourseSkillCapturePolicy.FormatSource(attributedLesson);
    Check(skillSource.Contains(attributedLesson.SourceUrl) && skillSource.Contains("125-240 seconds") &&
          skillSource.Contains("Color grading"),
        "captured skills retain the exact lesson URL, time range, and section attribution");
    var overlongAttributedLesson = attributedLesson with { Title = new string('L', 200) };
    await CheckThrowsAsync<ArgumentException>(
        () => Task.Run(() => CourseSkillCapturePolicy.FormatSource(overlongAttributedLesson)),
        "skill capture refuses overlong attribution instead of silently dropping source provenance");

    var store = new MemoryStore(tempDirectory);
    Check((await store.ListAsync()).Count == 0, "new memory store starts empty");

    var id = await store.AddAsync("  Personal  ", "  User-selected test memory  ");
    var entries = await store.ListAsync();
    Check(entries.Count == 1, "memory add is persisted and listed");
    Check(entries[0].Id == id && entries[0].Category == "Personal" &&
          entries[0].Content == "User-selected test memory", "memory values are trimmed and preserved");
    Check((await store.ListAsync("SELECT * FROM MemoryEntries")).Count == 0,
        "SQL statement text is searched literally, not executed");
    Check((await store.ListAsync("' OR 1=1 --")).Count == 0,
        "SQL injection-like search text is treated as plain text");
    Check((await store.ListAsync("test memory")).Count == 1,
        "memory search finds matching content case-insensitively");
    Check((await store.ListAsync("personal")).Count == 1,
        "memory search includes category names");
    Check((await store.ListAsync("no match")).Count == 0,
        "memory search returns an empty result for unmatched text");

    await store.DeleteAsync(id);
    Check((await store.ListAsync()).Count == 0, "memory delete removes the selected entry");

    await store.AddAsync("", "General category fallback");
    Check((await store.ListAsync()).Single().Category == "General", "blank category defaults to General");

    await CheckThrowsAsync<ArgumentException>(
        () => store.AddAsync("General", new string('x', 2001)),
        "oversized memory content is rejected");

    await CheckThrowsAsync<ArgumentException>(
        () => store.ListAsync(new string('x', 201)),
        "oversized memory search terms are rejected");

    var sampleFolder = Path.Combine(tempDirectory, "files");
    Directory.CreateDirectory(sampleFolder);
    var sampleFile = Path.Combine(sampleFolder, "recover-me.txt");
    await File.WriteAllTextAsync(sampleFile, "safe file operation test");
    var quarantined = SafeFileOperationService.MoveToQuarantine(sampleFile);
    Check(!File.Exists(sampleFile) && File.Exists(quarantined.QuarantinedPath),
        "safe file move places the file in the SHADOW quarantine folder");
    var persistedHistory = SafeFileOperationService.ListQuarantinedFiles(sampleFolder);
    Check(persistedHistory.Count == 1 && persistedHistory[0].QuarantinedPath == quarantined.QuarantinedPath,
        "quarantine history is persisted and can be listed after service reinitialization");
    SafeFileOperationService.Restore(persistedHistory[0]);
    Check(File.Exists(sampleFile) && !File.Exists(quarantined.QuarantinedPath),
        "restore from persisted quarantine history recovers the original file");
    Check(SafeFileOperationService.ListQuarantinedFiles(sampleFolder).Count == 0,
        "successful restore removes the item from persistent quarantine history");
    var conflict = SafeFileOperationService.MoveToQuarantine(sampleFile);
    await File.WriteAllTextAsync(sampleFile, "do not overwrite");
    try
    {
        SafeFileOperationService.Restore(conflict);
        throw new InvalidOperationException("FAIL: restore must not overwrite an existing file");
    }
    catch (IOException)
    {
        Check(await File.ReadAllTextAsync(sampleFile) == "do not overwrite",
            "safe file restore refuses to overwrite an existing file");
    }

    var nestedFolder = Path.Combine(sampleFolder, "nested", "deeper");
    Directory.CreateDirectory(nestedFolder);
    var nestedFile = Path.Combine(nestedFolder, "nested-recovery.txt");
    await File.WriteAllTextAsync(nestedFile, "nested recovery test");
    var nestedQuarantine = SafeFileOperationService.MoveToQuarantine(nestedFile);
    var recursiveHistory = SafeFileOperationService.ListQuarantinedFilesRecursive(sampleFolder);
    Check(recursiveHistory.Any(item => item.QuarantinedPath == nestedQuarantine.QuarantinedPath),
        "recursive quarantine history discovers entries in nested folders");
    SafeFileOperationService.Restore(recursiveHistory.Single(item => item.QuarantinedPath == nestedQuarantine.QuarantinedPath));
    Check(File.Exists(nestedFile), "recursive quarantine restore returns nested file to its original path");

    var secondNestedFile = Path.Combine(nestedFolder, "second-recovery.txt");
    await File.WriteAllTextAsync(secondNestedFile, "second recovery item");
    var secondQuarantine = SafeFileOperationService.MoveToQuarantine(secondNestedFile);
    var allRecoveryItems = SafeFileOperationService.ListQuarantinedFilesRecursive(sampleFolder);
    Check(allRecoveryItems.Any(item => item.QuarantinedPath == conflict.QuarantinedPath) &&
          allRecoveryItems.Any(item => item.QuarantinedPath == secondQuarantine.QuarantinedPath),
        "recovery history lists multiple outstanding items across nested folders");
    var chosenRecoveryItem = allRecoveryItems.Single(item => item.QuarantinedPath == secondQuarantine.QuarantinedPath);
    SafeFileOperationService.Restore(chosenRecoveryItem);
    Check(File.Exists(secondNestedFile) && File.Exists(conflict.QuarantinedPath),
        "restoring one selected recovery item leaves other quarantined items untouched");

    var workspace = Path.Combine(tempDirectory, "workspace");
    Directory.CreateDirectory(workspace);
    var createdSource = AgentWorkspaceService.CreateFile(workspace, Path.Combine("src", "Sample.cs"), "class Sample {}");
    Check(File.Exists(createdSource) && await File.ReadAllTextAsync(createdSource) == "class Sample {}",
        "workspace agent creates a new source file inside the selected workspace");
    var createdPython = AgentWorkspaceService.CreateFile(workspace, Path.Combine("src", "main.py"), "print(\u0022hello\u0022)");
    Check(File.Exists(createdPython), "workspace agent can create Python source files");
    var createdWeb = AgentWorkspaceService.CreateFile(workspace, Path.Combine("web", "app.tsx"), "export default function App() {}");
    Check(File.Exists(createdWeb), "workspace agent can create TypeScript React source files");
    var dotnetProject = Path.Combine(workspace, "dotnet-project");
    Directory.CreateDirectory(dotnetProject);
    await File.WriteAllTextAsync(Path.Combine(dotnetProject, "Sample.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>");
    var dotnetBuildPlan = ProjectBuildAdapters.CreatePlan("dotnet", "build", dotnetProject);
    var dotnetTestPlan = ProjectBuildAdapters.CreatePlan("dotnet", "test", dotnetProject);
    Check(dotnetBuildPlan.Executable == "dotnet" && dotnetBuildPlan.Arguments.SequenceEqual(["build", "Sample.csproj"]) &&
          dotnetTestPlan.Arguments.SequenceEqual(["test", "Sample.csproj"]),
        ".NET adapter selects fixed dotnet build and test commands for a single project");
    Check(ProjectBuildAdapters.GetRequiredTools("dotnet", "build").SequenceEqual(["dotnet"]) &&
          ProjectBuildAdapters.GetRequiredTools("dotnet", "test").SequenceEqual(["dotnet"]),
        ".NET build and test preflight require the .NET SDK");
    Check(AgentWorkspaceService.FormatDotnetResult(false, 0, "Build succeeded").Contains("exit code: 0"),
        ".NET build reports success only for exit code zero");
    await CheckThrowsAsync<InvalidOperationException>(
        () => Task.Run(() => AgentWorkspaceService.FormatDotnetResult(true, 1, "Failed: test assertion")),
        ".NET test non-zero exit code is surfaced as a failed tool result");

    var nodeProject = Path.Combine(workspace, "node-project");
    Directory.CreateDirectory(nodeProject);
    await File.WriteAllTextAsync(Path.Combine(nodeProject, "package.json"), """{"scripts":{"build":"vite build","test":"vitest run"}}""");
    var nodeBuildPlan = ProjectBuildAdapters.CreatePlan("node", "build", nodeProject);
    Check(nodeBuildPlan.Executable == "cmd.exe" && nodeBuildPlan.Arguments.Contains("npm run build"),
        "Node adapter selects a fixed npm build command after validating package scripts");
    var flutterProject = Path.Combine(workspace, "flutter-project");
    Directory.CreateDirectory(flutterProject);
    await File.WriteAllTextAsync(Path.Combine(flutterProject, "pubspec.yaml"), "name: sample");
    Check(ProjectBuildAdapters.CreatePlan("flutter", "build", flutterProject).Arguments.Contains("flutter build apk"),
        "Flutter adapter selects the Android APK build command");
    var gradleProject = Path.Combine(workspace, "gradle-project");
    Directory.CreateDirectory(gradleProject);
    await File.WriteAllTextAsync(Path.Combine(gradleProject, "gradlew.bat"), "@echo off");
    Check(ProjectBuildAdapters.CreatePlan("gradle", "test", gradleProject).Arguments.Contains("gradlew.bat test"),
        "Gradle adapter uses the project wrapper for tests");
    var nativeAndroidProject = Path.Combine(workspace, "native-android-project");
    Directory.CreateDirectory(Path.Combine(nativeAndroidProject, "app", "src", "main"));
    await File.WriteAllTextAsync(Path.Combine(nativeAndroidProject, "gradlew.bat"), "@echo off");
    await File.WriteAllTextAsync(Path.Combine(nativeAndroidProject, "settings.gradle.kts"), "include(\":app\")");
    await File.WriteAllTextAsync(Path.Combine(nativeAndroidProject, "app", "build.gradle.kts"), """plugins { id("com.android.application") }""");
    await File.WriteAllTextAsync(Path.Combine(nativeAndroidProject, "app", "src", "main", "AndroidManifest.xml"), "<manifest />");
    var androidBuildPlan = ProjectBuildAdapters.CreatePlan("android-native", "build", nativeAndroidProject);
    Check(androidBuildPlan.Arguments.Contains("gradlew.bat assembleDebug"),
        "native Android adapter selects the project wrapper APK build task");
    var androidTestPlan = ProjectBuildAdapters.CreatePlan("android-native", "test", nativeAndroidProject);
    Check(androidTestPlan.Arguments.Contains("gradlew.bat testDebugUnitTest"),
        "native Android adapter selects the debug unit-test task");
    var androidApkFolder = Path.Combine(nativeAndroidProject, "app", "build", "outputs", "apk", "debug");
    Directory.CreateDirectory(androidApkFolder);
    await File.WriteAllBytesAsync(Path.Combine(androidApkFolder, "app-debug.apk"), [1, 2, 3]);
    var androidArtifacts = ProjectArtifactDiscovery.Discover(workspace, "native-android-project", "android-native");
    Check(androidArtifacts.Count == 1 && androidArtifacts[0].EndsWith("app-debug.apk", StringComparison.OrdinalIgnoreCase),
        "native Android artifact discovery finds the generated debug APK");
    try
    {
        ProjectBuildAdapters.CreatePlan("android-native", "build", gradleProject);
        throw new InvalidOperationException("FAIL: generic Gradle project must not be treated as Android");
    }
    catch (ArgumentException)
    {
        Check(true, "native Android adapter validates the Android app module structure");
    }
    var pythonProject = Path.Combine(workspace, "python-project");
    Directory.CreateDirectory(pythonProject);
    await File.WriteAllTextAsync(Path.Combine(pythonProject, "pyproject.toml"), "[build-system]");
    Check(ProjectBuildAdapters.CreatePlan("python", "build", pythonProject).Arguments.SequenceEqual(["-m", "build"]),
        "Python adapter selects the bounded module build command");
    var rustProject = Path.Combine(workspace, "rust-project");
    Directory.CreateDirectory(rustProject);
    await File.WriteAllTextAsync(Path.Combine(rustProject, "Cargo.toml"), "[package]");
    Check(ProjectBuildAdapters.CreatePlan("cargo", "test", rustProject).Arguments.SequenceEqual(["test"]),
        "Rust adapter selects cargo test");
    var goProject = Path.Combine(workspace, "go-project");
    Directory.CreateDirectory(goProject);
    await File.WriteAllTextAsync(Path.Combine(goProject, "go.mod"), "module example.com/sample\n\ngo 1.22\n");
    var goBuildPlan = ProjectBuildAdapters.CreatePlan("go", "build", goProject);
    var goTestPlan = ProjectBuildAdapters.CreatePlan("go", "test", goProject);
    Check(goBuildPlan.Executable == "go" && goBuildPlan.Arguments.SequenceEqual(["build", "./..."]) &&
          goTestPlan.Arguments.SequenceEqual(["test", "./..."]),
        "Go adapter selects fixed go build and go test commands for module packages");
    Check(ProjectBuildAdapters.GetRequiredTools("go", "build").SequenceEqual(["go"]) &&
          ProjectBuildAdapters.GetRequiredTools("go", "test").SequenceEqual(["go"]),
        "Go build and test preflight require the Go toolchain");
    var nodeDist = Path.Combine(nodeProject, "dist");
    Directory.CreateDirectory(nodeDist);
    await File.WriteAllTextAsync(Path.Combine(nodeDist, "index.html"), "<html>built</html>");
    var nodeArtifacts = ProjectArtifactDiscovery.Discover(workspace, "node-project", "node");
    Check(nodeArtifacts.Count == 1 && nodeArtifacts[0].EndsWith("index.html", StringComparison.OrdinalIgnoreCase) &&
          File.Exists(nodeArtifacts[0]),
        "artifact discovery verifies files in a Node dist output folder");
    var flutterApkFolder = Path.Combine(flutterProject, "build", "app", "outputs", "flutter-apk");
    Directory.CreateDirectory(flutterApkFolder);
    await File.WriteAllBytesAsync(Path.Combine(flutterApkFolder, "app-release.apk"), [1, 2, 3]);
    var flutterArtifacts = ProjectArtifactDiscovery.Discover(workspace, "flutter-project", "flutter");
    Check(flutterArtifacts.Count == 1 && flutterArtifacts[0].EndsWith("app-release.apk", StringComparison.OrdinalIgnoreCase),
        "artifact discovery locates the standard Flutter APK deliverable");
    try
    {
        ProjectArtifactDiscovery.Discover(workspace, Path.Combine("..", "outside"), "node");
        throw new InvalidOperationException("FAIL: artifact discovery must reject paths outside the workspace");
    }
    catch (ArgumentException)
    {
        Check(true, "artifact discovery blocks workspace path traversal");
    }
    try
    {
        ProjectBuildAdapters.CreatePlan("node", "deploy", nodeProject);
        throw new InvalidOperationException("FAIL: unsupported build operations must be rejected");
    }
    catch (ArgumentException)
    {
        Check(true, "project build adapters reject unapproved operations");
    }

    var editedSource = await File.ReadAllTextAsync(createdSource);
    var editResult = AgentWorkspaceService.ReplaceFile(workspace, Path.Combine("src", "Sample.cs"),
        editedSource, "class Sample { int Value => 42; }");
    Check(await File.ReadAllTextAsync(createdSource) == "class Sample { int Value => 42; }" &&
          File.Exists(editResult.BackupPath) && await File.ReadAllTextAsync(editResult.BackupPath) == editedSource,
        "workspace edit applies exact content and creates a recoverable backup");
    try
    {
        AgentWorkspaceService.ReplaceFile(workspace, Path.Combine("src", "Sample.cs"), editedSource, "stale edit");
        throw new InvalidOperationException("FAIL: stale workspace edits must be rejected");
    }
    catch (IOException)
    {
        Check(await File.ReadAllTextAsync(createdSource) == "class Sample { int Value => 42; }",
            "workspace edit rejects stale source content without overwriting newer changes");
    }

    var contentBeforeDeniedEdit = await File.ReadAllTextAsync(createdSource);
    var backupsBeforeDeniedEdit = Directory.GetFiles(Path.Combine(workspace, ".shadow-backups")).Length;
    var deniedEditAgent = new AgentToolEngine((_, _) => false);
    var deniedEditResult = deniedEditAgent.Execute("apply_workspace_edit",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            workspace,
            relative_path = Path.Combine("src", "Sample.cs"),
            expected_content = contentBeforeDeniedEdit,
            replacement_content = "class Sample { int Value => 99; }"
        }));
    Check(!deniedEditResult.IsSuccess &&
          await File.ReadAllTextAsync(createdSource) == contentBeforeDeniedEdit &&
          Directory.GetFiles(Path.Combine(workspace, ".shadow-backups")).Length == backupsBeforeDeniedEdit,
        "agent edit approval denial leaves source and backup history unchanged");

    try
    {
        AgentWorkspaceService.CreateFile(workspace, Path.Combine("src", "Sample.cs"), "overwrite");
        throw new InvalidOperationException("FAIL: workspace file creation must not overwrite");
    }
    catch (IOException)
    {
        Check(await File.ReadAllTextAsync(createdSource) == "class Sample { int Value => 42; }",
            "workspace agent refuses to overwrite an edited file");
    }
    try
    {
        AgentWorkspaceService.CreateFile(workspace, Path.Combine("..", "outside.cs"), "blocked");
        throw new InvalidOperationException("FAIL: workspace traversal must be rejected");
    }
    catch (ArgumentException)
    {
        Check(!File.Exists(Path.Combine(tempDirectory, "outside.cs")),
            "workspace agent blocks paths that escape the selected folder");
    }
    try
    {
        AgentWorkspaceService.CreateFile(workspace, "payload.exe", "blocked");
        throw new InvalidOperationException("FAIL: executable creation must be rejected");
    }
    catch (ArgumentException)
    {
        Check(!File.Exists(Path.Combine(workspace, "payload.exe")),
            "workspace agent refuses executable file extensions");
    }

    var externalWorkspaceTarget = Path.Combine(tempDirectory, "external-workspace-target");
    Directory.CreateDirectory(externalWorkspaceTarget);
    var workspaceLink = Path.Combine(workspace, "linked-outside");
    var directoryLinkCreated = false;
    try
    {
        Directory.CreateSymbolicLink(workspaceLink, externalWorkspaceTarget);
        directoryLinkCreated = true;
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or PlatformNotSupportedException or IOException)
    {
        Check(true, "workspace link-escape test skipped because the host does not permit directory symbolic links");
    }
    if (directoryLinkCreated)
    {
        try
        {
            AgentWorkspaceService.CreateFile(workspace, Path.Combine("linked-outside", "escaped.cs"), "class Escaped {}");
            throw new InvalidOperationException("FAIL: workspace creation must not follow a directory link");
        }
        catch (ArgumentException)
        {
            Check(!File.Exists(Path.Combine(externalWorkspaceTarget, "escaped.cs")),
                "workspace agent rejects linked parent directories before creating files outside the workspace");
        }
    }

    var backupLinkWorkspace = Path.Combine(tempDirectory, "backup-link-workspace");
    var externalBackupTarget = Path.Combine(tempDirectory, "external-backup-target");
    Directory.CreateDirectory(backupLinkWorkspace);
    Directory.CreateDirectory(externalBackupTarget);
    var backupLinkSource = Path.Combine(backupLinkWorkspace, "Sample.cs");
    await File.WriteAllTextAsync(backupLinkSource, "class Original {}");
    var backupLinkCreated = false;
    try
    {
        Directory.CreateSymbolicLink(Path.Combine(backupLinkWorkspace, ".shadow-backups"), externalBackupTarget);
        backupLinkCreated = true;
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or PlatformNotSupportedException or IOException)
    {
        Check(true, "workspace backup-link test skipped because the host does not permit directory symbolic links");
    }
    if (backupLinkCreated)
    {
        try
        {
            AgentWorkspaceService.ReplaceFile(backupLinkWorkspace, "Sample.cs", "class Original {}", "class Edited {}");
            throw new InvalidOperationException("FAIL: workspace edit must not create backups through a linked directory");
        }
        catch (ArgumentException)
        {
            Check(await File.ReadAllTextAsync(backupLinkSource) == "class Original {}" &&
                  Directory.GetFileSystemEntries(externalBackupTarget).Length == 0,
                "workspace edit rejects linked backup folders before creating external backup files");
        }
    }

    Check(!ToolchainDiscovery.IsToolPresent("node", [tempDirectory]),
        "toolchain discovery reports a missing executable without running commands");
    var fakeToolDirectory = Path.Combine(tempDirectory, "fake-tools");
    Directory.CreateDirectory(fakeToolDirectory);
    await File.WriteAllTextAsync(Path.Combine(fakeToolDirectory, OperatingSystem.IsWindows() ? "node.exe" : "node"), "not executed");
    Check(ToolchainDiscovery.IsToolPresent("node", [fakeToolDirectory]),
        "toolchain discovery detects an executable by file presence only");
    var fakeProgramFiles = Path.Combine(tempDirectory, "Program Files");
    var unityEditor = Path.Combine(fakeProgramFiles, "Unity", "Hub", "Editor", "6000.0.1", "Editor");
    Directory.CreateDirectory(unityEditor);
    await File.WriteAllTextAsync(Path.Combine(unityEditor, "Unity.exe"), "test editor");
    var discoveredUnity = ToolchainDiscovery.FindKnownInstallation("unity", fakeProgramFiles, tempDirectory);
    Check(discoveredUnity is not null && discoveredUnity.EndsWith(Path.Combine("Editor", "Unity.exe"), StringComparison.OrdinalIgnoreCase),
        "toolchain discovery locates Unity Hub editor installs outside PATH");
    var unrealEditor = Path.Combine(fakeProgramFiles, "Epic Games", "UE_5.6", "Engine", "Binaries", "Win64");
    Directory.CreateDirectory(unrealEditor);
    await File.WriteAllTextAsync(Path.Combine(unrealEditor, "UnrealEditor.exe"), "test editor");
    var discoveredUnreal = ToolchainDiscovery.FindKnownInstallation("unreal", fakeProgramFiles, tempDirectory);
    Check(discoveredUnreal is not null && discoveredUnreal.EndsWith("UnrealEditor.exe", StringComparison.OrdinalIgnoreCase),
        "toolchain discovery locates Unreal Engine installs outside PATH");
    var unityProject = Path.Combine(workspace, "unity-project");
    Directory.CreateDirectory(Path.Combine(unityProject, "Assets"));
    Directory.CreateDirectory(Path.Combine(unityProject, "ProjectSettings"));
    await File.WriteAllTextAsync(Path.Combine(unityProject, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.0.1");
    var fakeUnityExe = Path.Combine(fakeToolDirectory, "Unity.exe");
    await File.WriteAllTextAsync(fakeUnityExe, "test unity executable");
    var unityPlan = ProjectBuildAdapters.CreatePlan("unity", "build", unityProject, fakeUnityExe);
    Check(unityPlan.Executable == Path.GetFullPath(fakeUnityExe) &&
          unityPlan.Arguments.Contains("-buildWindows64Player") &&
          unityPlan.Arguments.Contains(Path.Combine(unityProject, "Build", "Windows", "SHADOW-Game.exe")),
        "Unity adapter creates a fixed Windows x64 player build plan inside the project");
    var unityOutput = Path.Combine(unityProject, "Build", "Windows");
    Directory.CreateDirectory(unityOutput);
    await File.WriteAllBytesAsync(Path.Combine(unityOutput, "SHADOW-Game.exe"), [1, 2, 3]);
    Check(ProjectArtifactDiscovery.Discover(workspace, "unity-project", "unity")
            .Any(path => path.EndsWith("SHADOW-Game.exe", StringComparison.OrdinalIgnoreCase)),
        "Unity artifact discovery finds the packaged Windows player");

    var unrealProject = Path.Combine(workspace, "unreal-project");
    Directory.CreateDirectory(unrealProject);
    await File.WriteAllTextAsync(Path.Combine(unrealProject, "SampleGame.uproject"), "{}");
    var fakeRunUat = Path.Combine(fakeToolDirectory, "RunUAT.bat");
    await File.WriteAllTextAsync(fakeRunUat, "@echo off");
    var unrealPlan = ProjectBuildAdapters.CreatePlan("unreal", "build", unrealProject, fakeRunUat);
    var unrealCommand = string.Join(" ", unrealPlan.Arguments);
    Check(unrealPlan.Executable == "cmd.exe" && unrealCommand.Contains("-platform=Win64", StringComparison.Ordinal) &&
          unrealCommand.Contains("-build -cook -stage -pak -archive", StringComparison.Ordinal) &&
          unrealCommand.Contains(Path.Combine(unrealProject, "Build", "Packaged", "Windows"), StringComparison.Ordinal),
        "Unreal adapter creates a fixed Windows x64 BuildCookRun package plan");
    var unrealOutput = Path.Combine(unrealProject, "Build", "Packaged", "Windows");
    Directory.CreateDirectory(unrealOutput);
    await File.WriteAllBytesAsync(Path.Combine(unrealOutput, "SampleGame.exe"), [1, 2, 3]);
    Check(ProjectArtifactDiscovery.Discover(workspace, "unreal-project", "unreal")
            .Any(path => path.EndsWith("SampleGame.exe", StringComparison.OrdinalIgnoreCase)),
        "Unreal artifact discovery finds files in the packaged Windows output folder");
    try
    {
        ProjectBuildAdapters.CreatePlan("unity", "test", unityProject, fakeUnityExe);
        throw new InvalidOperationException("FAIL: Unity test command must not be advertised as implemented");
    }
    catch (ArgumentException)
    {
        Check(true, "Unity adapter rejects unsupported automated test execution");
    }
    try
    {
        ProjectBuildAdapters.CreatePlan("unreal", "test", unrealProject, fakeRunUat);
        throw new InvalidOperationException("FAIL: Unreal test command must not be advertised as implemented");
    }
    catch (ArgumentException)
    {
        Check(true, "Unreal adapter rejects unsupported automated test execution");
    }
    var androidAdb = Path.Combine(tempDirectory, "Android", "Sdk", "platform-tools");
    Directory.CreateDirectory(androidAdb);
    await File.WriteAllTextAsync(Path.Combine(androidAdb, "adb.exe"), "test adb");
    var discoveredAdb = ToolchainDiscovery.FindKnownInstallation("adb", fakeProgramFiles, tempDirectory);
    Check(discoveredAdb is not null && discoveredAdb.EndsWith("adb.exe", StringComparison.OrdinalIgnoreCase),
        "toolchain discovery locates the default per-user Android SDK path");
    try
    {
        ToolchainDiscovery.IsToolPresent("unknown-tool", [fakeToolDirectory]);
        throw new InvalidOperationException("FAIL: unknown tool identifiers must be rejected");
    }
    catch (ArgumentException)
    {
        Check(true, "toolchain discovery rejects unknown tool identifiers");
    }

    Check(UniversalProjectCatalog.Analyze("Build an Android APK using Kotlin").Contains("Android native application", StringComparison.Ordinal),
        "universal project catalog identifies native Android projects");
    Check(UniversalProjectCatalog.Analyze("Create a Flutter mobile app for Android and iOS").Contains("Cross-platform mobile application", StringComparison.Ordinal),
        "universal project catalog identifies cross-platform mobile projects");
    Check(UniversalProjectCatalog.Analyze("Build a Swift iPhone app").Contains("Apple iOS application", StringComparison.Ordinal),
        "universal project catalog identifies native iOS projects");

    var ideDirectory = Path.Combine(tempDirectory, "fake-vscode");
    Directory.CreateDirectory(ideDirectory);
    await File.WriteAllTextAsync(Path.Combine(ideDirectory, "Code.exe"), "fake executable");
    var foundIde = IdeIntegrationService.FindExecutable("vs-code", [ideDirectory]);
    Check(foundIde is not null && foundIde.EndsWith("Code.exe", StringComparison.OrdinalIgnoreCase),
        "IDE discovery resolves an allow-listed VS Code executable");
    Check(IdeIntegrationService.ValidateProjectTarget(tempDirectory, ".") == Path.GetFullPath(tempDirectory),
        "IDE integration accepts an existing project folder inside the workspace");
    try
    {
        IdeIntegrationService.ValidateProjectTarget(tempDirectory, "..");
        throw new InvalidOperationException("FAIL: IDE target traversal must be rejected");
    }
    catch (ArgumentException)
    {
        Check(true, "IDE integration rejects project paths outside the workspace");
    }
    try
    {
        IdeIntegrationService.FindExecutable("unknown-ide", [ideDirectory]);
        throw new InvalidOperationException("FAIL: unsupported IDE identifiers must be rejected");
    }
    catch (ArgumentException)
    {
        Check(true, "IDE discovery rejects unknown IDE identifiers");
    }

    var iosHandoff = IosBuildHandoff.CreateMarkdown(tempDirectory, false, false);
    Check(iosHandoff.Contains("A supported Mac with a compatible macOS release", StringComparison.Ordinal) &&
          iosHandoff.Contains("xcodebuild -list", StringComparison.Ordinal) &&
          iosHandoff.Contains("archive", StringComparison.Ordinal) &&
          iosHandoff.Contains("does not install Xcode", StringComparison.Ordinal),
        "iOS handoff documents Xcode inspection, build, archive, signing prerequisites, and honest limitations");
    Check(UniversalProjectCatalog.Analyze("Create a React website").Contains("Website / web application", StringComparison.Ordinal),
        "universal project catalog identifies web projects");
    Check(UniversalProjectCatalog.Analyze("Create a Unity 3D game").Contains("Unity game", StringComparison.Ordinal),
        "universal project catalog identifies Unity game projects");
    Check(UniversalProjectCatalog.Analyze("Build a REST API backend").Contains("Backend service / API", StringComparison.Ordinal),
        "universal project catalog identifies backend API projects");
    Check(UniversalProjectCatalog.Analyze("Create a Python machine learning chatbot").Contains("AI / data application", StringComparison.Ordinal),
        "universal project catalog identifies AI and data projects");
    Check(UniversalProjectCatalog.Analyze("make something cool").Contains("not confidently classified", StringComparison.Ordinal),
        "universal project catalog does not guess when the request is vague");
    try
    {
        UniversalProjectCatalog.Analyze(new string('x', 4001));
        throw new InvalidOperationException("FAIL: oversized project requests must be rejected");
    }
    catch (ArgumentException)
    {
        Check(true, "universal project catalog bounds untrusted request size");
    }

    using var cancelledToolRequest = new CancellationTokenSource();
    cancelledToolRequest.Cancel();
    var cancellableAgent = new AgentToolEngine((_, _) => true, cancelledToolRequest.Token);
    try
    {
        cancellableAgent.Execute("search_files", System.Text.Json.JsonSerializer.Serialize(new
        {
            folder = tempDirectory,
            name_filter = "sample"
        }));
        throw new InvalidOperationException("FAIL: cancelled agent requests must stop file-search tools");
    }
    catch (OperationCanceledException)
    {
        Check(true, "agent tool cancellation reaches long-running file-search operations");
    }

    using var cancelledBrowserRequest = new CancellationTokenSource();
    cancelledBrowserRequest.Cancel();
    await CheckThrowsAsync<OperationCanceledException>(
        () => BrowserAutomationService.Shared.ReadPageTextAsync(cancelledBrowserRequest.Token),
        "browser automation honors cancellation before waiting for its active-session gate");

    Check(SpeechLanguageSupport.IsRecognizerAvailable("ur-PK", ["en-US", "ur-PK"]) &&
          !SpeechLanguageSupport.IsRecognizerAvailable("ur-PK", ["en-US", "hi-IN"]),
        "speech input availability requires an exact culture match and never treats Hindi as Urdu");
    Check(SpeechLanguageSupport.IsVoiceAvailable("ur-PK", ["en-US", "ur-PK"]) &&
          !SpeechLanguageSupport.IsVoiceAvailable("ur-PK", ["en-US"]),
        "speech output availability requires an installed voice for the requested culture");
    Check(SpeechLanguageSupport.ResolveVoiceCulture("auto", "السلام علیکم") == "ur-PK" &&
          SpeechLanguageSupport.ResolveVoiceCulture("auto", "Hello SHADOW") == "en-US" &&
          SpeechLanguageSupport.ResolveVoiceCulture("ur-PK", "Hello") == "ur-PK",
        "automatic speech voice selection follows Urdu script or English text while respecting explicit language choice");

    var guardStatePath = Path.Combine(tempDirectory, "coding-repair-guards.json");
    var conversationGuardStore = new CodingAgentRetryGuardStore(guardStatePath);
    var conversationGuardA = conversationGuardStore.GetOrCreate("conversation-a");
    Check(ReferenceEquals(conversationGuardA, conversationGuardStore.GetOrCreate("conversation-a")),
        "coding repair guard is reused across messages in the same conversation");
    Check(!ReferenceEquals(conversationGuardA, conversationGuardStore.GetOrCreate("conversation-b")),
        "separate conversations receive independent coding repair guards");
    Check(conversationGuardA.TryCreateProposal("first message proposal", out var conversationProposal) &&
          conversationGuardA.Approve(conversationProposal!.Id) &&
          conversationGuardA.TryConsumeApproval(conversationProposal.Id),
        "first message can consume its conversation-scoped repair approval");
    conversationGuardA.CompleteVerification(false);
    var restartedGuardStore = new CodingAgentRetryGuardStore(guardStatePath);
    var laterMessageGuard = restartedGuardStore.GetOrCreate("conversation-a");
    Check(laterMessageGuard.ProposalCount == 1 &&
          laterMessageGuard.TryCreateProposal("later message retry", out var laterProposal) &&
          laterProposal!.Attempt == 2,
        "conversation repair attempt count survives an application restart");

    var interruptedGuard = restartedGuardStore.GetOrCreate("conversation-interrupted");
    Check(interruptedGuard.TryCreateProposal("interrupted repair", out var interruptedProposal) &&
          interruptedGuard.Approve(interruptedProposal!.Id) &&
          interruptedGuard.TryConsumeApproval(interruptedProposal.Id),
        "repair enters its approved verification phase before simulated restart");
    var afterInterruptedRestart = new CodingAgentRetryGuardStore(guardStatePath).GetOrCreate("conversation-interrupted");
    Check(afterInterruptedRestart.IsFinished &&
          !afterInterruptedRestart.TryCreateProposal("unsafe automatic retry", out _),
        "an app restart during repair verification restores the conversation in a fail-closed state");

    Check(restartedGuardStore.Remove("conversation-a") &&
          !restartedGuardStore.GetOrCreate("conversation-a").IsFinished &&
          restartedGuardStore.Remove("conversation-interrupted"),
        "deleting a conversation clears its persisted repair guard state");

    Check(LanguagePolicy.BuildSystemInstruction("ur-PK").Contains("Urdu script", StringComparison.Ordinal) &&
          LanguagePolicy.BuildSystemInstruction("ur-PK").Contains("Roman Urdu", StringComparison.Ordinal) &&
          LanguagePolicy.BuildSystemInstruction("ur-PK").Contains("Devanagari", StringComparison.Ordinal),
        "SHADOW language policy prioritizes Pakistani Urdu script and understands Roman Urdu without Hindi-script fallback");
    Check(LanguagePolicy.BuildSystemInstruction("en-US").Contains("English", StringComparison.Ordinal),
        "SHADOW language policy supports an explicitly selected English response language");
    Check(LanguagePolicy.BuildSystemInstruction("auto").Contains("match the user's language", StringComparison.Ordinal),
        "SHADOW language policy supports automatic response-language matching");

    var agentTools = new AgentToolEngine((_, _) => false);
    var availableTools = agentTools.GetTools();
    var safeCancellationTools = new[]
    {
        "analyze_project_request", "search_learned_skills", "search_course_lessons",
        "search_course_progress", "search_skill_practice", "list_skill_versions",
        "inspect_build_diagnostic_source", "analyze_build_diagnostics"
    };
    Check(safeCancellationTools.All(tool =>
              AgentToolEngine.IsSafeReadOnlyCancellationTool("research", tool)) &&
          new[] { "discover_toolchains", "browser_navigate", "browser_read_page", "browser_list_tabs",
              "create_workspace_file", "apply_workspace_edit", "apply_fix_and_verify",
              "run_dotnet_build", "open_browser", "launch_app" }
              .All(tool => !AgentToolEngine.IsSafeReadOnlyCancellationTool("research", tool)) &&
          new[] { "programmer", "computer", "files", "testing" }
              .All(role => safeCancellationTools.All(tool =>
                  !AgentToolEngine.IsSafeReadOnlyCancellationTool(role, tool))),
        "individual cancellation allow-list includes only the exact read-only Research tools and denies browser, write, and other specialist roles");

    var progressTask = new AgentTask(
        "progress-smoke-task", "research", "Progress correlation smoke test",
        AgentTaskStatus.Running, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    AgentTaskProgressEventArgs? observedProgress = null;
    EventHandler<AgentTaskProgressEventArgs> progressHandler = (_, args) => observedProgress = args;
    AgentCoordinator.TaskProgressChanged += progressHandler;
    try
    {
        AgentCoordinator.ReportProgress(progressTask, new string('x', 200));
        AgentCoordinator.ReportProgress(progressTask, "   ");
    }
    finally
    {
        AgentCoordinator.TaskProgressChanged -= progressHandler;
    }
    Check(observedProgress is not null &&
          observedProgress.TaskId == progressTask.Id &&
          observedProgress.Message.Length == 120,
        "live progress notices preserve task correlation, enforce a bounded message, and ignore blank updates");
    Check(availableTools.Any(tool => tool.Name == "inspect_build_diagnostic_source" &&
          tool.Description.Contains("MSVC", StringComparison.Ordinal)),
        "agent tool registry advertises MSVC diagnostic inspection support");
    Check(!agentTools.Execute("apply_workspace_edit", System.Text.Json.JsonSerializer.Serialize(new { workspace = tempDirectory, relative_path = "sample.cs", expected_content = "old", replacement_content = "new" })).IsSuccess,
        "workspace edits require explicit user approval");

    var fixWorkflowOutside = Path.Combine(tempDirectory, "fix-workflow-outside.cs");
    await File.WriteAllTextAsync(fixWorkflowOutside, "keep outside unchanged");
    var fixWorkflowDenied = agentTools.Execute("apply_fix_and_verify", System.Text.Json.JsonSerializer.Serialize(new
    {
        workspace,
        relative_path = "../fix-workflow-outside.cs",
        expected_content = "keep outside unchanged",
        replacement_content = "modified",
        project_path = "node-project",
        adapter = "node"
    }));
    Check(!fixWorkflowDenied.IsSuccess && await File.ReadAllTextAsync(fixWorkflowOutside) == "keep outside unchanged",
        "fix-and-verify rejects source paths outside the workspace before editing");

    var siblingDirectory = Path.Combine(workspace, "shared");
    Directory.CreateDirectory(siblingDirectory);
    var siblingSource = Path.Combine(siblingDirectory, "Shared.cs");
    await File.WriteAllTextAsync(siblingSource, "class Shared { }");
    var siblingFix = agentTools.Execute("apply_fix_and_verify", System.Text.Json.JsonSerializer.Serialize(new
    {
        workspace,
        relative_path = Path.Combine("shared", "Shared.cs"),
        expected_content = "class Shared { }",
        replacement_content = "class Shared { int Value => 1; }",
        project_path = "node-project",
        adapter = "node"
    }));
    Check(!siblingFix.IsSuccess &&
          siblingFix.Message.Contains("inside the selected project", StringComparison.OrdinalIgnoreCase) &&
          await File.ReadAllTextAsync(siblingSource) == "class Shared { }",
        "fix-and-verify rejects edits to a sibling workspace project before approval or file changes");

    var fixWorkflowSource = Path.Combine(workspace, "src", "Sample.cs");
    var fixWorkflowCurrent = await File.ReadAllTextAsync(fixWorkflowSource);
    var failedFixReview = agentTools.Execute("review_failed_fix", System.Text.Json.JsonSerializer.Serialize(new
    {
        workspace,
        output = "src/Sample.cs(1,1): error CS0103: The name 'missingValue' does not exist in the current context",
        previous_change_summary = "Renamed the variable in the previous reviewed edit."
    }));
    Check(failedFixReview.IsSuccess &&
          failedFixReview.Message.Contains("Read-only failed-fix review") &&
          failedFixReview.Message.Contains("CS0103") &&
          failedFixReview.Message.Contains("Do not apply it automatically") &&
          await File.ReadAllTextAsync(fixWorkflowSource) == fixWorkflowCurrent,
        "failed-fix review returns fresh diagnostics and next-step guidance without changing source files");
    var backupDirectory = Path.Combine(workspace, ".shadow-backups");
    var backupsBeforeDeniedFix = Directory.Exists(backupDirectory)
        ? Directory.GetFiles(backupDirectory, "*.bak").Length : 0;
    var deniedFix = agentTools.Execute("apply_fix_and_verify", System.Text.Json.JsonSerializer.Serialize(new
    {
        workspace,
        relative_path = Path.Combine("src", "Sample.cs"),
        expected_content = fixWorkflowCurrent,
        replacement_content = "class Sample { int Value => 43; }",
        project_path = "node-project",
        adapter = "node"
    }));
    var backupsAfterDeniedFix = Directory.Exists(backupDirectory)
        ? Directory.GetFiles(backupDirectory, "*.bak").Length : 0;
    Check(!deniedFix.IsSuccess &&
          await File.ReadAllTextAsync(fixWorkflowSource) == fixWorkflowCurrent &&
          backupsAfterDeniedFix == backupsBeforeDeniedFix,
        "fix-and-verify denial leaves the source unchanged and creates no backup");

    Check(availableTools.Any(tool => tool.Name == "review_failed_fix" &&
          tool.Description.Contains("Read-only", StringComparison.OrdinalIgnoreCase)),
        "agent tool registry exposes read-only review for a failed fix attempt");
    Check(availableTools.Any(tool => tool.Name == "open_project_in_ide") &&
          availableTools.Any(tool => tool.Name == "create_ios_build_handoff") &&
          availableTools.Any(tool => tool.Name == "discover_toolchains") &&
          availableTools.Any(tool => tool.Name == "analyze_project_request") &&
          availableTools.Any(tool => tool.Name == "open_browser") &&
          availableTools.Any(tool => tool.Name == "launch_app") &&
          availableTools.Any(tool => tool.Name == "search_files") &&
          availableTools.Any(tool => tool.Name == "read_text_file") &&
          availableTools.Any(tool => tool.Name == "apply_workspace_edit") &&
          availableTools.Any(tool => tool.Name == "apply_fix_and_verify") &&
          availableTools.Any(tool => tool.Name == "create_workspace_file") &&
          availableTools.Any(tool => tool.Name == "run_dotnet_build") &&
          availableTools.Any(tool => tool.Name == "run_project_build") &&
          availableTools.Any(tool => tool.Name == "browser_navigate") &&
          availableTools.Any(tool => tool.Name == "browser_read_page") &&
          availableTools.Any(tool => tool.Name == "browser_click") &&
          availableTools.Any(tool => tool.Name == "browser_fill") &&
          availableTools.Any(tool => tool.Name == "browser_new_tab") &&
          availableTools.Any(tool => tool.Name == "browser_list_tabs") &&
          availableTools.Any(tool => tool.Name == "browser_switch_tab") &&
          availableTools.Any(tool => tool.Name == "browser_close_tab") &&
          availableTools.Any(tool => tool.Name == "browser_session_status") &&
          availableTools.Any(tool => tool.Name == "browser_end_session") &&
          availableTools.Any(tool => tool.Name == "browser_save_session") &&
          availableTools.Any(tool => tool.Name == "browser_restore_session") &&
          availableTools.Any(tool => tool.Name == "browser_delete_saved_session") &&
          availableTools.Any(tool => tool.Name == "browser_saved_session_status") &&
          availableTools.Any(tool => tool.Name == "browser_workflow"),
        "agent tool registry exposes app, file, workspace build, and browser automation tools");
    Check(agentTools.Execute("discover_toolchains", """{"profile_id":"web-app"}""").IsSuccess,
        "AI tool registry exposes read-only toolchain discovery");
    try
    {
        ProjectBuildAdapters.GetRequiredTools("not-an-adapter", "build");
        throw new InvalidOperationException("FAIL: unknown build adapters must be rejected by preflight");
    }
    catch (ArgumentException)
    {
        Check(true, "build preflight rejects unsupported adapter identifiers");
    }
    Check(ProjectBuildAdapters.GetRequiredTools("flutter", "test").SequenceEqual(["flutter"]),
        "Flutter test preflight does not require Android SDK or Java");
    Check(ProjectBuildAdapters.GetRequiredTools("flutter", "build").SequenceEqual(["flutter", "java"]),
        "Flutter APK build preflight requires Flutter and Java");
    Check(ProjectBuildAdapters.GetRequiredTools("android-native", "test").SequenceEqual(["java"]),
        "Native Android unit-test preflight does not require an attached device or adb");
    Check(ProjectBuildAdapters.GetRequiredTools("android-native", "build").SequenceEqual(["java"]),
        "Native Android debug build preflight checks Java and the project wrapper");
    Check(ProjectBuildAdapters.GetRequiredTools("python", "test").SequenceEqual(["python"]),
        "Python test preflight checks only the Python runtime");
    try
    {
        ToolchainDiscovery.FindToolExecutable("not-a-tool");
        throw new InvalidOperationException("FAIL: unknown toolchain identifiers must be rejected");
    }
    catch (ArgumentException)
    {
        Check(true, "toolchain executable lookup rejects unsupported tool identifiers");
    }
    Check(!agentTools.Execute("discover_toolchains", """{"profile_id":"not-a-profile"}""").IsSuccess,
        "toolchain discovery rejects unsupported project profiles");
    Check(!agentTools.Execute("open_project_in_ide", System.Text.Json.JsonSerializer.Serialize(new { workspace = tempDirectory, project_path = ".", ide = "vs-code" })).IsSuccess,
        "opening projects in an IDE requires explicit user approval");
    Check(!agentTools.Execute("create_ios_build_handoff", System.Text.Json.JsonSerializer.Serialize(new { workspace = tempDirectory, project_path = "." })).IsSuccess,
        "iOS handoff file creation requires explicit user approval");
    Check(agentTools.Execute("analyze_project_request", """{"request":"Build an Android app in Kotlin"}""").Message.Contains("Android native application", StringComparison.Ordinal),
        "AI tool registry exposes universal project analysis");
    Check(!agentTools.Execute("analyze_project_request", """{"request":""}""").IsSuccess,
        "universal project analysis rejects an empty request");
    Check(!agentTools.Execute("run_project_build", System.Text.Json.JsonSerializer.Serialize(new { workspace, project_path = "node-project", adapter = "node", command = "build" })).IsSuccess,
        "multi-language project builds require explicit user approval");
    Check(!agentTools.Execute("unknown_tool", "{}").IsSuccess,
        "agent rejects tools that are not registered");
    Check(!agentTools.Execute("launch_app", "{invalid-json").IsSuccess,
        "agent rejects malformed tool arguments");
    Check(!agentTools.Execute("launch_app", """{"app":"powershell.exe"}""").IsSuccess,
        "agent rejects an application outside the explicit allow-list");
    Check(!agentTools.Execute("search_files", """{"folder":"Z:\\missing","name_filter":"x"}""").IsSuccess,
        "agent refuses file searches against missing folders");
    Check(BrowserAutomationService.GetSupportedBrowsers().Contains("chrome") &&
          BrowserAutomationService.GetSupportedBrowsers().Contains("firefox") &&
          BrowserAutomationService.GetSupportedBrowsers().Contains("edge") &&
          BrowserAutomationService.GetSupportedBrowsers().Contains("brave"),
        "browser automation supports Chrome, Edge, Firefox, Chromium-family browsers, and WebKit");
    await CheckThrowsAsync<ArgumentException>(
        () => BrowserAutomationService.ValidatePublicWebAsync("http://127.0.0.1"),
        "browser request policy blocks loopback HTTP destinations");
    using var cancelledBrowserValidation = new CancellationTokenSource();
    cancelledBrowserValidation.Cancel();
    await CheckThrowsAsync<OperationCanceledException>(
        () => BrowserAutomationService.ValidatePublicWebAsync("https://example.com", cancelledBrowserValidation.Token),
        "browser DNS validation respects cancellation before resolving a hostname");
    await CheckThrowsAsync<OperationCanceledException>(
        () => BrowserAutomationService.Shared.NewTabAsync("https://cancelled.invalid", cancelledBrowserValidation.Token),
        "opening a URL in a new browser tab respects cancellation before DNS resolution");
    var blockedAddresses = new[]
    {
        "0.0.0.0", "10.0.0.1", "100.64.0.1", "127.0.0.1", "169.254.1.1",
        "172.16.0.1", "192.0.0.1", "192.0.2.1", "192.88.99.1", "192.168.1.1",
        "198.18.0.1", "198.19.0.1", "198.51.100.1", "203.0.113.1", "224.0.0.1",
        "240.0.0.1", "::", "::1", "fc00::1", "fe80::1", "ff02::1",
        "2001:db8::1", "2001:2::1", "2001:0::1", "2001:1::1",
        "2002::1", "3fff:0:1::1", "::ffff:127.0.0.1",
        "::ffff:10.0.0.1", "::ffff:192.168.1.1"
    };
    foreach (var value in blockedAddresses)
        Check(BrowserAutomationService.IsNonPublic(IPAddress.Parse(value)),
            $"browser destination policy blocks reserved address {value}");
    var allowedAddresses = new[] { "1.1.1.1", "8.8.8.8", "93.184.216.34", "2606:4700:4700::1111" };
    foreach (var value in allowedAddresses)
        Check(!BrowserAutomationService.IsNonPublic(IPAddress.Parse(value)),
            $"browser destination policy allows public address {value}");
    await CheckThrowsAsync<ArgumentException>(
        () => BrowserAutomationService.ValidatePublicWebAsync("http://[::ffff:127.0.0.1]"),
        "browser request policy blocks IPv4-mapped IPv6 loopback destinations");
    Check(!agentTools.Execute("browser_navigate", """{"url":"http://127.0.0.1"}""").IsSuccess,
        "browser navigation still requires explicit approval for HTTP destinations");
    Check(!agentTools.Execute("browser_navigate", """{"url":"https://example.com"}""").IsSuccess,
        "browser navigation cannot run without explicit user approval");
    Check(!agentTools.Execute("browser_click", """{"selector":"#submit"}""").IsSuccess,
        "browser clicks cannot run without explicit user approval");
    Check(!agentTools.Execute("browser_fill", """{"selector":"#email","value":"user@example.com"}""").IsSuccess,
        "browser form filling cannot run without explicit user approval");
    Check(!agentTools.Execute("browser_new_tab", """{}""").IsSuccess,
        "opening a browser tab cannot run without explicit user approval");
    Check(!agentTools.Execute("browser_switch_tab", """{"index":1}""").IsSuccess,
        "switching browser tabs cannot run without explicit user approval");
    Check(!agentTools.Execute("browser_close_tab", """{"index":1}""").IsSuccess,
        "closing browser tabs cannot run without explicit user approval");
    Check(!agentTools.Execute("browser_end_session", """{}""").IsSuccess,
        "ending a browser session cannot run without explicit user approval");
    Check(!agentTools.Execute("browser_save_session", """{}""").IsSuccess,
        "saving sensitive browser cookies requires explicit approval");
    Check(!agentTools.Execute("browser_restore_session", """{"browser":"chrome"}""").IsSuccess,
        "restoring saved browser cookies requires explicit approval");
    Check(!agentTools.Execute("browser_delete_saved_session", """{"browser":"chrome"}""").IsSuccess,
        "deleting saved browser sessions requires explicit approval");
    Check(!agentTools.Execute("browser_workflow", """{"steps":[{"action":"navigate","url":"https://example.com"},{"action":"read"}]}""").IsSuccess,
        "browser workflow stops when its first action is not approved");
    Check(!agentTools.Execute("browser_workflow", """{"steps":[]}""").IsSuccess,
        "browser workflow rejects an empty sequence");
    Check(!agentTools.Execute("browser_workflow", """{"steps":[{"action":"submit"}]}""").IsSuccess,
        "browser workflow rejects unsupported actions");
    Check(!agentTools.Execute("browser_workflow", """{"steps":[{"action":"wait_for","selector":"#result"}]}""").IsSuccess,
        "browser workflow requires approval before waiting for page state");
    var browserApprovalAttempts = 0;
    var deniedBrowserWorkflow = new AgentToolEngine((_, _) => { browserApprovalAttempts++; return false; },
        auditPath: Path.Combine(Path.GetTempPath(), "SHADOW-browser-denial-" + Guid.NewGuid().ToString("N"), "audit.log"));
    var deniedBrowserStep = deniedBrowserWorkflow.Execute("browser_workflow",
        """{"steps":[{"action":"wait_for","selector":"#result"}]}""");
    Check(!deniedBrowserStep.IsSuccess && browserApprovalAttempts == 1,
        "browser workflow does not repeat a step after the user denies its approval");
    var resumedWorkflow = agentTools.Execute("browser_workflow", """{"start_at":2,"steps":[{"action":"navigate","url":"https://example.com"},{"action":"read"}]}""");
    Check(!resumedWorkflow.IsSuccess && resumedWorkflow.Message.Contains("Step 1: skipped by explicit resume request", StringComparison.Ordinal),
        "workflow recovery skips completed steps when explicitly resumed from a checkpoint");
    Check(!agentTools.Execute("browser_workflow", """{"start_at":2,"steps":[{"action":"read"}]}""").IsSuccess,
        "workflow recovery rejects a checkpoint outside the submitted sequence");
    var protectedSession = BrowserSessionVault.Protect("""{"cookies":[{"name":"session","value":"test-secret"}],"origins":[]}""");
    Check(!System.Text.Encoding.UTF8.GetString(protectedSession).Contains("test-secret", StringComparison.Ordinal),
        "DPAPI-encrypted browser session bytes do not expose plaintext cookie values");
    Check(BrowserSessionVault.Unprotect(protectedSession).Contains("test-secret", StringComparison.Ordinal),
        "DPAPI browser session data round-trips for the current Windows user");
    System.Security.Cryptography.CryptographicOperations.ZeroMemory(protectedSession);
    var sessionStatus = await BrowserAutomationService.Shared.GetSessionStatusAsync();
    Check(sessionStatus.Contains("No SHADOW browser session is active", StringComparison.Ordinal),
        "browser session status reports an inactive session safely");
    var endedSession = await BrowserAutomationService.Shared.EndSessionAsync();
    Check(endedSession.Contains("no active SHADOW browser session", StringComparison.OrdinalIgnoreCase),
        "ending an inactive browser session is safe and idempotent");
    await CheckThrowsAsync<ArgumentOutOfRangeException>(
        () => BrowserAutomationService.Shared.SwitchTabAsync(1),
        "browser service rejects switching to a tab when no tab exists");
    await CheckThrowsAsync<ArgumentOutOfRangeException>(
        () => BrowserAutomationService.Shared.CloseTabAsync(1),
        "browser service rejects closing a tab when no tab exists");
    Check(!agentTools.Execute("read_text_file", """{"path":"C:\\Windows\\System32\\cmd.exe"}""").IsSuccess,
        "agent refuses executable files when asked to read text");

    Check(!ComputerControlPolicy.TryResolveExecutable("powershell.exe", out _, out _),
        "unapproved executable is rejected");
    Check(!ComputerControlPolicy.TryResolveExecutable(@"..\
otepad.exe", out _, out _),
        "path traversal is rejected");
    Check(ComputerControlPolicy.TryResolveExecutable("notepad.exe", out var name, out var path),
        "allow-listed Notepad resolves from Windows system directory");
    Check(name == "Notepad" &&
          string.Equals(Path.GetDirectoryName(path), Environment.GetFolderPath(Environment.SpecialFolder.System),
              StringComparison.OrdinalIgnoreCase),
        "resolved app path is confined to Windows system directory");
}
finally
{
    SqliteConnection.ClearAllPools();
    if (Directory.Exists(tempDirectory))
        Directory.Delete(tempDirectory, recursive: true);
}

// Coding-agent repair guard: proposals are bounded, approval is scoped and one-shot.
var retryGuard = new CodingAgentRetryGuard();
Check(!retryGuard.TryCreateProposal("", out _), "coding repair guard refuses empty diagnostics");
var deniedGuard = new CodingAgentRetryGuard();
Check(deniedGuard.TryCreateProposal("user-review proposal", out var deniedProposal),
    "repair guard creates a proposal for user review");
Check(deniedGuard.CancelPendingProposal(deniedProposal!.Id),
    "denied proposal can be cancelled without consuming a repair attempt");
Check(deniedGuard.ProposalCount == 0 &&
      deniedGuard.TryCreateProposal("replacement reviewed proposal", out var replacementProposal) &&
      replacementProposal!.Attempt == 1,
    "a denied proposal releases its slot and the next proposal remains attempt one");
Check(!deniedGuard.CancelPendingProposal("not-the-pending-id"),
    "cancellation cannot release another proposal's pending slot");
Check(retryGuard.TryCreateProposal("first build failure", out var firstRepair) && firstRepair!.Attempt == 1,
    "coding repair guard creates the first bounded proposal");
Check(!retryGuard.TryConsumeApproval(firstRepair!.Id), "repair cannot be applied before explicit approval");
Check(retryGuard.Approve(firstRepair.Id), "approval is tied to the exact proposal identifier");
Check(retryGuard.TryConsumeApproval(firstRepair.Id), "approved repair authorization can be consumed once");
Check(!retryGuard.TryConsumeApproval(firstRepair.Id), "repair approval cannot be replayed");
Check(retryGuard.CompleteVerification(false), "failed first verification opens one retry opportunity");
Check(retryGuard.TryCreateProposal("second build failure", out var secondRepair) && secondRepair!.Attempt == 2,
    "failed first repair allows exactly one retry proposal");
Check(!retryGuard.TryCreateProposal("third build failure", out _), "repair guard blocks a third proposal");
Check(retryGuard.Approve(secondRepair!.Id) && retryGuard.TryConsumeApproval(secondRepair.Id),
    "second proposal requires and consumes its own approval");
Check(retryGuard.CompleteVerification(false) && retryGuard.IsFinished,
    "failed second verification terminates the repair task");
var repairRoot = Path.Combine(Path.GetTempPath(), "SHADOW-REPAIR-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(repairRoot);
try
{
    Check(CodingAgentRetryGuard.IsAllowedWorkspacePath(repairRoot, Path.Combine(repairRoot, "src", "Example.cs")),
        "repair guard permits a normal source file inside the workspace");
    Check(!CodingAgentRetryGuard.IsAllowedWorkspacePath(repairRoot, Path.Combine(repairRoot, ".git", "config")),
        "repair guard blocks writes into git metadata");
    Check(!CodingAgentRetryGuard.IsAllowedWorkspacePath(repairRoot, Path.Combine(repairRoot, "secrets", "token.txt")),
        "repair guard blocks secret directories");
    Check(!CodingAgentRetryGuard.IsAllowedWorkspacePath(repairRoot, Path.Combine(repairRoot, "appsettings.json")),
        "repair guard blocks application configuration that may contain secrets");
    Check(!CodingAgentRetryGuard.IsAllowedWorkspacePath(repairRoot, Path.Combine(repairRoot, "..", "outside.cs")),
        "repair guard rejects workspace path traversal");
}
finally
{
    if (Directory.Exists(repairRoot)) Directory.Delete(repairRoot, recursive: true);
}



var repairIntegrationRoot = Path.Combine(Path.GetTempPath(), "SHADOW-REPAIR-INTEGRATION-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(repairIntegrationRoot);
try
{
    var repairProject = Path.Combine(repairIntegrationRoot, "Repair.csproj");
    var repairSource = Path.Combine(repairIntegrationRoot, "src", "Program.cs");
    Directory.CreateDirectory(Path.GetDirectoryName(repairSource)!);
    await File.WriteAllTextAsync(repairProject, "<Project />");
    await File.WriteAllTextAsync(repairSource, "int originalValue = 1;");

    var approvalEvents = new List<string>();
    var buildCommands = new List<string>();
    Func<string, string, string, string, CancellationToken, Task<string>> successfulRunner =
        (workspace, project, adapter, command, cancellationToken) =>
        {
            buildCommands.Add(command);
            if (command == "build")
            {
                var outputDirectory = Path.Combine(repairIntegrationRoot, "bin", "Debug", "net8.0");
                Directory.CreateDirectory(outputDirectory);
                File.WriteAllText(Path.Combine(outputDirectory, "Repair.dll"), "mock assembly");
            }
            return Task.FromResult("mock " + command + " passed");
        };
    var repairEngine = new AgentToolEngine(
        (action, target) => { approvalEvents.Add(action); return true; },
        codingRetryGuard: new CodingAgentRetryGuard(),
        buildRunner: successfulRunner,
        toolchainValidator: (adapter, command) => null,
        auditPath: Path.Combine(repairIntegrationRoot, "approved-audit.log"));
    var successfulRepair = repairEngine.Execute("apply_fix_and_verify",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            workspace = repairIntegrationRoot,
            relative_path = "src/Program.cs",
            expected_content = "int originalValue = 1;",
            replacement_content = "int repairedValue = 1;",
            project_path = ".",
            adapter = "dotnet"
        }));
    Check(successfulRepair.IsSuccess && File.ReadAllText(repairSource) == "int repairedValue = 1;" &&
          buildCommands.SequenceEqual(new[] { "build", "test" }) &&
          successfulRepair.Message.Contains("Verified artifacts:", StringComparison.Ordinal) &&
          successfulRepair.Message.Contains("Repair.dll", StringComparison.Ordinal),
        "approved coding repair applies an exact edit, runs its build and test, and reports .NET artifacts");
    Check(approvalEvents.SequenceEqual(new[]
          {
              "Review and approve coding repair proposal",
              "Build project after reviewed fix",
              "Run project tests after successful build"
          }),
        "coding repair requires separate approval for the edit, build, and test");
    var repairBackups = Directory.GetFiles(Path.Combine(repairIntegrationRoot, ".shadow-backups"));
    Check(repairBackups.Any(path => File.ReadAllText(path) == "int originalValue = 1;"),
        "approved coding repair preserves the original file in a recoverable backup");

    var deniedRoot = Path.Combine(repairIntegrationRoot, "denied");
    Directory.CreateDirectory(Path.Combine(deniedRoot, "src"));
    await File.WriteAllTextAsync(Path.Combine(deniedRoot, "Denied.csproj"), "<Project />");
    var deniedSource = Path.Combine(deniedRoot, "src", "Program.cs");
    await File.WriteAllTextAsync(deniedSource, "int unchanged = 1;");
    var deniedCommands = new List<string>();
    var deniedIntegrationGuard = new CodingAgentRetryGuard();
    Func<string, string, string, string, CancellationToken, Task<string>> deniedRunner =
        (workspace, project, adapter, command, cancellationToken) =>
        {
            deniedCommands.Add(command);
            return Task.FromResult("unexpected command");
        };
    var deniedEngine = new AgentToolEngine(
        (action, target) => action != "Review and approve coding repair proposal",
        codingRetryGuard: deniedIntegrationGuard,
        buildRunner: deniedRunner,
        toolchainValidator: (adapter, command) => null,
        auditPath: Path.Combine(deniedRoot, "audit.log"));
    var deniedRepair = deniedEngine.Execute("apply_fix_and_verify",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            workspace = deniedRoot,
            relative_path = "src/Program.cs",
            expected_content = "int unchanged = 1;",
            replacement_content = "int shouldNotBeApplied = 2;",
            project_path = ".",
            adapter = "dotnet"
        }));
    Check(!deniedRepair.IsSuccess && File.ReadAllText(deniedSource) == "int unchanged = 1;" &&
          deniedCommands.Count == 0 && deniedIntegrationGuard.ProposalCount == 0,
        "denied coding repair changes no file, runs no command, and consumes no proposal");

    var retryRoot = Path.Combine(repairIntegrationRoot, "retry");
    Directory.CreateDirectory(Path.Combine(retryRoot, "src"));
    await File.WriteAllTextAsync(Path.Combine(retryRoot, "Retry.csproj"), "<Project />");
    var retrySource = Path.Combine(retryRoot, "src", "Program.cs");
    await File.WriteAllTextAsync(retrySource, "int originalValue = 1;");
    var retryCommands = new List<string>();
    var retryBuildCount = 0;
    Func<string, string, string, string, CancellationToken, Task<string>> retryRunner =
        (workspace, project, adapter, command, cancellationToken) =>
        {
            retryCommands.Add(command);
            if (command == "build")
            {
                retryBuildCount++;
                if (retryBuildCount == 1)
                {
                    var diagnostic = retrySource + "(1,14): error CS0103: The name 'missingValue' does not exist in the current context";
                    return Task.FromException<string>(new InvalidOperationException(diagnostic));
                }
            }
            return Task.FromResult("mock " + command + " passed");
        };
    var retryApprovals = new List<string>();
    var retryGuardForFlow = new CodingAgentRetryGuard();
    var retryEngine = new AgentToolEngine(
        (action, target) => { retryApprovals.Add(action); return true; },
        codingRetryGuard: retryGuardForFlow,
        buildRunner: retryRunner,
        toolchainValidator: (adapter, command) => null,
        auditPath: Path.Combine(retryRoot, "audit.log"));
    var firstAttempt = retryEngine.Execute("apply_fix_and_verify",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            workspace = retryRoot,
            relative_path = "src/Program.cs",
            expected_content = "int originalValue = 1;",
            replacement_content = "int firstAttempt = missingValue;",
            project_path = ".",
            adapter = "dotnet"
        }));
    Check(!firstAttempt.IsSuccess && firstAttempt.Message.Contains("CS0103") &&
          File.ReadAllText(retrySource) == "int firstAttempt = missingValue;" &&
          retryCommands.SequenceEqual(new[] { "build" }),
        "failed first repair returns diagnostics, keeps its backup, and does not run tests");
    var secondAttempt = retryEngine.Execute("apply_fix_and_verify",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            workspace = retryRoot,
            relative_path = "src/Program.cs",
            expected_content = "int firstAttempt = missingValue;",
            replacement_content = "int repairedValue = 1;",
            project_path = ".",
            adapter = "dotnet"
        }));
    Check(secondAttempt.IsSuccess && File.ReadAllText(retrySource) == "int repairedValue = 1;" &&
          retryCommands.SequenceEqual(new[] { "build", "build", "test" }) &&
          retryGuardForFlow.ProposalCount == 2 && retryGuardForFlow.IsFinished,
        "one separately approved retry can recover from a failed build and then pass build and test");
    var approvalsBeforeThirdAttempt = retryApprovals.Count;
    var commandsBeforeThirdAttempt = retryCommands.Count;
    var thirdAttempt = retryEngine.Execute("apply_fix_and_verify",
        System.Text.Json.JsonSerializer.Serialize(new
        {
            workspace = retryRoot,
            relative_path = "src/Program.cs",
            expected_content = "int repairedValue = 1;",
            replacement_content = "int thirdAttempt = 2;",
            project_path = ".",
            adapter = "dotnet"
        }));
    Check(!thirdAttempt.IsSuccess && retryApprovals.Count == approvalsBeforeThirdAttempt &&
          retryCommands.Count == commandsBeforeThirdAttempt,
        "completed two-proposal coding repair refuses a third edit or command");
}
finally
{
    Directory.Delete(repairIntegrationRoot, recursive: true);
}


Check(SpeechLanguageSupport.ToTranscriptionLanguageCode("ur-PK") == "ur" &&
      SpeechLanguageSupport.ToTranscriptionLanguageCode("en-GB") == "en" &&
      SpeechLanguageSupport.ToTranscriptionLanguageCode("zh-CN") == "zh",
    "selected speech cultures map to valid two-letter transcription language codes");
await CheckThrowsAsync<ArgumentException>(
    () => Task.Run(() => SpeechLanguageSupport.ToTranscriptionLanguageCode("not-a-culture")),
    "cloud transcription rejects unknown speech cultures");

Check(CloudSpeechRecorder.MaxRecordingBytes == 24 * 1024 * 1024 &&
      CloudSpeechRecorder.GetSafeWriteLength(0, 4097) == 4096 &&
      CloudSpeechRecorder.GetSafeWriteLength(CloudSpeechRecorder.MaxRecordingBytes - 2, 100) == 2 &&
      CloudSpeechRecorder.GetSafeWriteLength(CloudSpeechRecorder.MaxRecordingBytes, 100) == 0 &&
      CloudSpeechRecorder.GetSafeWriteLength(-1, 100) == 0 &&
      CloudSpeechRecorder.GetSafeWriteLength(0, -1) == 0,
    "cloud voice recorder enforces a bounded 24 MB limit and writes only complete 16-bit PCM samples");

var speechTestRoot = Path.Combine(Path.GetTempPath(), "SHADOW-SPEECH-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(speechTestRoot);
try
{
    var wavPath = Path.Combine(speechTestRoot, "sample.wav");
    await File.WriteAllBytesAsync(wavPath, [0x52, 0x49, 0x46, 0x46]);
    var expectedCloudLanguage = "ur";
    var speechHandler = new StubHttpMessageHandler(async request =>
    {
        var multipart = request.Content as MultipartFormDataContent;
        var modelPart = multipart?.FirstOrDefault(part =>
            string.Equals(part.Headers.ContentDisposition?.Name?.Trim('"'), "model", StringComparison.OrdinalIgnoreCase));
        var languagePart = multipart?.FirstOrDefault(part =>
            string.Equals(part.Headers.ContentDisposition?.Name?.Trim('"'), "language", StringComparison.OrdinalIgnoreCase));
        var filePart = multipart?.FirstOrDefault(part =>
            string.Equals(part.Headers.ContentDisposition?.FileName?.Trim('"'), "sample.wav", StringComparison.Ordinal));
        var modelValue = modelPart is null ? "" : await modelPart.ReadAsStringAsync();
        var languageValue = languagePart is null ? "" : await languagePart.ReadAsStringAsync();
        Check(request.RequestUri!.AbsoluteUri == "https://speech.example/v1/audio/transcriptions",
            "Urdu transcription targets the configured HTTPS provider endpoint");
        Check(request.Headers.Authorization?.Scheme == "Bearer" &&
              request.Headers.Authorization.Parameter == "test-api-key",
            "Urdu transcription sends the configured API key as a bearer credential");
        Check(modelValue == (expectedCloudLanguage == "ur" ? "test-urdu-model" : "test-english-model") &&
              languageValue == expectedCloudLanguage,
            "cloud transcription sends the configured model and selected speech language code");
        Check(filePart is not null,
            "cloud transcription uploads the selected WAV recording");
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(
                expectedCloudLanguage == "ur" ? "{\"text\":\"السلام علیکم\"}" : "{\"text\":\"hello\"}",
                System.Text.Encoding.UTF8, "application/json")
        };
    });
    using (var speechClient = new HttpClient(speechHandler))
    {
        var transcript = await new CloudSpeechTranscriptionService(speechClient)
            .TranscribeAsync(wavPath, "https://speech.example/v1", "test-api-key", "test-urdu-model");
        Check(transcript == "السلام علیکم",
            "cloud Urdu transcription returns the provider's original-language text");
        expectedCloudLanguage = "en";
        var englishTranscript = await new CloudSpeechTranscriptionService(speechClient)
            .TranscribeAsync(wavPath, "https://speech.example/v1", "test-api-key", "test-english-model", "en-GB");
        Check(englishTranscript == "hello",
            "cloud transcription honors an explicitly selected English speech culture");
    }

    var blockedHandler = new StubHttpMessageHandler(_ =>
        throw new InvalidOperationException("HTTP handler must not be called for an insecure remote endpoint"));
    using (var blockedClient = new HttpClient(blockedHandler))
    {
        await CheckThrowsAsync<InvalidOperationException>(
            () => new CloudSpeechTranscriptionService(blockedClient)
                .TranscribeAsync(wavPath, "http://speech.example/v1", "test-api-key", "model"),
            "Urdu transcription rejects insecure non-local provider endpoints");
    }
    await CheckThrowsAsync<InvalidOperationException>(
        () => new CloudSpeechTranscriptionService(new HttpClient(new StubHttpMessageHandler(_ =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)))))
            .TranscribeAsync(wavPath, "https://speech.example/v1", "", "model"),
        "Urdu transcription refuses to send audio without an API key");
}
finally
{
    Directory.Delete(speechTestRoot, recursive: true);
}


var synthesisHandler = new StubHttpMessageHandler(async request =>
{
    var json = await request.Content!.ReadAsStringAsync();
    using var payload = System.Text.Json.JsonDocument.Parse(json);
    Check(request.RequestUri!.AbsoluteUri == "https://speech.example/v1/audio/speech",
        "natural speech synthesis targets the configured HTTPS audio endpoint");
    Check(request.Headers.Authorization?.Parameter == "test-api-key",
        "natural speech synthesis uses the saved provider credential");
    Check(payload.RootElement.GetProperty("model").GetString() == "tts-1" &&
          payload.RootElement.GetProperty("voice").GetString() == "nova" &&
          payload.RootElement.GetProperty("input").GetString() == "السلام علیکم",
        "natural speech synthesis sends the selected voice, model, and exact Urdu text");
    return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
    {
        Content = new ByteArrayContent([0x49, 0x44, 0x33, 0x04])
    };
});
using (var synthesisClient = new HttpClient(synthesisHandler))
{
    var audio = await new CloudSpeechSynthesisService(synthesisClient).SynthesizeAsync(
        "السلام علیکم", "https://speech.example/v1", "test-api-key", "tts-1", "nova");
    Check(audio.SequenceEqual(new byte[] { 0x49, 0x44, 0x33, 0x04 }),
        "natural speech synthesis returns provider audio bytes for playback");
}
await CheckThrowsAsync<InvalidOperationException>(
    () => new CloudSpeechSynthesisService(new HttpClient(new StubHttpMessageHandler(_ =>
        throw new InvalidOperationException("Insecure TTS endpoint must not be contacted"))))
        .SynthesizeAsync("السلام", "http://speech.example/v1", "test-api-key", "tts-1", "nova"),
    "natural speech synthesis rejects insecure remote endpoints");
await CheckThrowsAsync<InvalidOperationException>(
    () => new CloudSpeechSynthesisService().SynthesizeAsync("السلام", "https://speech.example/v1", "", "tts-1", "nova"),
    "natural speech synthesis refuses requests without a provider key");


const long sixGiB = 6L * 1024 * 1024 * 1024;
Check(AgentCoordinator.GetRecommendedParallelism(0) == 1 &&
      AgentCoordinator.GetRecommendedParallelism(4L * 1024 * 1024 * 1024) == 1 &&
      AgentCoordinator.GetRecommendedParallelism(sixGiB) == 1 &&
      AgentCoordinator.GetRecommendedParallelism(sixGiB + 1) == 2 &&
      AgentCoordinator.GetRecommendedParallelism(8L * 1024 * 1024 * 1024) == 2 &&
      AgentCoordinator.GetRecommendedParallelism(long.MaxValue) == 2,
    "low-memory concurrency stays at one through the 6 GiB boundary and rises to two only above it");

var agentProfiles = DefaultAgentProfiles.Create();
Check(agentProfiles.Count == 5 &&
      agentProfiles.Select(profile => profile.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
          .SetEquals(new[] { "research", "programmer", "computer", "files", "testing" }),
    "multi-agent foundation registers five focused specialist profiles");
Check(!agentProfiles.Single(profile => profile.Id == "research").CanWrite &&
      agentProfiles.Where(profile => profile.Id != "research").All(profile => profile.CanWrite),
    "multi-agent profiles classify research as read-only and execution roles as write-capable");
Check(AgentToolEngine.IsSafeReadOnlyCancellationTool("research", "analyze_project_request") &&
      AgentToolEngine.IsSafeReadOnlyCancellationTool("research", "search_course_lessons") &&
      !AgentToolEngine.IsSafeReadOnlyCancellationTool("research", "browser_navigate") &&
      !AgentToolEngine.IsSafeReadOnlyCancellationTool("research", "discover_toolchains") &&
      !AgentToolEngine.IsSafeReadOnlyCancellationTool("programmer", "analyze_build_diagnostics"),
    "individual cancellation allow-list includes only pure read-only Research tools");

var coordinatorTaskStoreDirectory = Path.Combine(Path.GetTempPath(), "SHADOW-COORDINATOR-" + Guid.NewGuid().ToString("N"));
var coordinatorTaskStore = new AgentTaskStore(coordinatorTaskStoreDirectory, persistEnabled: false);
var agentCalls = new System.Collections.Concurrent.ConcurrentBag<string>();
var agentHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)((task, _, token) =>
    {
        token.ThrowIfCancellationRequested();
        agentCalls.Add(profile.Id + ":" + task.Description);
        return Task.FromResult(AgentExecutionResult.Completed(profile.DisplayName + " completed: " + task.Description));
    }),
    StringComparer.OrdinalIgnoreCase);
var coordinator = new AgentCoordinator(agentProfiles, agentHandlers, (_, _) => true, taskStore: coordinatorTaskStore);
var delegated = await coordinator.DelegateAsync(new[]
{
    ("research", "Find the official .NET 8 support policy."),
    ("testing", "Review the smoke test plan.")
});
Check(delegated.Count == 2 && delegated.All(task => task.Status == AgentTaskStatus.Succeeded) &&
      agentCalls.Count == 2,
    "agent coordinator delegates to registered specialists and records successful results");
Check(coordinator.GetTasks().Count == 2 &&
      coordinator.GetTasks().All(task => !string.IsNullOrWhiteSpace(task.Result)),
    "agent coordinator exposes task history and verified handler output");
var dependencyOrder = new System.Collections.Concurrent.ConcurrentQueue<string>();
var dependencyHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)((task, _, token) =>
    {
        token.ThrowIfCancellationRequested();
        dependencyOrder.Enqueue(task.Description);
        return Task.FromResult(AgentExecutionResult.Completed(task.Description));
    }),
    StringComparer.OrdinalIgnoreCase);
var dependencyCoordinator = new AgentCoordinator(agentProfiles, dependencyHandlers, (_, _) => true, taskStore: coordinatorTaskStore);
var dependencyResults = await dependencyCoordinator.DelegateAsync(new[]
{
    new AgentDelegationRequest("programmer", "Build after analysis", TaskKey: "build", DependsOn: new[] { "analyze" }),
    new AgentDelegationRequest("research", "Analyze project", TaskKey: "analyze"),
    new AgentDelegationRequest("research", "Independent reference lookup", TaskKey: "reference")
});
var dependencyExecutionOrder = dependencyOrder.ToArray();
Check(dependencyResults.All(task => task.Status == AgentTaskStatus.Succeeded) &&
      Array.IndexOf(dependencyExecutionOrder, "Analyze project") < Array.IndexOf(dependencyExecutionOrder, "Build after analysis"),
    "agent coordinator runs dependent tasks only after all prerequisites succeed while keeping independent tasks runnable");
Check(dependencyResults.Select(task => task.PlanId).Distinct().Count() == 1 &&
      dependencyResults.Single(task => task.TaskKey == "build").DependsOn!.SequenceEqual(new[] { "analyze" }),
    "agent coordinator attaches stable plan IDs and prerequisite keys to every task");


var failedDependencyCalls = new System.Collections.Concurrent.ConcurrentQueue<string>();
var failedDependencyHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)((task, _, _) =>
    {
        failedDependencyCalls.Enqueue(task.Description);
        return Task.FromResult(task.Description == "Fail prerequisite"
            ? AgentExecutionResult.Failed("controlled prerequisite failure")
            : AgentExecutionResult.Completed("unexpected dependent execution"));
    }),
    StringComparer.OrdinalIgnoreCase);
var failedDependencyCoordinator = new AgentCoordinator(agentProfiles, failedDependencyHandlers, (_, _) => true, taskStore: coordinatorTaskStore);
var failedDependencyResults = await failedDependencyCoordinator.DelegateAsync(new[]
{
    new AgentDelegationRequest("research", "Fail prerequisite", TaskKey: "prerequisite"),
    new AgentDelegationRequest("testing", "Must be skipped", TaskKey: "dependent", DependsOn: new[] { "prerequisite" })
});
Check(failedDependencyResults.Single(task => task.Description == "Fail prerequisite").Status == AgentTaskStatus.Failed &&
      failedDependencyResults.Single(task => task.Description == "Must be skipped").Status == AgentTaskStatus.Cancelled &&
      failedDependencyCalls.Count == 1,
    "agent coordinator cancels dependent tasks when a prerequisite fails and never invokes their handlers");

await CheckThrowsAsync<ArgumentException>(
    () => dependencyCoordinator.DelegateAsync(new[]
    {
        new AgentDelegationRequest("research", "Cycle A", TaskKey: "cycle-a", DependsOn: new[] { "cycle-b" }),
        new AgentDelegationRequest("research", "Cycle B", TaskKey: "cycle-b", DependsOn: new[] { "cycle-a" })
    }),
    "agent coordinator rejects cyclic task dependencies before persisting or executing tasks");

var priorTaskCount = coordinator.GetTasks().Count;
await CheckThrowsAsync<InvalidOperationException>(
    () => coordinator.DelegateAsync(new[]
    {
        ("research", "Must not remain pending."),
        ("unknown-agent", "Invalid later item.")
    }),
    "agent coordinator validates every specialist before persisting any task");
Check(coordinator.GetTasks().Count == priorTaskCount,
    "invalid later plan items do not leave earlier tasks pending");
await CheckThrowsAsync<ArgumentException>(
    () => dependencyCoordinator.DelegateAsync(new[]
    {
        new AgentDelegationRequest("research", "Invalid key", TaskKey: "bad task key")
    }),
    "agent coordinator rejects task keys containing unsupported characters");
await CheckThrowsAsync<ArgumentException>(
    () => dependencyCoordinator.DelegateAsync(new[]
    {
        new AgentDelegationRequest("research", "Unknown prerequisite", TaskKey: "child", DependsOn: new[] { "missing" })
    }),
    "agent coordinator rejects dependencies that reference unknown task keys");



await CheckThrowsAsync<ArgumentException>(
    () => dependencyCoordinator.DelegateAsync(new[]
    {
        new AgentDelegationRequest("research", "Unknown dependency", TaskKey: "orphan", DependsOn: new[] { "missing-task" })
    }),
    "agent coordinator rejects unknown dependency IDs before task execution");

var deniedDependencyCoordinator = new AgentCoordinator(agentProfiles, agentHandlers,
    (profile, task) => task.Description != "Deny prerequisite", taskStore: coordinatorTaskStore);
var deniedDependencyResults = await deniedDependencyCoordinator.DelegateAsync(new[]
{
    new AgentDelegationRequest("research", "Deny prerequisite", TaskKey: "denied-root"),
    new AgentDelegationRequest("testing", "Skip denied dependent", TaskKey: "denied-child", DependsOn: new[] { "denied-root" })
});
Check(deniedDependencyResults.Single(task => task.Description == "Deny prerequisite").Status == AgentTaskStatus.Cancelled &&
      deniedDependencyResults.Single(task => task.Description == "Skip denied dependent").Status == AgentTaskStatus.Cancelled,
    "agent coordinator cancels dependent tasks when the user denies a prerequisite");

var deniedPrerequisiteCalls = new System.Collections.Concurrent.ConcurrentQueue<string>();
var deniedPrerequisiteHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)((task, _, _) =>
    {
        deniedPrerequisiteCalls.Enqueue(task.Description);
        return Task.FromResult(AgentExecutionResult.Completed("unexpected execution"));
    }),
    StringComparer.OrdinalIgnoreCase);
var deniedPrerequisiteCoordinator = new AgentCoordinator(
    agentProfiles, deniedPrerequisiteHandlers,
    (_, task) => task.Description != "Deny prerequisite",
    taskStore: coordinatorTaskStore);
var deniedPrerequisiteResults = await deniedPrerequisiteCoordinator.DelegateAsync(new[]
{
    new AgentDelegationRequest("research", "Deny prerequisite", TaskKey: "denied-root"),
    new AgentDelegationRequest("testing", "Skip denied dependent", TaskKey: "denied-child", DependsOn: new[] { "denied-root" })
});
Check(deniedPrerequisiteResults.All(task => task.Status == AgentTaskStatus.Cancelled) &&
      deniedPrerequisiteCalls.IsEmpty,
    "agent coordinator cancels dependent tasks when a prerequisite is denied without invoking handlers");

var handoffDependentCalls = new System.Collections.Concurrent.ConcurrentQueue<string>();
var handoffDependencyHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)((task, _, _) =>
    {
        handoffDependentCalls.Enqueue(task.Description);
        return Task.FromResult(task.Description == "Pause for human verification"
            ? AgentExecutionResult.Completed("Waiting for user verification.", requiresUserAction: true)
            : AgentExecutionResult.Completed("Should not run."));
    }),
    StringComparer.OrdinalIgnoreCase);
var handoffDependencyCoordinator = new AgentCoordinator(agentProfiles, handoffDependencyHandlers,
    (_, _) => true, taskStore: coordinatorTaskStore);
var handoffDependencyResults = await handoffDependencyCoordinator.DelegateAsync(new[]
{
    new AgentDelegationRequest("computer", "Pause for human verification", TaskKey: "human-check"),
    new AgentDelegationRequest("testing", "Do not continue before verification", TaskKey: "after-check",
        DependsOn: new[] { "human-check" })
});
var handoffDependent = handoffDependencyResults.Single(task => task.TaskKey == "after-check");
Check(handoffDependencyResults.Single(task => task.TaskKey == "human-check").RequiresUserAction &&
      handoffDependent.Status == AgentTaskStatus.Cancelled &&
      handoffDependent.Error!.Contains("requires user action", StringComparison.OrdinalIgnoreCase) &&
      handoffDependentCalls.Count == 1,
    "agent coordinator blocks dependent tasks when a prerequisite hands control to the user");

var deniedCoordinator = new AgentCoordinator(agentProfiles, agentHandlers, (_, _) => false, taskStore: coordinatorTaskStore);
var denied = await deniedCoordinator.DelegateAsync(new[] { ("programmer", "Modify a source file.") });
Check(denied.Single().Status == AgentTaskStatus.Cancelled &&
      denied.Single().Error!.Contains("approval", StringComparison.OrdinalIgnoreCase),
    "agent coordinator refuses a specialist task when user approval is denied");
await CheckThrowsAsync<InvalidOperationException>(
    () => coordinator.DelegateAsync(new[] { ("unknown-agent", "Do something.") }),
    "agent coordinator rejects unregistered specialist identities");
await CheckThrowsAsync<ArgumentOutOfRangeException>(
    () => coordinator.DelegateAsync(Enumerable.Range(0, 6).Select(_ => ("research", "Too many tasks."))),
    "agent coordinator bounds the number of tasks in one delegation request");
var failingHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)((_, _, _) =>
        Task.FromResult(AgentExecutionResult.Failed("simulated specialist failure"))),
    StringComparer.OrdinalIgnoreCase);
var failingCoordinator = new AgentCoordinator(agentProfiles, failingHandlers, (_, _) => true, taskStore: coordinatorTaskStore);
var failedTask = await failingCoordinator.DelegateAsync(new[] { ("research", "Run a controlled failure test.") });
Check(failedTask.Single().Status == AgentTaskStatus.Failed &&
      failedTask.Single().Error == "simulated specialist failure",
    "agent coordinator records specialist failures without claiming success");
await CheckThrowsAsync<ArgumentException>(
    () => Task.Run(() => new AgentCoordinator(agentProfiles,
        new Dictionary<string, Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>>(),
        (_, _) => true)),
    "agent coordinator refuses profiles without registered execution handlers");

var activeReadOnly = 0;
var peakReadOnly = 0;
var concurrencyHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)(async (_, _, token) =>
    {
        if (profile.CanWrite) return AgentExecutionResult.Completed("write complete");
        var active = Interlocked.Increment(ref activeReadOnly);
        int observed;
        do
        {
            observed = peakReadOnly;
            if (observed >= active) break;
        } while (Interlocked.CompareExchange(ref peakReadOnly, active, observed) != observed);
        try
        {
            await Task.Delay(100, token);
            return AgentExecutionResult.Completed("read complete");
        }
        finally { Interlocked.Decrement(ref activeReadOnly); }
    }),
    StringComparer.OrdinalIgnoreCase);
var concurrentCoordinator = new AgentCoordinator(agentProfiles, concurrencyHandlers, (_, _) => true, maxParallel: 2, taskStore: coordinatorTaskStore);
var concurrentResults = await concurrentCoordinator.DelegateAsync(new[]
{
    ("research", "Read source A."),
    ("research", "Read source B.")
});
Check(concurrentResults.All(task => task.Status == AgentTaskStatus.Succeeded) && peakReadOnly == 2,
    "agent coordinator runs approved read-only specialists concurrently within its configured limit");

var activeReaders = 0;
var activeWriters = 0;
var peakWriters = 0;
var writeOverlappedReader = 0;
var mixedHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)(async (_, _, token) =>
    {
        if (profile.CanWrite)
        {
            if (Volatile.Read(ref activeReaders) > 0)
                Interlocked.Exchange(ref writeOverlappedReader, 1);
            var active = Interlocked.Increment(ref activeWriters);
            int observed;
            do
            {
                observed = peakWriters;
                if (observed >= active) break;
            } while (Interlocked.CompareExchange(ref peakWriters, active, observed) != observed);
            try
            {
                await Task.Delay(60, token);
                return AgentExecutionResult.Completed("write complete");
            }
            finally { Interlocked.Decrement(ref activeWriters); }
        }

        Interlocked.Increment(ref activeReaders);
        try
        {
            await Task.Delay(100, token);
            return AgentExecutionResult.Completed("read complete");
        }
        finally { Interlocked.Decrement(ref activeReaders); }
    }),
    StringComparer.OrdinalIgnoreCase);
var mixedCoordinator = new AgentCoordinator(agentProfiles, mixedHandlers, (_, _) => true, maxParallel: 2, taskStore: coordinatorTaskStore);
var mixedResults = await mixedCoordinator.DelegateAsync(new[]
{
    ("research", "Read a project file."),
    ("programmer", "Apply a reviewed source edit."),
    ("files", "Create a reviewed document.")
});
Check(mixedResults.All(task => task.Status == AgentTaskStatus.Succeeded) &&
      writeOverlappedReader == 0 && peakWriters == 1,
    "agent coordinator keeps write-capable specialists exclusive from readers and other writers");




var approvalFailureCoordinator = new AgentCoordinator(agentProfiles, agentHandlers,
    (_, _) => throw new InvalidOperationException("approval UI unavailable"), taskStore: coordinatorTaskStore);
await CheckThrowsAsync<InvalidOperationException>(
    () => approvalFailureCoordinator.DelegateAsync(new[]
    {
        ("research", "Approval callback failure."),
        ("testing", "Must not remain pending.")
    }),
    "agent coordinator surfaces approval callback failures");
var approvalFailureHistory = approvalFailureCoordinator.GetTasks();
Check(approvalFailureHistory.Single(task => task.Description == "Approval callback failure.").Status == AgentTaskStatus.Failed &&
      approvalFailureHistory.Single(task => task.Description == "Must not remain pending.").Status == AgentTaskStatus.Cancelled &&
      approvalFailureHistory.All(task => task.Status != AgentTaskStatus.Pending),
    "agent coordinator records approval failure and closes every unstarted task");

var preCancelledCoordinator = new AgentCoordinator(agentProfiles, agentHandlers, (_, _) => true, taskStore: coordinatorTaskStore);
using (var preCancelled = new CancellationTokenSource())
{
    preCancelled.Cancel();
    await CheckThrowsAsync<OperationCanceledException>(
        () => preCancelledCoordinator.DelegateAsync(new[]
        {
            ("research", "Cancel before approval."),
            ("testing", "Also cancel before approval.")
        }, preCancelled.Token),
        "agent coordinator propagates cancellation before approval");
}
Check(preCancelledCoordinator.GetTasks().Count == 2 &&
      preCancelledCoordinator.GetTasks().All(task => task.Status == AgentTaskStatus.Cancelled),
    "agent coordinator does not leave pending tasks after pre-approval cancellation");

var blockingHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)(async (_, _, token) =>
    {
        await Task.Delay(Timeout.Infinite, token);
        return AgentExecutionResult.Completed("unexpected completion");
    }),
    StringComparer.OrdinalIgnoreCase);
var runningCancelCoordinator = new AgentCoordinator(agentProfiles, blockingHandlers, (_, _) => true, taskStore: coordinatorTaskStore);
using (var runningCancellation = new CancellationTokenSource())
{
    var runningTask = runningCancelCoordinator.DelegateAsync(
        new[] { ("research", "Cancel active specialist work.") }, runningCancellation.Token);
    await Task.Delay(50);
    runningCancellation.Cancel();
    await CheckThrowsAsync<OperationCanceledException>(
        () => runningTask,
        "agent coordinator propagates cancellation to active specialist handlers");
}
Check(runningCancelCoordinator.GetTasks().Single().Status == AgentTaskStatus.Cancelled,
    "agent coordinator records active cancelled work accurately");

var readOnlyStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
var monitorCancellationHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)(async (_, _, token) =>
    {
        if (profile.Id == "research")
        {
            readOnlyStarted.TrySetResult(true);
            await Task.Delay(Timeout.Infinite, token);
        }
        return AgentExecutionResult.Completed("completed");
    }),
    StringComparer.OrdinalIgnoreCase);
var monitorCancellationCoordinator = new AgentCoordinator(
    agentProfiles, monitorCancellationHandlers, (_, _) => true, taskStore: coordinatorTaskStore);
var monitorCancellationRun = monitorCancellationCoordinator.DelegateAsync(
    new[]
    {
        new AgentDelegationRequest(
            "research", "A long-running read-only lookup.",
            AllowIndividualCancellation: true)
    });
await readOnlyStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
var monitorCancellationTask = monitorCancellationCoordinator.GetTasks().Single();
Check(AgentCoordinator.TryCancelReadOnlyTask(monitorCancellationTask.Id),
    "task monitor can request cancellation for an active read-only Research task");
var monitorCancellationResult = await monitorCancellationRun;
Check(monitorCancellationResult.Single().Status == AgentTaskStatus.Cancelled &&
      !AgentCoordinator.TryCancelReadOnlyTask(monitorCancellationTask.Id),
    "read-only task cancellation is reflected in history and cannot be repeated after completion");

var unoptedReadStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
var unoptedReadHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)(async (_, _, token) =>
    {
        if (profile.Id == "research")
        {
            unoptedReadStarted.TrySetResult(true);
            await Task.Delay(Timeout.Infinite, token);
        }
        return AgentExecutionResult.Completed("completed");
    }),
    StringComparer.OrdinalIgnoreCase);
var unoptedReadOnlyCoordinator = new AgentCoordinator(
    agentProfiles, unoptedReadHandlers, (_, _) => true, taskStore: coordinatorTaskStore);
using (var unoptedReadCancellation = new CancellationTokenSource())
{
    var unoptedReadRun = unoptedReadOnlyCoordinator.DelegateAsync(
        new[] { ("research", "Read-only work without individual-cancel opt-in.") },
        unoptedReadCancellation.Token);
    await unoptedReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
    var unoptedReadTask = unoptedReadOnlyCoordinator.GetTasks().Single();
    Check(!AgentCoordinator.TryCancelReadOnlyTask(unoptedReadTask.Id),
        "read-only tasks are not individually cancellable unless their tool is explicitly allow-listed");
    unoptedReadCancellation.Cancel();
    await CheckThrowsAsync<OperationCanceledException>(
        () => unoptedReadRun,
        "non-allow-listed read-only tasks remain cancellable through whole-request Stop only");
}

var writerStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
var writerCancellationHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)(async (_, _, token) =>
    {
        if (profile.Id == "programmer")
        {
            writerStarted.TrySetResult(true);
            await Task.Delay(Timeout.Infinite, token);
        }
        return AgentExecutionResult.Completed("completed");
    }),
    StringComparer.OrdinalIgnoreCase);
var writerCancellationCoordinator = new AgentCoordinator(
    agentProfiles, writerCancellationHandlers, (_, _) => true, taskStore: coordinatorTaskStore);
using (var writerRequestCancellation = new CancellationTokenSource())
{
    var writerRun = writerCancellationCoordinator.DelegateAsync(
        new[] { ("programmer", "A write-capable source edit.") }, writerRequestCancellation.Token);
    await writerStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
    var writerTask = writerCancellationCoordinator.GetTasks().Single();
    Check(!AgentCoordinator.TryCancelReadOnlyTask(writerTask.Id),
        "task monitor cannot individually cancel write-capable specialist tasks");
    writerRequestCancellation.Cancel();
    await CheckThrowsAsync<OperationCanceledException>(
        () => writerRun,
        "write-capable tasks remain cancellable only through the existing whole-request Stop action");
}



var timeoutCoordinator = new AgentCoordinator(agentProfiles, blockingHandlers, (_, _) => true,
    executionTimeout: TimeSpan.FromMilliseconds(150), taskStore: coordinatorTaskStore);
var timedOut = await timeoutCoordinator.DelegateAsync(
    new[] { ("research", "This task intentionally exceeds its time budget.") });
Check(timedOut.Single().Status == AgentTaskStatus.Failed &&
      timedOut.Single().Error!.Contains("time limit", StringComparison.OrdinalIgnoreCase),
    "agent coordinator applies a bounded per-task execution timeout without reporting success");

var oversizedOutputHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)((_, _, _) =>
        Task.FromResult(AgentExecutionResult.Completed(new string('x', 20_000)))),
    StringComparer.OrdinalIgnoreCase);
var boundedOutputCoordinator = new AgentCoordinator(agentProfiles, oversizedOutputHandlers, (_, _) => true, taskStore: coordinatorTaskStore);
var boundedOutput = await boundedOutputCoordinator.DelegateAsync(
    new[] { ("research", "Return an oversized result.") });
Check(boundedOutput.Single().Status == AgentTaskStatus.Succeeded &&
      boundedOutput.Single().Result!.Length < 16_100 &&
      boundedOutput.Single().Result!.Contains("truncated", StringComparison.OrdinalIgnoreCase),
    "agent coordinator bounds specialist result size before retaining task history");

await CheckThrowsAsync<ArgumentOutOfRangeException>(
    () => Task.Run(() => new AgentCoordinator(agentProfiles, agentHandlers, (_, _) => true,
        executionTimeout: TimeSpan.FromMinutes(16))),
    "agent coordinator rejects execution timeouts above its hard maximum");


var durableTaskStore = new AgentTaskStore(coordinatorTaskStoreDirectory);
var interruptedTask = new AgentTask(
    Guid.NewGuid().ToString("N"), "research", "Simulate a task interrupted by app restart",
    AgentTaskStatus.Running, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
var progressNotices = new List<AgentTaskProgressEventArgs>();
EventHandler<AgentTaskProgressEventArgs> progressHandler = (_, e) => progressNotices.Add(e);
AgentCoordinator.TaskProgressChanged += progressHandler;
try
{
    AgentCoordinator.ReportProgress(interruptedTask, new string('x', 200));
}
finally
{
    AgentCoordinator.TaskProgressChanged -= progressHandler;
}
Check(progressNotices.Count == 1 && progressNotices[0].TaskId == interruptedTask.Id &&
      progressNotices[0].Message.Length == 120,
    "specialist live progress notices are transient, correlated to task ID, and length bounded");
var historyNotifications = 0;
EventHandler historyChanged = (_, _) => historyNotifications++;
AgentTaskStore.TaskHistoryChanged += historyChanged;
try
{
    durableTaskStore.SaveTask(interruptedTask);
}
finally
{
    AgentTaskStore.TaskHistoryChanged -= historyChanged;
}
Check(historyNotifications == 1,
    "task store notifies an open monitor after each committed lifecycle update");
var pendingBeforeRestart = new AgentTask(
    Guid.NewGuid().ToString("N"), "testing", "Simulate a queued task interrupted by app restart",
    AgentTaskStatus.Pending, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
    PlanId: "plan-recovery", TaskKey: "queued");
durableTaskStore.SaveTask(pendingBeforeRestart);
var privacyTask = new AgentTask(
    Guid.NewGuid().ToString("N"), "files",
    "Task: Read private document containing user data\nTool: read_text_file",
    AgentTaskStatus.Succeeded, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
    Result: "PRIVATE DOCUMENT BODY MUST NOT BE STORED",
    PlanId: "plan-safe", TaskKey: "read",
    DependsOn: new[] { "prepare", "inspect" });
durableTaskStore.SaveTask(privacyTask);
var restartedTaskStore = new AgentTaskStore(coordinatorTaskStoreDirectory);
var recoveredTask = restartedTaskStore.ListTasks().Single(task => task.Id == interruptedTask.Id);
Check(recoveredTask.Status == AgentTaskStatus.Failed &&
      recoveredTask.Error!.Contains("restarted", StringComparison.OrdinalIgnoreCase),
    "SQLite task history survives store recreation and marks running tasks interrupted on restart");
var recoveredPendingTask = restartedTaskStore.ListTasks().Single(task => task.Id == pendingBeforeRestart.Id);
Check(recoveredPendingTask.Status == AgentTaskStatus.Failed &&
      recoveredPendingTask.Error!.Contains("restarted", StringComparison.OrdinalIgnoreCase) &&
      recoveredPendingTask.PlanId == "plan-recovery" && recoveredPendingTask.TaskKey == "queued",
    "queued tasks are also marked interrupted after restart while retaining their plan identity");
var persistedPrivacyTask = restartedTaskStore.ListTasks().Single(task => task.Id == privacyTask.Id);
Check(persistedPrivacyTask.Description == "Tool: read_text_file" &&
      persistedPrivacyTask.Status == AgentTaskStatus.Succeeded &&
      persistedPrivacyTask.Result is null &&
      persistedPrivacyTask.PlanId == "plan-safe" &&
      persistedPrivacyTask.TaskKey == "read" &&
      persistedPrivacyTask.DependsOn!.SequenceEqual(new[] { "prepare", "inspect" }) &&
      !restartedTaskStore.ListTasks().Any(task => task.Result?.Contains("PRIVATE DOCUMENT BODY") == true),
    "persistent task records keep only the tool label and never store private prompts or tool output: " +
    $"label={persistedPrivacyTask.Description}; status={persistedPrivacyTask.Status}; result={(persistedPrivacyTask.Result is null ? "null" : "present")}");

var legacyTaskStoreDirectory = Path.Combine(Path.GetTempPath(), "SHADOW-LEGACY-TASKS-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(legacyTaskStoreDirectory);
var legacyDatabasePath = Path.Combine(legacyTaskStoreDirectory, "shadow.db");
using (var legacyConnection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = legacyDatabasePath }.ToString()))
{
    legacyConnection.Open();
    using var legacySchema = legacyConnection.CreateCommand();
    legacySchema.CommandText = """
        CREATE TABLE AgentTasks (
            Id TEXT PRIMARY KEY,
            AgentId TEXT NOT NULL,
            Description TEXT NOT NULL,
            Status TEXT NOT NULL,
            CreatedUtc TEXT NOT NULL,
            UpdatedUtc TEXT NOT NULL,
            Result TEXT NULL,
            Error TEXT NULL,
            RequiresUserAction INTEGER NOT NULL DEFAULT 0
        );
        INSERT INTO AgentTasks
            (Id, AgentId, Description, Status, CreatedUtc, UpdatedUtc, Result, Error, RequiresUserAction)
        VALUES
            ('legacy-task', 'research', 'Specialist task', 'Succeeded',
             '2026-12-09T00:00:00.0000000+00:00', '2026-12-09T00:00:00.0000000+00:00',
             NULL, 'Completed; output was not stored.', 0);
        """;
    legacySchema.ExecuteNonQuery();
}
var migratedTaskStore = new AgentTaskStore(legacyTaskStoreDirectory);
var migratedLegacyTask = migratedTaskStore.ListTasks().Single(task => task.Id == "legacy-task");
Check(migratedLegacyTask.Status == AgentTaskStatus.Succeeded &&
      migratedLegacyTask.PlanId is null && migratedLegacyTask.TaskKey is null &&
      migratedLegacyTask.DependsOn!.Count == 0,
    "SQLite schema migration adds plan metadata columns without losing earlier task history");

var structuredHandlers = agentProfiles.ToDictionary(
    profile => profile.Id,
    profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)((_, inputJson, token) =>
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(AgentExecutionResult.Completed(inputJson ?? "missing input", requiresUserAction: true));
    }),
    StringComparer.OrdinalIgnoreCase);
var structuredCoordinator = new AgentCoordinator(agentProfiles, structuredHandlers, (_, _) => true, taskStore: coordinatorTaskStore);
var structuredTask = await structuredCoordinator.DelegateAsync(new[]
{
    new AgentDelegationRequest("computer", "Pass a structured action payload.", "{\"action\":\"inspect\",\"scope\":\"current tab\"}")
});
Check(structuredTask.Single().Result!.Contains("\"action\":\"inspect\"") &&
      structuredTask.Single().RequiresUserAction,
    "agent coordinator passes structured tool input and preserves human-handoff state");

var specialistApprovals = new System.Collections.Concurrent.ConcurrentBag<string>();
var specialistWorkspace = Path.Combine(Path.GetTempPath(), "SHADOW-SPECIALIST-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(specialistWorkspace);
try
{
    var specialistEngine = new AgentToolEngine(
        (action, target) => { specialistApprovals.Add(action + "|" + target); return true; },
        auditPath: Path.Combine(specialistWorkspace, "specialist-audit.log"));
    Check(specialistEngine.GetTools().Any(tool => tool.Name == "delegate_specialist_tasks"),
        "chat tool registry exposes bounded specialist delegation");
    var researchDelegation = specialistEngine.Execute("delegate_specialist_tasks", """
        {"tasks":[{"agent_id":"research","description":"Classify a Windows app request","tool_name":"analyze_project_request","arguments":{"request":"Create a small Windows desktop calculator"}}]}
        """);
    Check(researchDelegation.IsSuccess &&
          researchDelegation.Message.Contains("Research Agent [Succeeded]") &&
          specialistApprovals.Any(value =>
              value.StartsWith("Delegate task to Research Agent|", StringComparison.Ordinal) &&
              value.Contains("Tool: analyze_project_request", StringComparison.Ordinal)),
        "research specialist executes an allow-listed SHADOW analysis tool after task approval");

    var dependencyDelegation = specialistEngine.Execute("delegate_specialist_tasks", """
        {"tasks":[
          {"agent_id":"testing","task_id":"diagnostics","depends_on":["project-analysis"],"description":"Analyze diagnostics after project analysis","tool_name":"analyze_build_diagnostics","arguments":{"output":"src/App.cs(2,1): error CS0103: The name 'missingValue' does not exist in the current context"}},
          {"agent_id":"research","task_id":"project-analysis","description":"Classify the project request first","tool_name":"analyze_project_request","arguments":{"request":"Create a small Windows desktop calculator"}}
        ]}
        """);
    Check(dependencyDelegation.IsSuccess &&
          dependencyDelegation.Message.Contains("Research Agent [Succeeded]") &&
          dependencyDelegation.Message.Contains("Testing Agent [Succeeded]"),
        "chat delegation parser accepts task IDs and runs specialist prerequisites before dependents");

    var resultHandoffDelegation = specialistEngine.Execute("delegate_specialist_tasks", JsonSerializer.Serialize(new
    {
        tasks = new object[]
        {
            new
            {
                agent_id = "programmer",
                task_id = "review",
                depends_on = new[] { "project-summary" },
                description = "Review build notes using the research result",
                tool_name = "review_failed_fix",
                arguments = new
                {
                    workspace = specialistWorkspace,
                    output = "Build completed; no compiler diagnostics were emitted.",
                    previous_change_summary = "placeholder"
                },
                result_inputs = new[]
                {
                    new { from_task = "project-summary", to_argument = "previous_change_summary" }
                }
            },
            new
            {
                agent_id = "research",
                task_id = "project-summary",
                description = "Summarize the requested Windows project",
                tool_name = "analyze_project_request",
                arguments = new { request = "Create a small Windows desktop calculator" }
            }
        }
    }));
    Check(resultHandoffDelegation.IsSuccess &&
          resultHandoffDelegation.Message.Contains("Previous reviewed change:") &&
          resultHandoffDelegation.Message.Contains("Windows", StringComparison.OrdinalIgnoreCase) &&
          !resultHandoffDelegation.Message.Contains("Previous reviewed change: placeholder"),
        "specialist delegation passes a successful prerequisite result into a dependent tool's existing string argument");
    var computerDelegation = specialistEngine.Execute("delegate_specialist_tasks", """
        {"tasks":[{"agent_id":"computer","description":"Inspect current SHADOW browser tabs","tool_name":"browser_list_tabs","arguments":{}}]}
        """);
    Check(computerDelegation.IsSuccess && computerDelegation.Message.Contains("No SHADOW browser tabs are open"),
        "computer specialist is connected to the safe browser-session inspection tool");

    var fileToRead = Path.Combine(specialistWorkspace, "lesson.txt");
    await File.WriteAllTextAsync(fileToRead, "SHADOW specialist file test");
    var fileDelegation = specialistEngine.Execute("delegate_specialist_tasks", JsonSerializer.Serialize(new
    {
        tasks = new[]
        {
            new
            {
                agent_id = "files",
                description = "Read the user-selected lesson note",
                tool_name = "read_text_file",
                arguments = new { path = fileToRead }
            }
        }
    }));
    Check(fileDelegation.IsSuccess && fileDelegation.Message.Contains("SHADOW specialist file test"),
        "file specialist uses the existing approval-gated text-file reader");

    var sourceDirectory = Path.Combine(specialistWorkspace, "src");
    Directory.CreateDirectory(sourceDirectory);
    var sourceFile = Path.Combine(sourceDirectory, "Sample.cs");
    await File.WriteAllTextAsync(sourceFile, "line one\nint broken = missingValue;\nline three");
    var programmerDelegation = specialistEngine.Execute("delegate_specialist_tasks", JsonSerializer.Serialize(new
    {
        tasks = new[]
        {
            new
            {
                agent_id = "programmer",
                description = "Inspect the compiler error and nearby source",
                tool_name = "inspect_build_diagnostic_source",
                arguments = new
                {
                    workspace = specialistWorkspace,
                    output = $"{sourceFile}(2,13): error CS0103: The name 'missingValue' does not exist in the current context"
                }
            }
        }
    }));
    Check(programmerDelegation.IsSuccess &&
          programmerDelegation.Message.Contains("Sample.cs") &&
          programmerDelegation.Message.Contains("CS0103"),
        "programmer specialist is connected to bounded workspace diagnostic inspection: " + programmerDelegation.Message);

    var testingDelegation = specialistEngine.Execute("delegate_specialist_tasks", """
        {"tasks":[{"agent_id":"testing","description":"Analyze a compiler diagnostic","tool_name":"analyze_build_diagnostics","arguments":{"output":"src/App.cs(2,1): error CS0103: The name 'missingValue' does not exist in the current context"}}]}
        """);
    Check(testingDelegation.IsSuccess && testingDelegation.Message.Contains("CS0103"),
        "testing specialist is connected to compiler diagnostic analysis");

    var blockedDelegation = specialistEngine.Execute("delegate_specialist_tasks", """
        {"tasks":[{"agent_id":"research","description":"Try an unrelated desktop action","tool_name":"launch_app","arguments":{"app":"notepad.exe"}}]}
        """);
    Check(!blockedDelegation.IsSuccess && blockedDelegation.Message.Contains("not allowed", StringComparison.OrdinalIgnoreCase),
        "specialist tool routing rejects capabilities outside the agent-specific allow-list");
    var longGameBuild = specialistEngine.Execute("delegate_specialist_tasks", JsonSerializer.Serialize(new
    {
        tasks = new[]
        {
            new
            {
                agent_id = "testing",
                description = "Package a Unity project",
                tool_name = "run_project_build",
                arguments = new
                {
                    workspace = specialistWorkspace,
                    project_path = ".",
                    adapter = "unity",
                    command = "build"
                }
            }
        }
    }));
    Check(!longGameBuild.IsSuccess && longGameBuild.Message.Contains("30 minutes") &&
          specialistEngine.GetTools().Any(tool => tool.Name == "run_project_build"),
        "long Unity/Unreal builds remain available through direct approval but are not misrouted into the shorter specialist timeout");

    var unsafeBatch = specialistEngine.Execute("delegate_specialist_tasks", """
        {"tasks":[{"agent_id":"computer","description":"Pause for CAPTCHA","tool_name":"browser_handoff_to_user","arguments":{"reason":"captcha"}},{"agent_id":"research","description":"Continue another task","tool_name":"analyze_project_request","arguments":{"request":"A desktop app"}}]}
        """);
    Check(!unsafeBatch.IsSuccess && unsafeBatch.Message.Contains("delegated alone", StringComparison.OrdinalIgnoreCase),
        "specialist browser handoff cannot be mixed with parallel tasks");
}
finally
{
    if (Directory.Exists(specialistWorkspace))
        Directory.Delete(specialistWorkspace, recursive: true);
}

var deniedSpecialistEngine = new AgentToolEngine((_, _) => false);
var deniedSpecialistResult = deniedSpecialistEngine.Execute("delegate_specialist_tasks", """
    {"tasks":[{"agent_id":"research","description":"This delegation should be denied","tool_name":"analyze_project_request","arguments":{"request":"A Windows app"}}]}
    """);
Check(deniedSpecialistResult.IsSuccess &&
      deniedSpecialistResult.Message.Contains("Cancelled", StringComparison.OrdinalIgnoreCase),
    "specialist delegation records a denied task without invoking its handler");

Console.WriteLine("SHADOW memory/file/computer-control smoke tests passed.");


internal sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken) => responder(request);
}
