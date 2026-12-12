# Installation and first use

## Requirements

- Windows 10 or Windows 11, x64.
- .NET Framework 4.8.
- Internet access for first-time tool setup and online media downloads.
- About 180 MiB of first-time downloads and 330 MiB for installed tools. Allow at least 1 GiB of free space for setup, plus space for your videos and temporary media files.

StreamForge runs as a normal user. It does not need an administrator installer, an Android emulator or Python. The beta executable is unsigned and remains subject to your existing Windows and device policies.

## Download and setup

Download `StreamForge.exe` from [the project's Releases page](https://github.com/Markuss0/StreamForge/releases), selecting **1.1.0-beta.2**. The release checksum can be compared with:

```powershell
Get-FileHash .\StreamForge.exe -Algorithm SHA256
```

On first launch, StreamForge downloads the exact yt-dlp, FFmpeg and Deno assets listed in [the manifest](../dependencies/manifest.json) directly from their upstream hosts. It checks the archive/file SHA-256 values before using them. The public app executable does not embed those tool binaries. Once the cached tools are verified, later launches reuse them.

If setup fails, read the activity message, check Internet access and free disk space, then restart the app. A checksum mismatch is a setup failure; it is not treated as a successful installation.

## Download a video or audio file

1. Paste a single YouTube video URL. You can omit `https://`; the normalized link appears in the input field.
2. Select **Analyze link** and wait for the title and format options.
3. Choose an MP4 quality, MP3 audio, or original-quality audio.
4. Choose a destination and select **Add & download**.

Additional analyzed links join the sequential queue. **Pause queue** stops the current transfer; **Start queue** continues pending work. Partial data is reused when the source supports it. **Retry** is available for failed or cancelled jobs. **Clear finished** removes completed, cancelled and failed history entries; it leaves media files in place.

Closing the app pauses unfinished jobs. Saved jobs do not start automatically at the next launch. Pause/resume is a beta feature with incomplete end-to-end validation.

## Local data and diagnostics

| Data | Default location |
| --- | --- |
| Tool cache | `%LOCALAPPDATA%\StreamForge\engines` |
| Settings and history | `%LOCALAPPDATA%\StreamForge\settings.json` |
| Download diagnostics | `%LOCALAPPDATA%\StreamForge\logs` |
| Saved media | Your `Videos\StreamForge` folder, or the folder you choose |

The activity area uses a severity label and symbol as well as color: red for errors, amber for warnings and teal for success. Errors and important warnings stay visible while background progress continues. You can select and copy the detail text. Review diagnostics before sharing them; remove private URLs, filenames or other personal information.

The app checks the processing tools before starting media transfer. Download percentages describe transfer progress; completion is reported only after processing has finished and a nonempty final file is found. Failed or cancelled jobs keep any existing or partial files.

## Updates

New StreamForge releases can update the pinned dependency versions. Download an updated application from this project's Releases page when available. Site support can change independently of the app, and this beta does not guarantee every link will work.
