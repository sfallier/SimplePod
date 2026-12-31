# SimplePod

A simple podcast player for Android and iOS phones and tablets, with Android Auto and Apple CarPlay support.

## How to work on this project

Start each session with:

> Read SPEC.md. Implement the first `todo` task whose dependencies are done, and only that task. Work on a branch, run its Verify steps, update its status and the decisions log, then open a PR.

- Status is `todo`, `doing`, `done` or `blocked`.
- `Manual:` checks need a person or a device. Ask for them, and don't mark the task `done` until they pass.
- If a requirement is unclear or wrong, ask. Record the answer here.
- This repo is public. Never commit real listening history, backups or signing files. Real samples belong in `private/`, which is git-ignored. Tests use made-up data.

## Product rules

- Autoplay is OFF by default. Playback always stops when an episode ends, even if the queue has items.
- When an episode ends, the next one is cued for Play or Next: first the queue, then the next newer episode of the last played show if it hasn't been played, otherwise nothing.
- With autoplay ON, the cued episode starts automatically.
- There is no sleep timer.
- Users can import subscriptions and played status from Apple Podcasts on iOS. Partially played episodes may be imported as unplayed.
- Personal data stays on the device.

## Architecture

| Path | Contents |
| --- | --- |
| `src/SimplePod.Core` | Models, feeds, storage, queue rules, import. No UI or platform code. |
| `src/SimplePod.App` | .NET MAUI app for Android and iOS. Platform code goes in `Platforms/`. |
| `tests/SimplePod.Core.Tests` | xUnit tests for Core. |

- Playback sits behind one C# interface, using Media3 on Android and AVPlayer on iOS.
- Android Auto uses a Media3 `MediaLibraryService`. CarPlay uses `CPTemplateApplicationSceneDelegate`.
- Storage is SQLite.

### Commands

```powershell
dotnet test tests/SimplePod.Core.Tests
dotnet build src/SimplePod.App -f net10.0-android
```

iOS apps need a Mac or macOS CI to build and run.

### Development PC

- Windows 11 21H2 (build 22000) and Visual Studio 2022 can't be upgraded. Build with `dotnet`, not Visual Studio.
- On that Windows build, the .NET 10 `csc.exe` exits with "Your Windows doesn't fully support CET". `Directory.Build.props` works around it by running the same compiler through `dotnet`. It applies only to build 22000.
- Other .NET 9+ `.exe` tools can fail the same way. Run their `.dll` with `dotnet` instead.

## Tasks

### T01: Continuous integration   [done]
Depends on: none
Goal: Every push and PR is built and tested on GitHub Actions.
Acceptance:
- Core tests run.
- The Android app builds.
- The iOS app builds for the simulator, unsigned, on a macOS runner with a matching Xcode.
- NuGet packages are cached.
Out of scope: signing, releases
Verify: all jobs pass on the PR

### T02: RSS feed parsing   [done]
Depends on: none
Goal: Turn podcast RSS XML into shows and episodes.
Acceptance:
- Reads show title, author, description and artwork, and episode title, GUID, publish date, duration, description and audio URL.
- An episode without a GUID gets a stable identifier from its audio URL.
- Items without audio are skipped.
- Common date and duration variations parse. A bad value doesn't fail the whole feed.
Out of scope: downloading feeds, storage
Verify: `dotnet test`

### T03: Local storage   [done]
Depends on: none
Goal: Save shows, episodes and played state in SQLite.
Acceptance:
- Shows are unique by feed URL, and episodes by show and GUID.
- Played state is unplayed, partially played with a position, or played.
- Played state can be stored for an episode that isn't in the feed.
- The schema is versioned so later tasks can migrate it.
Out of scope: UI
Verify: `dotnet test`

### T04: Subscribe and refresh   [done]
Depends on: T02, T03
Goal: Subscribe to a show by feed URL and keep it up to date.
Acceptance:
- Subscribing downloads, parses and saves the feed.
- Refreshing adds and updates episodes without losing played state.
- Episodes that leave the feed keep their played state.
- One failing feed doesn't stop the others, and its error is reported.
- Unsubscribing removes the show from the library.
Out of scope: search, UI, background refresh
Verify: `dotnet test`

