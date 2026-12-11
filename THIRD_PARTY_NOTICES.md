# Third-party notices

StreamForge's newly authored application and build/test code is covered by the [MIT license](LICENSE). That license does not replace the licenses of external tools.

The public **1.1.0-beta.1** executable contains the app, a textual dependency manifest and notices. It downloads the pinned upstream assets directly on first use and runs the tools as separate processes. Tool binaries are not embedded in the public executable or checked into this source repository.

| Tool | Pinned version | Purpose | License and upstream sources |
| --- | --- | --- | --- |
| yt-dlp Windows standalone executable | 2026.12.06 | Video information and downloads | The source project uses the Unlicense; its PyInstaller-bundled executable includes other code and is licensed as a combined work under **GPLv3 or later**. See [upstream licensing](https://github.com/yt-dlp/yt-dlp#licensing), [versioned source](https://github.com/yt-dlp/yt-dlp/tree/2026.12.06) and [third-party licenses](https://github.com/yt-dlp/yt-dlp/blob/2026.12.06/THIRD_PARTY_LICENSES.txt). |
| FFmpeg and FFprobe, Gyan essentials Windows build | 9.1 | Audio/video merging, remuxing, extraction and inspection | The selected build is **GPLv3** and includes separately licensed libraries. See [the Gyan release](https://github.com/GyanD/codexffmpeg/releases/tag/9.1), [build information](https://www.gyan.dev/ffmpeg/builds/), [FFmpeg licensing](https://ffmpeg.org/legal.html) and [the GPLv3 text](https://www.gnu.org/licenses/gpl-3.0.html). |
| Deno Windows runtime | 2.9.9 | JavaScript runtime for yt-dlp | **MIT**, copyright 2018–2026 the Deno authors; included third-party components retain their own licenses. See [the versioned license](https://github.com/denoland/deno/blob/v2.9.9/LICENSE.md) and [source tree](https://github.com/denoland/deno/tree/v2.9.9). |

Exact download URLs and archive/executable SHA-256 values are recorded in [dependencies/manifest.json](dependencies/manifest.json). FFmpeg 9.1's Gyan release identifies its FFmpeg source revision as [`74e4393595`](https://github.com/FFmpeg/FFmpeg/commit/74e4393595). Build configuration, external libraries and their source references are maintained by the build provider.

These links are attribution and source-location references. This repository is **not a complete offline collection of corresponding source for the downloaded executables and every compiled dependency**. Anyone choosing to redistribute external tool binaries must review the applicable licenses and provide the required notices and corresponding source; the MIT license on StreamForge alone is not sufficient for that redistribution.

The plain-text [runtime notices](licenses/THIRD-PARTY-NOTICES.txt) are also included in the application. YouTube and Google names identify compatibility targets; StreamForge is not affiliated with or endorsed by either company. FFmpeg is a trademark of Fabrice Bellard.
