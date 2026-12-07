# SHADOW Roadmap

## Milestone 1 — Desktop foundation
- [x] Establish repository structure and project documentation
- [x] WPF dashboard shell and navigation
- [x] Separate AI Chat window
- [x] OpenAI-compatible chat request path
- [x] Confirm successful Windows CI build
- [ ] User-side build and smoke test

## Milestone 2 — Core application
- [x] Settings UI for provider configuration
- [x] Local SQLite chat history with clear-history action and legacy JSON migration
- [x] Secure API-key storage using Windows Credential Manager
- [x] Rotating diagnostic logging with secret-safe event details

## Milestone 3 — AI chat
- [x] Basic provider-compatible chat request
- [x] Streaming responses and cancellation
- [ ] Conversation management and export
- [ ] Retry and rate-limit handling

## Milestone 4 — Voice
- [x] Local Windows speech-to-text adapter (default microphone)
- [x] Local Windows text-to-speech adapter
- [x] Push-to-talk start/stop controls
- [ ] Microphone device selection and clearer permission diagnostics
- [ ] Wake-word support only after resource testing

## Milestone 5 — Local tools
- [x] Read-only local file-name search and text preview (1 MB preview limit)
- [ ] Safe file operations with explicit confirmation
- [ ] File-content search and document extraction for supported formats
- [ ] Explicit approval workflow for sensitive actions
- [ ] Audit trail for computer-control actions

## Milestone 6 — Release
- [ ] Installer and clean uninstall
- [ ] Windows compatibility matrix
- [ ] Low-memory performance testing
- [ ] Signed release and user documentation

A checkbox is only marked complete after implementation and verification. A checked implementation item does not imply that the user's PC has been tested.
