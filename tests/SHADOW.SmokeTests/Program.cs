using System.IO;
using System.Net.Http;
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

var sseFixture = """
data: {"choices":[{"delta":{"content":"Assalam "}}]}

data: {"choices":[{"delta":{"content":"alaikum"}}]}

data: {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"get_","arguments":"{\"city\":"}}]}}]}

data: {"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"name":"weather","arguments":"\"Karachi\"}"}}]}}]}

data: [DONE]

""";
var streamedDeltas = new System.Text.StringBuilder();
using (var streamContent = new StringContent(sseFixture, System.Text.Encoding.UTF8, "text/event-stream"))
{
    var parsedStream = await ChatStreamParser.ReadAsync(streamContent, delta => streamedDeltas.Append(delta), CancellationToken.None);
    Check(parsedStream.Content == "Assalam alaikum" && streamedDeltas.ToString() == parsedStream.Content,
        "chat SSE parser emits incremental text deltas in their original order");
    Check(parsedStream.ToolCalls is { ValueKind: System.Text.Json.JsonValueKind.Array } &&
          parsedStream.ToolCalls.Value.GetArrayLength() == 1 &&
          parsedStream.ToolCalls.Value[0].GetProperty("id").GetString() == "call_1" &&
          parsedStream.ToolCalls.Value[0].GetProperty("function").GetProperty("name").GetString() == "get_weather",
        "chat SSE parser assembles fragmented streamed tool-call IDs and function names");
    using var arguments = System.Text.Json.JsonDocument.Parse(
        parsedStream.ToolCalls!.Value[0].GetProperty("function").GetProperty("arguments").GetString()!);
    Check(arguments.RootElement.GetProperty("city").GetString() == "Karachi",
        "chat SSE parser assembles fragmented JSON tool arguments without corruption");
}
using (var jsonContent = new StringContent(
    """{"choices":[{"message":{"content":"JSON fallback","tool_calls":[{"id":"call_json","type":"function","function":{"name":"lookup","arguments":"{}"}}]}}]}""",
    System.Text.Encoding.UTF8,
    "application/json"))
{
    var fallback = await ChatStreamParser.ReadAsync(jsonContent, null, CancellationToken.None);
    Check(fallback.Content == "JSON fallback" &&
          fallback.ToolCalls is { ValueKind: System.Text.Json.JsonValueKind.Array } &&
          fallback.ToolCalls.Value[0].GetProperty("id").GetString() == "call_json",
        "chat parser remains compatible with providers that ignore streaming and return JSON");
}
using (var cancelledContent = new StringContent("data: [DONE]\n", System.Text.Encoding.UTF8, "text/event-stream"))
{
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    await CheckThrowsAsync<OperationCanceledException>(
        () => ChatStreamParser.ReadAsync(cancelledContent, null, cancelled.Token),
        "chat SSE parser honours cancellation before consuming another event");
}

var logSecret = "DO_NOT_LOG_SHADOW_TEST_SECRET";
try
{
    throw new InvalidOperationException(logSecret);
}
catch (Exception exception)
{
    AppLog.Error("smoke.log.sanitization", exception);
}
var diagnosticLogPath = Path.Combine(
    AppLog.GetLogDirectoryPath(),
    $"shadow-{DateTime.Now:yyyyMMdd}.log");
var diagnosticLog = await File.ReadAllTextAsync(diagnosticLogPath);
Check(diagnosticLog.Contains("smoke.log.sanitization", StringComparison.Ordinal) &&
      diagnosticLog.Contains("System.InvalidOperationException", StringComparison.Ordinal),
    "startup diagnostics record the exception type and event name");
Check(!diagnosticLog.Contains(logSecret, StringComparison.Ordinal),
    "diagnostic logs do not write exception messages that may contain secrets");

