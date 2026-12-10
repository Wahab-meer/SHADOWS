# Windows installation and setup

## Choose a package

SHADOW targets Windows 10 and Windows 11. Select the package for the Windows architecture:

- **x64 installer**: `SHADOW-Setup-x64` for 64-bit Windows (recommended).
- **x86 installer**: `SHADOW-Setup-x86` for 32-bit Windows.
- **Portable x64/x86**: use the matching `SHADOW-win-x64-portable` or `SHADOW-win-x86-portable` package.

The packages are self-contained; a separate .NET runtime installation is not required. The installer installs under Program Files and requests administrator approval. Installers are unsigned. GitHub Actions verifies install, reinstall, and uninstall in a temporary folder on a clean hosted Windows runner; application launch and target-PC upgrade remain unverified.

## Download from GitHub Actions

1. Open the [Windows release packages workflow](https://github.com/Wahab-meer/SHADOWS/actions/workflows/release-packages.yml).
2. Open the latest successful run on the project branch or release.
3. In **Artifacts**, download the installer or portable package for your architecture. GitHub downloads each artifact as a ZIP file.
4. Extract the ZIP. For an installer, run `SHADOW-Setup-x64.exe` or `SHADOW-Setup-x86.exe`. For portable, extract the publish folder and run `SHADOW.exe`.

Pull-request and manual workflow artifacts are retained for 14 days. Use the workflow link above to open the latest successful run and download its artifacts.

## First-run setup

1. Launch SHADOW from the Start menu or desktop shortcut.
2. Open **Settings** and enter the OpenAI-compatible provider's API base URL and model.
3. Enter the API key in the password field and choose **Save settings**. SHADOW stores it in the current Windows user's Credential Manager, not in the plain-text settings file.
4. Open **AI Chat** and send a short message to verify the provider connection.

Cloud AI, online speech recognition, and cloud speech synthesis need a compatible provider, a valid API key, network access, and provider support for the selected model. Usage may incur provider charges. Never paste API keys into chat, screenshots, source files, or public issues.

On PCs with a .NET runtime memory limit of 6 GiB or less, SHADOW automatically limits specialist read-only concurrency to one task to reduce memory pressure. On a 4 GB PC, close other heavy applications and avoid running browser automation and builds at the same time. This is a conservative scheduling safeguard, not a substitute for real-device performance testing.

### 4 GB RAM operating guidance

- SHADOW does not start microphone capture, speech recognition, or a Playwright-controlled browser when the main dashboard opens. Voice components are initialized only when you open the Voice window or start a voice action; the controlled browser is created only when a browser action is requested.
- Keep only one heavy activity active at a time: use either browser automation or a project build, not both. Close the SHADOW browser session when finished so its browser processes and page memory can be released.
- Chat loads at most the latest 200 messages from SQLite and keeps at most 200 message controls in the visible window. Older saved messages remain in the local SQLite history archive and are not loaded into the active chat window; clearing a conversation deletes its full history. The current chat export action exports only the active, loaded window, so full-archive export is not yet available.
- For the lightest session, start SHADOW, open AI Chat only when needed, use cloud AI rather than attempting a local language model, and close Voice/Browser windows or sessions after use.
- These are operating recommendations based on the current code paths, not measured RAM figures. Actual idle and peak memory use still needs to be measured on the target 4 GB Windows 11 PC.

## Voice setup and privacy

- Select an input language and microphone in **Settings** or the Voice window.
- Local Windows speech recognition requires the matching Windows speech component. If it is missing, local recognition reports that fact instead of silently switching Urdu to Hindi or English.
- Online transcription is disabled until explicitly enabled in Settings. Starting an online recording first asks for permission. Audio stays on the PC while recording; it is sent over HTTPS only after pressing **Stop & transcribe**. Recordings are limited to 24 MB (below the provider's 25 MB upload ceiling) and temporary audio is deleted after the request.
- Cloud speech output uses the configured synthesis model and voice. Urdu voice quality depends on the chosen provider and has not been verified on a physical target PC.
- Wake-word listening is not implemented; voice control is push-to-talk.

## Updates, uninstall, and local data

- To update an installed copy, download and run the newer installer for the same architecture.
- Uninstall SHADOW from **Windows Settings → Apps → Installed apps**.
- Chat history, memories, skills, and settings are stored under `%LOCALAPPDATA%\SHADOW`; the API key is stored separately in Windows Credential Manager. Uninstalling SHADOW does not remove those user data or credentials. Remove the saved key in SHADOW Settings before uninstalling if you want to revoke it.
- Chat history and saved memories are not encrypted. Do not store passwords or other secrets in SHADOW chat or memory.

## Build verification

GitHub Actions verifies the solution build and smoke tests, creates x86/x64 self-contained installers and portable artifacts, and performs install/reinstall/uninstall smoke tests in temporary folders. These CI checks do not test GUI launch or in-place upgrade on the target PC. Code signing, real microphone tests, Urdu voice-quality checks, wake-word false-positive tests, and low-memory performance testing remain outstanding.
