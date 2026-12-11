# Contributing

StreamForge is a Windows YouTube downloader in public beta. Small, reviewable fixes to downloads, accessibility, diagnostics and reliability are welcome.

## Build and check

Use Windows x64 with .NET Framework 4.8. From the repository root:

```powershell
.\build.ps1
.\scripts\test.ps1
```

Follow the existing C#5-compatible style. The normal .NET Framework compiler is the supported build path; changes should not require an unannounced SDK or package restore. See [testing notes](docs/testing.md) before claiming integration or GUI coverage.

Keep dependency updates explicit: record the official pinned version, URL and hashes in the dependency manifest, and update the third-party notices. Do not add downloaded tool binaries, fixture media, logs, settings/history or generated build output to a pull request.

## Report a problem

Use the bug-report template. Include the app version, Windows version, chosen format, reproduction steps and sanitized activity text. If possible, use a public example you are authorized to download. Do not post cookies, tokens, private URLs, personal media or unreviewed logs.

For UI changes, include a clean screenshot and explain the resulting behavior. For engine changes, run checks that exercise the changed behavior and report failures or gaps accurately. State what was tested and what remains unverified.

Please keep requests and discussions respectful. Security-sensitive reports should follow [SECURITY.md](SECURITY.md).
