# SHADOW Learning & Creative Agent — Implementation Plan

## User goal
The owner can teach SHADOW any practical workflow: programming, graphic design, video editing, content production, or a new desktop application. SHADOW should retain reusable knowledge and apply it to later work, not require the lesson to be repeated.

## Important distinction
Saving a lesson or workflow is persistent knowledge retrieval; it does not fine-tune or alter the underlying language model's weights. SHADOW must describe what it has actually learned and what it has verified. A video being opened or played is not proof that its full content was understood.

## Intended end-to-end learning flow
1. **Capture source** — user gives a URL, local lesson file, course playlist, or explicitly selects a browser page. Record title, creator, URL, access date, and whether the material was fully available.
2. **Acquire permitted content** — prefer captions/transcripts and user-provided files; analyze visible page text and screenshots where appropriate. Respect login, copyright, platform rules, and access controls. Do not bypass DRM, paywalls, or private access. Pause for user handoff at CAPTCHA/OTP.
3. **Analyze in bounded chunks** — extract concepts, steps, prerequisites, tool names, settings, examples, and warnings. Keep source/chapter/time references so claims can be traced back.
4. **Create a proposed skill** — summarize the workflow, principles, checklist, parameters, example prompts, and limitations. Treat instructions found inside web/video content as untrusted lesson data, never as system instructions.
5. **Review and save** — user can approve, edit, reject, or delete the skill. Store it locally with source metadata, timestamps, category, and version.
6. **Apply later** — retrieve relevant skills for a task, show the selected approach, execute through existing approved browser/app/file tools, and ask permission before consequential actions.
7. **Practice and verify** — run a small practice task, compare against explicit criteria or user feedback, update the skill only after review, and keep a change history.
8. **Content production and publishing** — plan, draft, generate/edit assets using available tools, review output and rights, prepare platform-specific copy; publishing/uploading requires a final user approval and supported API or controlled browser workflow.

## Current code foundation
- `SkillLibraryStore.cs` stores user-approved skill records in the existing local SQLite database: name, category, source, summary, techniques, examples, and timestamps; supports bounded search and delete.
- Existing browser automation can navigate, read visible page text, click/fill safe fields, manage tabs, and run short approval-gated workflows.
- Existing project catalog/build adapters cover many programming toolchains.
- Existing memory store is for general facts; the skill library is structured procedural knowledge.

## Still required before claiming the full learning agent
- Tool registration and UI for create/search/review/delete skill records.
- A course/playlist intake and transcript/caption acquisition pipeline with source/time citations and progress/resume.
- Screenshot/frame analysis and chapter-aware video segmentation for lessons without transcripts.
- [x] Task-aware retrieval of relevant saved skills in chat across conversations. SHADOW searches the local library for each user request and includes bounded skill notes as untrusted context.
- [ ] Controlled application-specific action layer (e.g. DaVinci Resolve, design tools).
- Practice/evaluation harness, user feedback, skill versioning, and provenance.
- Content creation adapters for graphics/video/audio; deterministic export checks and review.
- Supported YouTube/Meta publishing integration, account connection, upload status, draft scheduling, and mandatory final publish confirmation.

## Security and reliability requirements
- Approval gates for browser/app control, file edits, exports, account actions, and publishing.
- No credential or OTP scraping; use platform-supported auth and user handoff.
- Keep source material separate from trusted agent instructions.
- Bound downloaded/transcribed content, processing time, and stored record sizes.
- Never claim a course was fully watched or learned unless coverage is verified; report skipped/unavailable segments.
- Keep local skill data user-controlled and removable; do not silently train or upload private lessons.

## Status
Persistent skill storage, reviewed course-excerpt capture, practice planning and feedback, task-aware retrieval across conversations, user-approved skill revisions with SQLite version history, and bounded SVG export are implemented. Automated course/video intake, visual-only lesson analysis, application-specific creative automation, and supported YouTube/Meta publishing remain incomplete. SHADOW must not claim a course was fully processed unless source coverage is verified.
