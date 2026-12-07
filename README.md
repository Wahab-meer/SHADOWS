# SHADOW
**Your Personal AI Assistant for Windows**

SHADOW is a lightweight Windows desktop assistant with a JARVIS-inspired command-center interface. It is being developed for modest hardware, with cloud AI used for demanding language tasks and local features designed to work without a large local model.

## Current implementation
- WPF desktop dashboard and navigation
- Separate AI Chat window
- OpenAI-compatible chat endpoint integration
- In-app AI provider settings for API base URL and model
- API key saved in the current Windows user's Credential Manager (environment-variable fallback supported)
- Streaming AI responses with a Stop button
- Local push-to-talk speech recognition and text-to-speech using Windows speech services
- Voice transcripts can be opened directly in AI Chat
- Provider error handling and request timeout
- Chat history saved locally in SQLite at `%LOCALAPPDATA%\SHADOW\shadow.db`
- Legacy JSON history is migrated automatically and retained as a `.migrated` backup
- Clear-history action in the chat window
- Chat history is limited to the most recent 200 messages and the request context to 40 messages

Chat history currently uses a local SQLite database and is **not encrypted**. Diagnostic logs are stored under `%LOCALAPPDATA%\SHADOW\Logs` and rotate to keep disk usage bounded. Do not store passwords, API keys, or other secrets in chat. API keys entered through Settings are stored separately in Windows Credential Manager.

## Not implemented yet
Wake-word activation, microphone device selection, file-content search, document extraction, file modification/deletion tools, computer automation, live system monitoring, installer, and offline language-model chat. These must not be considered available until implemented and tested.

## Voice requirements
- A Windows speech recognition language must be installed and available to the current Windows user.
- Windows microphone privacy settings must allow desktop applications to access the microphone.
- Voice recognition and speech synthesis use local Windows speech services; the voice module does not upload microphone audio.

## Requirements
- Windows 11 (initial development target)
- Visual Studio 2022 with the **.NET 8 SDK** and **.NET desktop development** workload

## Build and run
Open `SHADOW.sln` in Visual Studio 2022, choose **Release** or **Debug**, then build and run. You can also run:

```powershell
dotnet build SHADOW.sln --configuration Release
dotnet run --project src/SHADOW.Desktop/SHADOW.Desktop.csproj
```

## Configure AI Chat
See [AI Chat setup](docs/AI-CHAT-SETUP.md). Configure the provider in the app's Settings page. Existing environment variables are also supported:
- `SHADOW_API_KEY` — optional fallback if no key is saved in Credential Manager
- `SHADOW_MODEL` — model name (defaults to `gpt-4o-mini`)
- `SHADOW_API_BASE_URL` — API base URL (defaults to OpenAI's `https://api.openai.com/v1`)

Never put secrets in source files or GitHub commits. The in-app Settings page is the recommended way to save the API key.

## Project documentation
- [Roadmap](ROADMAP.md)
- [Architecture](docs/ARCHITECTURE.md)
- [AI Chat setup](docs/AI-CHAT-SETUP.md)
- [Security policy](SECURITY.md)

## Hardware approach
The target baseline is a Windows 11 PC with 4 GB RAM and an older Intel CPU. SHADOW avoids bundling a large local LLM. Offline support will initially focus on lightweight local commands and file operations.

## Safety
Computer-control actions will be permission-gated. File deletion, overwrite, installations, administrative commands and system-setting changes must require explicit confirmation. Model output is untrusted and must never be executed directly.
