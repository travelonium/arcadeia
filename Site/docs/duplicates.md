---
title: "Find Duplicate and Similar Photos and Videos — Arcadeia"
titleTemplate: false
outline: deep
description: "Find duplicate files and photos or videos that look alike in your Arcadeia library, select the copies to remove, and skip uploads that are already there."
---

# Duplicates and Similar Files

Arcadeia finds two kinds of copies in your library:

- **Duplicates** are files with exactly the same content, whatever their names or folders.
- **Similar** files are photos or videos that look alike but are not the same file, such as a resized, recompressed or converted copy.

Both are filters in the toolbar above the library, next to **Favorites** and **Subfolders**. Only one of the two can be on at a time.

## Find duplicates

1. Open the folder you want to check. Open the library root to check everything.
2. Turn on **Subfolders** to include the folders below it, at any depth.
3. Turn on **Duplicates**.

The view lists every file that has the same content as another file among those listed. Each file shows the count of its other copies and, below its name, the folder it is in. Click the folder to open it. The **Similar** view and the results of a search show it as well.

The copies of a file are listed next to each other on a shared band, which alternates between two tints from one group to the next. A band that reaches the end of a row runs on at the start of the next one. The **Similar** view groups the files that look alike the same way.

Things to know:

- A file is only listed when its copy is also among the files listed. If the only copy is in another folder, open a folder that contains both and turn on **Subfolders**.
- A search, **Favorites** and the [**Filter** menu](/docs/getting-started.html#filter-what-is-listed) narrow the files that are compared, too.
- Deleted files are not counted.
- Duplicates are told by a checksum of the file's content, so a copy that was resized or saved in another format is not a duplicate. Use **Similar** for those.

## Find similar photos and videos

Turn on **Similar** instead of **Duplicates**. The view lists the photos and videos that look like another one, group by group, with the one that would be kept of each group first. Each file shows the count of the others in its group; click the count to list only that group, and go back in the browser to see them all again.

Arcadeia tells them apart by a fingerprint of what each file looks like:

- **Photos** are compared by a small grayscale impression of the picture.
- **Videos** are compared by their thumbnails through the length of the video, and only with videos of about the same length (within a second, or a hundredth of the length for long ones). A photo is never matched with a video.

New and changed files get a fingerprint when they are scanned. Files that were in your library before this feature have none yet, and the view says **Nothing Fingerprinted Yet** when no file in the folder has one. To give them one, turn on **Force Generate Missing Fingerprints** in [Settings](/docs/settings.html#media-scanner-tab) and run a scan or an update. Photos are read for it. Videos use their existing thumbnails, so the videos themselves are not read.

The same scan measures how sharp each photo is, which decides the photo that is kept when you [select the copies to remove](#select-the-copies-to-remove).

### Adjust the sensitivity

While **Similar** is on, the **Level** menu next to it holds a slider that sets how alike files have to look to be listed together. It goes from level 1, the strictest, to level 8, the loosest, and each level lets the fingerprints differ a little more than the one before:

| Level | Effect |
| --- | --- |
| **1** | Only copies whose fingerprints are the same or all but the same. The fewest wrong matches, but most copies that came out a little different are left out. |
| **2** to **3** | Near-identical copies. |
| **4** | The default. |
| **5** to **8** | Finds more copies, such as heavily compressed ones, at the price of more files that merely resemble each other, the more so the higher the level. |

The list regroups when you let go of the slider; nothing is scanned again. The level is remembered in your browser, and **Similarity** in the [Interface settings](/docs/settings.html#interface-tab) sets it too. Look through the groups before removing anything at the higher levels.

### What Similar finds and what it misses

Similar is meant for copies of the same picture or the same recording:

| Found | Not found |
| --- | --- |
| A photo at another size, compression or format | A cropped, rotated or edited photo |
| A video at another resolution, quality, codec or container | A trimmed, re-cut, letterboxed or sped-up video |

Also keep in mind:

- Blank or nearly uniform pictures, pages of text and very dark videos have nothing to tell them apart by, so they get no fingerprint and are never listed.
- A video needs its full set of thumbnails before it gets a fingerprint. Turn on **Force Generate Missing Thumbnails** if some are missing.
- Very short videos (under about 8 seconds) and copies at another frame rate are matched less reliably.
- The fingerprint of a video depends on the number of thumbnails configured. If you change that number, regenerate the thumbnails before relying on Similar.
- A group can hold files that each look like a third one more than like each other. Look at a group before removing anything from it.

## Select the copies to remove

Open the **Select** menu at the right of the toolbar and choose **Duplicates** (it reads **Similar** in the Similar view). Arcadeia selects every file of each group except the one to keep, so you can review the selection and then delete or move it.

Exactly one file of every group is kept:

| View | The file that is kept |
| --- | --- |
| **Duplicates** | A favorite first, then the one viewed more, the one whose name does not end in a copy number like `(1)`, the one in fewer folders, and the one added earlier. |
| **Similar** | The one with more pixels. Of photos with the same pixels, the ones clearly less sharp than the sharpest are left out, then the larger file is kept. After that, the same order as for duplicates. |

### Blurred shots

When you took several shots of the same picture and some came out blurred, the Similar view keeps a sharp one. A photo that is clearly less sharp than another one of the same pixels in its group shows a droplet mark, and it is never the one that is kept.

- Sharpness is measured on the photo itself, not on its thumbnail, so it also tells a shot that is only a little soft at full size.
- Photos within 15% of the sharpest of their group count as equally sharp, because that much can come and go with compression. The larger file is kept of those.
- Shots of a burst are only listed together when they look alike enough. Try a [higher level](#adjust-the-sensitivity) if they are not.
- Videos are not measured. Photos that were in your library before this feature are measured when **Force Generate Missing Fingerprints** is on, which reads each of them once, and a group is chosen the old way until all of its largest photos are.

Nothing is deleted by selecting. Check the selection before you delete, especially in the Similar view.

If you delete a favorite while another file of its group stays, the file that stays becomes a favorite, so the star is not lost with the copy. This applies in the **Duplicates** and **Similar** views, however the files were selected.

## Skip uploads that are already in the library

When you upload a file, Arcadeia checks whether a file with the same content is already in the library and leaves the upload out if so. Of several files with the same content dropped together, only the first is uploaded.

- Skipped files are listed under **Skipped** in the Uploads dialog, with the file they were left out for.
- **Upload Anyway** uploads a skipped file regardless. It is available until you reload the page.
- The **Reupload what's already in the library** switch in the Uploads dialog, or **Reupload** in the [Interface settings](/docs/settings.html#interface-tab), turns the check off. It is off by default, so what's in the library already is left out.

The same applies to URLs you drop into the library. A URL of a page that a file in the library was downloaded from already is skipped without downloading it again. Other addresses of the same page count too, such as a short link or one with a start time or a tracking parameter added: Arcadeia asks the site for the page's own address first, which takes a few seconds but not the download.

The content of any other URL is only known once it has been downloaded, so the download still takes its time. The downloaded file is then removed again if the library already has it, and the URL is listed as skipped.

Only exact copies are skipped. A file that merely looks like one in the library, such as the same video in another quality, is still uploaded and shows up in the **Similar** view afterwards.
