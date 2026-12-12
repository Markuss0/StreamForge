# Changelog

## 1.1.0-beta.2

- Use English UI resources and formatting regardless of the Windows display or regional language.
- Replace the system-language folder browser with an English folder picker, including navigation and folder creation.
- Provide English text-edit context menus and English Windows error explanations.
- Keep decimal points and time/size formatting stable, including when started under German regional settings.
- Add language regression checks covering the UI thread, background workers, progress formatting and native errors.

## 1.1.0-beta.1

First public beta of StreamForge, a native YouTube downloader for Windows.

- Analyze single-video links and choose MP4 quality, MP3 or original audio.
- Manage a sequential queue with pause/resume, cancel, retry and saved history.
- Display readable speed/remaining time and a separate media-processing stage.
- Highlight errors, warnings and success with severity text, icons and color. Important messages stay visible during background progress.
- Accept links without a scheme and display the normalized HTTPS URL without changing video-ID, path or query case.
- Check media-processing tools before transfer; retain partial files on failure and report completion only after a nonempty final file exists.
- Download pinned, SHA-256-verified yt-dlp, FFmpeg and Deno tools on first use, keeping the public application download small.

This is a beta: complete pause/resume, interactive GUI and broad live YouTube coverage remain incomplete. See [testing notes](docs/testing.md).
