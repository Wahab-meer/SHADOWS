# SHADOW — Pre-release notes

This document describes the current CI-built Windows preview on the `codex/complete-shadow-assistant` development branch. It is not a claim of production release or target-PC certification.

## Included

- Windows 10/11 WPF desktop application targeting .NET 8, with self-contained x64 and x86 packages.
- OpenAI-compatible chat with streaming, cancellation, bounded retries, SQLite conversation history, and API-key storage in Windows Credential Manager.
- Urdu-first chat behavior, Roman Urdu and mixed-language command understanding, configurable speech culture, push-to-talk, and optional cloud speech recognition/synthesis.
- Local file search, bounded PDF/DOCX extraction, reversible quarantine/recovery, explicit local memory, and protected Calculator/Notepad/File Explorer actions.
- Approval-gated browser actions and human handoff for CAPTCHA, one-time-code, and payment steps.
- Workspace-constrained coding tools, approved build/test adapters, bounded diagnostics, and recoverable file edits.
- Five tool-backed specialist roles (Research, Programmer, Computer, Files, Testing), bounded delegation, dependency validation, and a local task monitor.
- Memory-aware specialist scheduling: one concurrent read-only task on runtime memory limits at or below 6 GiB; up to two above that threshold.
- Reviewed skills/course notes and approval-gated offline SVG export.

## Packaging verification

The Windows CI workflow builds self-contained x64 and x86 publish folders and Inno Setup installers. It runs solution smoke tests and checks installer install, reinstall, and uninstall in temporary directories on hosted Windows runners.

CI success does **not** verify interactive GUI launch, in-place upgrades on the user's PC, microphone hardware, natural Urdu voice quality, or performance on a 4 GB machine. The installers are currently unsigned.

## Known limitations

- Wake-word activation and offline Urdu speech recognition are not implemented.
- Voice is push-to-talk; cloud speech features require a compatible provider, network access, and explicit configuration/consent.
- Specialist roles are tool-backed profiles, not five separate LLMs.
- Broad keyboard/mouse automation, automated YouTube/Meta publishing, mobile remote control, full video editing, and broad graphic-design adapters are not implemented.
- Toolchain discovery is read-only; automatic toolchain installation is not implemented.
- Dependency plans enforce order but do not automatically inject predecessor outputs into later task arguments.
- Percentage progress and safe individual cancellation for write-capable tasks are not implemented.
- 4 GB RAM performance, target-PC GUI/audio operation, and target-PC upgrade behavior still require real-device testing.

## Recommended first test

On a 64-bit Windows 10/11 PC, use the x64 package. Begin with dashboard startup, chat connection, Urdu text replies, conversation history, memory, and file search. Then test voice and approval-gated computer actions separately. On a 4 GB PC, close unnecessary applications and avoid running multiple heavy tasks concurrently.

## Data and security notes

- Chat history and saved memories are stored locally and are not encrypted.
- API keys are stored separately in the current Windows user's Credential Manager.
- Uninstalling the application preserves SHADOW user data under `%LOCALAPPDATA%\SHADOW` and does not automatically remove the saved API credential.
- Do not put passwords or other secrets into chat or memory. Remove the saved API key from SHADOW Settings before uninstalling if you want to revoke it.


## Verified CI run (2026-12-09)

The final documented preview commit for this run, `726416fe83f61f03924c846e27086e6fe06ec13b`, completed both workflows successfully:

- [Windows build and smoke tests](https://github.com/Wahab-meer/SHADOWS/actions/runs/48268733056) — passed.
- [Windows x86/x64 release packages](https://github.com/Wahab-meer/SHADOWS/actions/runs/48268733104) — passed. Both architecture jobs completed self-contained publish, installer creation, install/reinstall/uninstall smoke tests, and artifact uploads.
- Uploaded artifacts: `SHADOW-Setup-x64`, `SHADOW-win-x64-portable`, `SHADOW-Setup-x86`, and `SHADOW-win-x86-portable`.

The GitHub Actions artifacts are temporary CI downloads (not a permanent public release). Use the x64 artifact for 64-bit Windows. The installer remains unsigned. Successful hosted-runner installer checks do not replace a real Windows 11 GUI, microphone, upgrade, and 4 GB RAM test.
