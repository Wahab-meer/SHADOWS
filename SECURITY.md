# Security Policy

## Reporting
Do not publish API keys, passwords, access tokens, private documents, or personal data in issues or discussions. Rotate any credential that may have been exposed.

## Current safeguards
- AI credentials are read from environment variables and are not included in source code.
- The chat client accepts HTTPS endpoints; plain HTTP is permitted only for localhost loopback development.
- Computer-control actions are not implemented or enabled in this milestone.

## Required safeguards for future milestones
- Store secrets with Windows Credential Manager or DPAPI rather than plain text.
- Require explicit confirmation for destructive or privileged actions.
- Use an allow-list of computer actions and validate all arguments.
- Keep an auditable record of approved actions without recording secrets.
- Treat all model responses and retrieved documents as untrusted data.
