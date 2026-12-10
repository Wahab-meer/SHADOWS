# Architecture

## Current implementation

SHADOW is currently a single .NET 8 WPF desktop application plus a console smoke-test project. The UI windows own presentation and user interaction; focused service classes handle provider requests, SQLite persistence, credential storage, file search/recovery, and computer-control policy.

- **SHADOW.Desktop** — WPF dashboard with a shared runtime-state model (idle/listening/thinking/speaking/working/error) driving the animated assistant core, feature windows, OpenAI-compatible chat client, SQLite chat history and explicit memory, locally persisted Soul/character profiles that shape chat system instructions and optional spoken voice, Windows Credential Manager integration, rotating local diagnostics, Windows speech adapters, bounded local file search/document extraction, persistent quarantine history, and confirmation-gated computer-control actions.
- **SHADOW.SmokeTests** — executable smoke tests for memory CRUD/search, file quarantine/history/restore safety, and computer-control allow-list/path validation.
- **GitHub Actions** — Windows build and smoke tests, plus self-contained x64/x86 publish and Inno Setup installer packaging.

The proposed SHADOW.Core, SHADOW.Infrastructure, and broader automated UI-test projects are not yet present. They remain possible future refactoring targets rather than current architecture. Soul profiles are stored separately in `%LOCALAPPDATA%\\SHADOW\\soul-profiles.json`; profile preferences are added to new chat requests, and a profile may override the Settings voice for spoken replies. Avatar appearance is currently descriptive/preview metadata, not a dynamic avatar renderer. The dashboard animation is now driven by the shared runtime state; it reflects activity but does not yet render per-profile avatar artwork.

## Design principles

1. Keep the WPF shell responsive and lightweight.
2. Keep network AI, voice engines, persistence, and automation behind focused service boundaries.
3. Do not block the UI thread during network, file, or model operations.
4. Treat model output and retrieved documents as untrusted input; never execute them directly.
5. Require explicit user approval for consequential computer actions.
6. Make online/offline capability visible and honest.
7. Prefer reversible file operations; never silently overwrite or permanently delete user files.

## Low-resource target

The baseline target is Windows 10/11 with 4 GB RAM and an older Intel CPU. SHADOW does not bundle a large local language model. AI chat requires a configured OpenAI-compatible provider; a provider running locally on the same PC may be used if it exposes the supported API. Local speech, file operations, saved memory, and dashboard functions do not require cloud inference.

Wake-word activation and a bundled offline model remain deferred until idle-resource use, false activation, model footprint, and response latency are measured on target hardware.

## Security boundaries

- API secrets are stored in the current Windows user's Credential Manager, not in source code or plain-text settings.
- Chat history and saved memories currently reside in an unencrypted local SQLite database.
- File search and document extraction are bounded; quarantined files have persistent JSON history and selected-item restore. Restore refuses overwrite.
- Computer control is limited to a strict application allow-list, resolves executables from the Windows system directory, requires per-action confirmation, and writes a local audit record before launch.
- Broad shell, keyboard/mouse automation, administrative actions, permanent file deletion, and system-setting changes are not enabled.
- Audit records avoid prompts, credentials, and private document contents.

## Planned mobile and multi-device architecture

The Windows application remains the trusted device agent. Each installed PC/laptop has its own identity and executes local actions only on that selected device. A paired Android client is a remote control surface, not an unrestricted tunnel into the desktop.

- Pair devices with a short-lived QR code or one-time code; provide device listing and revocation.
- Use authenticated TLS sessions with short-lived tokens, rotation, rate limits, replay protection, and expiry.
- Prefer an outbound desktop connection to a relay rather than exposing inbound router ports.
- Require explicit, scoped approval for consequential actions; show which PC will execute the request.
- Report task state, progress, cancellation, and results; recover safely after reconnect.
- Keep files, credentials, chats, and memory local by default. Optional sync must be explicitly enabled and encrypted; do not copy API keys to the phone by default.

This remote service, pairing flow, phone client, and sync are not implemented in the current build. A phone cannot control a powered-off or disconnected PC. See [Mobile and multi-device plan](MULTI-DEVICE-PLAN.md).
