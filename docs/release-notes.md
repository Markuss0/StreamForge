# StreamForge 1.1.0-beta.2 — English interface update

This beta makes StreamForge's own interface consistently English, including on Windows configured in German or another language.

## Changed in beta.2

- English UI resources and formatting on the main thread and background workers.
- An app-owned English folder picker and text-edit context menus.
- English Windows error explanations and stable decimal points in progress displays.
- Language regression tests starting from a German regional environment.

Video titles, uploader names and actual folder names retain their original text.

## Included

- Analyze a YouTube video link, preview its title and duration, and choose a quality.
- Save MP4 video, MP3 audio, or original-quality audio.
- Queue downloads with pause, resume, cancel and retry controls.
- Readable remaining time and distinct download/processing stages.
- Highlighted errors, warnings and success messages.
- Automatic HTTPS completion for links pasted without a protocol.
- Remove completed, cancelled or failed history entries without deleting media files.

## Installation

Download `StreamForge.exe` or the Windows ZIP, then start the app. No administrator installation is required. .NET Framework 4.8 is required.

The small public EXE contains StreamForge's own code and dependency metadata. On first use it downloads approximately 180 MiB of tools directly from their official publishers, verifies their SHA-256 hashes, and installs about 330 MiB under `%LOCALAPPDATA%\StreamForge`. An existing matching cache may be reused after verification. No third-party tool binaries are included in this release.

## Beta notes

This is an unsigned beta. Windows/device policies can block unknown executables. Use the source and build instructions if you want to inspect or build the app yourself; no security settings need to be changed by StreamForge.

YouTube extraction depends on yt-dlp and changes to YouTube. Some links can fail. The complete interactive pause/resume workflow needs wider testing. Playlists, sign-in/cookie import and an embedded player are not included.

StreamForge is independent and is not affiliated with YouTube or Google. Use it only for media you are authorized to save.

See the README, testing notes and third-party notices for setup details, dependencies and known limits.
