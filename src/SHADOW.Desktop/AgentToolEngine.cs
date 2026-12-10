using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Playwright;

namespace SHADOW.Desktop;

/// <summary>
/// A deliberately small, permission-gated tool registry for SHADOW's agent runtime.
/// Model output is treated as untrusted data; every invocation is validated locally.
/// </summary>
internal sealed class AgentToolEngine
{
    private readonly Func<string, string, bool> _requestApproval;
    private readonly CancellationToken _cancellationToken;
    private readonly CodingAgentRetryGuard _codingRetryGuard;
    private readonly Func<string, string, string, string, CancellationToken, Task<string>> _runBuild;
    private readonly Func<string, string, string?> _validateToolchain;
    private readonly string _auditPath;
    private readonly CourseLessonStore _courseLessonStore;
    private readonly SkillLibraryStore _skillLibraryStore;
    private readonly AgentCoordinator? _specialistCoordinator;
    private readonly Action<string>? _progressReporter;
    private readonly bool _usesDefaultBuildRunner;

    public AgentToolEngine(
        Func<string, string, bool> requestApproval,
        CancellationToken cancellationToken = default,
        CodingAgentRetryGuard? codingRetryGuard = null,
        CourseLessonStore? courseLessonStore = null,
        SkillLibraryStore? skillLibraryStore = null,
        Func<string, string, string, string, CancellationToken, Task<string>>? buildRunner = null,
        Func<string, string, string?>? toolchainValidator = null,
        string? auditPath = null,
        bool enableSpecialistDelegation = true,
        Action<string>? progressReporter = null)
    {
        _requestApproval = requestApproval ?? throw new ArgumentNullException(nameof(requestApproval));
        _cancellationToken = cancellationToken;
        _codingRetryGuard = codingRetryGuard ?? new CodingAgentRetryGuard();
        _courseLessonStore = courseLessonStore ?? new CourseLessonStore();
        _skillLibraryStore = skillLibraryStore ?? new SkillLibraryStore();
        _runBuild = buildRunner ?? ProjectBuildAdapters.RunAsync;
        _usesDefaultBuildRunner = buildRunner is null;
        _progressReporter = progressReporter;
        _validateToolchain = toolchainValidator ?? ProjectBuildAdapters.ValidateToolchain;
        _auditPath = string.IsNullOrWhiteSpace(auditPath)
            ? ComputerControlWindow.AuditPath
            : Path.GetFullPath(auditPath);

        if (enableSpecialistDelegation)
        {
            var profiles = DefaultAgentProfiles.Create();
            var handlers = profiles.ToDictionary(
                profile => profile.Id,
                profile => (Func<AgentTask, string?, CancellationToken, Task<AgentExecutionResult>>)
                    ((task, inputJson, token) => ExecuteSpecialistTaskAsync(profile, task, inputJson, token,
                        message => AgentCoordinator.ReportProgress(task, message))),
                StringComparer.OrdinalIgnoreCase);
            _specialistCoordinator = new AgentCoordinator(
                profiles,
                handlers,
                (profile, task) => _requestApproval(
                    $"Delegate task to {profile.DisplayName}",
                    task.Description),
                maxParallel: AgentCoordinator.GetRecommendedParallelism(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes),
                executionTimeout: TimeSpan.FromMinutes(6));
        }
    }

