<div align="center">
    <img src="https://github.com/raynedotstudio/github-resources/blob/main/branding/rise/icon_player_windows.png"
        title="Rise Media Player" alt="Rise Media Player logo" width="128" />
    <h1>Rise Media Player</h1>
    <p>
        <b>Bring your media to a whole new level. Beta 2 out now.</b>
        <br/>
        <br/>
        <a href="https://get.microsoft.com/installer/download/9NXL1CPCH64H?referrer=appbadge" target="_self" >
    <picture>
      <source media="(prefers-color-scheme: light)" srcset="https://get.microsoft.com/images/en-us%20light.svg">
      <source media="(prefers-color-scheme: dark)" srcset="https://get.microsoft.com/images/en-us%20dark.svg">
      <img src="https://get.microsoft.com/images/en-us%20dark.svg" width="200"/>
    </picture>
            </a>
        <a href="https://github.com/raynedotstudio/rise-media-player/releases/latest" target="_self" >
            <picture>
      <source media="(prefers-color-scheme: light)" srcset="https://github.com/raynedotstudio/github-resources/blob/main/general/github_light.svg">
      <source media="(prefers-color-scheme: dark)" srcset="https://github.com/raynedotstudio/github-resources/blob/main/general/github_dark.svg">
      <img src="https://github.com/raynedotstudio/github-resources/blob/main/general/github_dark.svg" width="200"/>
    </picture>
        </a>
        <div align="center">
    <img src="https://github.com/raynedotstudio/github-resources/blob/main/branding/rise/screenshot_banner.png"
        title="Rise Media Player" alt="Rise Media Player logo" width="512" />
</div>
        Part of the Rise Media suite of applications
    </p>
    <!-- <a href="https://rayne.studio/rise">
        rise @ rayne.studio
    </a> -->
</div>





> [!NOTE]
> This repo contains the core media player component of the Rise Media suite of applications. Other parts of the suite can be found under Rise Media repos.

## Downloads

[Download latest release for Windows (x64, x86, ARM64)](https://github.com/raynedotstudio/rise-media-player/releases/latest)

> [!NOTE]
> While Rise Media Player is in a stable beta release, features are subject to change and bugs may occur. 
> Components, other apps within the Rise Media suite, .risepack and .risex extensions are in very early versions and will contain bugs and may cause crashes.

## Rise Media Repositories

### Apps
#### Available now
- [Rise Media Player - risems_core (current repo)](https://github.com/raynedotstudio/rise-media-player)
- [Equaliser - risems_app_equaliser](https://github.com/raynedotstudio/risems-equaliser)

#### Coming very soon
- [Content hub - add full media organisation to RiseMP](https://github.com/raynedotstudio/risems_app_contenthub)

### Extensions (.risex)
.risex extensions are installable addons that provide additional functionality to Rise Media apps. These can include online functionality, support for legacy media types and devices and so on. These are only currently available from ourselves, but developers will soon be able to create their own .risex extensions.

These can be installed from supported apps, or imported manually from local storage.

#### Available now
Extensions are currently paused for Beta 2 while we build the new extensions API. All functionality extensions provide is built into Beta 2.

**More coming soon.**

## Credits

### MPV Media Player and libmpv
[libmpv](https://github.com/mpv-player/mpv) is used for the base of Rise Media Player, and helps provide all our support for as many codecs and file extensions as possible. 
### VLC Media Player and libvlc
[vlc](https://github.com/videolan/vlc) is vital for our Advanced Metadata Manager and conversion backend. Really important.


### LRCLIB - Open source LRC library*
[lrclib](https://github.com/tranxuanthang/lrclib) acts as a secondary option for pulling LRC files using our lyrics extension.
[unison - betterlyrics](https://github.com/better-lyrics/unison) acts as the first choice for live tracked lyrics.
