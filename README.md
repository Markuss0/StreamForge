# StreamForge — YouTube Downloader for Windows

![StreamForge — YouTube Downloader for Windows, public beta](docs/streamforge-banner.svg)

A native Windows app for saving YouTube videos as MP4 or extracting audio as MP3 or its original format. Choose a quality, add links to a queue, and follow download and conversion progress in one window.

**Public beta: 1.1.0-beta.2** · Windows 10/11 x64 · .NET Framework 4.8

[Download the beta](https://github.com/Markuss0/StreamForge/releases) · [Installation](docs/installation.md) · [Testing and limitations](docs/testing.md) · [Deutsch](README.de.md)

## Get started

1. Download `StreamForge.exe` from the **1.1.0-beta.2** release and run it.
2. Let first-time setup download and verify the required tools. This needs Internet access, about **180 MiB of downloads**, and **330 MiB of installed tools**.
3. Paste a YouTube video link and select **Analyze link**. Links such as `youtube.com/watch?v=...` also work without typing `https://`.
4. Choose video quality or audio format, select a save folder, then select **Add & download**.

No administrator installation, Android emulator, or Python installation is needed to use the app. Tools and settings are stored under `%LOCALAPPDATA%\StreamForge`. Videos default to your `Videos\StreamForge` folder.

## Features

- Video title, uploader and duration preview before downloading.
- MP4 video with available resolution choices; MP3 and original-quality audio.
- Sequential queue with pause, resume, cancel and retry controls.
- Download speed, readable remaining time and a separate processing stage.
- Clear error, warning and success messages with selectable diagnostic text.
- English interface, folder picker, edit menus and number formatting on every supported Windows display language. Video titles and folder names retain their original text.
- Saved history, file/folder shortcuts, and removal of finished or failed history entries without deleting media files.

The interface is newly authored in C# Windows Forms. [yt-dlp](https://github.com/yt-dlp/yt-dlp) handles media extraction; [FFmpeg](https://ffmpeg.org/) handles media processing; [Deno](https://deno.com/) provides the JavaScript runtime used by yt-dlp.

## Beta scope

YouTube support depends on yt-dlp and on changes to YouTube itself. Some links may fail. This release handles **one video per link**; playlist downloads, an embedded browser/player, casting, sign-in and cookie import are not included.

Earlier backend checks covered MP4 downloads, MP3/original-audio extraction and media merging. The complete pause/resume sequence and interactive GUI coverage remain incomplete. The new first-run downloader also needs wider testing. See [the testing notes](docs/testing.md) for what has and has not been verified.

Use StreamForge only for content you are authorized to save. StreamForge is an independent project and is not affiliated with or endorsed by YouTube or Google.

## Build from source

On Windows x64 with .NET Framework 4.8, open PowerShell in the repository root:

```powershell
.\build.ps1
.\scripts\test.ps1
```

The build uses the Windows .NET Framework C# compiler, without Visual Studio, NuGet restore or the .NET SDK. The app is written to `dist\StreamForge.exe`; its checksum is written alongside it. Building the app does not download the media tools. The public executable downloads pinned tools on first use and verifies their SHA-256 hashes against [the dependency manifest](dependencies/manifest.json).

## License and contributing

StreamForge's newly authored code is [MIT licensed](LICENSE). Separately downloaded tools have their own licenses, including GPL-licensed components; see [third-party notices](THIRD_PARTY_NOTICES.md).

[Contributions and bug reports](CONTRIBUTING.md) are welcome. Read the [security policy](SECURITY.md) before sharing sensitive diagnostic information.