### T05: Apple Podcasts import, parsing and matching   [done]
Depends on: T04
Goal: Read an Apple Podcasts export and work out what to import.
Acceptance:
- Reads `MTLibrary.sqlite` from an iPhone backup or a Mac: followed shows and per-episode played status.
- Reads the privacy.apple.com files for shows and `Podcasts Playstate.csv`.
- Matches episodes by feed URL and GUID, then by title and publish date.
- Reports matched, unmatched and skipped items. Unmatched played status is kept.
- Importing the same file twice changes nothing.
- A missing column or table gives a clear error.
- Played status matches what Apple Podcasts shows. From `MTLibrary.sqlite`, `ZPLAYSTATE` alone decides it: 0 is played, 1 is partially played, 2 is unplayed.
- An episode marked played with no recorded plays is imported as played. An episode with state 2 is unplayed even if it has a play count.
Notes: Apple reportedly marks a show's back catalogue as played when you follow it. That is kept on purpose.

Findings from a real iPhone backup (sample at `private/MTLibrary.sqlite`):
- `ZMTPODCAST.ZSUBSCRIBED = 1` marks followed shows. `ZFEEDURL` holds the feed address, and `ZUPDATEDFEEDURL` may hold a newer one.
- `ZMTEPISODE.ZPODCASTUUID` joins to `ZMTPODCAST.ZUUID`. `ZGUID` is the episode GUID.
- The `ZPLAYSTATE` meanings are inferred from the data: every episode with a `ZLASTUSERMARKEDASPLAYEDDATE` has state 0, and every episode with state 1 has a `ZPLAYHEAD` above zero. Check a few episodes against the Podcasts app during the manual step.
- Most episodes with state 0 have no play count, which fits the back-catalogue behaviour above.
- `ZHASBEENPLAYED` and `ZMARKASPLAYED` are empty for followed shows. Don't use them.
Out of scope: UI
Verify: `dotnet test`. Manual: totals from a real file in `private/` look right, and a few played, partially played and unplayed episodes match the Podcasts app.

### T06: Library, show and episode screens   [doing]
Depends on: T04
Goal: Browse subscriptions and episodes.
Acceptance:
- Library lists shows with artwork and unplayed counts.
- A show lists its episodes, newest first, with played status.
- Episodes can be marked played or unplayed.
- A show can be added by URL and removed.
- The layout suits phones and tablets, in portrait and landscape.
Out of scope: playback, search
Verify: Android build. Manual: check on phone and tablet emulators.

### T07: Run on a real iPhone or iPad   [todo]
Depends on: T01
Goal: Install a development build on the owner's device through the Mac.
Acceptance:
- Steps to build, sign with a free Apple account and install are written in this file.
- The build can be started from the Windows PC over SSH.
Notes: Needs Remote Login on the Mac and a matching Xcode version.
Out of scope: TestFlight, CarPlay entitlement
Verify: Manual: the app opens on the device.

### T08: Apple Podcasts import on iOS   [todo]
Depends on: T05, T06, T07
Goal: Import subscriptions and played status on an iPhone or iPad. **Critical for the first version.**
Acceptance:
- The user can open a file from the Files app or the share sheet.
- In-app instructions explain how to get the file.
- A preview shows the shows and played counts before anything is saved.
- Progress is shown, and results list anything that couldn't be imported.
- Cancelling or failing leaves the library unchanged.
Out of scope: reading the Podcasts app directly, which iOS doesn't allow
Verify: Manual: the owner's real library imports correctly on the device.

### T09: Next-episode selection and queue rules   [done]
Depends on: T04
Goal: Decide which episode is cued when one ends.
Acceptance:
- Queue has items: cue the first queued episode.
- Queue is empty: cue the next newer episode of the last played show, if it is unplayed or partially played.
- No newer episode, or it is already played: cue nothing.
- Autoplay off: never start the cued episode automatically.
- Queue items can be added, removed and reordered, and survive a restart.
Out of scope: queue UI
Verify: `dotnet test`

