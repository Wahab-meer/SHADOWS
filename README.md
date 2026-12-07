# SHADOW
**Your Personal AI Assistant for Windows**

SHADOW is a Windows desktop assistant project with a JARVIS-inspired command-center interface. The design goal is a lightweight, modular application that can run on modest Windows hardware while using cloud AI for demanding language tasks.

## Current status
Repository setup is in progress. The first milestone is a clean, buildable WPF desktop foundation. AI services, voice, persistent memory, file intelligence and computer automation are separate milestones and must not be considered implemented until their code and tests are present.

## Planned modules
- Desktop dashboard and navigation
- AI chat (provider/API integration, streaming, conversation history)
- Voice input and speech output
- Permission-gated computer actions
- Local file search and document tools
- SQLite conversation and preference storage
- Settings, privacy controls and secure API-key handling
- Installer and release packaging

## Hardware-aware design
The initial target is Windows 11 on a low-resource PC (4 GB RAM, older Intel CPU). The desktop shell should remain lightweight. Cloud AI is the primary intelligence path; offline mode will initially focus on local commands and file operations rather than promising a large offline language model.

## Build
Open `src/SHADOW.Desktop/SHADOW.Desktop.csproj` in Visual Studio 2022 with the .NET 8 SDK installed, then build and run.

## Safety
Computer-control actions must be permission-gated. Destructive file operations, installations, administrative commands and system-setting changes require explicit confirmation. Never commit API keys, passwords, tokens or personal files.

## Roadmap
See [ROADMAP.md](ROADMAP.md) and [ARCHITECTURE.md](docs/ARCHITECTURE.md).