var soulTestRoot = Path.Combine(Path.GetTempPath(), "SHADOW-SOUL-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(soulTestRoot);
try
{
    var soulStore = new SoulProfileStore(soulTestRoot);
    var defaultSoul = soulStore.GetActiveProfile();
    Check(defaultSoul.Name == "SHADOW" && soulStore.GetProfiles().Count == 1,
        "Soul profile store creates a safe default SHADOW character on first use");

    var customSoul = soulStore.CreateProfile("Urdu Companion");
    Check(soulStore.GetActiveProfile().Id == customSoul.Id,
        "creating a character profile activates it");
    var editedSoul = soulStore.SaveProfile(customSoul with
    {
        Personality = "Friendly, patient, and precise.",
        ResponseStyle = "Reply in natural Pakistani Urdu unless asked otherwise.",
        BehaviorRules = "Never claim an action succeeded unless verified.",
        AvatarStyle = "Soft cyan holographic orb",
        Voice = "nova"
    });
    soulStore.SetActiveProfile(editedSoul.Id);
    var reloadedSoul = new SoulProfileStore(soulTestRoot).GetActiveProfile();
    Check(reloadedSoul.Name == "Urdu Companion" &&
          reloadedSoul.Personality == "Friendly, patient, and precise." &&
          reloadedSoul.ResponseStyle.Contains("Pakistani Urdu", StringComparison.Ordinal) &&
          reloadedSoul.AvatarStyle == "Soft cyan holographic orb" &&
          reloadedSoul.Voice == "nova",
        "Soul profile edits persist across store instances, including language style, avatar description, and voice");
    var soulInstruction = SoulProfileStore.BuildSystemInstruction(reloadedSoul);
    Check(soulInstruction.Contains("Urdu Companion", StringComparison.Ordinal) &&
          soulInstruction.Contains("Pakistani Urdu", StringComparison.Ordinal) &&
          soulInstruction.Contains("Never claim an action succeeded", StringComparison.Ordinal),
        "active Soul profile produces a system instruction for real chat behaviour");

    var duplicateRejected = false;
    try { soulStore.CreateProfile("urdu companion"); }
    catch (ArgumentException) { duplicateRejected = true; }
    Check(duplicateRejected, "Soul profile store rejects duplicate names without overwriting existing profiles");

    var invalidVoiceRejected = false;
    try { soulStore.SaveProfile(editedSoul with { Voice = "unsupported-voice" }); }
    catch (ArgumentException) { invalidVoiceRejected = true; }
    Check(invalidVoiceRejected, "Soul profile store validates voice choices");

    soulStore.DeleteProfile(editedSoul.Id);
    Check(soulStore.GetActiveProfile().Name == "SHADOW" && soulStore.GetProfiles().Count == 1,
        "deleting the active character safely selects the remaining default profile");

    var lastProfileRejected = false;
    try { soulStore.DeleteProfile(defaultSoul.Id); }
    catch (InvalidOperationException) { lastProfileRejected = true; }
    Check(lastProfileRejected, "Soul profile store prevents deleting the final remaining character");
}
finally
{
    if (Directory.Exists(soulTestRoot))
        Directory.Delete(soulTestRoot, recursive: true);
}

Check(MainWindowLayoutPolicy.ShouldShowNavigation(1440) &&
      MainWindowLayoutPolicy.ShouldShowContextPanel(1440),
    "wide dashboard keeps navigation and context panels visible");
Check(MainWindowLayoutPolicy.ShouldShowNavigation(1100) &&
      !MainWindowLayoutPolicy.ShouldShowContextPanel(1100),
    "medium dashboard hides the context panel but keeps navigation");
Check(!MainWindowLayoutPolicy.ShouldShowNavigation(900) &&
      !MainWindowLayoutPolicy.ShouldShowContextPanel(900),
    "minimum-width dashboard collapses both side panels");
Check(!MainWindowLayoutPolicy.ShouldShowNavigation(1019.9) &&
      MainWindowLayoutPolicy.ShouldShowNavigation(1020) &&
      !MainWindowLayoutPolicy.ShouldShowContextPanel(1219.9) &&
      MainWindowLayoutPolicy.ShouldShowContextPanel(1220),
    "dashboard responsive breakpoints behave consistently at their boundaries");

var observedRuntimeStates = new List<AssistantRuntimeState>();
void CaptureRuntimeState(AssistantRuntimeState state) => observedRuntimeStates.Add(state);
AssistantRuntime.StateChanged += CaptureRuntimeState;
try
{
    AssistantRuntime.SetState(AssistantRuntimeState.Thinking);
    AssistantRuntime.SetState(AssistantRuntimeState.Thinking);
    AssistantRuntime.SetState(AssistantRuntimeState.Working);
    AssistantRuntime.SetState(AssistantRuntimeState.Speaking);
    AssistantRuntime.SetState(AssistantRuntimeState.Listening);
    AssistantRuntime.SetState(AssistantRuntimeState.Error);
    AssistantRuntime.SetState(AssistantRuntimeState.Idle);
    Check(observedRuntimeStates.SequenceEqual(new[]
    {
        AssistantRuntimeState.Thinking,
        AssistantRuntimeState.Working,
        AssistantRuntimeState.Speaking,
        AssistantRuntimeState.Listening,
        AssistantRuntimeState.Error,
        AssistantRuntimeState.Idle
    }), "shared assistant runtime publishes real state changes and suppresses duplicate notifications");
    Check(AssistantRuntime.Current == AssistantRuntimeState.Idle,
        "shared assistant runtime exposes the current state after transitions");
}
finally
{
    AssistantRuntime.StateChanged -= CaptureRuntimeState;
    AssistantRuntime.SetState(AssistantRuntimeState.Idle);
}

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

    await skillStore.DeleteAsync(skillId);
    Check((await skillStore.SearchAsync()).Count == 0,
        "skill library deletes the selected skill by ID");
    Check((await practiceStore.SearchAsync(skillId)).Count == 0,
        "deleting a skill atomically removes its dependent practice reviews");

    var lessonStore = new CourseLessonStore(tempDirectory);
    var lessonId = await lessonStore.SaveAsync("DaVinci Resolve Color Basics",
        "https://www.youtube.com/watch?v=example", "YouTube", "Color wheels",
        "Adjust lift, gamma, and gain independently.", "Use scopes to check exposure.", 125, 210);
    var lessons = await lessonStore.SearchAsync("gamma");
    Check(lessons.Count == 1 && lessons[0].Id == lessonId &&
          lessons[0].StartSeconds == 125 && lessons[0].EndSeconds == 210 &&
          lessons[0].SourceUrl.Contains("youtube.com"),
        "course notebook stores searchable transcript excerpts with source URL and time range");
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

    var srtSample = "1\n00:00:01,200 --> 00:00:03,400\n<b>Hello</b> &amp; welcome\n\n2\n00:00:04,000 --> 00:00:06,000\nSecond caption\n";
    var parsedSrt = TranscriptImportService.Parse(srtSample);
    Check(parsedSrt.Count == 1 && parsedSrt[0].StartSeconds == 1 && parsedSrt[0].EndSeconds == 6 &&
          parsedSrt[0].Text.Contains("Hello & welcome") && parsedSrt[0].Text.Contains("Second caption"),
        "SRT import parses timestamps, strips markup, and decodes caption entities");
    var vttSample = "WEBVTT\n\n00:00:02.000 --> 00:00:04.500 align:start\nFirst line\n\n00:00:05.000 --> 00:00:07.000\nSecond line\n";
    var parsedVtt = TranscriptImportService.Parse(vttSample);
    Check(parsedVtt.Count == 1 && parsedVtt[0].StartSeconds == 2 && parsedVtt[0].EndSeconds == 7,
        "WebVTT import accepts cue settings and preserves timestamp ranges");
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

    var store = new MemoryStore(tempDirectory);
    Check((await store.ListAsync()).Count == 0, "new memory store starts empty");

    var id = await store.AddAsync("  Personal  ", "  User-selected test memory  ");
    var entries = await store.ListAsync();
    Check(entries.Count == 1, "memory add is persisted and listed");
    Check(entries[0].Id == id && entries[0].Category == "Personal" &&
          entries[0].Content == "User-selected test memory", "memory values are trimmed and preserved");
    var updated = await store.UpdateAsync(id, "  Work  ", "  Updated memory text  ");
    var edited = (await store.ListAsync()).Single();
    Check(updated && edited.Id == id && edited.Category == "Work" &&
          edited.Content == "Updated memory text",
        "memory update edits the selected entry without changing its identity");
    Check(!await store.UpdateAsync(id + 999, "Work", "Missing entry"),
        "memory update reports when the selected entry no longer exists");
    await CheckThrowsAsync<ArgumentException>(
        () => store.UpdateAsync(id, "Work", " "),
        "memory update rejects empty content");
    await CheckThrowsAsync<ArgumentException>(
        () => store.UpdateAsync(id, "Work", new string('x', 2001)),
        "memory update rejects oversized content");
    Check(await store.UpdateAsync(id, "Personal", "User-selected test memory"),
        "memory update can restore the original category and content for subsequent search checks");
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
    var settingsMarkup = File.ReadAllText(Path.Combine(
        Directory.GetCurrentDirectory(), "src", "SHADOW.Desktop", "SettingsWindow.xaml"));
    Check(settingsMarkup.Contains("Automatically detect speech language", StringComparison.Ordinal) &&
          settingsMarkup.Contains("Tag=\"auto\"", StringComparison.Ordinal),
        "speech settings expose automatic language detection for mixed Urdu and English speech");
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

    var blockedBrowserAddresses = new[]
    {
        "0.0.0.0", "10.0.0.1", "100.64.0.1", "127.0.0.1", "169.254.1.1",
        "172.16.0.1", "192.0.2.1", "192.168.1.1", "198.18.0.1",
        "198.51.100.1", "203.0.113.1", "224.0.0.1", "240.0.0.1",
        "::", "::1", "fc00::1", "fe80::1", "ff02::1", "2001:db8::1",
        "2001:2::1", "2002::1", "::ffff:127.0.0.1", "::ffff:192.168.1.1"
    };
    foreach (var address in blockedBrowserAddresses)
        Check(BrowserAutomationService.IsNonPublic(System.Net.IPAddress.Parse(address)),
            $"browser destination policy blocks non-public address {address}");
    Check(!BrowserAutomationService.IsNonPublic(System.Net.IPAddress.Parse("1.1.1.1")) &&
          !BrowserAutomationService.IsNonPublic(System.Net.IPAddress.Parse("2606:4700:4700::1111")),
        "browser destination policy allows representative public IPv4 and IPv6 addresses");
    await CheckThrowsAsync<ArgumentException>(
        () => BrowserAutomationService.ValidatePublicWebAsync("https://192.0.2.1"),
        "browser request policy blocks IPv4 documentation/reserved ranges");
    await CheckThrowsAsync<ArgumentException>(
        () => BrowserAutomationService.ValidatePublicWebAsync("https://[::ffff:127.0.0.1]"),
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


var speechTestRoot = Path.Combine(Path.GetTempPath(), "SHADOW-SPEECH-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(speechTestRoot);
try
{
    var wavPath = Path.Combine(speechTestRoot, "sample.wav");
    await File.WriteAllBytesAsync(wavPath, [0x52, 0x49, 0x46, 0x46]);
    var speechHandler = new StubHttpMessageHandler(async request =>
    {
        var body = await request.Content!.ReadAsStringAsync();
        Check(request.RequestUri!.AbsoluteUri == "https://speech.example/v1/audio/transcriptions",
            "Urdu transcription targets the configured HTTPS provider endpoint");
        Check(request.Headers.Authorization?.Scheme == "Bearer" &&
              request.Headers.Authorization.Parameter == "test-api-key",
            "Urdu transcription sends the configured API key as a bearer credential");
        Check(body.Contains("test-urdu-model", StringComparison.Ordinal) &&
              body.Contains("ur", StringComparison.Ordinal) &&
              body.Contains("model", StringComparison.OrdinalIgnoreCase) &&
              body.Contains("language", StringComparison.OrdinalIgnoreCase),
            "Urdu transcription explicitly sends the selected model and Urdu language code");
        Check(body.Contains("sample.wav", StringComparison.Ordinal),
            "Urdu transcription uploads the selected WAV recording");
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent("{\"text\":\"السلام علیکم\"}", System.Text.Encoding.UTF8, "application/json")
        };
    });
    using (var speechClient = new HttpClient(speechHandler))
    {
        var transcript = await new CloudSpeechTranscriptionService(speechClient)
            .TranscribeAsync(wavPath, "https://speech.example/v1", "test-api-key", "test-urdu-model");
        Check(transcript == "السلام علیکم",
            "Urdu transcription returns the provider's Urdu text without language substitution");
    }

    Check(CloudSpeechTranscriptionService.ResolveLanguageCode("ur-PK") == "ur" &&
          CloudSpeechTranscriptionService.ResolveLanguageCode("en-US") == "en" &&
          CloudSpeechTranscriptionService.ResolveLanguageCode("auto") is null,
        "speech transcription maps selected cultures to provider language codes and supports automatic detection");
    await CheckThrowsAsync<ArgumentException>(
        () => Task.Run(() => CloudSpeechTranscriptionService.ResolveLanguageCode("not-a-real-culture")),
        "speech transcription rejects invalid recognition cultures before sending audio");

    var autoDetectionHandler = new StubHttpMessageHandler(async request =>
    {
        var body = await request.Content!.ReadAsStringAsync();
        Check(!body.Contains("name=\"language\"", StringComparison.OrdinalIgnoreCase),
            "automatic speech detection omits the forced language field");
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent("{\"text\":\"Hello السلام\"}", System.Text.Encoding.UTF8, "application/json")
        };
    });
    using (var autoClient = new HttpClient(autoDetectionHandler))
    {
        var mixedTranscript = await new CloudSpeechTranscriptionService(autoClient)
            .TranscribeAsync(wavPath, "https://speech.example/v1", "test-api-key", "test-model", "auto");
        Check(mixedTranscript == "Hello السلام",
            "automatic transcription preserves mixed English and Urdu provider output");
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

Check(AvatarAppearancePolicy.ResolveAccent("blue cyan holographic").ToString() == "#FF61D9FF",
    "avatar appearance resolves cyan holographic styling");
Check(AvatarAppearancePolicy.ResolveAccent("mystic violet orb").ToString() == "#FFB391FF",
    "avatar appearance resolves violet styling");
Check(AvatarAppearancePolicy.ResolveAccent("emerald green assistant").ToString() == "#FF67E6B2",
    "avatar appearance resolves emerald styling");
Check(AvatarAppearancePolicy.ResolveAccent("gold amber light").ToString() == "#FFFFC46B",
    "avatar appearance resolves warm gold styling");
Check(AvatarAppearancePolicy.ResolveAccent("unspecified style") == AvatarAppearancePolicy.DefaultAccent,
    "unknown avatar descriptions safely use the default accent");

Check(BrowserWorkflowCheckpointPolicy.ShouldContinue(true),
    "browser workflow continues only after a checkpoint is successfully audited");
Check(!BrowserWorkflowCheckpointPolicy.ShouldContinue(false),
    "browser workflow stops before the next step when checkpoint audit persistence fails");
Check(BrowserSessionRecoveryPolicy.CanReuseSession(true, true, true),
    "browser session reuses a live page with a connected browser and context");
Check(!BrowserSessionRecoveryPolicy.CanReuseSession(true, false, true),
    "browser session is rebuilt when the browser process has disconnected");
Check(!BrowserSessionRecoveryPolicy.CanReuseSession(false, true, true),
    "browser session is rebuilt when the active page has closed");
Check(!BrowserSessionRecoveryPolicy.CanReuseSession(true, true, false),
    "browser session is rebuilt when its context is unavailable");

Check(!BrowserClickSafetyPolicy.TryGetBlockReason("button", "button", "", "Search", "", "Search", "", "", out _),
    "browser click policy allows ordinary non-submitting search buttons");
Check(BrowserClickSafetyPolicy.TryGetBlockReason("button", "submit", "", "Continue", "", "Continue", "", "", out _),
    "browser click policy blocks generic form submission buttons");
Check(BrowserClickSafetyPolicy.TryGetBlockReason("button", "button", "", "", "", "Delete account", "", "", out _),
    "browser click policy blocks destructive account actions");
Check(BrowserClickSafetyPolicy.TryGetBlockReason("a", "", "link", "", "", "Pay now", "https://shop.example/pay", "", out _),
    "browser click policy blocks payment links");
Check(BrowserClickSafetyPolicy.TryGetBlockReason("button", "button", "", "", "", "Publish post", "", "", out _),
    "browser click policy blocks externally visible publishing actions");
Check(BrowserClickSafetyPolicy.TryGetBlockReason("a", "", "link", "", "", "Continue", "", "https://shop.example/checkout", out _),
    "browser click policy inspects form action destinations before clicking");

var firstMicFailure = new IOException("first capture failure");
var laterMicFailure = new InvalidOperationException("later capture failure");
Check(ReferenceEquals(MicrophoneFailurePolicy.PreserveFirst(null, firstMicFailure), firstMicFailure) &&
      ReferenceEquals(MicrophoneFailurePolicy.PreserveFirst(firstMicFailure, laterMicFailure), firstMicFailure),
    "microphone failure policy preserves the first actionable device or recording error");
var notificationCount = 0;
Action<Exception> failingObserver = _ => throw new InvalidOperationException("observer failure");
Action<Exception> healthyObserver = exception =>
{
    if (ReferenceEquals(exception, firstMicFailure))
        notificationCount++;
};
MicrophoneFailurePolicy.NotifySafely(
    failingObserver + healthyObserver,
    firstMicFailure);
Check(notificationCount == 1,
    "microphone failure notifications isolate faulty observers and still notify later subscribers");
var cleanupOrder = new List<string>();
var cleanupFirstFailure = new IOException("first cleanup failure");
var cleanupLaterFailure = new InvalidOperationException("later cleanup failure");
var cleanupResult = MicrophoneFailurePolicy.RunCleanupSafely(
    null,
    () => { cleanupOrder.Add("first"); throw cleanupFirstFailure; },
    () => { cleanupOrder.Add("second"); throw cleanupLaterFailure; },
    () => cleanupOrder.Add("third"));
Check(cleanupOrder.SequenceEqual(new[] { "first", "second", "third" }) &&
      ReferenceEquals(cleanupResult, cleanupFirstFailure),
    "microphone cleanup attempts every resource after failures and preserves the first cleanup error");

using (var microphoneReadContract = new MicrophoneAudioStream(0))
{
    Check(microphoneReadContract.Read(Array.Empty<byte>(), 0, 0) == 0,
        "microphone stream returns immediately for a zero-length read");
    var invalidReadRejected = false;
    try { microphoneReadContract.Read(Array.Empty<byte>(), 0, 1); }
    catch (ArgumentOutOfRangeException) { invalidReadRejected = true; }
    Check(invalidReadRejected,
        "microphone stream rejects read ranges beyond the destination buffer");
}

Check(VoiceOperationPolicy.CanStartCapture(false, false, false, false),
    "voice capture can start when no voice operation is active");
Check(!VoiceOperationPolicy.CanStartCapture(false, false, false, true),
    "voice capture is blocked while speech playback is active");
Check(!VoiceOperationPolicy.CanStartCapture(true, false, false, false),
    "voice capture policy prevents overlapping local listening");
Check(!VoiceOperationPolicy.CanStartCapture(false, true, false, false),
    "voice capture policy prevents overlapping cloud recording");
Check(!VoiceOperationPolicy.CanStartCapture(false, false, true, false),
    "voice capture policy prevents overlapping cloud transcription");
Check(VoiceOperationPolicy.CanOfferCloudCapture(true, true, false, false) &&
      !VoiceOperationPolicy.CanOfferCloudCapture(false, true, false, false) &&
      !VoiceOperationPolicy.CanOfferCloudCapture(true, false, false, false) &&
      !VoiceOperationPolicy.CanOfferCloudCapture(true, true, true, false),
    "online microphone capture is offered only when a device exists, the feature is enabled, and no recording is active");
var voiceMarkup = File.ReadAllText(Path.Combine(
    Directory.GetCurrentDirectory(), "src", "SHADOW.Desktop", "VoiceWindow.xaml"));
Check(voiceMarkup.Contains("Microphone is optional", StringComparison.Ordinal) &&
      voiceMarkup.Contains("Type or paste your command", StringComparison.Ordinal) &&
      voiceMarkup.Contains("TranscriptBox", StringComparison.Ordinal),
    "voice window exposes a typed command fallback when microphone hardware is missing");
Check(VoiceOperationPolicy.CanStartSpeech(false, false, false),
    "speech playback can start when microphone operations are idle");
Check(!VoiceOperationPolicy.CanStartSpeech(true, false, false) &&
      !VoiceOperationPolicy.CanStartSpeech(false, true, false) &&
      !VoiceOperationPolicy.CanStartSpeech(false, false, true),
    "speech playback is blocked during local listening, cloud recording, and transcription");

var lowResourceProfile = AdaptivePerformancePolicy.Create(4L * 1024 * 1024 * 1024, 2);
Check(lowResourceProfile.Tier == PerformanceTier.LowResource &&
      !lowResourceProfile.EnableAmbientAnimations &&
      lowResourceProfile.MetricsRefreshInterval == TimeSpan.FromSeconds(5),
    "adaptive hardware policy selects low-overhead mode for a 4 GB dual-core PC");
var balancedProfile = AdaptivePerformancePolicy.Create(8L * 1024 * 1024 * 1024, 4);
Check(balancedProfile.Tier == PerformanceTier.Balanced &&
      balancedProfile.EnableAmbientAnimations &&
      balancedProfile.MetricsRefreshInterval == TimeSpan.FromSeconds(3),
    "adaptive hardware policy selects balanced mode for an everyday 8 GB quad-core PC");
var highPerformanceProfile = AdaptivePerformancePolicy.Create(16L * 1024 * 1024 * 1024, 8);
Check(highPerformanceProfile.Tier == PerformanceTier.HighPerformance &&
      highPerformanceProfile.EnableAmbientAnimations &&
      highPerformanceProfile.MetricsRefreshInterval == TimeSpan.FromSeconds(2),
    "adaptive hardware policy enables the full experience on higher-spec PCs");
var lowMemoryProfile = AdaptivePerformancePolicy.Create(5L * 1024 * 1024 * 1024, 8);
Check(lowMemoryProfile.Tier == PerformanceTier.LowResource,
    "adaptive hardware policy prioritizes memory limits even with many CPU cores");
var invalidHardwareRejected = false;
try { AdaptivePerformancePolicy.Create(0, 4); }
catch (ArgumentOutOfRangeException) { invalidHardwareRejected = true; }
Check(invalidHardwareRejected, "adaptive hardware policy rejects invalid memory measurements");

var discoveredDevices = MicrophoneDeviceDiscovery.Discover(
    3,
    index => index switch
    {
        0 => "USB Microphone",
        1 => throw new IOException("device driver unavailable"),
        2 => "Headset Microphone",
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    });
Check(discoveredDevices.Count == 2 &&
      discoveredDevices[0].DeviceNumber == 0 &&
      discoveredDevices[0].Name == "USB Microphone" &&
      discoveredDevices[1].DeviceNumber == 2 &&
      discoveredDevices[1].Name == "Headset Microphone",
    "microphone discovery skips one failing driver and still exposes healthy devices");
Check(MicrophoneDeviceDiscovery.CreateSignature(discoveredDevices) ==
      "0:USB Microphone|2:Headset Microphone",
    "microphone device signature is stable and excludes unavailable devices");
Check(MicrophoneDeviceDiscovery.Discover(0, _ => throw new InvalidOperationException()).Count == 0,
    "microphone discovery safely supports PCs with no input devices");
var microphoneDiscoveryFailures = new List<int>();
var partiallyAvailableDevices = MicrophoneDeviceDiscovery.Discover(
    2,
    index => index == 0 ? throw new IOException("device removed") : "Working microphone",
    (index, _) => microphoneDiscoveryFailures.Add(index));
Check(partiallyAvailableDevices.Count == 1 &&
      partiallyAvailableDevices[0].DeviceNumber == 1 &&
      microphoneDiscoveryFailures.SequenceEqual(new[] { 0 }),
    "microphone discovery reports an unavailable device without blocking remaining devices");

Console.WriteLine("SHADOW memory/file/computer-control smoke tests passed.");


internal sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken) => responder(request);
}
