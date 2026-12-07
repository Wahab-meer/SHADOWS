# SHADOW
**Your Personal AI Assistant for Windows**

SHADOW is a lightweight Windows desktop assistant with a JARVIS-inspired command-center interface. It is designed for modest hardware, using cloud AI for demanding language tasks and local Windows features for voice and file operations.

## Current implementation
- WPF desktop dashboard and navigation
- OpenAI-compatible AI chat with streaming, cancellation, bounded retries, and provider settings
- API keys stored in the current Windows user's Credential Manager
- SQLite chat history, multiple conversations, rename/delete, and legacy JSON migration
- Explicit local memory manager; saved memories are only sent to AI when the user opts in
- Local push-to-talk speech recognition and text-to-speech using Windows speech services
- Local file search and bounded PDF/DOCX text extraction; selected files can be moved into a reversible adjacent SHADOW Bin and restored with Undo while the Files window remains open
- Protected computer-control panel limited to Calculator, Notepad, and File Explorer; confirmation and audit logging required
- Dashboard CPU, RAM, and network-availability monitoring
- Windows release workflow configured to create self-contained x64 and x86 packages and Inno Setup installers

Chat history and saved memories are stored locally in SQLite and are **not encrypted**. API keys entered in Settings are stored separately in Windows Credential Manager. Diagnostic logs rotate under `%LOCALAPPDATA%\SHADOW\Logs`. Do not store passwords or other secrets in chat.

## Not implemented / not release-verified
- Wake-word activation
- Microphone device selection
- Persistent file-operation history and undo after restarting the app
- Broad computer automation
- Broad computer automation
- Offline language-model chat
- Code signing
- Clean-machine installer, upgrade, uninstall, and low-memory performance verification
- User-side testing on the target PCs

The installer workflow is configured but must pass on GitHub Actions before downloadable packages are considered available. CI success alone does not prove the installer has been tested on your PC.

## Windows support
The current application uses .NET 8 WPF. Supported target: Windows 10 and Windows 11. Separate x64 and x86 packages are planned by the release workflow.

**Windows 8.1, 8, 7, Vista, and XP are not supported by this .NET 8 application.** Supporting those older systems would require a separate legacy application target and different dependencies; an installer cannot remove this platform limitation. See [Windows support policy](docs/WINDOWS-SUPPORT.md).

## Voice requirements
- A Windows speech recognition language must be installed for the current user.
- Windows microphone privacy settings must allow desktop applications to access the microphone.
- Voice recognition and speech synthesis use local Windows speech services; this module does not upload microphone audio.

## Build and run
Open `SHADOW.sln` in Visual Studio 2022 with the **.NET 8 SDK** and **.NET desktop development** workload, then build and run. Or use:

```powershell
dotnet build SHADOW.sln --configuration Release
dotnet run --project src/SHADOW.Desktop/SHADOW.Desktop.csproj
```

## Configure AI Chat
See [AI Chat setup](docs/AI-CHAT-SETUP.md). Configure the provider in Settings. Supported environment variables:
- `SHADOW_API_KEY` — optional fallback if no key is saved in Credential Manager
- `SHADOW_MODEL` — model name (defaults to `gpt-4o-mini`)
- `SHADOW_API_BASE_URL` — API base URL (defaults to OpenAI's `https://api.openai.com/v1`)

Never put secrets in source files or GitHub commits.

## Project documentation
- [Roadmap](ROADMAP.md)
- [Architecture](docs/ARCHITECTURE.md)
- [AI Chat setup](docs/AI-CHAT-SETUP.md)
- [Windows support policy](docs/WINDOWS-SUPPORT.md)
- [Security policy](SECURITY.md)

## Hardware approach
The baseline target is a Windows 11 PC with 4 GB RAM and an older Intel CPU. SHADOW does not bundle a large local LLM. Wake-word and offline model features remain deferred until resource testing demonstrates they are practical.

## Safety
Computer-control actions remain allow-listed and confirmation-gated. File deletion, overwrite, administrative commands, and system-setting changes are not enabled. Model output and retrieved documents are untrusted and must never be executed directly.