    public IReadOnlyList<AgentToolDefinition> GetTools() =>
    [
        new("review_failed_fix", "Review a failed, user-approved fix attempt by comparing the supplied change summary with fresh bounded build diagnostics and workspace source excerpts. Read-only: does not edit files or run commands; any revised edit must be separately proposed and approved through apply_fix_and_verify.",
            """{"type":"object","properties":{"workspace":{"type":"string","description":"Absolute existing workspace folder"},"output":{"type":"string","minLength":1,"maxLength":12000,"description":"Latest build or test output"},"previous_change_summary":{"type":"string","minLength":1,"maxLength":2000,"description":"Brief explanation of the last reviewed change and what it attempted to fix"}},"required":["workspace","output","previous_change_summary"],"additionalProperties":false}"""),
        new("inspect_build_diagnostic_source", "Analyze bounded .NET/MSBuild, MSVC, TypeScript, GCC/Clang, Dart, and Rust diagnostics; read a small source excerpt around supported file/line locations from the selected workspace. Refuses paths outside the workspace, unsupported files, reparse points, and files over 64 KB. Does not edit files or execute commands.",
            """{"type":"object","properties":{"workspace":{"type":"string","description":"Absolute existing workspace folder"},"output":{"type":"string","minLength":1,"maxLength":12000,"description":"Build output containing file and line diagnostics"}},"required":["workspace","output"],"additionalProperties":false}"""),
        new("discover_toolchains", "Check whether known SDKs and build tools are present for a project profile. Read-only; does not execute programs or install anything.",
            """{"type":"object","properties":{"profile_id":{"type":"string","maxLength":80,"description":"Profile ID from project analysis, or all to inventory all known tools"}},"additionalProperties":false}"""),
        new("open_project_in_ide", "Open an existing project folder or solution inside the selected workspace using an installed Visual Studio, VS Code, or Android Studio. Launches the IDE only; does not automate its editor UI.",
            """{"type":"object","properties":{"workspace":{"type":"string","description":"Absolute existing workspace folder"},"project_path":{"type":"string","description":"Relative project folder or solution file"},"ide":{"type":"string","enum":["visual-studio","vs-code","android-studio"]}},"required":["workspace","project_path","ide"],"additionalProperties":false}"""),
        new("create_ios_build_handoff", "Create an approval-gated Markdown handoff document for building and signing an iOS project on macOS with Xcode. This does not run Xcode or claim an iOS build succeeded.",
            """{"type":"object","properties":{"workspace":{"type":"string","description":"Absolute existing workspace folder"},"project_path":{"type":"string","description":"Project directory relative to the workspace"}},"required":["workspace","project_path"],"additionalProperties":false}"""),
        new("analyze_project_request", "Classify a software project request and recommend a platform-specific stack, SDKs, deliverables, and constraints. Analysis only; does not install tools or modify files.",
            """{"type":"object","properties":{"request":{"type":"string","minLength":1,"maxLength":4000,"description":"Plain-language description of the software the user wants built"}},"required":["request"],"additionalProperties":false}"""),
        new("save_learned_skill", "Save a reusable skill distilled from a user-provided lesson or demonstration into SHADOW's local skill library. Requires explicit approval; this stores procedural notes and does not train model weights.",
            """{"type":"object","properties":{"name":{"type":"string","minLength":1,"maxLength":120},"category":{"type":"string","minLength":1,"maxLength":60},"source":{"type":"string","maxLength":500},"summary":{"type":"string","minLength":1,"maxLength":4000},"techniques":{"type":"string","minLength":1,"maxLength":8000},"examples":{"type":"string","maxLength":8000}},"required":["name","category","summary","techniques"],"additionalProperties":false}"""),
        new("capture_skill_from_lesson", "Create a reusable skill from an exact saved course lesson excerpt. SHADOW shows the lesson source, transcript excerpt, notes, and proposed skill for explicit approval; the saved skill retains the lesson URL and time range. This stores notes, not model training.",
            """{"type":"object","properties":{"lesson_id":{"type":"integer","minimum":1},"name":{"type":"string","minLength":1,"maxLength":120},"category":{"type":"string","minLength":1,"maxLength":60},"summary":{"type":"string","minLength":1,"maxLength":2000},"techniques":{"type":"string","minLength":1,"maxLength":4000},"examples":{"type":"string","maxLength":2000}},"required":["lesson_id","name","category","summary","techniques"],"additionalProperties":false}"""),
        new("search_learned_skills", "Search SHADOW's saved procedural skills by topic or category. Read-only.",
            """{"type":"object","properties":{"query":{"type":"string","maxLength":200},"category":{"type":"string","maxLength":60},"limit":{"type":"integer","minimum":1,"maximum":50}},"additionalProperties":false}"""),
        new("revise_learned_skill", "Prepare a reviewed revision of a saved skill. The exact previous version and proposal are shown for explicit approval; the source attribution is preserved, the update creates a new local version, and a stale review cannot overwrite a newer edit.",
            """{"type":"object","properties":{"skill_id":{"type":"integer","minimum":1},"expected_updated_utc":{"type":"string","minLength":20,"maxLength":40,"format":"date-time"},"name":{"type":"string","minLength":1,"maxLength":120},"category":{"type":"string","minLength":1,"maxLength":60},"summary":{"type":"string","minLength":1,"maxLength":4000},"techniques":{"type":"string","minLength":1,"maxLength":8000},"examples":{"type":"string","maxLength":8000}},"required":["skill_id","expected_updated_utc","name","category","summary","techniques"],"additionalProperties":false}"""),
        new("list_skill_versions", "List saved versions of one skill, including source attribution and revision time. Read-only.",
            """{"type":"object","properties":{"skill_id":{"type":"integer","minimum":1},"limit":{"type":"integer","minimum":1,"maximum":50}},"required":["skill_id"],"additionalProperties":false}"""),
        new("delete_learned_skill", "Delete one saved skill by its exact numeric ID after explicit user approval.",
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1}},"required":["id"],"additionalProperties":false}"""),
        new("record_skill_practice", "Record the outcome and user feedback from applying a saved skill. Requires explicit approval; this creates a review record and does not modify the saved skill automatically.",
            """{"type":"object","properties":{"skill_id":{"type":"integer","minimum":1},"task":{"type":"string","minLength":1,"maxLength":1000},"outcome":{"type":"string","enum":["success","partial","failed"]},"rating":{"type":"integer","minimum":1,"maximum":5},"feedback":{"type":"string","minLength":1,"maxLength":3000}},"required":["skill_id","task","outcome","rating","feedback"],"additionalProperties":false}"""),
        new("search_skill_practice", "Read recent practice and feedback records for a saved skill. Read-only.",
            """{"type":"object","properties":{"skill_id":{"type":"integer","minimum":1},"limit":{"type":"integer","minimum":1,"maximum":50}},"required":["skill_id"],"additionalProperties":false}"""),
        new("save_course_lesson", "Save one reviewed transcript or caption excerpt with its HTTPS source, section, and time range into the local course notebook. Requires explicit approval; only the supplied excerpt is stored, not an entire video.",
            """{"type":"object","properties":{"title":{"type":"string","minLength":1,"maxLength":200},"source_url":{"type":"string","minLength":1,"maxLength":2048},"platform":{"type":"string","minLength":1,"maxLength":40},"section":{"type":"string","maxLength":200},"transcript":{"type":"string","minLength":1,"maxLength":8000},"notes":{"type":"string","maxLength":4000},"start_seconds":{"type":"integer","minimum":0},"end_seconds":{"type":"integer","minimum":0,"maximum":86400}},"required":["title","source_url","platform","transcript","start_seconds","end_seconds"],"additionalProperties":false}"""),
        new("search_course_lessons", "Search saved course transcript excerpts and notes. Read-only.",
            """{"type":"object","properties":{"query":{"type":"string","maxLength":200},"limit":{"type":"integer","minimum":1,"maximum":50}},"additionalProperties":false}"""),
        new("start_or_resume_course", "Create or resume a local study checkpoint for an HTTPS course or video URL. Requires approval; it records progress only and does not download or analyze the video.",
            """{"type":"object","properties":{"title":{"type":"string","minLength":1,"maxLength":200},"source_url":{"type":"string","minLength":1,"maxLength":2048},"platform":{"type":"string","minLength":1,"maxLength":40}},"required":["title","source_url","platform"],"additionalProperties":false}"""),
        new("update_course_progress", "Update one saved course checkpoint after reviewing completed material. Requires approval; progress never moves backwards.",
            """{"type":"object","properties":{"id":{"type":"integer","minimum":1},"completed_seconds":{"type":"integer","minimum":0,"maximum":86400},"status":{"type":"string","enum":["active","paused","completed"]},"notes":{"type":"string","maxLength":1000}},"required":["id","completed_seconds","status"],"additionalProperties":false}"""),
        new("search_course_progress", "List saved course study checkpoints and resume positions. Read-only.",
            """{"type":"object","properties":{"query":{"type":"string","maxLength":200},"limit":{"type":"integer","minimum":1,"maximum":50}},"additionalProperties":false}"""),
        new("open_browser", "Open a validated HTTPS website in the default browser.",
            """{"type":"object","properties":{"url":{"type":"string","description":"HTTPS URL to open"}},"required":["url"],"additionalProperties":false}"""),
        new("launch_app", "Launch one of SHADOW's explicitly allow-listed Windows applications.",
            """{"type":"object","properties":{"app":{"type":"string","enum":["calc.exe","notepad.exe","explorer.exe"]}},"required":["app"],"additionalProperties":false}"""),
        new("search_files", "Search a user-approved folder for file names and optional text content. Read-only; returns at most 15 matching paths.",
            """{"type":"object","properties":{"folder":{"type":"string","description":"Absolute existing folder path to search"},"name_filter":{"type":"string","description":"Optional substring to match in file names"},"content_filter":{"type":"string","description":"Optional text to find inside supported text and document files"}},"required":["folder"],"additionalProperties":false}"""),
        new("read_text_file", "Read a user-approved small text or source-code file. Maximum 64 KB; executable and binary files are refused.",
            """{"type":"object","properties":{"path":{"type":"string","description":"Absolute path to a supported text file"}},"required":["path"],"additionalProperties":false}"""),
        new("apply_workspace_edit", "Apply an exact reviewed text replacement to an existing source/project file inside the selected workspace. Requires exact current file content, creates a recoverable backup, and requires user approval.",
            """{"type":"object","properties":{"workspace":{"type":"string","description":"Absolute existing workspace folder"},"relative_path":{"type":"string","description":"Relative existing source file path"},"expected_content":{"type":"string","description":"Complete current file content read from the workspace"},"replacement_content":{"type":"string","description":"Complete proposed replacement file content"}},"required":["workspace","relative_path","expected_content","replacement_content"],"additionalProperties":false}"""),
        new("apply_fix_and_verify", "Apply one exact reviewed source edit with a recoverable backup. Each edit, build, and test requires separate approval; a conversation allows at most two repair proposals. Stops on failure with bounded diagnostics and never auto-applies a retry.",
            """{"type":"object","properties":{"workspace":{"type":"string","description":"Absolute existing workspace folder"},"relative_path":{"type":"string","description":"Relative existing source file path"},"expected_content":{"type":"string","description":"Complete current file content"},"replacement_content":{"type":"string","description":"Complete reviewed replacement file content"},"project_path":{"type":"string","description":"Project directory relative to workspace"},"adapter":{"type":"string","enum":["dotnet","node","flutter","gradle","android-native","python","cargo","go"]}},"required":["workspace","relative_path","expected_content","replacement_content","project_path","adapter"],"additionalProperties":false}"""),
        new("create_svg_design", "Create a standalone vector graphic as a validated SVG file inside the selected workspace. Requires user approval, never overwrites files, and blocks scripts, event handlers, external resources, and oversized canvases. Open the saved SVG in a browser or installed design editor to review it.",
            """{"type":"object","properties":{"workspace":{"type":"string","description":"Absolute existing workspace folder"},"relative_path":{"type":"string","minLength":1,"maxLength":240,"description":"New relative file path ending in .svg"},"svg":{"type":"string","minLength":1,"maxLength":131072,"description":"Complete standalone SVG markup using the standard SVG namespace"}}, "required":["workspace","relative_path","svg"],"additionalProperties":false}"""),
        new("create_workspace_file", "Create a new source or project text file inside an existing selected workspace. Never overwrites existing files.",
            """{"type":"object","properties":{"workspace":{"type":"string","description":"Absolute path to an existing workspace folder"},"relative_path":{"type":"string","description":"New relative file path, such as src/App.cs"},"content":{"type":"string","description":"Complete text content of the new file"}},"required":["workspace","relative_path","content"],"additionalProperties":false}"""),
        new("run_project_build", "Run a supported Node/npm, Flutter, generic Gradle, native Android Gradle, Python, Rust, Go, Unity, or Unreal build adapter in an approved workspace. Game-engine builds package Windows x64 only; project scripts may execute code and require explicit approval.",
            """{"type":"object","properties":{"workspace":{"type":"string","description":"Absolute workspace folder"},"project_path":{"type":"string","description":"Project directory relative to the workspace"},"adapter":{"type":"string","enum":["node","flutter","gradle","android-native","python","cargo","go","unity","unreal"]},"command":{"type":"string","enum":["build","test"]}},"required":["workspace","project_path","adapter","command"],"additionalProperties":false}"""),
        new("run_dotnet_build", "Run dotnet build or dotnet test for an existing .csproj or .sln inside an approved workspace. Project build targets may execute code.",
            """{"type":"object","properties":{"workspace":{"type":"string","description":"Absolute path to the workspace folder"},"project_path":{"type":"string","description":"Relative .csproj or .sln path inside the workspace"},"command":{"type":"string","enum":["build","test"]}},"required":["workspace","project_path","command"],"additionalProperties":false}"""),
        new("browser_navigate", "Navigate a selected installed browser (Chrome, Edge, Firefox, Chromium, Brave, Opera, Vivaldi, or WebKit) to a public HTTP or HTTPS website after user approval (HTTP requires an insecure-connection warning).",
            """{"type":"object","properties":{"url":{"type":"string","description":"Public HTTP or HTTPS URL to visit; HTTP is unencrypted and requires a warning."},"browser":{"type":"string","enum":["auto","chrome","edge","firefox","chromium","brave","opera","vivaldi","webkit"],"description":"Browser to use; auto selects an installed supported browser"}},"required":["url"],"additionalProperties":false}"""),
        new("browser_read_page", "Read visible text from the current SHADOW browser page, up to 8000 characters, after user approval.",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        new("browser_click", "Click exactly one element selected by a CSS selector on the current SHADOW browser page after user approval. Do not use for payments, purchases, account deletion or other sensitive actions.",
            """{"type":"object","properties":{"selector":{"type":"string","description":"CSS selector matching exactly one element"}},"required":["selector"],"additionalProperties":false}"""),
        new("browser_fill", "Fill exactly one editable non-sensitive text field on the current browser page after user approval. Passwords, OTPs, payment, identity, and banking fields are blocked. Does not submit the form.",
            """{"type":"object","properties":{"selector":{"type":"string","description":"CSS selector matching exactly one safe text field"},"value":{"type":"string","description":"Text to enter; max 2000 characters"}},"required":["selector","value"],"additionalProperties":false}"""),
        new("browser_new_tab", "Open a new SHADOW browser tab, optionally at a public HTTP or HTTPS URL. Requires approval.",
            """{"type":"object","properties":{"url":{"type":"string","description":"Optional public HTTP or HTTPS URL; omit for a blank tab"}},"additionalProperties":false}"""),
        new("browser_list_tabs", "List titles and URLs of open SHADOW browser tabs; read-only.",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        new("browser_switch_tab", "Switch to an open SHADOW browser tab by its 1-based tab number. Requires approval.",
            """{"type":"object","properties":{"index":{"type":"integer","minimum":1}},"required":["index"],"additionalProperties":false}"""),
        new("browser_close_tab", "Close one SHADOW browser tab by its 1-based tab number. Requires approval; the final tab cannot be closed.",
            """{"type":"object","properties":{"index":{"type":"integer","minimum":1}},"required":["index"],"additionalProperties":false}"""),
        new("browser_session_status", "Report whether a temporary SHADOW browser session is active and how many tabs are open; read-only.",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        new("browser_end_session", "End the active SHADOW browser session and discard its temporary cookies and page state. Requires approval.",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        new("browser_save_session", "Save the current SHADOW browser cookies and local-storage state encrypted with Windows DPAPI for the current Windows account. Requires explicit approval.",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        new("browser_restore_session", "Restore a previously saved DPAPI-encrypted SHADOW browser session for a selected browser. Requires explicit approval.",
            """{"type":"object","properties":{"browser":{"type":"string","enum":["auto","chrome","edge","firefox","chromium","brave","opera","vivaldi","webkit"]}},"additionalProperties":false}"""),
        new("browser_delete_saved_session", "Permanently delete the encrypted saved SHADOW browser session for a selected browser. Requires approval.",
            """{"type":"object","properties":{"browser":{"type":"string","enum":["auto","chrome","edge","firefox","chromium","brave","opera","vivaldi","webkit"]}},"additionalProperties":false}"""),
        new("browser_saved_session_status", "Check whether an encrypted saved SHADOW browser session exists for a selected browser; read-only.",
            """{"type":"object","properties":{"browser":{"type":"string","enum":["auto","chrome","edge","firefox","chromium","brave","opera","vivaldi","webkit"]}},"additionalProperties":false}"""),
        new("browser_handoff_to_user", "Pause browser automation and hand the visible browser to the user so they can complete a CAPTCHA, one-time code, or payment confirmation themselves. Does not read, enter, click, or submit sensitive values. Wait for the user to say they are done before continuing.",
            """{"type":"object","properties":{"reason":{"type":"string","enum":["captcha","otp","payment"]}},"required":["reason"],"additionalProperties":false}"""),
        new("browser_workflow", "Run up to 8 sequential browser steps (navigate, read, click, fill). Every step requests its own approval, sensitive fields remain blocked, and the workflow stops immediately on failure.",
            """{"type":"object","properties":{"steps":{"type":"array","minItems":1,"maxItems":8,"items":{"type":"object","properties":{"action":{"type":"string","enum":["navigate","read","click","fill","wait_for"]},"url":{"type":"string"},"browser":{"type":"string","enum":["auto","chrome","edge","firefox","chromium","brave","opera","vivaldi","webkit"]},"selector":{"type":"string"},"value":{"type":"string"}},"required":["action"],"additionalProperties":false}}},"required":["steps"],"properties":{"start_at":{"type":"integer","minimum":1,"maximum":8,"description":"Resume at this 1-based step after reviewing the last checkpoint; earlier steps are skipped."}},"additionalProperties":false}"""),
        new("delegate_specialist_tasks", "Delegate 1–5 bounded tasks to SHADOW's focused specialists. Use task_id and depends_on for a bounded dependency plan. A dependent may use result_inputs to copy a successful direct prerequisite's result into an existing string argument (maximum four mappings); the result is passed as untrusted text and the receiving tool still validates it and applies its own approvals. Prerequisites that fail, are denied, or pause for human action cancel their dependents. Independent read-only tasks may run concurrently; write-capable tasks run exclusively. Each specialist invokes exactly one existing role-allow-listed tool. This does not start separate local LLMs.",
            """{"type":"object","properties":{"tasks":{"type":"array","minItems":1,"maxItems":5,"items":{"type":"object","properties":{"agent_id":{"type":"string","enum":["research","programmer","computer","files","testing"]},"task_id":{"type":"string","minLength":1,"maxLength":40},"depends_on":{"type":"array","maxItems":4,"items":{"type":"string","minLength":1,"maxLength":40}},"description":{"type":"string","minLength":1,"maxLength":1000},"tool_name":{"type":"string","minLength":1,"maxLength":80},"arguments":{"type":"object","description":"The exact JSON arguments required by the selected existing SHADOW tool."},"result_inputs":{"type":"array","maxItems":4,"items":{"type":"object","properties":{"from_task":{"type":"string","minLength":1,"maxLength":40},"to_argument":{"type":"string","minLength":1,"maxLength":64}},"required":["from_task","to_argument"],"additionalProperties":false}}},"required":["agent_id","description","tool_name","arguments"],"additionalProperties":false}}},"required":["tasks"],"additionalProperties":false}"""),
    ];

    public AgentToolResult Execute(string toolName, string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(toolName) || string.IsNullOrWhiteSpace(argumentsJson))
            return AgentToolResult.Failure("Tool name and arguments are required.");

        try
        {
            using var document = JsonDocument.Parse(argumentsJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return AgentToolResult.Failure("Tool arguments must be a JSON object.");

            return toolName switch
            {
                "review_failed_fix" => ReviewFailedFix(root),
                "inspect_build_diagnostic_source" => AgentToolResult.Success(BuildDiagnosticAnalyzer.AnalyzeWithWorkspace(ReadContentString(root, "output"), ReadRequiredString(root, "workspace"))),
                "analyze_build_diagnostics" => AgentToolResult.Success(BuildDiagnosticAnalyzer.Analyze(ReadContentString(root, "output"))),
                "discover_toolchains" => AgentToolResult.Success(ToolchainDiscovery.Discover(ReadOptionalString(root, "profile_id", 80))),
                "analyze_project_request" => AgentToolResult.Success(UniversalProjectCatalog.Analyze(ReadRequiredString(root, "request"))),
                "save_learned_skill" => SaveLearnedSkill(root),
                "capture_skill_from_lesson" => CaptureSkillFromLesson(root),
                "search_learned_skills" => SearchLearnedSkills(root),
                "revise_learned_skill" => ReviseLearnedSkill(root),
                "list_skill_versions" => ListSkillVersions(root),
                "delete_learned_skill" => DeleteLearnedSkill(root),
                "record_skill_practice" => RecordSkillPractice(root),
                "search_skill_practice" => SearchSkillPractice(root),
                "save_course_lesson" => SaveCourseLesson(root),
                "search_course_lessons" => SearchCourseLessons(root),
                "start_or_resume_course" => StartOrResumeCourse(root),
                "update_course_progress" => UpdateCourseProgress(root),
                "search_course_progress" => SearchCourseProgress(root),
                "create_ios_build_handoff" => CreateIosBuildHandoff(root),
                "open_project_in_ide" => OpenProjectInIde(root),
                "apply_workspace_edit" => ApplyWorkspaceEdit(root),
                "apply_fix_and_verify" => ApplyFixAndVerify(root),
                "open_browser" => OpenBrowser(ReadRequiredString(root, "url")),
                "launch_app" => LaunchApp(ReadRequiredString(root, "app")),
                "search_files" => SearchFiles(root),
                "read_text_file" => ReadTextFile(ReadRequiredString(root, "path")),
                "create_svg_design" => CreateSvgDesign(root),
                "create_workspace_file" => CreateWorkspaceFile(root),
                "run_dotnet_build" => RunDotnetBuild(root),
                "run_project_build" => RunProjectBuild(root),
                "browser_navigate" => BrowserNavigate(ReadRequiredString(root, "url"), ReadOptionalString(root, "browser", 20)),
                "browser_read_page" => BrowserReadPage(),
                "browser_click" => BrowserClick(ReadRequiredString(root, "selector")),
                "browser_fill" => BrowserFill(ReadRequiredString(root, "selector"), ReadContentString(root, "value")),
                "browser_new_tab" => BrowserNewTab(ReadOptionalString(root, "url", 2048)),
                "browser_list_tabs" => BrowserListTabs(),
                "browser_switch_tab" => BrowserSwitchTab(ReadRequiredInt(root, "index")),
                "browser_close_tab" => BrowserCloseTab(ReadRequiredInt(root, "index")),
                "browser_session_status" => BrowserSessionStatus(),
                "browser_end_session" => BrowserEndSession(),
                "browser_save_session" => BrowserSaveSession(),
                "browser_restore_session" => BrowserRestoreSession(ReadOptionalString(root, "browser", 20)),
                "browser_delete_saved_session" => BrowserDeleteSavedSession(ReadOptionalString(root, "browser", 20)),
                "browser_saved_session_status" => BrowserSavedSessionStatus(ReadOptionalString(root, "browser", 20)),
                "browser_handoff_to_user" => BrowserHandoffToUser(ReadRequiredString(root, "reason")),
                "browser_workflow" => BrowserWorkflow(root),
                "delegate_specialist_tasks" => DelegateSpecialistTasks(root),
                _ => AgentToolResult.Failure("This tool is not registered.")
            };
        }
        catch (JsonException)
        {
            return AgentToolResult.Failure("Tool arguments are not valid JSON.");
        }
        catch (ArgumentException ex)
        {
            return AgentToolResult.Failure(ex.Message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or
                                   UnauthorizedAccessException or IOException or TimeoutException or PlaywrightException)
        {
            AppLog.Error("agent.tool.failed", ex);
            return AgentToolResult.Failure("The requested action failed: " + Limit(ex.Message, 240));
        }
    }

    private AgentToolResult DelegateSpecialistTasks(JsonElement root)
    {
        if (_specialistCoordinator is null)
            return AgentToolResult.Failure("Specialist delegation is unavailable in this execution context.");
        if (!root.TryGetProperty("tasks", out var taskArray) ||
            taskArray.ValueKind != JsonValueKind.Array ||
            taskArray.GetArrayLength() is < 1 or > 5)
            return AgentToolResult.Failure("Provide between 1 and 5 specialist tasks.");

        var requests = new List<AgentDelegationRequest>();
        foreach (var item in taskArray.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                return AgentToolResult.Failure("Each specialist task must be an object.");
            var agentId = ReadRequiredString(item, "agent_id");
            var description = ReadRequiredString(item, "description");
            var toolName = ReadRequiredString(item, "tool_name");
            if (!item.TryGetProperty("arguments", out var arguments) ||
                arguments.ValueKind != JsonValueKind.Object)
                return AgentToolResult.Failure("Each specialist task requires an arguments object.");
            if (!IsSpecialistToolAllowed(agentId, toolName))
                return AgentToolResult.Failure($"Tool '{toolName}' is not allowed for the '{agentId}' specialist.");
            if (toolName == "run_project_build" &&
                arguments.TryGetProperty("adapter", out var buildAdapter) &&
                buildAdapter.ValueKind == JsonValueKind.String &&
                buildAdapter.GetString() is { } adapterName &&
                (adapterName.Equals("unity", StringComparison.OrdinalIgnoreCase) ||
                 adapterName.Equals("unreal", StringComparison.OrdinalIgnoreCase)))
                return AgentToolResult.Failure("Unity and Unreal packaging may run for up to 30 minutes; use the direct approval-gated build tool instead of the six-minute specialist task limit.");
            if ((toolName is "browser_workflow" or "browser_handoff_to_user") && taskArray.GetArrayLength() != 1)
                return AgentToolResult.Failure("Browser handoff/workflow tasks must be delegated alone so no parallel task continues during a user handoff.");

            var inputJson = JsonSerializer.Serialize(new { tool_name = toolName, arguments = arguments.Clone() });
            if (inputJson.Length > 32_000)
                return AgentToolResult.Failure("A specialist tool request exceeds the 32 KB input limit.");
            var taskKey = ReadOptionalString(item, "task_id", 40);
            var dependsOn = ReadOptionalStringArray(item, "depends_on", 4, 40);
            var resultInputs = ReadResultInputs(item);
            requests.Add(new AgentDelegationRequest(
                agentId,
                $"Task: {description.Trim()}\nTool: {toolName}",
                inputJson,
                taskKey,
                dependsOn,
                AllowIndividualCancellation: IsSafeReadOnlyCancellationTool(agentId, toolName),
                ResultInputs: resultInputs));
        }

        var results = _specialistCoordinator.DelegateAsync(requests, _cancellationToken)
            .GetAwaiter().GetResult();
        var profiles = _specialistCoordinator.GetProfiles().ToDictionary(profile => profile.Id, StringComparer.OrdinalIgnoreCase);
        var lines = results.Select(task =>
        {
            var displayName = profiles.TryGetValue(task.AgentId, out var profile) ? profile.DisplayName : task.AgentId;
            var detail = task.Status switch
            {
                AgentTaskStatus.Succeeded => task.Result ?? "Completed without a text result.",
                AgentTaskStatus.Failed => task.Error ?? "The specialist task failed.",
                AgentTaskStatus.Cancelled => task.Error ?? "The specialist task was cancelled.",
                _ => $"Unexpected final state: {task.Status}."
            };
            return $"{displayName} [{task.Status}]: {Limit(detail, 2500)}";
        });
        var summary = string.Join(Environment.NewLine, lines);
        return results.Any(task => task.RequiresUserAction)
            ? AgentToolResult.Handoff(summary)
            : AgentToolResult.Success(summary);
    }

    private async Task<AgentExecutionResult> ExecuteSpecialistTaskAsync(
        AgentProfile profile,
        AgentTask task,
        string? inputJson,
        CancellationToken cancellationToken,
        Action<string> progressReporter)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(inputJson))
            return AgentExecutionResult.Failed("The specialist task did not include a structured tool request.");

        using var payload = JsonDocument.Parse(inputJson);
        var root = payload.RootElement;
        var toolName = ReadRequiredString(root, "tool_name");
        if (!IsSpecialistToolAllowed(profile.Id, toolName))
            return AgentExecutionResult.Failed($"Tool '{toolName}' is not allowed for this specialist.");
        if (!root.TryGetProperty("arguments", out var arguments) || arguments.ValueKind != JsonValueKind.Object)
            return AgentExecutionResult.Failed("The specialist tool arguments must be a JSON object.");

        var specialistEngine = new AgentToolEngine(
            _requestApproval,
            cancellationToken,
            _codingRetryGuard,
            _courseLessonStore,
            _skillLibraryStore,
            _runBuild,
            _validateToolchain,
            _auditPath,
            enableSpecialistDelegation: false,
            progressReporter: progressReporter);
        var result = await Task.Run(
            () => specialistEngine.Execute(toolName, arguments.GetRawText()),
            cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return result.IsSuccess
            ? AgentExecutionResult.Completed(result.Message, result.RequiresUserAction)
            : AgentExecutionResult.Failed(result.Message);
    }

    internal static bool IsSafeReadOnlyCancellationTool(string agentId, string toolName) =>
        agentId.Equals("research", StringComparison.OrdinalIgnoreCase) &&
        toolName is (
            "analyze_project_request" or
            "search_learned_skills" or
            "search_course_lessons" or
            "search_course_progress" or
            "search_skill_practice" or
            "list_skill_versions" or
            "inspect_build_diagnostic_source" or
            "analyze_build_diagnostics");

    private static bool IsSpecialistToolAllowed(string agentId, string toolName) => agentId switch
    {
        "research" => toolName is
            "analyze_project_request" or "discover_toolchains" or "search_learned_skills" or
            "search_course_lessons" or "search_course_progress" or "search_skill_practice" or
            "list_skill_versions" or "inspect_build_diagnostic_source" or "analyze_build_diagnostics" or
            "browser_navigate" or "browser_read_page" or "browser_list_tabs",
        "programmer" => toolName is
            "review_failed_fix" or "inspect_build_diagnostic_source" or "analyze_build_diagnostics" or
            "discover_toolchains" or "create_workspace_file" or "apply_workspace_edit" or
            "apply_fix_and_verify" or "run_dotnet_build" or "run_project_build" or
            "open_project_in_ide" or "create_ios_build_handoff",
        "computer" => toolName is
            "open_browser" or "launch_app" or "browser_navigate" or "browser_read_page" or
            "browser_click" or "browser_fill" or "browser_new_tab" or "browser_list_tabs" or
            "browser_switch_tab" or "browser_close_tab" or "browser_session_status" or
            "browser_end_session" or "browser_save_session" or "browser_restore_session" or
            "browser_delete_saved_session" or "browser_saved_session_status" or
            "browser_handoff_to_user" or "browser_workflow",
        "files" => toolName is
            "search_files" or "read_text_file" or "save_learned_skill" or "capture_skill_from_lesson" or
            "search_learned_skills" or "revise_learned_skill" or "list_skill_versions" or
            "delete_learned_skill" or "record_skill_practice" or "search_skill_practice" or
            "save_course_lesson" or "search_course_lessons" or "start_or_resume_course" or
            "update_course_progress" or "search_course_progress" or "create_svg_design" or
            "create_workspace_file",
        "testing" => toolName is
            "inspect_build_diagnostic_source" or "analyze_build_diagnostics" or
            "discover_toolchains" or "review_failed_fix" or "run_dotnet_build" or "run_project_build",
        _ => false
    };

    private AgentToolResult ReviewFailedFix(JsonElement root)
    {
        var workspace = ReadRequiredString(root, "workspace");
        var output = ReadContentString(root, "output");
        var previousChange = ReadContentString(root, "previous_change_summary");
        if (previousChange.Length > 2000)
            return AgentToolResult.Failure("The previous change summary exceeds the 2 KB review limit.");

        var diagnosis = BuildDiagnosticAnalyzer.AnalyzeWithWorkspace(output, workspace);
        var review = "Read-only failed-fix review. Previous reviewed change: " + Limit(previousChange, 2000) +
            Environment.NewLine + diagnosis +
            Environment.NewLine + "Next step: compare the new diagnostics and source excerpt with the previous change; propose one revised exact edit for user review. Do not apply it automatically. Use apply_fix_and_verify only after separate user approval; build and tests will request their own approvals.";
        return AgentToolResult.Success(Limit(review, 16000));
    }

    private AgentToolResult OpenBrowser(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo))
            return AgentToolResult.Failure("Only valid HTTPS URLs without embedded credentials can be opened.");

        var display = uri.GetLeftPart(UriPartial.Authority);
        if (!_requestApproval("Open website", uri.AbsoluteUri))
        {
            WriteAudit("denied", "open_browser", display);
            return AgentToolResult.Failure("The user denied permission.");
        }

        if (!WriteAudit("approved", "open_browser", display))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");

        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        WriteAudit("launched", "open_browser", display);
        return AgentToolResult.Success("The website was opened in the default browser.");
    }

    private AgentToolResult LaunchApp(string executable)
    {
        if (!ComputerControlPolicy.TryResolveExecutable(executable, out var displayName, out var path))
            return AgentToolResult.Failure("The requested application is not on SHADOW's approved application list.");

        if (!_requestApproval("Launch application", displayName))
        {
            WriteAudit("denied", "launch_app", displayName);
            return AgentToolResult.Failure("The user denied permission.");
        }

        if (!WriteAudit("approved", "launch_app", displayName))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");

        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        WriteAudit("launched", "launch_app", displayName);
        return AgentToolResult.Success(displayName + " launch was requested.");
    }


    private AgentToolResult SearchFiles(JsonElement root)
    {
        var folder = ReadRequiredString(root, "folder");
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
            return AgentToolResult.Failure("Choose an existing absolute folder path.");

        var canonical = Path.GetFullPath(folder);
        var attributes = File.GetAttributes(canonical);
        if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
            return AgentToolResult.Failure("The search root must be a normal folder, not a link.");

        var nameFilter = ReadOptionalString(root, "name_filter", 120);
        var contentFilter = ReadOptionalString(root, "content_filter", 200);
        if (nameFilter.Length == 0 && contentFilter.Length == 0)
            return AgentToolResult.Failure("Provide a file-name filter or a content filter.");

        if (!_requestApproval("Search files (read-only)", canonical))
        {
            WriteAudit("denied", "search_files", canonical);
            return AgentToolResult.Failure("The user denied permission.");
        }

        if (!WriteAudit("approved", "search_files", canonical))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");

        var results = new FileSearchService()
            .SearchAsync(canonical, nameFilter, contentFilter, _cancellationToken, 15)
            .GetAwaiter().GetResult();

        WriteAudit("completed", "search_files", $"folder={canonical}; results={results.Count}");
        if (results.Count == 0)
            return AgentToolResult.Success("No matching files were found.");

        var summary = string.Join(Environment.NewLine, results.Select(item =>
            $"{item.Name} | {item.FullPath} | {item.SizeBytes} bytes"));
        return AgentToolResult.Success($"Found {results.Count} matching file(s):{Environment.NewLine}{summary}");
    }

    private AgentToolResult ReadTextFile(string rawPath)
    {
        if (!Path.IsPathFullyQualified(rawPath))
            return AgentToolResult.Failure("An absolute file path is required.");

        var path = Path.GetFullPath(rawPath);
        var allowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".txt", ".md", ".json", ".xml", ".csv", ".log", ".cs", ".py",
            ".html", ".htm", ".css", ".js", ".yml", ".yaml", ".ini", ".config", ".xaml", ".xml", ".csproj", ".sln",
            ".props", ".targets", ".ts", ".tsx", ".jsx", ".kt", ".kts", ".java", ".swift", ".dart", ".rs", ".go", ".sql", ".toml"
        };
        var info = new FileInfo(path);
        if (!info.Exists || !allowedExtensions.Contains(info.Extension))
            return AgentToolResult.Failure("This file type is not supported for agent reading.");
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            return AgentToolResult.Failure("Linked files cannot be read by this tool.");
        if (info.Length > 64 * 1024)
            return AgentToolResult.Failure("The file is larger than the 64 KB read limit.");

        if (!_requestApproval("Read text file", path))
        {
            WriteAudit("denied", "read_text_file", path);
            return AgentToolResult.Failure("The user denied permission.");
        }

        if (!WriteAudit("approved", "read_text_file", path))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");

        var content = File.ReadAllText(path);
        WriteAudit("completed", "read_text_file", path);
        return AgentToolResult.Success($"File: {path}{Environment.NewLine}{content}");
    }



    private AgentToolResult BrowserWorkflow(JsonElement root)
    {
        if (!root.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array ||
            steps.GetArrayLength() is < 1 or > 8)
            return AgentToolResult.Failure("A browser workflow must contain between 1 and 8 steps.");

        var startAt = 1;
        if (root.TryGetProperty("start_at", out var startElement) &&
            (!startElement.TryGetInt32(out startAt) || startAt < 1 || startAt > steps.GetArrayLength()))
            return AgentToolResult.Failure("start_at must identify an existing 1-based workflow step.");

        var output = new List<string>();
        var index = 0;
        foreach (var step in steps.EnumerateArray())
        {
            _cancellationToken.ThrowIfCancellationRequested();
            index++;
            if (index < startAt)
            {
                output.Add($"Step {index}: skipped by explicit resume request.");
                continue;
            }
            if (step.ValueKind != JsonValueKind.Object)
                return AgentToolResult.Failure($"Workflow stopped: step {index} is not an object.");
            var action = ReadRequiredString(step, "action").Trim().ToLowerInvariant();
            AgentToolResult result;
            try
            {
                result = action switch
                {
                    "navigate" => BrowserNavigate(
                        ReadRequiredString(step, "url"),
                        ReadOptionalString(step, "browser", 20)),
                    "read" => BrowserReadPage(),
                    "click" => BrowserClick(ReadRequiredString(step, "selector")),
                    "fill" => BrowserFill(
                        ReadRequiredString(step, "selector"),
                        ReadContentString(step, "value")),
                    "wait_for" => BrowserWaitFor(ReadRequiredString(step, "selector")),
                    _ => AgentToolResult.Failure("Unsupported workflow action. Use navigate, read, click, fill, or wait_for.")
                };
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or
                                       UnauthorizedAccessException or IOException or TimeoutException or PlaywrightException)
            {
                result = AgentToolResult.Failure(ex.Message);
            }

            if (!result.IsSuccess)
            {
                output.Add($"Step {index} ({action}): FAILED — {result.Message}");
                output.Add($"Workflow stopped. Recovery checkpoint: last completed step {index - 1}; review the page, then resubmit the same steps with start_at={index} to continue. Earlier steps will be skipped.");
                WriteAudit("recovery_available", "browser_workflow", $"stopped at step {index}; last completed step {index - 1}; resume requires user resubmission with start_at={index}; no form values or page content recorded");
                return AgentToolResult.Failure(string.Join(Environment.NewLine, output));
            }

            output.Add($"Step {index} ({action}): {result.Message}");
            WriteAudit("checkpoint", "browser_workflow", $"completed step {index} of {steps.GetArrayLength()}; next step {index + 1}; no form values or page content recorded");
        }

        return AgentToolResult.Success("Browser workflow completed:" + Environment.NewLine +
                                       string.Join(Environment.NewLine, output));
    }

    private AgentToolResult BrowserWaitFor(string selector)
    {
        if (!_requestApproval("Wait for one browser element to become visible", selector))
        {
            WriteAudit("denied", "browser_wait_for", selector);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_wait_for", selector))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.WaitForSelectorAsync(selector, cancellationToken: _cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_wait_for", selector);
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserNavigate(string url, string browser)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
            return AgentToolResult.Failure("Only public HTTP or HTTPS websites without embedded credentials are allowed.");
        var selectedBrowser = string.IsNullOrWhiteSpace(browser) ? "auto" : browser;
        var approvalAction = uri.Scheme == Uri.UriSchemeHttp
            ? "Open UNENCRYPTED HTTP website (connection may be intercepted) in " + selectedBrowser
            : "Navigate " + selectedBrowser + " browser to HTTPS website";
        if (!_requestApproval(approvalAction, uri.AbsoluteUri))
        {
            WriteAudit("denied", "browser_navigate", uri.Host);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_navigate", uri.Host))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.NavigateAsync(uri.AbsoluteUri, selectedBrowser, _cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_navigate", uri.Host);
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserReadPage()
    {
        if (!_requestApproval("Read visible text from current browser page", "Current SHADOW browser tab"))
        {
            WriteAudit("denied", "browser_read_page", "current tab");
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_read_page", "current tab"))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.ReadPageTextAsync(_cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_read_page", "current tab");
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserHandoffToUser(string reason)
    {
        var reasonLabel = BrowserHumanHandoffPolicy.NormalizeReason(reason);
        if (!WriteAudit("handoff", "browser_handoff_to_user", reasonLabel))
            return AgentToolResult.Failure("Human handoff could not be recorded in the audit log; browser control remains paused.");

        var result = BrowserAutomationService.Shared
            .HandoffToUserAsync(reason, _cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_handoff_to_user", reasonLabel);
        return AgentToolResult.Handoff(result);
    }

    private AgentToolResult BrowserClick(string selector)
    {
        if (!_requestApproval("Click browser element (review carefully; no payment or destructive actions)", selector))
        {
            WriteAudit("denied", "browser_click", selector);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_click", selector))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.ClickAsync(selector, _cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_click", selector);
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserFill(string selector, string value)
    {
        var preview = value.Length > 120 ? value[..120] + "…" : value;
        if (!_requestApproval("Fill one non-sensitive browser form field", selector + Environment.NewLine + "Value: " + preview))
        {
            WriteAudit("denied", "browser_fill", selector);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_fill", selector))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.FillAsync(selector, value, _cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_fill", selector);
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserNewTab(string url)
    {
        if (url.Length > 0 && (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)))
            return AgentToolResult.Failure("Only public HTTP or HTTPS URLs without embedded credentials are allowed.");
        var target = url.Length == 0 ? "Blank browser tab" : url;
        var action = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? "Open new tab to UNENCRYPTED HTTP website (connection may be intercepted)"
            : "Open new browser tab";
        if (!_requestApproval(action, target))
        {
            WriteAudit("denied", "browser_new_tab", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_new_tab", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.NewTabAsync(url.Length == 0 ? null : url, _cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_new_tab", target);
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserListTabs()
    {
        var result = BrowserAutomationService.Shared.ListTabsAsync(_cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_list_tabs", "current browser session");
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserSessionStatus()
    {
        var result = BrowserAutomationService.Shared.GetSessionStatusAsync(_cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_session_status", "current browser session");
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserSaveSession()
    {
        const string target = "Current SHADOW browser cookies and local-storage tokens; encrypted with Windows DPAPI for this Windows account.";
        if (!_requestApproval("Save sensitive browser login session", target))
        {
            WriteAudit("denied", "browser_save_session", "current browser session");
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_save_session", "current browser session"))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.SaveSessionAsync(_cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_save_session", "current browser session; DPAPI encrypted");
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserRestoreSession(string browser)
    {
        browser = string.IsNullOrWhiteSpace(browser) ? "auto" : browser;
        if (!_requestApproval("Restore sensitive saved browser login session", browser + "; decrypts only for the current Windows account"))
        {
            WriteAudit("denied", "browser_restore_session", browser);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_restore_session", browser))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.RestoreSessionAsync(browser, _cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_restore_session", browser);
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserDeleteSavedSession(string browser)
    {
        browser = string.IsNullOrWhiteSpace(browser) ? "auto" : browser;
        if (!_requestApproval("Delete encrypted saved browser session", browser))
        {
            WriteAudit("denied", "browser_delete_saved_session", browser);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_delete_saved_session", browser))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.DeleteSavedSessionAsync(browser, _cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_delete_saved_session", browser);
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserSavedSessionStatus(string browser)
    {
        browser = string.IsNullOrWhiteSpace(browser) ? "auto" : browser;
        var result = BrowserAutomationService.Shared.GetSavedSessionStatusAsync(browser, _cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_saved_session_status", browser);
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserEndSession()
    {
        if (!_requestApproval("End SHADOW browser session and discard temporary cookies/page state", "Active SHADOW browser session"))
        {
            WriteAudit("denied", "browser_end_session", "current browser session");
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_end_session", "current browser session"))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.EndSessionAsync(_cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_end_session", "current browser session");
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserSwitchTab(int index)
    {
        if (!_requestApproval("Switch active browser tab", "Tab " + index))
        {
            WriteAudit("denied", "browser_switch_tab", "tab " + index);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_switch_tab", "tab " + index))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.SwitchTabAsync(index, _cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_switch_tab", "tab " + index);
        return AgentToolResult.Success(result);
    }

    private AgentToolResult BrowserCloseTab(int index)
    {
        if (!_requestApproval("Close browser tab", "Tab " + index + ". The final tab is protected."))
        {
            WriteAudit("denied", "browser_close_tab", "tab " + index);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "browser_close_tab", "tab " + index))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = BrowserAutomationService.Shared.CloseTabAsync(index, _cancellationToken).GetAwaiter().GetResult();
        WriteAudit("completed", "browser_close_tab", "tab " + index);
        return AgentToolResult.Success(result);
    }

    private AgentToolResult SaveLearnedSkill(JsonElement root)
    {
        var name = ReadRequiredString(root, "name");
        var category = ReadRequiredString(root, "category");
        var source = ReadOptionalString(root, "source", 500);
        var summary = ReadContentString(root, "summary");
        var techniques = ReadContentString(root, "techniques");
        var examples = ReadOptionalString(root, "examples", 8000);
        var target = name + " [" + category + "]";
        if (!_requestApproval("Save learned skill to local library", target))
        {
            WriteAudit("denied", "save_learned_skill", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "save_learned_skill", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var id = _skillLibraryStore.SaveAsync(name, category, source, summary, techniques, examples)
            .GetAwaiter().GetResult();
        WriteAudit("completed", "save_learned_skill", "skill_id=" + id);
        return AgentToolResult.Success("Saved reviewed skill '" + name + "' with ID " + id +
            " in the local skill library. This is persistent knowledge retrieval, not model-weight training.");
    }

    private AgentToolResult CaptureSkillFromLesson(JsonElement root)
    {
        var lessonId = ReadRequiredInt(root, "lesson_id");
        var lesson = _courseLessonStore.GetByIdAsync(lessonId).GetAwaiter().GetResult();
        if (lesson is null)
            return AgentToolResult.Failure("The selected course lesson ID was not found. Search the course notebook and choose an exact lesson ID.");

        var name = ReadRequiredString(root, "name");
        var category = ReadRequiredString(root, "category");
        var summary = ReadContentString(root, "summary");
        var techniques = ReadContentString(root, "techniques");
        var examples = ReadOptionalString(root, "examples", 2000);
        if (name.Length > 120 || category.Length > 60 || summary.Length > 2000 || techniques.Length > 4000)
            return AgentToolResult.Failure("The proposed skill exceeds its field size limit; shorten it before requesting approval.");

        var source = CourseSkillCapturePolicy.FormatSource(lesson);
        var approvalLines = new List<string>
        {
            "Lesson: " + lesson.Title + " (" + lesson.Platform + ")",
            "Source attribution: " + source,
            "Saved transcript excerpt: " + lesson.Transcript,
            "Proposed skill: " + name + " [" + category + "]",
            "Summary: " + summary,
            "Techniques: " + techniques
        };
        if (!string.IsNullOrWhiteSpace(lesson.Notes))
            approvalLines.Add("Lesson notes: " + lesson.Notes);
        if (!string.IsNullOrWhiteSpace(examples))
            approvalLines.Add("Examples: " + examples);
        var approvalDetails = string.Join(Environment.NewLine, approvalLines);
        if (!_requestApproval("Capture reviewed course lesson as a reusable skill", approvalDetails))
        {
            WriteAudit("denied", "capture_skill_from_lesson", "lesson_id=" + lessonId);
            return AgentToolResult.Failure("The user denied permission; no skill was saved.");
        }
        if (!WriteAudit("approved", "capture_skill_from_lesson", "lesson_id=" + lessonId))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");

        var id = _skillLibraryStore.SaveAsync(name, category, source, summary, techniques, examples)
            .GetAwaiter().GetResult();
        WriteAudit("completed", "capture_skill_from_lesson", "lesson_id=" + lessonId + "; skill_id=" + id);
        return AgentToolResult.Success("Saved reviewed skill '" + name + "' with ID " + id +
            ". Its source records the exact lesson URL and transcript time range; SHADOW did not train model weights.");
    }

    private AgentToolResult ReviseLearnedSkill(JsonElement root)
    {
        if (!root.TryGetProperty("skill_id", out var idElement) || !idElement.TryGetInt64(out var skillId) || skillId <= 0)
            return AgentToolResult.Failure("Provide a valid positive skill ID.");
        var expectedText = ReadRequiredString(root, "expected_updated_utc");
        if (!DateTime.TryParse(expectedText, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var expectedUpdatedUtc))
            return AgentToolResult.Failure("Provide the exact UTC update timestamp returned by skill search.");

        var current = _skillLibraryStore.GetByIdAsync(skillId).GetAwaiter().GetResult();
        if (current is null)
            return AgentToolResult.Failure("The selected saved skill was not found.");
        if (current.UpdatedUtc.ToUniversalTime().ToString("O") != expectedUpdatedUtc.ToUniversalTime().ToString("O"))
            return AgentToolResult.Failure("This skill changed after it was reviewed. Search it again and prepare a fresh revision.");

        var name = ReadRequiredString(root, "name");
        var category = ReadRequiredString(root, "category");
        var summary = ReadContentString(root, "summary");
        var techniques = ReadContentString(root, "techniques");
        var examples = ReadOptionalString(root, "examples", 8000);
        if (name.Length > 120 || category.Length > 60 || summary.Length > 4000 ||
            techniques.Length > 8000 || examples.Length > 8000)
            return AgentToolResult.Failure("The proposed skill revision exceeds a field size limit.");

        var preview = string.Join(Environment.NewLine, new[]
        {
            "Skill ID: " + current.Id,
            "Expected current version: " + current.UpdatedUtc.ToString("O"),
            "Source attribution will remain unchanged: " + Limit(current.Source, 500),
            "Current name/category: " + Limit(current.Name, 120) + " [" + Limit(current.Category, 60) + "]",
            "Current summary: " + Limit(current.Summary, 1200),
            "Current techniques: " + Limit(current.Techniques, 1600),
            "Proposed name/category: " + name + " [" + category + "]",
            "Proposed summary: " + Limit(summary, 1200),
            "Proposed techniques: " + Limit(techniques, 1600),
            "Proposed examples: " + Limit(examples, 800),
            "Approval saves a new local version. It does not train model weights."
        });
        var target = "Skill ID " + skillId + " from version " + current.UpdatedUtc.ToString("O");
        if (!_requestApproval("Review and approve skill revision", preview))
        {
            WriteAudit("denied", "revise_learned_skill", target);
            return AgentToolResult.Failure("The user denied the proposed revision; the saved skill and version history were unchanged.");
        }
        if (!WriteAudit("approved", "revise_learned_skill", target))
            return AgentToolResult.Failure("Revision blocked because the audit log could not be written.");

        var version = _skillLibraryStore.ReviseAsync(skillId, expectedUpdatedUtc, name, category,
                summary, techniques, examples)
            .GetAwaiter().GetResult();
        WriteAudit("completed", "revise_learned_skill", "skill_id=" + skillId + "; version=" + version);
        return AgentToolResult.Success("Saved reviewed revision " + version + " for skill ID " + skillId +
            ". Original source attribution was preserved.");
    }

    private AgentToolResult ListSkillVersions(JsonElement root)
    {
        if (!root.TryGetProperty("skill_id", out var idElement) || !idElement.TryGetInt64(out var skillId) || skillId <= 0)
            return AgentToolResult.Failure("Provide a valid positive skill ID.");
        var limit = root.TryGetProperty("limit", out var limitElement) && limitElement.ValueKind == JsonValueKind.Number
            ? Math.Clamp(limitElement.GetInt32(), 1, 50) : 20;
        var versions = _skillLibraryStore.ListVersionsAsync(skillId, limit).GetAwaiter().GetResult();
        if (versions.Count == 0) return AgentToolResult.Success("No saved versions were found for this skill.");
        return AgentToolResult.Success(string.Join(Environment.NewLine + Environment.NewLine, versions.Select(version =>
            "Version " + version.Version + " | " + version.Name + " [" + version.Category + "] | Updated (UTC): " +
            version.UpdatedUtc.ToString("O") + Environment.NewLine + "Source: " + Limit(version.Source, 500) +
            Environment.NewLine + "Summary: " + Limit(version.Summary, 1000) +
            Environment.NewLine + "Techniques: " + Limit(version.Techniques, 1600) +
            Environment.NewLine + "Examples: " + Limit(version.Examples, 800))));
    }

    private AgentToolResult SearchLearnedSkills(JsonElement root)
    {
        var query = ReadOptionalString(root, "query", 200);
        var category = ReadOptionalString(root, "category", 60);
        var limit = root.TryGetProperty("limit", out var limitElement) && limitElement.ValueKind == JsonValueKind.Number
            ? Math.Clamp(limitElement.GetInt32(), 1, 50) : 20;
        var skills = _skillLibraryStore.SearchAsync(query, category, limit).GetAwaiter().GetResult();
        if (skills.Count == 0) return AgentToolResult.Success("No saved skills matched the search.");
        return AgentToolResult.Success(string.Join(Environment.NewLine + Environment.NewLine, skills.Select(skill =>
            $"ID: {skill.Id} | {skill.Name} | {skill.Category}\nUpdated (UTC): {skill.UpdatedUtc:O}\nSource: {skill.Source}\nSummary: {skill.Summary}\nTechniques: {skill.Techniques}\nExamples: {skill.Examples}")));
    }

    private AgentToolResult DeleteLearnedSkill(JsonElement root)
    {
        if (!root.TryGetProperty("id", out var idElement) || !idElement.TryGetInt64(out var id) || id <= 0)
            return AgentToolResult.Failure("Provide a valid positive skill ID.");
        var target = "Skill ID " + id;
        if (!_requestApproval("Delete saved skill", target))
        {
            WriteAudit("denied", "delete_learned_skill", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "delete_learned_skill", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        _skillLibraryStore.DeleteAsync(id).GetAwaiter().GetResult();
        WriteAudit("completed", "delete_learned_skill", target);
        return AgentToolResult.Success("Deleted " + target + " from the local skill library.");
    }

    private AgentToolResult RecordSkillPractice(JsonElement root)
    {
        var skillId = ReadRequiredInt(root, "skill_id");
        var task = ReadRequiredString(root, "task");
        var outcome = ReadRequiredString(root, "outcome");
        var rating = ReadRequiredInt(root, "rating");
        var feedback = ReadContentString(root, "feedback");
        var target = $"Skill {skillId} | {outcome} | rating {rating}/5";
        if (!_requestApproval("Record skill practice feedback", target))
        {
            WriteAudit("denied", "record_skill_practice", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "record_skill_practice", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var id = new SkillPracticeStore().SaveAsync(skillId, task, outcome, rating, feedback).GetAwaiter().GetResult();
        WriteAudit("completed", "record_skill_practice", "practice_id=" + id);
        return AgentToolResult.Success($"Recorded practice review {id} for skill {skillId}. Saved skill content was not changed.");
    }

    private AgentToolResult SearchSkillPractice(JsonElement root)
    {
        var skillId = ReadRequiredInt(root, "skill_id");
        var limit = root.TryGetProperty("limit", out var element) && element.ValueKind == JsonValueKind.Number
            ? Math.Clamp(element.GetInt32(), 1, 50) : 20;
        var reviews = new SkillPracticeStore().SearchAsync(skillId, limit).GetAwaiter().GetResult();
        if (reviews.Count == 0) return AgentToolResult.Success("No practice reviews were found for this skill.");
        return AgentToolResult.Success(string.Join(Environment.NewLine + Environment.NewLine, reviews.Select(review =>
            $"Review ID: {review.Id} | {review.Outcome} | Rating: {review.Rating}/5 | {review.CreatedUtc:O}\\nTask: {review.Task}\\nFeedback: {review.Feedback}")));
    }

    private AgentToolResult SaveCourseLesson(JsonElement root)
    {
        var title = ReadRequiredString(root, "title");
        var sourceUrl = ReadRequiredString(root, "source_url");
        var platform = ReadRequiredString(root, "platform");
        var section = ReadOptionalString(root, "section", 200);
        var transcript = ReadContentString(root, "transcript");
        var notes = ReadOptionalString(root, "notes", 4000);
        var start = ReadRequiredInt(root, "start_seconds");
        var end = ReadRequiredInt(root, "end_seconds");
        var target = title + " | " + sourceUrl + " | " + start + "-" + end + " sec";
        if (!_requestApproval("Save reviewed course lesson excerpt", target))
        {
            WriteAudit("denied", "save_course_lesson", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "save_course_lesson", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var id = new CourseLessonStore().SaveAsync(title, sourceUrl, platform, section,
            transcript, notes, start, end).GetAwaiter().GetResult();
        WriteAudit("completed", "save_course_lesson", "lesson_id=" + id);
        return AgentToolResult.Success("Saved lesson excerpt ID " + id +
            " with source URL and time range. Only the supplied transcript/caption excerpt was stored; this does not mean the full video was analyzed.");
    }

    private AgentToolResult SearchCourseLessons(JsonElement root)
    {
        var query = ReadOptionalString(root, "query", 200);
        var limit = root.TryGetProperty("limit", out var limitElement) && limitElement.ValueKind == JsonValueKind.Number
            ? Math.Clamp(limitElement.GetInt32(), 1, 50) : 20;
        var lessons = new CourseLessonStore().SearchAsync(query, limit).GetAwaiter().GetResult();
        if (lessons.Count == 0) return AgentToolResult.Success("No saved course lesson excerpts matched the search.");
        return AgentToolResult.Success(string.Join(Environment.NewLine + Environment.NewLine, lessons.Select(lesson =>
            $"ID: {lesson.Id} | {lesson.Title} | {lesson.Platform} | {lesson.Section}\nSource: {lesson.SourceUrl}\nTime: {TimeSpan.FromSeconds(lesson.StartSeconds):hh\\:mm\\:ss}–{TimeSpan.FromSeconds(lesson.EndSeconds):hh\\:mm\\:ss}\nNotes: {lesson.Notes}\nTranscript: {lesson.Transcript}")));
    }

    private AgentToolResult StartOrResumeCourse(JsonElement root)
    {
        var title = ReadRequiredString(root, "title");
        var url = ReadRequiredString(root, "source_url");
        var platform = ReadRequiredString(root, "platform");
        var target = title + " | " + url;
        if (!_requestApproval("Create or resume course study checkpoint", target))
        {
            WriteAudit("denied", "start_or_resume_course", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "start_or_resume_course", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var study = new CourseLessonStore().StartOrResumeAsync(title, url, platform).GetAwaiter().GetResult();
        WriteAudit("completed", "start_or_resume_course", "course_id=" + study.Id);
        return AgentToolResult.Success($"Course checkpoint {(study.LastCompletedSeconds > 0 ? "resumed" : "created")}: ID {study.Id}; {study.Title}; position {TimeSpan.FromSeconds(study.LastCompletedSeconds):hh\\:mm\\:ss}; status {study.Status}. This stores progress only; it does not fetch or analyze the video.");
    }

    private AgentToolResult UpdateCourseProgress(JsonElement root)
    {
        var id = ReadRequiredInt(root, "id");
        var seconds = ReadRequiredInt(root, "completed_seconds");
        var status = ReadRequiredString(root, "status");
        var notes = ReadOptionalString(root, "notes", 1000);
        var target = $"Course ID {id}; checkpoint {seconds} seconds; status {status}";
        if (!_requestApproval("Update course study checkpoint", target))
        {
            WriteAudit("denied", "update_course_progress", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "update_course_progress", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var study = new CourseLessonStore().UpdateProgressAsync(id, seconds, status, notes).GetAwaiter().GetResult();
        WriteAudit("completed", "update_course_progress", "course_id=" + id);
        return AgentToolResult.Success($"Course checkpoint saved: {study.Title}; position {TimeSpan.FromSeconds(study.LastCompletedSeconds):hh\\:mm\\:ss}; status {study.Status}.");
    }

    private AgentToolResult SearchCourseProgress(JsonElement root)
    {
        var query = ReadOptionalString(root, "query", 200);
        var limit = root.TryGetProperty("limit", out var element) && element.ValueKind == JsonValueKind.Number
            ? Math.Clamp(element.GetInt32(), 1, 50) : 20;
        var studies = new CourseLessonStore().SearchStudiesAsync(query, limit).GetAwaiter().GetResult();
        if (studies.Count == 0) return AgentToolResult.Success("No saved course checkpoints matched.");
        return AgentToolResult.Success(string.Join(Environment.NewLine, studies.Select(study =>
            $"ID: {study.Id} | {study.Title} | {study.Platform} | {study.Status} | Resume at {TimeSpan.FromSeconds(study.LastCompletedSeconds):hh\\:mm\\:ss} | {study.SourceUrl} | {study.Notes}")));
    }

    private AgentToolResult CreateSvgDesign(JsonElement root)
    {
        var workspace = ReadRequiredString(root, "workspace");
        var relativePath = ReadRequiredString(root, "relative_path");
        var svg = ReadContentString(root, "svg");
        if (!Path.GetExtension(relativePath).Equals(".svg", StringComparison.OrdinalIgnoreCase))
            return AgentToolResult.Failure("The vector design must be saved with an .svg extension.");

        CreativeAssetPolicy.ValidateSvg(svg);
        var rootPath = AgentWorkspaceService.ResolveRoot(workspace);
        var target = Path.GetFullPath(Path.Combine(rootPath, relativePath));
        if (!CodingAgentRetryGuard.IsAllowedWorkspacePath(rootPath, target))
            return AgentToolResult.Failure("The SVG path is outside the selected workspace or targets a protected location.");

        if (!_requestApproval("Save validated SVG design (no scripts or external resources)", target))
        {
            WriteAudit("denied", "create_svg_design", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "create_svg_design", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");

        var created = AgentWorkspaceService.CreateFile(workspace, relativePath, svg);
        WriteAudit("completed", "create_svg_design", created);
        return AgentToolResult.Success("Created validated SVG design: " + created + ". Open it in a browser or design editor to review the graphic.");
    }

    private AgentToolResult CreateWorkspaceFile(JsonElement root)
    {
        var workspace = ReadRequiredString(root, "workspace");
        var relativePath = ReadRequiredString(root, "relative_path");
        var content = ReadContentString(root, "content");
        if (content.Length > 128 * 1024)
            return AgentToolResult.Failure("New file content exceeds the 128 KB limit.");
        var rootPath = AgentWorkspaceService.ResolveRoot(workspace);
        var target = Path.GetFullPath(Path.Combine(rootPath, relativePath));
        if (!CodingAgentRetryGuard.IsAllowedWorkspacePath(rootPath, target))
            return AgentToolResult.Failure("The new file path is outside allowed workspace source paths or targets a protected file/folder.");
        if (!_requestApproval("Create new workspace file (no overwrite)", target))
        {
            WriteAudit("denied", "create_workspace_file", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "create_workspace_file", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var created = AgentWorkspaceService.CreateFile(workspace, relativePath, content);
        WriteAudit("completed", "create_workspace_file", created);
        return AgentToolResult.Success("Created new file: " + created);
    }

    private AgentToolResult ApplyWorkspaceEdit(JsonElement root)
    {
        var workspace = ReadRequiredString(root, "workspace");
        var relativePath = ReadRequiredString(root, "relative_path");
        var expected = ReadContentString(root, "expected_content");
        var replacement = ReadContentString(root, "replacement_content");
        if (expected.Length > 128 * 1024 || replacement.Length > 128 * 1024)
            return AgentToolResult.Failure("File edit content exceeds the 128 KB limit.");
        var rootPath = AgentWorkspaceService.ResolveRoot(workspace);
        var target = Path.GetFullPath(Path.Combine(rootPath, relativePath));
        if (!CodingAgentRetryGuard.IsAllowedWorkspacePath(rootPath, target))
            return AgentToolResult.Failure("The edit path is outside allowed workspace source paths or targets a protected file/folder.");
        var preview = "File: " + target + Environment.NewLine +
            "Expected current content: " + expected.Length + " characters" + Environment.NewLine +
            "Replacement content: " + replacement.Length + " characters" + Environment.NewLine +
            "A backup will be saved in .shadow-backups before replacement.";
        if (!_requestApproval("Apply reviewed workspace file edit", preview))
        {
            WriteAudit("denied", "apply_workspace_edit", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "apply_workspace_edit", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = AgentWorkspaceService.ReplaceFile(workspace, relativePath, expected, replacement);
        WriteAudit("completed", "apply_workspace_edit", target + "; backup=" + result.BackupPath);
        return AgentToolResult.Success("Updated file: " + result.Path + Environment.NewLine + "Backup: " + result.BackupPath);
    }

    private AgentToolResult ApplyFixAndVerify(JsonElement root)
    {
        var workspace = ReadRequiredString(root, "workspace");
        var relativePath = ReadRequiredString(root, "relative_path");
        var expected = ReadContentString(root, "expected_content");
        var replacement = ReadContentString(root, "replacement_content");
        var projectPath = ReadRequiredString(root, "project_path");
        var adapter = ReadRequiredString(root, "adapter");
        if (expected.Length > 128 * 1024 || replacement.Length > 128 * 1024)
            return AgentToolResult.Failure("File edit content exceeds the 128 KB limit.");

        var rootPath = AgentWorkspaceService.ResolveRoot(workspace);
        if (Path.IsPathFullyQualified(relativePath) || Path.IsPathFullyQualified(projectPath))
            return AgentToolResult.Failure("Source file and project paths must be relative to the selected workspace.");
        var target = Path.GetFullPath(Path.Combine(rootPath, relativePath));
        var projectDirectory = Path.GetFullPath(Path.Combine(rootPath, projectPath));
        var targetRelative = Path.GetRelativePath(rootPath, target);
        var projectRelative = Path.GetRelativePath(rootPath, projectDirectory);
        var targetWithinProject = Path.GetRelativePath(projectDirectory, target);
        if (targetWithinProject == ".." ||
            targetWithinProject.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(targetWithinProject))
            return AgentToolResult.Failure("The repair target must be inside the selected project directory.");
        if (!CodingAgentRetryGuard.IsAllowedWorkspacePath(rootPath, target))
            return AgentToolResult.Failure("The repair target is outside the allowed workspace source paths or is a protected file/folder.");
        if (targetRelative == ".." || targetRelative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(targetRelative) || projectRelative == ".." ||
            projectRelative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(projectRelative) || !Directory.Exists(projectDirectory))
            return AgentToolResult.Failure("Source file and project directory must exist inside the selected workspace.");
        var currentProjectPath = rootPath;
        foreach (var part in projectRelative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            currentProjectPath = Path.Combine(currentProjectPath, part);
            if ((File.Exists(currentProjectPath) || Directory.Exists(currentProjectPath)) &&
                (File.GetAttributes(currentProjectPath) & FileAttributes.ReparsePoint) != 0)
                return AgentToolResult.Failure("Project paths cannot follow symbolic links or junctions.");
        }
        _ = ProjectBuildAdapters.CreatePlan(adapter, "build", projectDirectory);
        _ = ProjectBuildAdapters.CreatePlan(adapter, "test", projectDirectory);
        var buildToolchainIssue = _validateToolchain(adapter, "build");
        if (buildToolchainIssue is not null) return AgentToolResult.Failure(buildToolchainIssue);
        var testToolchainIssue = _validateToolchain(adapter, "test");
        if (testToolchainIssue is not null) return AgentToolResult.Failure(testToolchainIssue);

        var proposalSummary = "Target: " + relativePath + Environment.NewLine +
            "Project: " + projectPath + " (" + adapter + ")" + Environment.NewLine +
            "Proposed replacement: " + Limit(replacement, 8000);
        if (!_codingRetryGuard.TryCreateProposal(proposalSummary, out var proposal) || proposal is null)
            return AgentToolResult.Failure("The repair task has reached its two-proposal limit, already has a pending proposal, or has been completed. No further repair was applied.");

        var editPreview = "Repair proposal " + proposal.Attempt + " of " + CodingAgentRetryGuard.MaximumProposals +
            Environment.NewLine + "Proposal ID: " + proposal.Id + Environment.NewLine +
            "Diagnostic/change summary: " + proposal.DiagnosticSummary + Environment.NewLine +
            "File: " + target + Environment.NewLine +
            "A recoverable backup will be created before the edit.";
        if (!_requestApproval("Review and approve coding repair proposal", editPreview))
        {
            WriteAudit("denied", "apply_fix_and_verify.edit", target);
            _codingRetryGuard.CancelPendingProposal(proposal.Id);
            return AgentToolResult.Failure("The user denied repair proposal " + proposal.Attempt + "; no file was changed and the repair attempt was not consumed.");
        }
        if (!_codingRetryGuard.Approve(proposal.Id))
        {
            _codingRetryGuard.CancelPendingProposal(proposal.Id);
            return AgentToolResult.Failure("The repair proposal approval could not be validated; no file was changed.");
        }
        if (!WriteAudit("approved", "apply_fix_and_verify.edit", target))
        {
            _codingRetryGuard.CancelPendingProposal(proposal.Id);
            return AgentToolResult.Failure("Action blocked because the audit log could not be written; the repair attempt was not consumed.");
        }
        if (!_codingRetryGuard.TryConsumeApproval(proposal.Id))
            return AgentToolResult.Failure("The repair proposal approval could not be consumed safely; no file was changed.");

        (string Path, string BackupPath) edit;
        try
        {
            edit = AgentWorkspaceService.ReplaceFile(workspace, relativePath, expected, replacement);
        }
        catch
        {
            _codingRetryGuard.CompleteVerification(false);
            throw;
        }
        WriteAudit("completed", "apply_fix_and_verify.edit", edit.Path + "; backup=" + edit.BackupPath);

        var buildTarget = projectDirectory + " (" + adapter + " build)";
        if (!_requestApproval("Build project after reviewed fix", buildTarget))
        {
            WriteAudit("denied", "apply_fix_and_verify.build", buildTarget);
            _codingRetryGuard.CompleteVerification(false);
            return AgentToolResult.Failure("The reviewed edit was applied and backed up, but the user denied the build. This repair attempt is closed. Backup: " + edit.BackupPath);
        }
        if (!WriteAudit("approved", "apply_fix_and_verify.build", buildTarget))
        {
            _codingRetryGuard.CompleteVerification(false);
            return AgentToolResult.Failure("Edit was applied and backed up, but build was blocked because the audit log could not be written. This repair attempt is closed. Backup: " + edit.BackupPath);
        }

        string buildOutput;
        try
        {
            buildOutput = _runBuild(workspace, projectPath, adapter, "build", _cancellationToken)
                .GetAwaiter().GetResult();
            WriteAudit("completed", "apply_fix_and_verify.build", buildTarget);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception or JsonException)
        {
            WriteAudit("failed", "apply_fix_and_verify.build", buildTarget);
            var details = Limit(ex.Message, 10000);
            string diagnostics;
            try { diagnostics = BuildDiagnosticAnalyzer.AnalyzeWithWorkspace(details, workspace); }
            catch (Exception analysisError) when (analysisError is ArgumentException or IOException or UnauthorizedAccessException)
            { diagnostics = "Diagnostic inspection could not complete: " + Limit(analysisError.Message, 300); }
            _codingRetryGuard.CompleteVerification(false);
            return AgentToolResult.Failure("Repair proposal " + proposal.Attempt + " was applied, but build failed. One reviewed retry may be proposed if available. No test was run. Recoverable backup: " +
                edit.BackupPath + Environment.NewLine + diagnostics);
        }

        var testTarget = projectDirectory + " (" + adapter + " test)";
        if (!_requestApproval("Run project tests after successful build", testTarget))
        {
            WriteAudit("denied", "apply_fix_and_verify.test", testTarget);
            _codingRetryGuard.CompleteVerification(false);
            return AgentToolResult.Failure("Build succeeded, but the user denied the test run. This repair attempt is closed. Edit backup: " + edit.BackupPath +
                Environment.NewLine + buildOutput);
        }
        if (!WriteAudit("approved", "apply_fix_and_verify.test", testTarget))
        {
            _codingRetryGuard.CompleteVerification(false);
            return AgentToolResult.Failure("Build succeeded, but tests were blocked because the audit log could not be written. This repair attempt is closed. Edit backup: " +
                edit.BackupPath + Environment.NewLine + buildOutput);
        }

        try
        {
            var testOutput = _runBuild(workspace, projectPath, adapter, "test", _cancellationToken)
                .GetAwaiter().GetResult();
            WriteAudit("completed", "apply_fix_and_verify.test", testTarget);
            var artifacts = ProjectArtifactDiscovery.Discover(workspace, projectPath, adapter);
            _codingRetryGuard.CompleteVerification(true);
            return AgentToolResult.Success("Repair proposal " + proposal.Attempt + " applied. Build and tests both succeeded; this coding repair task is now complete." + Environment.NewLine +
                "Updated file: " + edit.Path + Environment.NewLine + "Recoverable backup: " + edit.BackupPath +
                Environment.NewLine + buildOutput + Environment.NewLine + testOutput +
                (artifacts.Count > 0 ? Environment.NewLine + "Verified artifacts:" + Environment.NewLine + string.Join(Environment.NewLine, artifacts) : ""));
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception or JsonException)
        {
            WriteAudit("failed", "apply_fix_and_verify.test", testTarget);
            string diagnostics;
            try { diagnostics = BuildDiagnosticAnalyzer.AnalyzeWithWorkspace(Limit(ex.Message, 10000), workspace); }
            catch (Exception analysisError) when (analysisError is ArgumentException or IOException or UnauthorizedAccessException)
            { diagnostics = "Diagnostic inspection could not complete: " + Limit(analysisError.Message, 300); }
            _codingRetryGuard.CompleteVerification(false);
            return AgentToolResult.Failure("Repair proposal " + proposal.Attempt + " was applied; build succeeded but tests failed. One reviewed retry may be proposed if available. No automatic second edit was made. Recoverable backup: " +
                edit.BackupPath + Environment.NewLine + diagnostics);
        }
    }

    private AgentToolResult OpenProjectInIde(JsonElement root)
    {
        var workspace = ReadRequiredString(root, "workspace");
        var projectPath = ReadRequiredString(root, "project_path");
        var ide = ReadRequiredString(root, "ide");
        var target = IdeIntegrationService.ValidateProjectTarget(workspace, projectPath);
        var executable = IdeIntegrationService.ResolveExecutable(ide);
        if (executable is null)
            return AgentToolResult.Failure("The selected IDE was not found. Install it or add its executable directory to PATH.");
        var warning = "IDE: " + ide + Environment.NewLine + "Project: " + target +
            Environment.NewLine + "SHADOW will launch the IDE only; it will not control editor UI or modify project files.";
        if (!_requestApproval("Open project in IDE", warning))
        {
            WriteAudit("denied", "open_project_in_ide", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "open_project_in_ide", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var result = IdeIntegrationService.Launch(ide, target);
        WriteAudit("completed", "open_project_in_ide", target + "; ide=" + ide);
        return AgentToolResult.Success(result);
    }

    private AgentToolResult CreateIosBuildHandoff(JsonElement root)
    {
        var workspace = ReadRequiredString(root, "workspace");
        var projectPath = ReadRequiredString(root, "project_path");
        var rootPath = AgentWorkspaceService.ResolveRoot(workspace);
        if (string.IsNullOrWhiteSpace(projectPath) || Path.IsPathFullyQualified(projectPath))
            return AgentToolResult.Failure("Provide a project directory relative to the workspace.");
        var target = Path.GetFullPath(Path.Combine(rootPath, projectPath));
        var relative = Path.GetRelativePath(rootPath, target);
        if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relative) || !Directory.Exists(target))
            return AgentToolResult.Failure("The selected project directory must exist inside the workspace.");
        var content = IosBuildHandoff.CreateMarkdown(target, OperatingSystem.IsMacOS(),
            ToolchainDiscovery.FindToolExecutable("xcodebuild") is not null);
        var destination = Path.Combine(target, "IOS-BUILD-HANDOFF.md");
        if (!_requestApproval("Create iOS/macOS Xcode build handoff (no overwrite)", destination))
        {
            WriteAudit("denied", "create_ios_build_handoff", destination);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "create_ios_build_handoff", destination))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        var created = AgentWorkspaceService.CreateFile(workspace, Path.Combine(projectPath, "IOS-BUILD-HANDOFF.md"), content);
        WriteAudit("completed", "create_ios_build_handoff", created);
        return AgentToolResult.Success("Created iOS build handoff document: " + created +
            Environment.NewLine + (OperatingSystem.IsMacOS() && ToolchainDiscovery.FindToolExecutable("xcodebuild") is not null
                ? "macOS and xcodebuild were detected. Review scheme, signing, and team settings before running the documented commands."
                : "This host cannot perform an official iOS build. Transfer the project and this handoff document to a Mac with Xcode; no build was run."));
    }

    private AgentToolResult RunProjectBuild(JsonElement root)
    {
        var workspace = ReadRequiredString(root, "workspace");
        var projectPath = ReadRequiredString(root, "project_path");
        var adapter = ReadRequiredString(root, "adapter");
        var command = ReadRequiredString(root, "command");
        if (command is not ("build" or "test"))
            return AgentToolResult.Failure("Only build and test operations are supported.");
        var rootPath = AgentWorkspaceService.ResolveRoot(workspace);
        var target = Path.GetFullPath(Path.Combine(rootPath, projectPath));
        _ = ProjectBuildAdapters.CreatePlan(adapter, command, target);
        var toolchainIssue = ProjectBuildAdapters.ValidateToolchain(adapter, command);
        if (toolchainIssue is not null)
            return AgentToolResult.Failure(toolchainIssue);
        var action = $"Run {adapter} project {command}";
        var warning = target + Environment.NewLine +
            "Warning: build scripts, package hooks, tests, and project-defined tasks can execute code. SHADOW runs only fixed adapter commands after your approval.";
        if (!_requestApproval(action, warning))
        {
            WriteAudit("denied", "run_project_build", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "run_project_build", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        _progressReporter?.Invoke("Approved build process starting");
        var output = _usesDefaultBuildRunner
            ? ProjectBuildAdapters.RunAsync(workspace, projectPath, adapter, command, _cancellationToken,
                _progressReporter is null ? null : _ => _progressReporter("Build output received"))
                .GetAwaiter().GetResult()
            : _runBuild(workspace, projectPath, adapter, command, _cancellationToken).GetAwaiter().GetResult();
        _progressReporter?.Invoke("Build process finished; checking deliverables");
        var artifactReport = command == "build"
            ? ProjectArtifactDiscovery.Discover(workspace, projectPath, adapter)
            : Array.Empty<string>();
        WriteAudit("completed", "run_project_build", target + "; artifacts=" + artifactReport.Count);
        var report = artifactReport.Count == 0
            ? output + Environment.NewLine + (command == "build"
                ? "Build command succeeded, but no known deliverable was found in the adapter's standard output folders. Check the project configuration and output path."
                : "Tests completed successfully; no build artifact was expected.")
            : output + Environment.NewLine + "Verified build artifacts:" + Environment.NewLine +
              string.Join(Environment.NewLine, artifactReport);
        return AgentToolResult.Success(report);
    }

    private AgentToolResult RunDotnetBuild(JsonElement root)
    {
        var workspace = ReadRequiredString(root, "workspace");
        var projectPath = ReadRequiredString(root, "project_path");
        var command = ReadRequiredString(root, "command");
        if (command is not ("build" or "test"))
            return AgentToolResult.Failure("Only build and test commands are supported.");
        var target = Path.GetFullPath(Path.Combine(AgentWorkspaceService.ResolveRoot(workspace), projectPath));
        var action = command == "test" ? "Run .NET tests" : "Build .NET project";
        var warning = target + Environment.NewLine +
            "Warning: project-defined MSBuild targets may execute code. SHADOW will run only after your approval.";
        if (!_requestApproval(action, warning))
        {
            WriteAudit("denied", "run_dotnet_build", target);
            return AgentToolResult.Failure("The user denied permission.");
        }
        if (!WriteAudit("approved", "run_dotnet_build", target))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");
        _progressReporter?.Invoke("Approved .NET build/test starting");
        var output = AgentWorkspaceService.RunDotnetAsync(workspace, projectPath, command == "test", _cancellationToken,
            _progressReporter is null ? null : message => _progressReporter(message))
            .GetAwaiter().GetResult();
        _progressReporter?.Invoke(".NET build/test finished");
        WriteAudit("completed", "run_dotnet_build", target);
        return AgentToolResult.Success(output);
    }

    private static string ReadOptionalString(JsonElement root, string property, int maxLength)
    {
        if (!root.TryGetProperty(property, out var value))
            return string.Empty;
        if (value.ValueKind != JsonValueKind.String)
            throw new ArgumentException("Invalid argument: " + property);
        var result = value.GetString()?.Trim() ?? string.Empty;
        if (result.Length > maxLength)
            throw new ArgumentException("Argument is too long: " + property);
        return result;
    }

    private static IReadOnlyList<string> ReadOptionalStringArray(JsonElement root, string property, int maxItems, int maxLength)
    {
        if (!root.TryGetProperty(property, out var value))
            return Array.Empty<string>();
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > maxItems)
            throw new ArgumentException("Invalid array argument: " + property);

        var items = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw new ArgumentException("Invalid array item: " + property);
            var text = item.GetString()?.Trim() ?? string.Empty;
            if (text.Length is < 1 || text.Length > maxLength)
                throw new ArgumentException("Invalid array item length: " + property);
            items.Add(text);
        }
        return items;
    }

    private static IReadOnlyList<AgentResultInput> ReadResultInputs(JsonElement root)
    {
        if (!root.TryGetProperty("result_inputs", out var value))
            return Array.Empty<AgentResultInput>();
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 4)
            throw new ArgumentException("result_inputs must contain at most four mappings.");

        var mappings = new List<AgentResultInput>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Each result_inputs entry must be an object.");
            mappings.Add(new AgentResultInput(
                ReadRequiredString(item, "from_task"),
                ReadRequiredString(item, "to_argument")));
        }
        return mappings;
    }

    private static int ReadRequiredInt(JsonElement root, string property)
    {
        if (!root.TryGetProperty(property, out var value) || !value.TryGetInt32(out var result) || result < 1)
            throw new ArgumentException("Invalid positive integer argument: " + property);
        return result;
    }

    private static string ReadContentString(JsonElement root, string property)
    {
        if (!root.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
            throw new ArgumentException("Missing required string argument: " + property);
        return value.GetString() ?? string.Empty;
    }

    private static string ReadRequiredString(JsonElement root, string property)
    {
        if (!root.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
            throw new ArgumentException("Missing required string argument: " + property);
        var result = value.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(result) || result.Length > 2048)
            throw new ArgumentException("Invalid argument: " + property);
        return result;
    }

    private bool WriteAudit(string result, string tool, string target)
    {
        try
        {
            var path = _auditPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.UtcNow:O}\t{result}\t{tool}\t{Limit(target, 300)}{Environment.NewLine}");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warning("agent.audit_write.failed", ex);
            return false;
        }
    }

    private static string Limit(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";
}

internal sealed record AgentToolDefinition(string Name, string Description, string ParametersJson);
internal sealed record AgentToolResult(bool IsSuccess, string Message, bool RequiresUserAction = false)
{
    public static AgentToolResult Success(string message) => new(true, message);
    public static AgentToolResult Failure(string message) => new(false, message);
    public static AgentToolResult Handoff(string message) => new(true, message, RequiresUserAction: true);
}
