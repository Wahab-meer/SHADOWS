# Architecture

## Design principles
1. Keep the WPF shell responsive and lightweight.
2. Keep network AI, voice engines and automation behind interfaces.
3. Do not block the UI thread during I/O or model operations.
4. Treat model output as untrusted input; never execute it directly.
5. Require explicit user approval for consequential computer actions.
6. Make online/offline capability visible and honest.

## Proposed layers
- **SHADOW.Desktop** — WPF views, navigation, user interaction, local SQLite chat history, Windows Credential Manager, rotating logs, and local Windows speech recognition/text-to-speech, and read-only local file search.
- **SHADOW.Core** — contracts, domain models, permissions and orchestration.
- **SHADOW.Infrastructure** — HTTP clients, SQLite, logging and secure settings.
- **SHADOW.Tests** — unit and integration tests.

## Low-resource target
The first supported configuration is Windows 11 with 4 GB RAM and an older dual-core CPU. Avoid bundling a large local LLM. Cloud inference is optional and requires the user's own provider credentials. Local functionality should remain useful without an internet connection.

## Security boundaries
- API secrets must not be stored in source code or plain-text configuration.
- File deletion, overwrite, install, admin and system-setting actions require confirmation.
- Automation should use allow-listed actions and validated arguments.
- Log action outcomes without logging secrets or private document contents.
