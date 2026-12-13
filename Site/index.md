---
# The home page is drawn by the components in .vitepress/theme from what is told
# here: home-hero.vue draws the intro, and home-features.vue the highlights.
# The icons are the ones of Bootstrap that .vitepress/theme/icons.ts imports.
layout: home
title: Arcadeia — Self-hosted photo and video library
titleTemplate: false
description: Find photos and videos in your own archive with animated thumbnails, search and browser playback. Try the Arcadeia demo or install with Docker.

intro:
  eyebrow: "Open source · Self-hosted · AGPL-3.0"
  # the headline is the title followed by the highlight, which is underlined
  title: "Find the video you"
  highlight: "remember."
  tagline: "Browse your photos and videos with animated previews. An open-source media library you host on your own server."

  actions:
    - theme: brand
      text: Try The Demo
      icon: box-seam
      link: https://demo.arcadeia.org/Uploads/

    - theme: alt
      text: Get Started
      icon: book
      link: /docs/getting-started.html

    - theme: alt
      text: GitHub
      icon: github
      link: https://github.com/travelonium/arcadeia

# A highlight of the size large takes half of a row and one of the size wide all
# of it, where the others take a third. One with a link leads to it as a whole.
highlights:
  - title: Recognize videos at a glance
    details: Dynamic thumbnails automatically preview key moments, so you can find a familiar clip without opening every file.
    icon: collection-play
    size: large

  - title: Search your media archive
    details: Find media by filename, description or advanced query. Optional speech transcription makes spoken words searchable too.
    icon: search
    size: large

  - title: Find it by where it was taken
    details: Photos and videos that record their location are named after the nearest city, region and country on your own server. Search for a place, or open the spot on the map you prefer.
    icon: geo-alt
    link: /docs/settings.html#locations

  - title: Bring your media together
    details: Upload files, directories or URLs with drag and drop, and connect network storage locations. Uploads already in your library are skipped.
    icon: cloud-arrow-up

  - title: Clear out the copies
    details: Find duplicate files and the photos or videos that look alike at another size, quality or format, and select the ones to remove.
    icon: files
    link: /docs/duplicates.html

  - title: Keep up with your folders
    details: Scans pick up new and changed files and drop the entries of the ones you deleted. Scan the whole library on a schedule, or just the folder you are looking at.
    icon: binoculars
    link: /docs/settings.html#what-a-scan-removes

  - title: Watch in your browser
    details: Transcode videos into web-friendly formats on the fly and browse your library from your devices.
    icon: play-circle

  - title: Host it yourself
    details: Run your media library on your own server using Docker and Docker Compose.
    icon: hdd-network
    link: /docs/getting-started.html

  - title: Share it with the people you choose
    details: Give each person an account with a library and a home folder of their own, assign them the folders they may see, and hide single files or folders from them. Thumbnails of the same file are stored once for everyone.
    icon: people
    size: wide
    link: /docs/settings.html#users

  - title: Open source
    details: Explore the source, report issues and contribute improvements. Licensed under AGPL-3.0.
    icon: code-slash
    size: wide
    link: https://github.com/travelonium/arcadeia
---

<div class="home-notice">

Arcadeia is intended for local or trusted network use. It has user accounts and sign-in, but it has not been fully tested for public deployment. Read the [deployment guidance](/docs/index.html) before exposing an instance to the internet.

</div>

<div class="home-split">

## A self-hosted photo and video library

Install Arcadeia with Docker, add a few photos or videos to Uploads, and let it generate previews. Browse clips visually, search for a filename or description, and mark favorites to revisit later.

Want to find a video by something someone said? Enable optional speech transcription in [Settings](/docs/settings.html#transcription) to search its spoken words.

</div>

<div class="home-split">

## Common questions

### Is Arcadeia free and open source?

Yes. Arcadeia is free software under the AGPL version 3 or later. You can run it on your own server and explore or contribute to the source on GitHub. Read the [license and legal guide](/docs/legal.html) for distribution terms and media rights.

### How do I install Arcadeia?

Use Docker and Docker Compose on a compatible host, then add a few photos or videos to your library. The [getting started guide](/docs/getting-started.html) covers installation, persistent storage and troubleshooting.

### Can I search for words spoken in videos?

Yes. Optional local speech recognition makes transcribed speech searchable. It is disabled by default; enable it in [transcription settings](/docs/settings.html#transcription). Supported embedded text subtitles can also supply searchable text.

### Can I find photos by where they were taken?

Yes. A photo or video that records its location, as phones and cameras with GPS do, is indexed with the city, region and country of the nearest place, so searching for `Sydney` or `Australia` finds what was taken there. The names come from a list kept on your server; no coordinates are sent anywhere. Its details also link to the spot on Google Maps, Apple Maps, Bing Maps or OpenStreetMap. Read about [locations](/docs/settings.html#locations).

### What happens when I add or delete files outside Arcadeia?

The next scan catches up. A scan indexes new and changed files and removes the entries of files and folders that are no longer on disk; your original media is never deleted by it. Scans run at startup and every hour by default, and you can scan one folder from the library toolbar. Read [what a scan removes](/docs/settings.html#what-a-scan-removes).

### Can Arcadeia find duplicate photos and videos?

Yes. The Duplicates filter lists files with identical content, and the Similar filter lists photos and videos that look alike at another size, quality or format. Uploads that are already in the library are skipped. Read the [duplicates guide](/docs/duplicates.html) for what is and isn't found.

### Can I use Arcadeia as a public media server?

Arcadeia has user accounts with sign-in, but it is intended for local or trusted network use and has not been fully tested for public deployment. Review the [deployment guidance](/docs/#deployment-status) before making an instance accessible over the internet.

</div>

<div class="home-band">

## Help shape Arcadeia

[Report an issue](https://github.com/travelonium/arcadeia/issues) or contribute through [GitHub](https://github.com/travelonium/arcadeia). Feedback on setup, browsing and playback helps improve the next release.

</div>
