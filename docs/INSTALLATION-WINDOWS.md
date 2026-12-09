# Install SHADOW on Windows

This guide is for the current .NET 8 WPF release. For a 64-bit Windows 10/11 PC, use the **x64** installer.

## Download the installer

1. Open the [SHADOW Windows release workflow](https://github.com/Wahab-meer/SHADOWS/actions/workflows/release-packages.yml).
2. Open the newest run whose status is **success**. Do not download artifacts from a failed, cancelled, or still-running run.
3. In the run's Artifacts section, download **SHADOW-Setup-x64**. GitHub downloads it as a ZIP archive.
4. Extract the ZIP, then locate and run `SHADOW-Setup-x64.exe`.
5. Follow the setup wizard. The current installer requests administrator permission to install under Program Files. A desktop shortcut is optional.
6. When setup finishes, launch SHADOW from the Start menu or desktop shortcut.

The release workflow also produces a portable x64 folder. Use the installer artifact for a normal Windows installation. Workflow artifacts are temporary and currently retained for 14 days; if the artifact has expired, use a newer successful run.

## First launch

1. Open **Settings** in SHADOW.
2. Configure an OpenAI-compatible provider URL, model name, and API key.
3. Save the key through Settings. SHADOW stores it in the current Windows user's Credential Manager; do not paste it into source code or commit it to Git.
4. Return to AI Chat and send a short test message while connected to the internet.

The installer is self-contained for its target architecture, so a separate .NET 8 runtime installation should not be required. AI chat and cloud speech features still require internet access and a valid provider credential.

## Notes for a 4 GB RAM PC

- Choose **x64** for 64-bit Windows.
- Close unnecessary applications before first launch to leave memory available.
- SHADOW does not bundle a large local language model. Cloud AI is the practical default on a 4 GB machine.
- Do not enable or install a large offline model expecting it to run comfortably on this hardware.
- Local Windows speech recognition depends on the exact speech language component being installed in Windows. Urdu cloud transcription is a separate online feature and requires a configured provider.

## Upgrade and uninstall

- Before upgrading, close SHADOW. Run the newer x64 installer and follow the setup wizard.
- To uninstall, open **Settings → Apps → Installed apps**, find **SHADOW Personal AI Assistant**, and choose **Uninstall**.
- Keep a separate backup of any important chats or memory before uninstalling or changing Windows installations. Do not assume a reinstall is a data backup.

## Verification limits

A successful GitHub Actions run verifies the automated Windows build, smoke tests, and package-generation steps that ran in that workflow. It does **not** prove clean-machine installation, upgrade, microphone behavior, or performance on every PC. Those checks still require testing on the target Windows machine.

The current installer is not code-signed. Download it only from the official SHADOW repository's successful workflow run. If Windows displays a publisher or SmartScreen warning, verify the download source before deciding whether to continue; do not bypass a warning for an installer from an unknown source.
