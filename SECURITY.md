# Security Policy

## Reporting
Do not publish API keys, passwords, access tokens, private documents, or personal data in issues or discussions. Rotate any credential that may have been exposed.

## Current safeguards
- API keys entered in Settings are stored using the current Windows user's Credential Manager. An environment-variable fallback remains available.
- API requests use HTTPS; HTTP is accepted only for loopback localhost development.
- Chat history and saved memories are stored locally in SQLite and are not encrypted. Avoid putting secrets or sensitive personal data in chat.
- Diagnostic logs are local, size-rotated, and record event names/statuses and exception types only. Prompts, responses, and API keys are not written to logs.
- Voice recognition uses the local Windows speech engine; microphone audio is not uploaded by this module.
- File search and preview are bounded. Selected files can be moved only after confirmation into an adjacent SHADOW quarantine folder; persistent history supports selecting and restoring entries across nested folders and app restarts. Restore refuses to overwrite. Opening executable/script files requires explicit confirmation.
- Computer control is restricted to Calculator, Notepad, and File Explorer, requires confirmation, and writes a local audit record before launch. If the audit record cannot be written, launch is blocked.
- Coding-agent workspace writes are limited to approved source/text extensions and a selected existing workspace. New files cannot overwrite existing files; edits require reviewed expected content and create backups. Path traversal and detected symbolic links/junctions are rejected, and .NET build/test execution has a time limit.
- Browser automation accepts HTTP/HTTPS destinations only, rejects embedded credentials and detected loopback/private/reserved IP destinations, and validates each routed request with a bounded DNS lookup. This is defense-in-depth, not a complete DNS-rebinding-proof network boundary; avoid using browser automation for sensitive internal networks.
- Installer uninstall intentionally preserves user data under LocalAppData.

## Not yet implemented
- Wake-word activation; microphone selection is implemented but needs real-device testing
- Permanent file deletion and editing are intentionally not enabled
- Broad computer automation, administrative actions, and system-setting changes
- Encryption of chat history and saved memories
- Code signing and clean-machine release verification

## Required safeguards for future milestones
- Require explicit confirmation for destructive or privileged actions.
- Keep computer actions allow-listed and validate all arguments.
- Keep an auditable record without recording secrets or private document contents.
- Treat model responses and retrieved documents as untrusted data; never execute them as commands.
