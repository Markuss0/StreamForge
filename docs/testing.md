# Testing and beta limitations

The release is a beta. A successful build or hash check does not establish that every video, website or GUI workflow works.

## Repeatable checks

From a Windows PowerShell terminal in the repository root:

```powershell
.\build.ps1
.\scripts\test.ps1
```

The build uses the .NET Framework compiler. The test script compiles the C# test harnesses and exercises URL/argument validation, offline dependency-bootstrap checks and failure-path regressions. The [Windows CI workflow](https://github.com/Markuss0/StreamForge/actions/workflows/ci.yml) also inspects the public executable and performs a clean first-run download of the pinned tools. It does not establish live YouTube compatibility or complete interactive GUI coverage. Read the actual workflow outcome and logs for the current result.

The engine tests include URL normalization/validation and Windows argument quoting. The baseline development run passed **72 static assertions**, including HTTPS insertion and preservation of video-ID/path/query case. Read the current test output for the current assertion count and outcome.

`LanguageTests` starts from `de-DE`, initializes the app's English culture, checks UI/background-thread defaults, and verifies decimal-point progress and transfer-size displays, remaining time and English native error presentation. It does not change Windows settings or translate user media metadata.

## Integration fixtures

Media integration tests require the real pinned tools. To download and verify them for local testing:

```powershell
.\scripts\restore-dependencies.ps1 -Destination .\artifacts\tools
```

The C# integration harness accepts a tools directory, fixture-server URL and output directory. `tests\fixture_server.py` serves a local synthetic MP4 with HTTP Range requests and throttling. Its use requires Python 3; Python is not an application runtime dependency. See the harness source for its arguments. The regression harness uses `tests\FakeEngineTool.cs` to test failure paths without downloading online media.

Keep fixture media, generated binaries, logs and test output outside tracked source. Do not add a personal video, a download history file, or private network metadata to a pull request.

## What development checks established

| Area | Evidence and scope |
| --- | --- |
| URL validation and process arguments | 72 static assertions passed during development. |
| Real media engine | Earlier checks passed for video metadata, MP4 with audio/video, MP3 extraction and original-audio extraction; output streams were checked with FFprobe. |
| Media processing | Synthetic split-stream merging was checked; a larger existing AV1/AAC stream-copy merge also succeeded. No private media or recovery artifacts are included here. |
| Missing processing tools | Earlier regression checks confirmed early failure, preservation of existing data, no false 100% completion and creation of a diagnostic log. |
| Hosted failure-path tests | The initial hosted Windows run passed all 31 regression assertions, including startup failure, missing output, progress completion and bounded tool-start timeout cases. |
| Transfer cancellation | A real transfer cancelled promptly without leaving new processing-tool processes behind. |

These are development observations using the media engine and pinned tool versions, not a claim that the current public app has passed a complete GUI or YouTube acceptance suite.

## Remaining gaps

- The complete corrected cancellation/partial-file/resume sequence has not been validated end to end.
- Interactive GUI coverage is incomplete. Some later changes were compile-checked and reviewed without a new GUI run.
- The development machine's application-control policy blocked some helper processes; the same regression harness passed on the hosted Windows runner. Other device-policy configurations still need testing.
- The public first-run download/bootstrap path is new and needs testing on additional Windows installations.
- Automated development checks do not prove broad live YouTube compatibility. Account-restricted, unavailable or protected media may fail, and the app has no sign-in/cookie-import workflow.

Report failures with the app version, Windows version, selected format and sanitized activity text. State which step failed: setup, analysis, transfer or processing. A failing check should remain a failing or unverified result rather than being described as passed.
