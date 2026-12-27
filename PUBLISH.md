# BatteryNotifier — Publishing & Distribution Guide

## Overview

BatteryNotifier is published as self-contained executables for Windows, macOS and Linux. Releases are distributed via GitHub Releases with SHA-256 checksums and Velopack installers. An in-app update checker notifies users when new versions are available.

---

## Quick Start — Local Build

```bash
# Windows x64
dotnet publish BatteryNotifier.Avalonia/BatteryNotifier.Avalonia.csproj \
  -c Release -r win-x64

# Windows ARM64 (Surface Pro X, Snapdragon laptops)
dotnet publish BatteryNotifier.Avalonia/BatteryNotifier.Avalonia.csproj \
  -c Release -r win-arm64

# macOS Apple Silicon (M1/M2/M3/M4)
dotnet publish BatteryNotifier.Avalonia/BatteryNotifier.Avalonia.csproj \
  -c Release -r osx-arm64

# macOS Intel
dotnet publish BatteryNotifier.Avalonia/BatteryNotifier.Avalonia.csproj \
  -c Release -r osx-x64

# Linux x64
dotnet publish BatteryNotifier.Avalonia/BatteryNotifier.Avalonia.csproj \
  -c Release -r linux-x64

# Linux ARM64 (Raspberry Pi, ARM servers)
dotnet publish BatteryNotifier.Avalonia/BatteryNotifier.Avalonia.csproj \
  -c Release -r linux-arm64
```

The `.csproj` already sets `SelfContained=true`, `PublishSingleFile=true`, `EnableCompressionInSingleFile=true`, and `IncludeNativeLibrariesForSelfExtract=false` — no extra `-p:` flags needed for basic builds.

macOS builds use Native AOT instead of a single-file JIT build: one native executable next to its `.dylib` files. They need the Xcode command line tools and can only be built on a Mac. `osx-x64` follows the same settings but is not built in CI.

Publish Windows builds on Windows. From another OS, `BatteryNotifier.Core` compiles without its Windows code (WMI, NAudio) unless you add `-p:IsWindowsTarget=true`.

Output: `BatteryNotifier.Avalonia/bin/Release/net10.0/<rid>/publish/`

### Trimming

The `.csproj` trims every assembly (`TrimMode=full`). CI overrides this with `-p:TrimMode=partial`, which trims only assemblies that opt in. Add the same flag to get the build that CI ships.

---

## CI/CD — GitHub Actions

The workflow at `.github/workflows/build-and-release.yml` handles everything:

### On every push/PR:
1. Restores, builds, and tests on all active targets (win-x64, win-arm64, osx-arm64, linux-x64, linux-arm64), and checks the notification model
2. Publishes self-contained builds as a folder of files (`PublishSingleFile=false`), native code on macOS
3. Packs Velopack installers, and an AppImage on Linux
4. Uploads build artifacts

### On version tags (`v*`):
All of the above, plus:
5. Signs the Windows `.exe` and `.dll` files with signtool
6. Signs + notarizes the macOS `.app` with codesign/notarytool
7. Generates SHA-256 checksums
8. Creates a GitHub Release with all artifacts, not marked as latest
9. Submits the Windows installers to winget and updates the Homebrew cask in `Sandip124/homebrew-tap`

### Triggering a release:

```bash
./scripts/bump-version.sh patch --tag   # or minor, or major
git push origin master --tags
```

The script changes `<Version>` in the `.csproj`, which owns the version, and `Info.plist`, then commits and tags. `Constants.ApplicationVersion` reads the version from the assembly.

The release is **public at once**, not a draft. Review the notes, then mark it as latest on GitHub: the app's own update check asks for the latest release.

---

## Code Signing

### Windows

Requires a code signing certificate (EV or standard).

**GitHub Secrets required:**
| Secret | Description |
|--------|-------------|
| `WINDOWS_CERTIFICATE` | Base64-encoded `.pfx` certificate |
| `WINDOWS_CERTIFICATE_PASSWORD` | PFX password |

**Encode your certificate:**
```bash
base64 -i certificate.pfx | pbcopy  # macOS
certutil -encode certificate.pfx encoded.txt  # Windows
```

**Local signing:**
```bash
signtool sign /f certificate.pfx /p "password" \
  /tr https://timestamp.digicert.com /td sha256 /fd sha256 \
  BatteryNotifier.exe
```

### macOS

Requires an Apple Developer ID certificate and an Apple Developer account for notarization.

**GitHub Secrets required:**
| Secret | Description |
|--------|-------------|
| `MACOS_CERTIFICATE` | Base64-encoded `.p12` Developer ID Application certificate |
| `MACOS_CERTIFICATE_PASSWORD` | P12 password |
| `MACOS_KEYCHAIN_PASSWORD` | Temporary keychain password (any random string) |
| `MACOS_SIGNING_IDENTITY` | Certificate CN, e.g. `"Developer ID Application: Your Name (TEAMID)"` |
| `APPLE_ID` | Apple ID email |
| `APPLE_TEAM_ID` | Apple Developer Team ID |
| `APPLE_APP_PASSWORD` | App-specific password (appleid.apple.com → Security → App-Specific Passwords) |

