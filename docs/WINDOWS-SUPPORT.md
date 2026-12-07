# Windows support policy

## Current target

SHADOW currently targets .NET 8 WPF on Windows 10 and Windows 11. The release workflow creates self-contained x64 and x86 packages so the matching app architecture does not require a separate .NET Desktop Runtime installation.

## Important compatibility limits

- Windows 10 and Windows 11 are the supported targets for this .NET 8 build.
- Windows 8.1, Windows 8, Windows 7, Vista, and XP are **not supported** by the current .NET 8 WPF application. A separate legacy application target and dependency strategy would be required; changing an installer setting cannot make .NET 8 run on those systems.
- x86 and x64 packages are built separately. The x86 package is intended for 32-bit Windows 10 installations; x64 is intended for 64-bit Windows 10/11.
- ARM Windows is not currently packaged.

## Before calling a release verified

The GitHub Actions package job must succeed for both architectures. Then the installer must be tested on clean Windows 10 x64, Windows 10 x86, and Windows 11 x64 machines, including upgrade, launch, data preservation, and uninstall checks. CI packaging is not a substitute for those real-device tests.

## User data

Uninstall removes the application files but intentionally preserves chat history, settings, saved memories, and audit records under the user's LocalAppData folder. Users must delete their own data folder separately if they explicitly want a full data wipe.
