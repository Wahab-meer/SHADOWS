using System.IO;

namespace SHADOW.Desktop;

internal static class IosBuildHandoff
{
    public static string CreateMarkdown(string projectDirectory, bool isMacOS, bool xcodebuildDetected)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory) || !Path.IsPathFullyQualified(projectDirectory) ||
            !Directory.Exists(projectDirectory))
            throw new ArgumentException("An existing absolute iOS project directory is required.");

        var host = isMacOS ? "macOS" : "Non-macOS host";
        var xcode = xcodebuildDetected ? "Detected" : "Not detected";
        return $$"""
# iOS Build Handoff

## Project
- Project directory: `{{projectDirectory}}`
- Handoff generated on: `{{host}}`
- Xcode command-line tools: `{{xcode}}`

## Host requirements
- A supported Mac with a compatible macOS release.
- Xcode installed and opened at least once so required components and licenses can be accepted.
- Apple platform SDKs supplied by the installed Xcode version.
- An Apple Developer account, signing certificate, and provisioning profile when device distribution or App Store upload requires them.

## Inspect the project on the Mac
Open Terminal in the project directory and run:

```bash
xcodebuild -version
xcodebuild -list
```

If the project contains an Xcode workspace, prefer its workspace name; otherwise use the Xcode project name. Replace the placeholders below with the exact scheme and destination reported by Xcode.

## Build and test
For an Xcode project:

```bash
xcodebuild -project "<ProjectName>.xcodeproj" -scheme "<Scheme>" -destination "generic/platform=iOS Simulator" build
xcodebuild -project "<ProjectName>.xcodeproj" -scheme "<Scheme>" -destination "generic/platform=iOS Simulator" test
```

For an Xcode workspace, replace `-project "<ProjectName>.xcodeproj"` with `-workspace "<WorkspaceName>.xcworkspace"`.

## Archive for device distribution
Only after selecting the correct team, bundle identifier, signing certificate, and provisioning profile:

```bash
xcodebuild -project "<ProjectName>.xcodeproj" -scheme "<Scheme>" -destination "generic/platform=iOS" -archivePath "build/SHADOW.xcarchive" archive
```

Export an IPA using an Xcode export-options plist appropriate to the intended distribution method:

```bash
xcodebuild -exportArchive -archivePath "build/SHADOW.xcarchive" -exportPath "build/export" -exportOptionsPlist "ExportOptions.plist"
```

## Before release
- Confirm bundle identifier, app version, build number, deployment target, and required capabilities.
- Verify signing team and provisioning profile; never put certificates, private keys, or passwords in this handoff file.
- Run unit tests and test on a real iPhone/iPad.
- Validate privacy descriptions, permissions, icons, launch screen, accessibility, and network security.
- Review archive/export logs and verify the resulting IPA exists before claiming a successful build.

## SHADOW status
This file is a build handoff only. It does not install Xcode, connect to a Mac, execute build commands, sign an app, or verify an IPA. A successful iOS build must be confirmed on the Mac build host.
""";
    }
}