**Local signing:**
```bash
# Sign
codesign --force --options runtime --timestamp \
  --entitlements BatteryNotifier.Avalonia/Entitlements.plist \
  --sign "Developer ID Application: Your Name (TEAMID)" \
  publish/BatteryNotifier

# Notarize
ditto -c -k --keepParent publish/BatteryNotifier /tmp/notarize.zip
xcrun notarytool submit /tmp/notarize.zip \
  --apple-id "your@email.com" \
  --team-id "TEAMID" \
  --password "app-specific-password" \
  --wait

xcrun stapler staple publish/BatteryNotifier
```

**Entitlements** (`Entitlements.plist`) grant the .NET runtime the JIT and unsigned memory permissions it needs. Without these, the signed binary will crash on Apple Silicon.

### Linux

Linux binaries are not typically code-signed, but you can GPG-sign the release tarball:

```bash
gpg --armor --detach-sign BatteryNotifier-linux-x64.tar.gz
```

Users verify with:
```bash
gpg --verify BatteryNotifier-linux-x64.tar.gz.asc
```

---

## Auto-Update

The app checks GitHub Releases API every 6 hours for new versions via `UpdateService`. When an update is found:

1. A message appears in the app window: "Update available"
2. The user can click "Check for Updates..." in the tray menu
3. A copy installed with a Velopack installer downloads the update and restarts. Any other copy opens the GitHub release page in the browser

**How it works:**
- `UpdateService` compares `Constants.ApplicationVersion` against the `tag_name` of the latest GitHub release
- Uses `System.Version` comparison (semver-compatible)
- First check happens 2 minutes after startup (avoids slowing launch)
- Rate-limited to the GitHub API's anonymous rate limit (60 req/hour)

---

## Tamper Protection & Integrity

### Build-time
- **Embedded PDB**: Stack traces work without shipping separate `.pdb` files (`DebugType=embedded`)

### Runtime
- **SHA-256 checksums**: Published alongside every release for verification

### Code signing
- **Windows Authenticode**: Prevents "Unknown publisher" warnings and ensures binary integrity
- **macOS Gatekeeper**: Signed + notarized binaries pass Gatekeeper without user intervention
- **Timestamp**: All signatures include RFC 3161 timestamps — valid even after certificate expiry

### What code signing does NOT protect against
- A determined attacker with admin access can still replace the binary
- Code signing proves *publisher identity*, not that the code is free of vulnerabilities
- For high-security environments, consider additional measures like application whitelisting

---

## Release Checklist

1. **Run tests locally**:
   ```bash
   dotnet test
   ```

2. **Test publish locally** (at least your current platform):
   ```bash
   dotnet publish BatteryNotifier.Avalonia/BatteryNotifier.Avalonia.csproj -c Release -r osx-arm64
   ./BatteryNotifier.Avalonia/bin/Release/net10.0/osx-arm64/publish/BatteryNotifier
   ```

3. **Bump the version, commit, tag, push**:
   ```bash
   ./scripts/bump-version.sh patch --tag
   git push origin master --tags
   ```

4. **Wait for CI** — builds all targets, signs (if secrets configured), creates the release, updates winget and Homebrew

5. **Review the release** on GitHub — edit release notes if needed, then mark it as latest

6. **Verify checksums** match artifacts:
   ```bash
   sha256sum -c checksums-sha256.txt
   ```

---

## Platform-Specific Notes

### Windows
- Users may see SmartScreen warnings until the signing certificate builds reputation
- EV (Extended Validation) certificates bypass SmartScreen immediately
- Standard certificates need ~1000 downloads to build trust

### macOS
- Unsigned builds require: System Settings → Privacy & Security → "Open Anyway"
- Notarized builds open without any warnings
- `LSUIElement=true` in Info.plist hides the Dock icon (tray-only app)

### Linux
- Run the AppImage, or extract the tarball and run the binary
- For desktop integration, copy the `.desktop` file to `~/.local/share/applications/`
- May need `chmod +x BatteryNotifier` after extraction

---

## Secrets Summary

| Secret | Platform | Required For |
|--------|----------|-------------|
| `WINDOWS_CERTIFICATE` | Windows | Code signing |
| `WINDOWS_CERTIFICATE_PASSWORD` | Windows | Code signing |
| `MACOS_CERTIFICATE` | macOS | Code signing |
| `MACOS_CERTIFICATE_PASSWORD` | macOS | Code signing |
| `MACOS_KEYCHAIN_PASSWORD` | macOS | CI keychain |
| `MACOS_SIGNING_IDENTITY` | macOS | Code signing |
| `APPLE_ID` | macOS | Notarization |
| `APPLE_TEAM_ID` | macOS | Notarization |
| `APPLE_APP_PASSWORD` | macOS | Notarization |
| `WINGET_TOKEN` | Windows | Submitting to winget |
| `HOMEBREW_TAP_TOKEN` | macOS | Updating the Homebrew cask |
| `GIT_EMAIL` | macOS | Author of the Homebrew commit |

The signing secrets are optional: builds work without them, just unsigned. The winget and Homebrew jobs need theirs.
