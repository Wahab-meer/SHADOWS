# Urdu and multilingual command guide

## SHADOW's default language

SHADOW's default chat response language is **Pakistani Urdu in Urdu script**. Its system instruction is designed to understand:
- Urdu script (اردو)
- Roman Urdu (for example, "mera project kholo")
- English
- Mixed Urdu-English sentences and technical vocabulary

It must not silently answer in Hindi or use Devanagari script. The user can change the reply language in Settings to English or automatic language matching.

## How to give commands

You do not need to memorize special command words. Speak naturally and state the goal. Examples:

- "SHADOW, mera Visual Studio wala project kholo aur pehle uska structure samjho."
- "Is project ko build karo. Agar error aaye to mujhe Urdu mein samjhao aur fix propose karo."
- "Pehle tests chalao, phir result batao. Meri approval ke baghair files change mat karna."
- "Mere liye ek Android app banao. Kotlin use karo aur project ko build karke verify karo."
- "Is English document ka Urdu mein summary bana do."
- "Mujhe jawab Urdu رسم الخط mein do."
- "Please answer this one in English."

For risky or irreversible actions, SHADOW should explain the action and ask permission. It must report honestly whether a command, build, test, upload, or installation actually succeeded.

## Programming and project languages

SHADOW's project catalog and adapters cover a range of project types. Relevant languages include:
- C# / .NET, C and C++
- Python, Java, Kotlin, Swift
- JavaScript and TypeScript
- HTML, CSS, PHP
- Go and Rust
- Dart / Flutter
- SQL and common configuration formats
- Shell and PowerShell scripts where a supported, approved workflow exists

Actual build and test ability depends on the project's framework, operating system, and installed SDK/toolchain. SHADOW must check prerequisites first and must not claim a language or platform build is available when the required tools are missing. For example, native iOS builds require macOS and Xcode; a Windows PC can prepare a handoff but cannot itself run Xcode.

## Speech recognition: current limitation

The speech-language selector supports Urdu (Pakistan), English, Arabic, Spanish, French, German, Chinese, Japanese, and an **automatic detection** option for online transcription. Automatic detection omits the forced provider language field so the configured provider can identify Urdu, Roman Urdu, English, or mixed-language speech. It is available only through the optional online transcription path; local Windows recognition still requires one specific installed culture. Audio remains local until the user confirms the recording upload.

The language selector in Settings records the requested speech language. Local recognition uses a Windows speech recognizer for that exact culture. The matching Windows speech component must be installed and available to the current user.

If Urdu (Pakistan) recognition is not installed, SHADOW reports that it is unavailable; it must not quietly interpret Urdu as Hindi or English. This is an important limitation: **Urdu voice transcription and Urdu voice synthesis still need a dedicated Urdu-capable engine and verified tests on real Windows devices.** Selecting Urdu in Settings does not by itself install or create that engine.

Microphone access also requires Windows desktop-app microphone permission. Voice input remains push-to-talk; wake-word listening is not enabled.

## Recommended development sequence

1. Verify Urdu text replies and mixed-language command interpretation in AI Chat.
2. Add a dedicated Urdu-capable speech-to-text provider with clear online/offline status and user consent before any audio leaves the PC.
3. Add Urdu-capable speech synthesis and select a matching installed voice.
4. Test Urdu script, Roman Urdu, noisy-room speech, English technical names, and mixed-language commands on the target Windows PCs.
5. Keep English and other language support configurable without changing source-code languages or project files.
