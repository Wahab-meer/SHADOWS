# SHADOW Windows compatibility and adaptive performance

## Compatibility target

SHADOW is a Windows desktop application, not a universal cross-platform app. The release pipeline builds two self-contained variants:

- **win-x64** for 64-bit Windows PCs.
- **win-x86** for 32-bit Windows PCs and compatible 32-bit environments.

The installer is designed for per-user installation under the current Windows profile and must not require administrator privileges. It must not overwrite user data when upgrading.

## Hardware adaptation

At startup SHADOW detects physical memory and logical processor count and selects one of three dashboard profiles:

| Profile | Detection | Behaviour |
|---|---|---|
| Efficiency | Less than 6 GB RAM or 2 or fewer logical CPUs | Disable ambient dashboard animations; refresh system metrics every 5 seconds |
| Balanced | At least 6 GB RAM and more than 2 CPUs, but less than 12 GB RAM or 4 or fewer CPUs | Keep assistant-state animation; refresh metrics every 3 seconds |
| Full experience | At least 12 GB RAM and more than 4 logical CPUs | Normal dashboard effects; refresh metrics every 2 seconds |

This policy adapts dashboard overhead. It does not claim that every optional AI model, browser workflow, or speech engine can run on every PC.

## Graceful capability fallback

- Cloud AI features require a configured provider, valid credentials, and network access. Provider/API charges depend on the selected provider.
- Local model execution is optional and must disclose its hardware requirements before download or activation.
- Voice features must detect missing microphones, speakers, permissions, and installed speech engines; unavailable capabilities must be explained without crashing the app.
- Missing hardware must not prevent SHADOW's dashboard, settings, history, or other unrelated features from opening.
- Use x86 packages on 32-bit Windows and x64 packages on 64-bit Windows.
- Keep the main window usable on smaller common desktop resolutions and avoid forcing the optional context/navigation panels when the window is narrow.

## Verification boundaries

CI validates clean builds, automated tests, and scripted install/reinstall/launch/uninstall on GitHub-hosted Windows runners. It does not prove compatibility with every PC, every audio driver, every GPU, or every Windows configuration. Maintain explicit compatibility tests and collect sanitized diagnostics for real-world failures.
