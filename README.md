<div align="center">
    <img src="https://github.com/raynedotstudio/github-resources/blob/main/branding/rise/icon_player_windows.png"
        title="Rise Player" alt="Rise Player logo" width="128" />
    <h1>Rise Player for Windows</h1>
    <p>
        <b>Brings all your media to a new level. Beta 2 out now.</b>
        <br/>
        <br/>
        <!-- <a href="https://get.microsoft.com/installer/download/9NXL1CPCH64H?referrer=appbadge" target="_self" >
    <picture>
      <source media="(prefers-color-scheme: light)" srcset="https://get.microsoft.com/images/en-us%20light.svg">
      <source media="(prefers-color-scheme: dark)" srcset="https://get.microsoft.com/images/en-us%20dark.svg">
      <img src="https://get.microsoft.com/images/en-us%20dark.svg" width="200"/>
    </picture> -->
                <div align="center">
    <img src="https://github.com/raynedotstudio/github-resources/blob/main/branding/rise/screenshot_banner_beta2.png"
        title="Rise Media Player" alt="Rise Media Player logo" width="864" />
</div>
            </a>
        <a href="https://github.com/raynedotstudio/rise-media-player/releases/latest" target="_self" >
            <picture>
      <source media="(prefers-color-scheme: light)" srcset="https://github.com/raynedotstudio/github-resources/blob/main/general/github_light.svg">
      <source media="(prefers-color-scheme: dark)" srcset="https://github.com/raynedotstudio/github-resources/blob/main/general/github_dark.svg">
      <img src="https://github.com/raynedotstudio/github-resources/blob/main/general/github_dark.svg" width="200"/>
    </picture>
        </a>
        <br/><br/>
        Part of the Rise Media suite of applications
    </p>
    <!-- <a href="https://rayne.studio/rise">
        rise @ rayne.studio
    </a> -->
</div>

<br/>

Rise Player is a reboot of the popular indie project Rise Media Player which was shelved in mid 2023. Glad to say it's back with a brand new, much more stable codebase and libmpv support to allow users to use a range of file types, codecs and devices! We're still in Beta, so features and user interface elements may change. But as always, give your feedback and report issues as you find them! Enjoy.

## Features

### Currently included
#### What's new in the latest release?
- The content hub! The familiar Rise Media Player interface is back with a change based indexer, support for all the same file types, support for animated album artwork as well as animated artist headers and logos.
- Albums, Songs and Artist Pages with view options and sorting options.
- Share media via sending files, metadata or creating links to popular streaming services*2
- Playlist support. Create playlists and add tracks and videos with titles and descriptions*3. Export or import to .m3u, .m3u8, .pls and .xspf!
- Subtitles are now rendered natively in WinUI with far more customisation options
- Support for secondary subtitles to use two languages at once, if needed.
- Preliminary search support. (The UI and functionality for this is very early, so please give as much feedback as you possibly can!)
- Song streaming. With yt-dlp, add a link from your favourite music streaming service (links from Apple Music, YT Music and Spotify only currently supported right now) and listen!


#### Included now and in previous releases
- Support for a range of file types with our custom build of libmpv. Play videos, music, audiobooks, streams with ease.
- Built in visualiser features and support for VLC (.milk) and WinAmp Classic (.avs) visualisers.
- Playlist support in .m3u, .m3u8, .pls and .xspf. Import and export
- Edit metadata for songs, albums, artists, videos including created and modified dates with Rise Metadata Manager built in*1
- Convert media to other file types with lossy or lossless compression.


### Coming soon
- Proper music streaming service support
- Recommendations
- Better support for video streaming
- Album, playlist and artist properties panels
- OpenSubtitles API
- And more! :3

## Downloads

[Download latest release for Windows (x64, x86, ARM64)](https://github.com/raynedotstudio/rise-media-player/releases/latest)

> [!NOTE]
> While Rise Media Player is in a stable beta release, features are subject to change and bugs may occur. 
> Components, other apps within the Rise Media suite, .risepack and .rmpx extensions are in very early versions and will contain bugs and may cause crashes.

## Rise Media Repositories

### Apps
#### Available now
- [Rise Player - rise-player-windows (current repo)](https://github.com/raynedotstudio/rise-playwr-windows)

### Extensions
Extensions are included as part of this new monorepo, and are included with the app by default. If you'd like to install extensions at a later date, you can install them from your releases page.

Currently, we have Lyrics, Rise Metadata Manager, Github (for submitting feedback) and Visualisers.

### Contributing

If you'd like to contribute, feel free to submit a pull request. We have a [contributing document](/docs/contributing.md) that might help you out. If you'd like to work on extensions (API still early!) check out our [extensions document](/docs/extensions.md)

Again, feel free to submit issues or get in touch via Github Issues our Discord (coming soon).

## Credits

### MPV Media Player and libmpv
[libmpv](https://github.com/mpv-player/mpv) is used for the base of Rise Media Player, and helps provide all our support for as many codecs and file extensions as possible. 
### yt-dlp
[yt-dlp](https://github.com/yt-dlp/yt-dlp) is used for streaming features when needed. 


### LRCLIB - Open source LRC library*
[lrclib](https://github.com/tranxuanthang/lrclib) acts as a secondary option for pulling LRC files using our lyrics extension.
[unison - betterlyrics](https://github.com/better-lyrics/unison) acts as the first choice for live tracked lyrics.


*1 - Rise Metadata Manager is a bundled in extension with Rise Player, though this functionality can be uninstalled if not needed, and reinstalled later.

*2 - Apple Music and YouTube are currently the only supported services for this features. Other services coming soon.

*3 - Descriptions for playlists will only be kept on export when using the .xspf format, as other supported formats do not offer this feature.