### T10: iOS playback   [todo]
Depends on: T06, T07, T09
Goal: Play episodes on iOS.
Acceptance:
- Play, pause, seek and resume from the saved position.
- Audio continues in the background and with the screen locked.
- Lock screen controls and artwork work.
- Calls and unplugged headphones pause playback.
- Finishing an episode marks it played and applies the T09 rules.
Out of scope: CarPlay, downloads
Verify: Manual: check on the device.

### T11: Android playback   [todo]
Depends on: T06, T09
Goal: Play episodes on Android, with the same behaviour as T10.
Acceptance:
- Play, pause, seek and resume from the saved position.
- Audio continues in the background with a media notification.
- Audio focus loss and unplugged headphones pause playback.
- Finishing an episode marks it played and applies the T09 rules.
Notes: The development PC has no Android emulator yet.
Out of scope: Android Auto, downloads
Verify: Android build. Manual: check on an emulator.

### T12: Player and queue screens   [todo]
Depends on: T10, T11
Goal: Control playback and the queue.
Acceptance:
- Player shows artwork, title, position and duration, with play, pause, seek and next.
- Playback speed and skip intervals can be changed and are remembered.
- Queue can be viewed, reordered and edited.
- Autoplay setting exists and is off by default.
- A mini player appears on the other screens.
Out of scope: sleep timer
Verify: Android build. Manual: check on both platforms.

### T13: Car integration spike   [todo]
Depends on: T10, T11
Goal: Choose how to build car support.
Acceptance:
- Compares `CarKit.Maui` with direct native code on maturity, licence and fit.
- Confirms how Android Auto and CarPlay can be tested with the available hardware.
- Records the choice in the decisions log.
Out of scope: production code
Verify: the owner agrees with the choice

### T14: Android Auto   [todo]
Depends on: T13
Goal: Browse and play from Android Auto.
Acceptance:
- Browse the queue, shows and episodes.
- Play, pause, skip and next work, and follow the product rules.
Out of scope: Android Automotive OS
Verify: Manual: check using the method chosen in T13.

### T15: CarPlay   [todo]
Depends on: T13
Goal: Browse and play from CarPlay, matching T14.
Acceptance:
- Browse the queue, shows and episodes.
- The Now Playing screen works, and follows the product rules.
Notes: Real use needs Apple Developer membership and Apple's approval of the CarPlay audio entitlement. Apply early.
Out of scope: other CarPlay app types
Verify: Manual: check in the CarPlay simulator, then in a car.

### T16: Signed builds and TestFlight   [todo]
Depends on: T01
Goal: Deliver test builds without a cable.
Acceptance:
- CI signs iOS builds and uploads them to TestFlight.
- Signing files are stored as GitHub secrets, never in the repo, and aren't available to PRs from forks.
Notes: Needs Apple Developer membership.
Out of scope: App Store release
Verify: Manual: install from TestFlight.

### Later

Podcast search, offline downloads, OPML import and export, Android backup.

## Decisions log

- 2026-12-30: C# with .NET MAUI 10. Support ends May 11, 2027, so plan a move to a newer version.
- 2026-12-30: Android and iOS only. Minimum versions are Android 7.0 (API 24) and iOS 15.
- 2026-12-30: App ID is `com.sfallier.simplepod`. It can change until the first store or TestFlight upload.
- 2026-12-30: Imported played status matches Apple Podcasts, including old episodes marked played with no recorded plays.
- 2026-12-30: One spec file while tasks run in order. Split it if agents start working in parallel.
- 2026-12-31: CI pins the .NET workload version and Xcode 26.6. Update them together, along with `global.json`.
- 2026-12-31: Importing again never moves an episode backwards (played to unplayed), so it can't undo listening done in SimplePod.
- 2026-12-31: A followed show whose feed can't be downloaded is still imported, with its played status, and can be refreshed later.
- 2026-12-31: The privacy.apple.com reader follows Apple's documented column names. It hasn't been tried on a real export yet.
- 2026-12-31: "Next newer episode" means the next one published. If it is already played, nothing is cued. Later episodes aren't searched, because that could jump over a whole back catalogue.
- 2026-12-31: A cued episode stays in the queue until it starts playing.
- 2026-12-31: Plain http is allowed on both platforms, because some podcast feeds and audio still use it.
- 2026-12-31: Android cloud backup is off for now, so the library stays on the device. Backup is listed under Later.
