# Security Policy

## Reporting
Do not publish API keys, passwords, access tokens, private documents, or personal data in issues or discussions. Rotate any credential that may have been exposed.

## Current safeguards
- API keys entered in Settings are stored using the current Windows user's Credential Manager. An environment-variable fallback remains available for existing setups.
- API requests use HTTPS; HTTP is accepted only for loopback localhost development.
- Chat history is stored locally in SQLite and is not encrypted. Avoid putting secrets or sensitive personal data in chat.
- Diagnostic logs are local, size-rotated, and record event names/statuses and exception types only. Prompts, responses, and API keys are not written to logs.
- Voice recognition uses the local Windows speech engine and the default microphone; microphone audio is not uploaded by this module.
- File search is read-only; content search and preview are limited to common text formats and files up to 1 MB. Opening executable/script files requires an explicit confirmation. File contents are processed locally and are not uploaded.
- Computer-control actions are not implemented or enabled in this milestone.

## Required safeguards for future milestones
- Require explicit confirmation for destructive or privileged actions.
- Use an allow-list of computer actions and validate all arguments.
- Keep an auditable record of approved actions without recording secrets or private document contents.
- Treat all model responses and retrieved documents as untrusted data.
