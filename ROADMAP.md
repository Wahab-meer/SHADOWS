# SHADOW Roadmap

## Milestone 1 — Desktop foundation
- [x] Establish repository structure and project documentation
- [x] WPF dashboard shell and navigation
- [x] Separate AI Chat window
- [x] OpenAI-compatible chat request path
- [x] Confirm successful Windows CI build
- [ ] User-side build and smoke test
- [x] Dashboard CPU, physical RAM, and network availability metrics (Windows local readings)

## Milestone 2 — Core application
- [x] Settings UI for provider configuration
- [x] Local SQLite chat history with per-conversation clear and legacy JSON migration
- [x] Multiple conversations: create, select, rename, delete, and auto-title
- [x] Secure API-key storage using Windows Credential Manager
- [x] Rotating diagnostic logging with secret-safe event details

## Milestone 3 — AI chat
- [x] Basic provider-compatible chat request
- [x] Streaming responses and cancellation
- [x] Export the current local conversation to Markdown or text
- [x] Bounded retry for HTTP 429 and 5xx provider responses (3 attempts; honors Retry-After up to 10 seconds)

## Milestone 4 — Voice
- [x] Local Windows speech-to-text adapter (default microphone)
- [x] Local Windows text-to-speech adapter
- [x] Push-to-talk start/stop controls
- [ ] Microphone device selection and clearer permission diagnostics
- [ ] Wake-word support only after resource testing

## Milestone 5 — Local tools, memory, and control
- [x] Read-only local file-name and text-content search with a 1 MB text-file limit
- [x] Bounded local text extraction and search for PDF (first 40 pages) and DOCX (up to 10 MB files)
- [x] Local SQLite memory manager: explicit add, list, and confirmed delete
- [x] Protected computer-control panel with a strict allow-list (Calculator, Notepad, File Explorer)
- [x] Per-action confirmation and local UTC audit log for approved/denied app launches
- [x] Resolve allow-listed app executables only from the Windows system directory
- [x] Automated Windows CI smoke tests for memory CRUD, validation, and computer-control allow-list/path checks
- [ ] User-side practical verification on target PCs
- [x] Connect selected memories to AI chat context with user-controlled inclusion (off by default; bounded to 20 entries)
- [ ] Safe file operations with explicit confirmation and undo
- [ ] Broader computer automation only after permission scopes, audit review, and rollback are implemented

## Milestone 6 — Release
- [ ] Installer and clean uninstall
- [ ] Windows compatibility matrix
- [ ] Low-memory performance testing
- [ ] Signed release and user documentation

A checkbox records implementation, not release readiness. New memory/control code must pass Windows CI and user-side testing before it is considered verified. A checked item does not imply that the user's PC has been tested.
