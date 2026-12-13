---
title: "Arcadeia Settings — UI and Configuration Guide"
titleTemplate: false
outline: deep
description: "Configure Arcadeia using the settings UI or JSON: scanning, network storage, transcoding, local speech recognition, thumbnails, logging and security."
---

# Settings

Use the application's settings screen to configure your library, scanning and playback. For Docker deployments, `appsettings.Production.json` in the installation directory overrides the bundled defaults. `./start production` creates an empty file if one is missing.

Use complete JSON objects when editing this file, and keep an existing configuration's other sections when adding an override. Paths refer to the application container's filesystem unless noted otherwise.

This reference follows the current source configuration; available options can differ in older releases.

## Defaults

These defaults are included directly from the current source configuration:

```json
<!--@include: ../../appsettings.json-->
```

## Settings in the application

Open **Settings** from the application navigation and select a tab from the sidebar. Most controls save when changed; **Network Mounts uses Apply and Reset**. Numeric transcription timeouts save when you leave the field, and sliders save when you release them or finish a keyboard adjustment. Read-only instances disable editing. Error notifications report unsuccessful requests; reload the screen to confirm the effective value after an error.

### Media Scanner tab

| UI control | How to use it | Default / configuration |
| --- | --- | --- |
| **Startup Scan** | Turn ON to find new or modified media, and remove the entries of media deleted from disk, whenever the scanner starts. **Start Now** queues a scan immediately without changing this switch. Original media is never deleted by a scan. | ON; `Scanner.StartupScan` |
| **Startup Cleanup** | Turn ON to remove orphaned thumbnail records at scanner startup. **Start Now** queues one cleanup. It neither rebuilds previews nor deletes original files. | OFF; `Scanner.StartupCleanup` |
| **Force Generate Missing Thumbnails** | Enable backfilling of empty thumbnail slots when files are processed. Existing previews are kept even if dimensions have changed. | OFF; `Scanner.ForceGenerateMissingThumbnails` |
| **Force Detect Missing Subtitles** | Check older indexed videos that have not had embedded subtitle detection. Already checked videos are skipped. | OFF; `Scanner.ForceDetectMissingSubtitles` |
| **Force Read Missing Locations** | Read where older indexed photos and videos were taken, and name the [city, region and country](#locations) they are found by. Files that have been read for it are skipped, whether they say where they were taken or not; new and changed files are always read. | OFF; `Scanner.ForceReadMissingLocations` |
| **Force Generate Missing Fingerprints** | Give older indexed photos and videos the fingerprint the [**Similar** view](/docs/duplicates.html#find-similar-photos-and-videos) finds the ones that look alike by, and measure how sharp the older photos are, which tells the blurred shots among them. The photos are read for it; the videos go by their thumbnails, so a video that has not all of its thumbnails yet is tried again on the next scan. Files that have them are skipped; new and changed files are always given them. | OFF; `Scanner.ForceGenerateMissingFingerprints` |
| **Periodic Scan Interval** | Move the slider from OFF to a whole-hour interval, up to 168 hours. OFF disables periodic jobs, while startup and manual scans remain available. | 1 hour; stored as `Scanner.PeriodicScanIntervalMilliseconds` |
| **Parallel Scanner Tasks** | Choose simultaneous scanning tasks, from 1 up to the displayed logical processor count. Increase cautiously for large archives. | 4 in configuration; `Scanner.ParallelScannerTasks` |

Saving a scanner setting restarts the scanner, including watchers and the timer. Enabled startup jobs may run again. Manual buttons show **Starting…** while submitting and **Running…** while the corresponding job runs; scanner status is refreshed periodically. Manual actions are unavailable in library read-only mode or while that action is running.

For example, to fill missing previews, enable **Force Generate Missing Thumbnails**, queue a scan with **Start Now**, and wait for processing to finish. This does not replace existing previews. See [thumbnail regeneration](#thumbnail-fields-and-regeneration) before changing preview dimensions.

### Network Mounts tab

Add an **SMB/CIFS (Windows Share)** or **NFS (Network File System)** mount using the add menu. Each mount has **Basic** and **Advanced** editors.

| UI field | What to enter |
| --- | --- |
| **Folder** | Destination inside the application. In Basic mode, `Photos` becomes `/Network/Photos`, within the default scanned location. Advanced mode accepts the full destination path. Each mount needs a unique folder. |
| SMB **Server** | Server and share, such as `nas/photos`; Basic mode adds the `//` prefix to form `//nas/photos`. |
| SMB **Protocol Version** | Leave `default` to negotiate, or select a version supported by the server. |
| SMB **User Name**, **Password** | Credentials permitted to access the share. They are stored in mount configuration. |
| NFS **Share** | Server and exported path in the separate fields, such as `nas` and `/photos`, forming `nas:/photos`. |
| Advanced **Device** | Full share source: `//nas/photos` for SMB or `nas:/photos` for NFS. |
| Advanced **Options** | Comma-separated mount options, passed to the mount utility. The eye button reveals or conceals the displayed value. |

Select **Apply** to save valid edits and restart mounting. **Reset** discards unapplied edits for that mount. Apply is disabled when there are no changes or the fields fail the UI checks. The red minus button removes the mount configuration immediately; it does not delete files on the remote share. Adding an empty card alone does not save a working mount.

The status dot is green when available, red when an error exists, and dim otherwise. Hover over an error dot for its message. Confirm that the container can reach the server and has the required mounting privileges. Hidden password/options fields do not encrypt stored credentials; settings API output can include them.

### Transcoding tab

| UI control | How to use it | Configuration |
| --- | --- | --- |
| **Hardware Acceleration** | Select a discovered method, or **Disabled** (default). A compatible GPU, driver and container device access may still be needed. | `FFmpeg.HardwareAcceleration` |
| **Video Encoder** | Select an available encoder, or **Default** for the application's automatic choice: libx264 at the `veryfast` preset. Hardware encoders have additional device requirements and are used with their own defaults. | `FFmpeg.Encoder.Video` |
| **Audio Encoder** | Select an available audio encoder, or **Default** for automatic selection. Choose a codec compatible with browser playback. | `FFmpeg.Encoder.Audio` |

Dropdowns reflect the installed FFmpeg build. Choices save immediately and apply to subsequent processing; start new playback to try them. If playback fails after a change, restore **Disabled** and **Default** and inspect the logs. Executable directories, utility timeout, decoders and subtitle encoders are configured outside these dedicated UI controls.

### Transcription tab

| UI control | How to use it | Default / configuration |
| --- | --- | --- |
| **Enabled** | Turn ON to start local speech recognition workers. Processing is queued in the background; it does not complete when the switch changes. A single video can be transcribed from its details while this is OFF. | OFF; `Transcription.Enabled` |
| **Model** | Choose Tiny, Base, Small, Medium or Large. **(Downloaded)** marks a model already present. Missing models download when needed; larger models require more resources. | Small; `Transcription.Model` |
| **Language** | Choose the recording's spoken language or **Detect Automatically**. Speech is recognized in its original language, rather than translated. | Automatic; `Transcription.Language` |
| **Timeout** | Enter a positive number of minutes and leave the field to save. Allow more time for long recordings or slow models. | 30 minutes; stored as `Transcription.TimeoutMilliseconds` |
| **Parallel Tasks** | Use the slider to select concurrent videos, from 1 up to the displayed logical processor count. | 1; `Transcription.ParallelTasks` |
| **Catch Up On Startup** | Queue eligible videos still missing transcripts when the workers start, including when enabling transcription live. | ON; `Transcription.CatchUpOnStartup` |

After changing **Parallel Tasks** or **Catch Up On Startup**, switch transcription OFF and ON to apply the new worker setup. Existing transcripts are not automatically replaced when changing model or language. The model dropdown uses the configured model directory; custom directories and executable paths require configuration/API changes.

To try speech search, leave Small and automatic language selected, enable transcription, then allow queued work to finish before searching for words spoken in a video. Supported embedded text subtitles can supply searchable text without speech recognition.

### Interface tab

These settings are kept in the browser rather than on the server, so each browser and device has its own, and a read-only instance doesn't lock them. They save when changed.

| UI control | How to use it | Default |
| --- | --- | --- |
| **Theme** | Choose LIGHT or DARK. The button in the navigation bar switches it too. | LIGHT |
| **Default View** | Choose how folders are shown, as **Cards** or **Thumbnails**. A view set for a folder from the toolbar takes precedence for that folder. | Cards |
| **Similarity** | Slide to how alike photos and videos have to look to be listed in the [**Similar** view](/docs/duplicates.html#find-similar-photos-and-videos), from level 1 to 8: a [lower level](/docs/duplicates.html#adjust-the-sensitivity) is stricter and lists fewer, a higher one is looser and lists more. The toolbar of the Similar view changes it too. | 4 |
| **Map** | Choose the map the location of a photo or a video is opened on from the pin beside **Location** in its details: **Google Maps**, **Apple Maps**, **Bing Maps** or **OpenStreetMap**. | Google Maps |
| **Search History** | Enter how many past searches are kept to pick from, from 0 to 1000. None are kept at 0. | 100 |
| **Simultaneous Uploads** | Enter how many files and URLs are uploaded at once, from 1 to 16. | 4 |
| **Reupload** | Turn ON to upload the files whose content is in the library already, and the URLs of pages a file was downloaded from already, rather than [leave them out](/docs/duplicates.html#skip-uploads-that-are-already-in-the-library). The switch in the Uploads dialog changes it too, and **Upload Anyway** uploads a single one that was left out. | OFF |
| **Conflict** | Choose what's done with an upload of the name of a file already in its folder: **Rename** saves it to the name with a number added, such as `name (1).mp4`, and **Overwrite** saves it over the file there. A URL whose page a file was downloaded from already is still left out unless **Reupload** is ON or it's uploaded anyway. | Rename |

### Logging tab

Each category has a severity dropdown. Selecting a level saves immediately. Levels run from the most detailed **Trace** and **Debug**, through **Information**, **Warning**, **Error** and **Critical**; **None** suppresses messages for that filter.

| UI category | Default | What it controls |
| --- | --- | --- |
| **Default** | Information | Fallback for categories without a more specific setting. |
| **Microsoft** | Warning | Microsoft framework messages. |
| **Microsoft.AspNetCore.SpaProxy** | Information | Development frontend proxy messages. |
| **Microsoft.Hosting.Lifetime** | Information | Application startup and shutdown messages. |

**Recent Logs** displays messages streamed from the application, with timestamp, category and severity. The list follows new entries while at the bottom; scrolling back lets you read older displayed messages. It is not an archive or a separate download of the complete deployment logs. Review messages for media paths and credentials before sharing them. Use Debug temporarily, then restore the usual level. Console formatter settings are configured outside this screen.

### Users tab

Shown to admins when authentication is enabled. It lists every account with its role, its home folder and the additional folders assigned to it.

- **Add User** creates an account with a username, a password and a role. The user gets an empty library of their own and a home folder named after them under `Users.HomeRoot`. If a home folder of that name already exists and is not empty (for example a deleted user's, left on disk), creation asks you to confirm before the new account is given that folder and everything in it.
- **Edit** changes the role, assigns or removes additional folders (a tick box for each network mount, and full paths, one per line, for any other folder) and disables the account. An assigned folder is scanned into that user's library; a removed one is taken out of their library and left on disk. Disabling signs the user out at once and keeps their library.
- **Reset Password** sets a new password and signs the user out everywhere.
- **Delete** removes the account and its library (favorites, views, history). The files in the home folder stay on disk; if a later account is created with the same username, **Add User** asks before handing it that folder. Your own account, the last admin and the account that holds the original library cannot be deleted; the latter can be disabled.

See [Users](#users) for how libraries, folders and roles work.

### Permissions tab

Shown to admins on an instance with users. It lists every file and folder that is hidden from users, with whom it is hidden from. **Edit** changes that, and **Remove** shows it to everyone again. A rule whose file or folder is no longer on disk is marked **Missing on disk**. See [Permissions](#permissions).

### Account tab

Shown to every signed-in user: the username and role, **Change Password**, **Sign Out**, the folders that make up the library and **Scan Now**, which queues a scan of them.

**Nickname** is optional: when set, it is what the user is called throughout the interface instead of their username, which they still sign in with. An admin can also set it when adding or editing a user.

**Profile Picture** takes a JPEG, PNG, WebP or GIF image of up to 8 MB, crops it to a square and stores it as a 256 × 256 JPEG with its metadata removed. It is shown in the account menu and to admins in the **Users** tab, where an admin can also remove it from the **Edit** dialog.

### About tab

**About** is read-only information:

- **Version** shows the running build, source commit/date, runtime, operating system and architecture. Source/release links help identify the code actually deployed.
- **Components** reports the versions of the tools and of the Solr server in use; unavailable components are marked accordingly. A newer version of FFmpeg, yt-dlp or whisper.cpp is shown beside the one in use, with an **Update** button where it can be installed from here.
- **License & Legal** explains the AGPL license and links to source code, the license text and the legal guide.
- **Media Rights and Privacy** describes media permissions, local transcription, external downloads and deployment responsibilities.
- **Bundled Tools**, **Server Libraries** and **Web Interface Libraries** link to principal third-party projects and license information, each with the version in use where it is known.

#### Updating components

Opening **About** asks where each tool is published for its latest version, at most once every six hours: Docker Hub for the `mwader/static-ffmpeg` image the Docker image takes FFmpeg from, and GitHub for the releases of yt-dlp and whisper.cpp. The rest of the tab is shown without them when they can't be reached.

**Update** downloads the latest version, checks it against the checksum published with it, runs it once to see that it works on the server, and only then puts it to use. Subsequent operations run it; an operation already running finishes with the previous one. One component is updated at a time.

- **FFmpeg** is updated together with `ffprobe`, on Linux for x64 and arm64, from the same image the Docker image is built with. The latest version can be a new major one.
- **yt-dlp** is updated with its standalone release executable, which includes what it depends on.
- **whisper.cpp** is compiled as the Docker image is built, so a newer version is only shown; it comes with a newer image.

An update is kept in the `tools` directory beside the thumbnails database (`Thumbnails.Database.Path`), so it survives the container being recreated when that directory is on a volume. In the Docker setup that is `/var/lib/app/data/tools`, on the `data` volume: redeploying or upgrading the image keeps it, while removing the volume removes it along with the thumbnails and the users. The tool the image came with is never overwritten: delete the files of a tool from `tools` to go back to it. At startup, an update that no longer runs, or that is not newer than the tool of the image, is removed, so a newer image takes over by itself.

A tool with a configured directory (`FFmpeg.Path`, `YtDlp.Path`) is not offered an update, and neither is any while the settings are read-only (`Security.Settings.ReadOnly`).

### Settings without dedicated UI controls

The tabs above do not expose every configuration option. Thumbnail layout and storage, executable directories, scanner folder lists and ignored patterns, supported extensions, streaming segment duration, Solr routing and API read-only flags are configured through the supported configuration/API sections below. Session, host and proxy settings require file or environment configuration. The full defaults and reference on this page cover both UI controls and those additional options.

## Configuration files and updates

The application loads `appsettings.json`, then `appsettings.{Environment}.json`; environment variables are applied after these files. In production the override file is `appsettings.Production.json`. An environment variable such as `Transcription__Enabled=true` overrides the corresponding JSON value, including subsequent changes saved through the settings screen.

The settings API merges nested objects into the writable environment file and replaces arrays in that file. File providers combine configuration by key, including numbered array elements: shortening an override array does not necessarily remove entries inherited from the base file. Check the effective settings after changing lists. Empty arrays in the settings response can appear as empty objects because of the configuration serialization.

The API permits these top-level sections: `Thumbnails`, `Streaming`, `SupportedExtensions`, `FFmpeg`, `Transcription`, `YtDlp`, `Solr`, `Scanner`, `Mounts`, `Security` and `Logging`. `Session`, `Places`, `AllowedHosts` and `KnownProxies` require file or environment configuration. The writable file must already exist and be writable by the application. Back it up before making changes.

### When changes take effect

| Change | Application behavior |
| --- | --- |
| `Scanner` saved through the API | Restarts the scanner, recreating watchers and its periodic timer; startup actions can run again. |
| `Mounts` saved through the API | Restarts the filesystem service to apply mounts. |
| Scanner or mounts edited directly in a file | Values reload, but running watchers, timers and mounts need an application restart to reliably match the new configuration. |
| `Transcription.Enabled` | Starts or stops transcription workers live after configuration reload. |
| `Transcription.ParallelTasks`, `CatchUpOnStartup` | Used when workers start; disable and re-enable transcription, or restart, to apply changes to an existing worker pool. |
| Transcription model, language, paths and timeouts; FFmpeg, yt-dlp, extensions and security flags | Read by subsequent operations; an operation already running may retain previous values. |
| Thumbnail dimensions and fields | Used during subsequent thumbnail generation; existing images are not automatically rebuilt. |
| Thumbnail database path/name | Changing the location through the settings API is refused, because it also relocates the user store and would reopen the first-admin setup. It is not a migration: stop the application and move/back up the database (and `Users.sqlite` and `keys/` beside it) before switching. |
| `Solr.URL`, session timeout and proxy pipeline | Restart the application to reliably update services configured at startup. |
| Logging | Configuration-driven filters can reload; restart after changing console formatter setup if output does not change. |
| Streaming segment duration | Used for subsequent streaming work; restart playback after changing it. |

Restart a Docker deployment with `./stop` followed by `./start production`. These scripts affect the full deployment, so active playback and background jobs will be interrupted.

## Scanner

The scanner indexes photos and videos, extracts their metadata and generates thumbnails.

| Setting | Default | Purpose |
| --- | --- | --- |
| `StartupScan` | `true` | Find new or modified media at startup and remove entries for files that have been deleted. |
| `StartupCleanup` | `false` | Remove orphaned thumbnail records whose media IDs are absent from Solr at scanner startup. |
| `ForceGenerateMissingThumbnails` | `false` | Regenerate missing thumbnails when media is accessed or scanned. |
| `ForceDetectMissingSubtitles` | `false` | Check previously indexed videos for embedded subtitle streams that have not been detected. |
| `ForceGenerateMissingFingerprints` | `false` | Generate the fingerprints the **Similar** view goes by for previously indexed photos and videos, and measure the sharpness of the photos. |
| `ForceReadMissingLocations` | `false` | Read where previously indexed photos and videos were taken and name the city, region and country. |
| `PeriodicScanIntervalMilliseconds` | `3600000` | Interval between scans, in milliseconds; `0` disables periodic scans. |
| `ParallelScannerTasks` | `4` | Number of concurrent scanning tasks. More tasks increase resource use. |
| `Folders` | `["/Network", "/Uploads"]` | Folders scanned recursively. |
| `WatchedFolders` | `[]` | Folders monitored for filesystem changes. |
| `IgnoredPatterns` | See defaults above | Regular expressions for paths excluded from indexing. |

`Folders` and `WatchedFolders` contain application-visible paths, not host paths. Unavailable directories are skipped with a warning. Watchers include subdirectories; file events can be unreliable on network shares, so periodic scans remain useful. The default ignored patterns exclude hidden paths containing a `/.` component and paths beginning with a dot. Use JSON escaping for backslashes in regular expressions.

The settings screen's scan action queues indexing; cleanup removes orphaned thumbnail rows. Cleanup does not delete original media or rebuild previews. Library read-only mode rejects these manual actions; it is not a general switch that disables every background service.

Start with a small media sample to check thumbnail generation and playback before scanning a large archive.

### What a scan removes

Every scan, whether at startup, periodic or manual, does two things to the folder it covers: it indexes the new and changed files, then removes the index entries of files and folders that are no longer on disk, together with duplicate entries for the same path. The original media is never touched, but an entry that is removed takes what only the index holds with it: favorites, view counts, descriptions, transcripts and thumbnails.

To keep a share that is mounted but fails to list its files from looking like a mass deletion, startup and periodic scans hold removals back, and log a warning, in two cases:

- the folder has no files at all on disk while the index still has entries for it;
- 100 or more entries are gone and they are more than half of what is indexed of the folder.

A manual scan holds nothing back. If the files really were deleted, run **Start Now** or scan the folder from the library toolbar to remove their entries. Entries under a network mount that is not attached are always kept, as are the entries of a scan that was cancelled or could not read the whole folder.

The two cases are judged over the whole folder being scanned. A share that lists nothing but sits beside others under one scanned folder is only held when its entries are more than half of that folder's, so give each share its own entry in `Scanner.Folders` if you rely on this.

Entries are removed one at a time, at roughly the speed files are scanned. A removal that fails, for instance because the search index is unreachable, leaves its entry in place and is tried again by the next scan.

There used to be a separate **Startup Update** job and `Scanner.StartupUpdate` setting for removing deleted files. Scans now do it, so the setting is ignored if it is still in a configuration file. With **Startup Scan** OFF nothing is removed at startup; the next periodic or manual scan does it.

### Scanning one folder

A single folder can be scanned without scanning the whole library. Open the folder in the library and use **Scan This Folder** at the right of the toolbar, beside **New Folder**. It does what a full scan does, limited to the folder and its subfolders, and as a manual scan it holds no removals back.

The scan is queued and starts a few seconds later; its progress shows in the activity panel like that of a full scan. The **Force …** switches above apply to a folder scan as they do to a full one, which makes one folder a quick place to try them. If the folder itself has been deleted from disk, the nearest folder above it that still exists is scanned instead, which removes its entries; anything else gone from that folder is held back as in an automatic scan. The button is not offered at the top of the library, where the settings screen's **Start Now** covers everything, nor in search results or a read-only library. The folder has to be inside one of `Scanner.Folders` or `Scanner.WatchedFolders`.

## Network storage

The `Mounts` array configures network mounts. Mounts use the container's `mount` utility and must be reachable from the Docker host and container.

For example, this override connects an NFS share:

```json
{
  "Mounts": [
    {
      "Device": "192.168.0.123:/photos",
      "Folder": "/Network/Photos",
      "Options": "nolock",
      "Types": "nfs"
    }
  ]
}
```

Mounting requires suitable container privileges, filesystem tools and network access. Mount errors and availability are reported in the settings screen. Passwords in the mount options are masked before the settings API returns them, and a mask sent back in an update stands for the stored password.

Replace the example address and share with your own. `Folder` is the path inside the application container. A folder under `/Network/` is included in the default scanner configuration.

| Property | Meaning |
| --- | --- |
| `Device` | Share or device to mount, such as `server:/photos` for NFS. |
| `Folder` | Container directory where the share will appear. |
| `Options` | Options passed to `mount -o`. |
| `Types` | Filesystem type passed to `mount -t`, such as `nfs`. |

## Transcription

Optional speech transcription uses **whisper.cpp** to process video audio locally and index the transcript for search. It is **disabled by default**. The Docker image includes `whisper-cli` and a small model; a native installation needs its own executable and model.

Enable it in the application's transcription settings, or add this override:

```json
{
  "Transcription": {
    "Enabled": true
  }
}
```

Transcription runs in a background queue. Allow it to finish before searching for spoken words. It is CPU-intensive, and its accuracy depends on the language, recording and model.

### Transcribing one video

The details of a video have a **Transcribe** button under **Transcript**, which transcribes that video whether transcription is enabled or not. Use it to get a transcript for one video without turning transcription on for the whole library, or to transcribe a video again after changing the model or the language.

- The video is transcribed in the background, ahead of the queue and one such video at a time, with the configured model, language and timeout. The details show **Waiting to be transcribed**, then **Preparing…** while the audio is read, then **Transcribing…** with how far it is in percent and a bar under it, then the result. whisper.cpp tells how far it is about every 5% of the audio, and no more often than every 30 seconds of it, so a short video goes in a few large steps. When transcription is also enabled, this runs beside its **Parallel Tasks**.
- A model that is configured but not yet downloaded is downloaded first, as it is when transcription is enabled.
- Reading the audio and transcribing it each get the transcription **Timeout** (30 minutes by default). A feature film may need more on a server without a fast CPU. A transcription that has started can't be cancelled.
- When the video is transcribed again and nothing comes of it (no speech found, or a failure), the transcript it already had is kept.
- A video with embedded text subtitles has no **Transcript** section: the player shows those subtitles and the search reads them, and a transcript would replace them in the search.
- A read-only library refuses it.
- What came of the last request is kept in memory only. After a restart during a transcription, ask for it again.

| Setting | Default | Purpose |
| --- | --- | --- |
| `Enabled` | `false` | Enable speech transcription and transcript search. |
| `Path` | `null` | Directory containing `whisper-cli`; the process search path is used when unset. |
| `Model` | `/usr/share/whisper/ggml-small.bin` | Model file accessible to the application. |
| `Language` | `auto` | Detect the spoken language or use a configured language code. |
| `TimeoutMilliseconds` | `1800000` | Maximum time for reading the audio of one video, and again for transcribing it: 30 minutes. |
| `ParallelTasks` | `1` | Number of concurrent transcription tasks. |
| `CatchUpOnStartup` | `true` | Queue existing videos that are still missing transcripts when transcription starts. |

A missing model file is downloaded on demand from the whisper.cpp model repository on Hugging Face using the configured filename. The model directory must be writable and outbound access must be available; this first download can take longer and requires additional disk space. Use an existing compatible `ggml-*.bin` model file to avoid downloading. Selecting a different model does not automatically replace transcripts already indexed.

`Path` is a directory, not a full executable filename. `Language` is passed to whisper-cli; use a language code supported by the installed executable or `auto`. `CatchUpOnStartup` runs when workers start, including when enabling transcription live. Embedded text subtitles can supply searchable text without running speech recognition.

## Subtitles

Arcadeia detects supported embedded text subtitle streams and converts them to WebVTT for the browser. Image-based DVD and Blu-ray subtitle formats are not supported by this conversion, and neither is TTML, which FFmpeg cannot read.

The player lists each embedded subtitle by its language and, where the video gives one that says more, its title: for example **English [SDH]** or **Portuguese (Português)**. Two that would still read the same are numbered. The names are read from the video when it opens, so a video whose embedded subtitles were already detected shows them without a rescan.

A subtitle is loaded when it is picked, not when the video opens. The first pick reads the whole video once and converts all of its text subtitles in that read, so the first one can take a while for a large video on slow storage; the others then show at once. Converted subtitles are kept in memory, up to 64 MB, until the application restarts or the video changes. The read is allowed 1 second for each 20 MB of the video, or `FFmpeg.TimeoutMilliseconds` if that is longer, and it carries on if the browser gives up waiting, so picking the subtitle again finds it ready.

`Scanner.ForceDetectMissingSubtitles` checks older indexed videos that have not been checked yet. Speech transcription can provide captions for videos without embedded subtitle streams.

## Locations

A photo or video that says where it was taken, as those of phones and of cameras with GPS do, is indexed with its coordinates and with the city, region and country of the nearest place. Its details show them above the coordinates, and searching for any of them, such as `Sydney` or `Australia`, finds the photos and videos taken there. The pin beside the coordinates opens the spot on the map chosen under [**Interface**, **Map**](#interface-tab).

The names come from a list of places kept on the server, the cities, towns and villages of more than 500 people of [GeoNames](https://www.geonames.org/), so no coordinates are sent anywhere to look them up. A location is named after the nearest place within 50 km. Farther than that from any, up to 200 km, it is given the region and country alone, and beyond that no name, as out at sea. There is no street address. As a place is a point rather than the area it covers, the nearest one is not always the one a location is in: close to a border it can be a town on the other side, and in a large city it can be a neighbouring municipality. The names are in English where GeoNames has them so.

| Setting | Default | Purpose |
| --- | --- | --- |
| `Places.Path` | `/usr/share/geonames` | Directory containing `cities500.txt`, and `admin1CodesASCII.txt` and `countryInfo.txt` for the names of the regions and countries, from the [GeoNames download server](https://download.geonames.org/export/dump/). |

The Docker image includes these files. A native installation needs its own copy: unzip `cities500.zip` and put the three files in one directory. Without them the coordinates are still indexed and shown, with no names.

New and changed files are read when they are scanned. `Scanner.ForceReadMissingLocations` reads the photos and videos indexed before, once each, the way a scan reads a new file, so the first pass over a large library of photos takes a while; leave it ON for one scan, then switch it OFF. While it is ON, a scan also names the files that were located before the places were installed.

## Thumbnails

Thumbnails are stored in SQLite. In the Docker setup, `Thumbnails.Database.Path` defaults to `data` under `/var/lib/app/`, persisted by the `data` volume; the file is named `Thumbnails.sqlite`.

The defaults generate large, medium and small previews for photos and videos. Videos also receive a sprite and up to 24 indexed `T` frames for dynamic thumbnails. The actual number of frames depends on the media and processing result.

| Property | Meaning |
| --- | --- |
| `Count` | Number of frames requested for an indexed field or sprite. |
| `Width`, `Height` | Pixel dimensions; video uses FFmpeg scaling and photos use an aspect-preserving bounding box unless cropped. |
| `Sprite` | Combine frames into one sprite image. |
| `Crop` | Crop preview frames; see the current per-field defaults above. |

### Thumbnail fields and regeneration

| Setting | Default and behavior |
| --- | --- |
| `Database.Name` | `Thumbnails.sqlite`; SQLite filename combined with `Database.Path`. |
| `Database.Path` | `data`; relative to the application's working directory. Changing it does not copy existing data. |
| `Video`, `Photo` | Dictionaries of named thumbnail fields. Preserve the standard names expected by the UI. |
| `Audio` | Empty dictionary in the settings class; standalone audio generation is not implemented. |
| `Width`, `Height` | Omitted dimensions default to `-1`. Use positive pixel dimensions for predictable sizing. Photos preserve aspect ratio unless cropped; omitted dimensions use source dimensions as the bounding geometry. |
| `Count` | Omitted value is `0`, which still generates one image under the field name. A positive value produces indexed frames; video counts are capped at whole seconds of duration, with at least one generation attempt for a nonzero video. Photo counts repeat generation of the same source image. |
| `Sprite` | Defaults to `false`. For video, combines sampled frames into a sprite stored under the field name. Photo generation does not use this flag. |
| `Crop` | Defaults to `false`. With cropping enabled, photo previews fill the requested area and are cropped centrally; video generation scales first, then limits crop height to the configured height, or to a 16:9 height when no positive height is supplied. Specifying both video dimensions scales to that exact size and can alter the source aspect ratio. |

Default video fields are `Large` (480 px wide), `Medium` (320), `Small` (160), `Sprite` (up to 60 frames at 160 px wide), and `T` (up to 24 frames at 480 × 272). Default photo fields have the same three widths and one `T` image at 480 × 272. Video sample positions are distributed across the duration. The defaults JSON above is the authoritative field configuration.

Changing dimensions, count or cropping does not replace populated thumbnail slots. `ForceGenerateMissingThumbnails=true` fills missing slots when files are processed; it does **not** force regeneration of existing slots. Modified media with a changed checksum triggers forced generation. There is no documented settings switch to rebuild every existing thumbnail; do not delete the database as a routine resize step. Keep a backup and use a tested maintenance workflow if rebuilding is necessary.

If you change the database directory, update the Docker volume configuration to persist the new location.

## Playback and FFmpeg

FFmpeg and FFprobe extract media properties, generate thumbnails and transcode videos for browser playback. They are bundled in the Docker image.

`Streaming.Segments.Duration` defaults to `10` seconds. Formats a browser can't open, such as MKV, MOV and AVI, are played through an HLS playlist whose segments are generated as the browser requests them. The player picks a quality on its own, starting low and moving up to the highest one the connection and the speed of transcoding keep up with, and the cog in its controls picks one by hand: 240p up to 2160p, each fitted to the frame of a 16:9 video of its height and never larger than the video itself. Each segment holds the first video and the first audio stream of the file; other audio tracks, subtitles, data streams and attachments are left out. Transcoded audio is AAC in mono, stereo or 5.1, at 96, 192 or 384 kbit/s, and at most 128 kbit/s in the qualities below 720p. A video started partway, as when it's resumed or a chapter of it is opened, is loaded from there rather than from its first segment, and a quality picked in the cog is played at once rather than after what's buffered of the one before. The quality on screen is shown beside the cog, in parentheses after "Auto" when the player picked it, such as "Auto (1080p)".

A video that browsers already decode is copied rather than transcoded in its original quality, which takes a fraction of a second for each segment. That holds for 8-bit 4:2:0 H.264 in an MKV or MP4 container, at up to 20 Mbit/s; AAC-LC audio is copied with it, and other audio is transcoded to AAC. Its segments start at its keyframes, the ones at or before each step of the segment duration, so they may be longer than the configured duration, and its lower qualities are cut at the same keyframes. The master playlist lists the copy in place of the quality of its size, without the qualities of a higher bitrate than it. A video that isn't copied, or whose keyframes can't be read from its index, is transcoded as before.

At most half as many segments as the host has processor cores (at least one) are transcoded at once; further requests wait for a free slot. Copied segments don't wait for one. A segment the player no longer waits for, as after it seeks or its quality is changed, is no longer transcoded: FFmpeg is stopped at once, leaving the processor to the segment asked for next. A segment that can't be generated is answered with an HTTP 500 error, and the reason is logged.

| FFmpeg setting | Default | Purpose |
| --- | --- | --- |
| `Path` | `null` | Directory containing `ffmpeg` and `ffprobe`; when unset, the ones [updated from the About tab](#updating-components) are used if there are any, and otherwise the process search path. |
| `TimeoutMilliseconds` | `30000` | Timeout for FFmpeg utility operations. Transcoding a playback segment may take longer: 4 seconds for each second of 1080p video, scaled up by the resolution above 1080p (40 seconds for a 10-second 1080p segment, 160 seconds for 4K), or this timeout if it is longer. Converting the embedded subtitles of a video for the player may also take longer: 1 second for each 20 MB of the video (about 3 minutes for a 4 GB video), or this timeout if it is longer. |
| `HardwareAcceleration` | `null` | Optional FFmpeg hardware acceleration method. |
| `Encoder.Video`, `Encoder.Audio`, `Encoder.Subtitle` | `null` | Optional encoder overrides. |
| `Decoder.Video`, `Decoder.Audio`, `Decoder.Subtitle` | `null` | Optional decoder overrides. |

The defaults leave encoder and decoder choices unset. Configure hardware acceleration only when the host, container and codec support the selected method.

## Supported extensions

`SupportedExtensions.Video` and `SupportedExtensions.Photo` list the accepted filename extensions, including their leading dots. See the defaults above for the current list.

An accepted extension does not guarantee that every codec inside that format will play directly in a browser. FFmpeg handles supported transcoding paths. Standalone audio files are not currently supported; the audio extension list is empty.

## URL imports

Dropping a supported media URL into the upload area uses **yt-dlp** to download and index the video. `YtDlp.Path` defaults to `null` for executable discovery, which finds the one [updated from the About tab](#updating-components) if there is one and otherwise the one on the process search path, and `YtDlp.Options` accepts additional command-line options.

`YtDlp.Path` is the directory containing `yt-dlp`. `Options` defaults to `[]`. Each entry is split on whitespace into separate arguments, and a double-quoted span stays one argument, so quote any value that contains spaces. Extra options can conflict with the application’s own download arguments.

yt-dlp runs with `--ignore-config`, so it reads none of its configuration files: not the system `/etc/yt-dlp.conf`, the user `~/.config/yt-dlp/config`, the portable one next to the executable, or one in the folder it downloads to, which users can write to. Put the options you need, such as `--cookies`, in `YtDlp.Options`. To keep using a configuration file that only you control, add `--config-locations /path/to/yt-dlp.conf` there.

A signed-in user can only import from the public internet. `YtDlp.AllowPrivateNetworkTargets` (default `false`) controls this. A URL that names a loopback, private, link-local or other non-public address is refused straight away. yt-dlp, and the ffmpeg it starts, then reach the network only through a proxy that Arcadeia runs on the loopback interface. That proxy checks every connection the same way, including redirects, the media URLs a page points to, and names whose DNS answer changes. This means an import can't reach Solr, other containers on the internal network, or a cloud metadata endpoint. Set `AllowPrivateNetworkTargets` to `true` only if you deliberately import from your own network; that turns off both checks.

A `--proxy` of your own in `YtDlp.Options` replaces Arcadeia's proxy, and a warning is logged. Your proxy is then responsible for blocking internal addresses. Streams over rtmp don't pass through an HTTP proxy. yt-dlp downloads them with `rtmpdump`, which the Docker image doesn't include, so they fail there. If you install `rtmpdump`, or add `--downloader ffmpeg` to `YtDlp.Options`, an rtmp stream can reach an internal address. Current yt-dlp versions have no downloader for rtsp or mms, so those fail. Plain ftp links go through Arcadeia's proxy, which refuses them.

Downloads can fail when a source restricts access or changes its site. Import only media you have permission to download and store.

## Solr

`Solr.URL` defaults to `/solr/Library`. The application resolves this to the bundled Solr service in Docker. Solr stores the searchable media index; it does not store your original video files. An absolute `http://` or `https://` URL selects an external endpoint. A relative `/solr/` path is resolved against `http://solr:8983` inside Docker or `http://localhost:8983` outside Docker. The core named in it is the default library: the only one on a public instance, and that of the first admin otherwise.

The browser no longer reaches Solr directly. It searches through `/api/solr/select`, which is limited to the library of whoever asks, accepts only the search parameters the interface uses and never writes. The bundled web server no longer forwards `/solr` to Solr. Scripts that used `/solr/<core>/select` or `/update` on the public address have to run against Solr from inside the Docker network instead.

`Solr.ConfigSet` (default `arcadeia`) names the configset the library of a new user is created from. The bundled Solr service prepares it on startup.

## Users

Authentication is on by default (`Security.Authentication.Enabled`). The first visit to an instance without accounts shows a one-time screen that creates the first admin. That screen asks for a **setup token**: at any start with no users the application prints one to its log (`docker compose logs app`) and writes it to a `setup.token` file in the `data` directory, readable only by its owner. This proves whoever creates the admin can reach the host, not merely the web port. Further accounts are created by admins in the **Users** tab; there is no self-registration.

An empty user store is not only a fresh install: it also happens if the `data` directory is lost, not persisted, or its path changed without moving `Users.sqlite` (see **Sessions** below). In every such case the setup screen opens again and asks for the token from that start's log or `setup.token` file, so a lost data directory cannot let a passer-by claim the existing library. Moving the database through the settings API is refused for this reason; stop the application and move the directory instead.

On an existing installation the first admin takes over the library as it is, with its favorites, views, transcripts and thumbnails. Nothing is rescanned.

| | Admin | User |
| --- | --- | --- |
| Browse, play and search their own library | Yes | Yes |
| Favorites, views and history of their own | Yes | Yes |
| Upload, rename, move and delete | Anywhere in their library | In their home folder only |
| Scan their own folders | Yes | Yes |
| Change server settings, mounts and logging; update components; run cleanup | Yes | No |
| Manage users | Yes | No |

**Libraries.** Every user has a search index (a Solr core) of their own, so favorites, views, history and edits are never shared. A user never sees a file of another user's library by path, by id or through search.

**Folders.** `Users.HomeRoot` (default `/Homes`, the `homes` volume in Docker) holds one home folder per user, `<HomeRoot>/<username>`, which is theirs alone and is never part of anyone else's library. An admin can assign additional folders to a user; these are read-only to a non-admin. The account with the original library also has `Scanner.Folders` and `Scanner.WatchedFolders`. A folder assigned to several users is scanned, and transcribed where transcription is on, once for each of them.

**Thumbnails.** The thumbnails database is shared. Thumbnails are stored by the content of a file (its checksum and size), so a file that several users have, or that sits in several places, has its thumbnails generated and stored once. Thumbnails created before this are moved to that scheme the next time a scan reaches their file; nothing is regenerated. They are removed only when no library has the file any more.

**Sessions.** Signing in sets an `HttpOnly`, `SameSite=Strict` cookie that lasts `Security.Authentication.ExpirationDays` (default `30`) when **Keep me signed in** is ticked, and the browser session otherwise. Disabling or deleting a user, changing their role or resetting their password ends their sessions immediately. Accounts are kept in `Users.sqlite` and the keys that protect the cookies in `keys/`, both in the application's `data` directory; keep that directory on a volume or users are lost when the container is recreated. If it is lost, the instance starts with no users and reopens the first-admin setup, which then requires the setup token from the new start's log or `setup.token` file, so the library cannot be claimed by whoever reaches it first.

### Permissions

An admin can hide a file or a folder from users without changing its permissions on disk. In the library, the shield button on a file or folder opens a dialog to hide it from **All users** (everyone with the User role, including users added later) or from the users ticked.

- **What hiding does:** the item, with everything inside it when it is a folder, is left out of the libraries of the users it is hidden from. It does not appear in listings or searches, and it cannot be opened, played or downloaded, and its thumbnails are refused. It is removed from those users' indexes only; nothing changes on disk or for anyone else.
- **Admins:** nothing is hidden from an admin. Making a user an admin shows them what was hidden, and making an admin a user hides it. The account that holds the original library is never affected by a rule, whatever its role.
- **Showing it again:** removing a rule scans the item back into the libraries it was hidden from. The favorites, views and transcripts those users had for it start again; thumbnails are kept.
- **Folders:** a rule on a folder covers everything in it. There are no exceptions inside a hidden folder.
- **Renaming and moving:** a rule follows its file or folder when it is renamed or moved in Arcadeia, and is removed when the file is deleted there. A rename or move made directly on disk leaves the rule on the old path, so the item becomes visible again until it is hidden anew.
- **Home folders:** nothing in the home folders can be hidden.
- **Public instances:** there are no users, so there are no permissions.

### Public instances

Set `Security.Authentication.Enabled` to `false` to run without accounts, as a demo does. There is then no sign-in, one library for everyone, and `Security.Library.ReadOnly` and `Security.Settings.ReadOnly` alone decide what a visitor may change. The setting is read at startup from the configuration file or environment (`Security__Authentication__Enabled=false`) and cannot be changed through the settings API.

## Session

`Session.IdleTimeoutSeconds` defaults to `600` seconds. Accessing a session resets its idle timer. Browser sessions are not user authentication; see [Users](#users) for that.

## Security

`Security.Library.ReadOnly` disables library modifications through the application API. `Security.Settings.ReadOnly` disables edits through the settings API. Both default to `false`. Setting settings read-only prevents changing it back through that API; edit the configuration file or environment to unlock it.

With authentication enabled, only admins can change settings whatever these flags say, and non-admins are not shown mounts, executable paths or logging. Passwords in mount options are masked for everyone and are kept as they are when a masked value is saved back. `Security.Authentication` is described under [Users](#users).

Authentication protects the application and its search endpoint. Other services you publish yourself are not covered. Follow the [deployment guidance](/docs/index.html#deployment-status) and restrict access to your instance as a whole.


## Logging

Logging sends messages to the application log stream and console. Category filters control verbosity; more verbose levels can produce large logs.

| Key | Default | Purpose |
| --- | --- | --- |
| `Logging.LogLevel.Default` | `Information` | Fallback for categories without a more specific filter. |
| `Logging.LogLevel.Microsoft` | `Warning` | Filter for Microsoft framework categories. |
| `Logging.LogLevel.Microsoft.AspNetCore.SpaProxy` | `Information` | SPA proxy messages. The dotted name is a literal JSON key within `LogLevel`. |
| `Logging.LogLevel.Microsoft.Hosting.Lifetime` | `Information` | Application startup/shutdown messages. |
| `Logging.Console.FormatterName` | `simple` | Console formatter; the application also selects the simple formatter during startup. |
| `Logging.Console.FormatterOptions.TimestampFormat` | `[yyyy-MM-dd HH:mm:ss] ` | Timestamp pattern, including the trailing space. |

Levels are `Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical` and `None`. Use `Debug` temporarily to investigate an issue, then restore a less verbose filter. Review logs for filenames, paths or mount details before publishing them.

## Host filtering and reverse proxies

| Setting | Default | Meaning |
| --- | --- | --- |
| `AllowedHosts` | `*` | Host filtering configuration. `*` allows all hosts; a restricted value is a semicolon-separated list of hostnames without schemes or port numbers. It does not provide authentication or configure listen addresses. |
| `KnownProxies` | `[]` | IP address strings intended to identify trusted reverse proxies. Hostnames and CIDR ranges are not accepted by the current `IPAddress.Parse` code. |

**Current implementation limitation:** startup registers configured proxy addresses in dependency-injection options, but the production pipeline passes a separate `ForwardedHeadersOptions` instance to the middleware. Consequently, do not assume that adding an address to `KnownProxies` changes the active trust list. The production middleware processes `X-Forwarded-For` and `X-Forwarded-Proto` subject to that instance's defaults. Proxy trust needs an implementation fix and deployment verification before relying on additional proxies. Development does not install this production forwarded-header middleware.

Configure these settings in the file or environment, then restart. Neither setting secures Solr or other published services, enables TLS, or replaces deployment access controls.

## Value constraints and error handling

Use the types shown in the defaults: JSON booleans for switches, integer numbers for durations/counts and arrays of strings for lists. `null` is meaningful for optional executable directories and codec overrides. A required value must remain present in the effective configuration, even when only a partial override is saved.

| Value | Constraint in the settings definitions |
| --- | --- |
| `Session.IdleTimeoutSeconds` | Integer from 1 to 2147483647. |
| `FFmpeg.TimeoutMilliseconds`, `Transcription.TimeoutMilliseconds`, `Transcription.ParallelTasks`, `Scanner.ParallelScannerTasks` | Integer from 1 to 2147483647. |
| `Scanner.PeriodicScanIntervalMilliseconds` | Unsigned integer from 0 to 4294967295; 0 disables the timer. Large values can still exceed runtime timer limits; use practical intervals. |
| FFmpeg encoder/decoder names | Nullable strings, at most 32 characters in the settings definitions. Availability depends on the installed FFmpeg build. |
| Supported extension entries | Definition requires a leading dot followed by word characters, such as `.mp4`. Use lowercase values matching the default conventions. |
| Thumbnail dimensions/counts and streaming duration | No explicit range annotations. Use positive dimensions, nonnegative counts and a positive segment duration; a lack of validation does not make arbitrary values usable. |
| Model, database name/path, Solr URL and required lists/sections | Required configuration values; paths and endpoints must also work in the running environment. |

Options are bound and validated during startup and reload, but data-annotation validation is not uniformly recursive across nested objects. The settings POST endpoint checks the top-level whitelist and writes changes before all consumers necessarily validate or use them. A successful save is not proof that executables, models, codecs, mounts or endpoints work. Invalid changes can cause startup or subsequent operations to fail; restore the override file from backup if needed.

## Read-only status and discovered capabilities

The settings response also includes computed values. They are status information, not settings to save:

- `System.ProcessorCount`: logical processor count.
- `System.FFmpeg.HardwareAcceleration` and `System.FFmpeg.Codecs`: capabilities discovered from FFmpeg. These are cached; restart after replacing FFmpeg to refresh them.
- `System.Transcription.Models`: model filenames currently present in the configured model directory, refreshed when settings are requested.
- `Mounts[].Available` and `Mounts[].Error`: mount status.
- `Scanner.Scanning` and `Scanner.Cleaning`: current job status.

The top-level `System` object is rejected by the settings POST whitelist. Submit configuration values rather than copying the entire GET response back unchanged.
