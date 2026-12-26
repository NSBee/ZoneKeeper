<h1 align="center">ZoneKeeper for Windows</h1>

<p align="center"><b>Set your zones once. Your apps stay put.</b></p>

<p align="center"><picture><source media="(max-width: 767px), (pointer: coarse)" srcset="page/opening-phone.avif"><img src="page/opening.avif" width="100%" alt="Windows all over the place? Golden lines divide the screen into four zones, each window glides into its own zone, and the zones become the ZoneKeeper icon."></picture></p>

Draw your zones once and give each one an app. Your apps move in and stay there. And when you sign in, they open in their places by themselves.

ZoneKeeper is **free and open source**, small (one file, under 300 KB) and needs no administrator rights.

## Install

Open **PowerShell** from the Start menu, paste this line and press Enter:

```powershell
irm https://github.com/NSBee/ZoneKeeper/releases/latest/download/install.ps1 | iex
```

It downloads the latest version, checks that the file is the published one, and starts ZoneKeeper. A short welcome then helps you set up your first zones.

<details>
<summary>Prefer a normal download?</summary>
<br>

Get **ZoneKeeper.exe** or **ZoneKeeper.zip** from the [latest release](https://github.com/NSBee/ZoneKeeper/releases/latest) and open it.

Windows may say that it doesn't know the app yet, because ZoneKeeper is new and isn't signed with a paid certificate. If you downloaded it from this page, choose **More info**, then **Run anyway**. Please don't install copies from other websites.

</details>

## Set up your zones

<picture><source media="(max-width: 767px), (pointer: coarse)" srcset="page/zones-phone.avif"><img src="page/zones.avif" width="100%" alt="A screen is split into zones, a line between them is dragged, each zone gets an app from a list, and after Save the apps fill their zones."></picture>

Split your screen the way you like, drag the lines, and pick an app for each zone. Click **Save**, and your apps move in. Every monitor has its own zones.

## Moved a window? Put it back

<picture><source media="(max-width: 767px), (pointer: coarse)" srcset="page/drag-phone.avif"><img src="page/drag.avif" width="100%" alt="A chat window is dragged out of its zone. With Shift held, it is dragged back: the zone lights up, and the window snaps in. Then two windows are out of place, and Alt and K bring both back at once."></picture>

Press **Alt + K** (or your own shortcut), and every app goes back to its zone. Or hold **Shift** while you drag a window: the zone under your mouse lights up, and the window snaps into it. That works with any window and any zone.

## Work now, game night later

<picture><source media="(max-width: 767px), (pointer: coarse)" srcset="page/workspaces-phone.avif"><img src="page/workspaces.avif" width="100%" alt="The workspace Game night is chosen in the menu. The work apps are minimized, and a game library, a chat and a music player take their zones. Ctrl, Alt and 1 bring the work apps back."></picture>

Make a workspace for each part of your day, each with its own zones and apps. Switch from the menu or with a shortcut. The apps you leave are only minimized, never closed.

## Sign in, and everything is there

<picture><source media="(max-width: 767px), (pointer: coarse)" srcset="page/signin-phone.avif"><img src="page/signin.avif" width="100%" alt="After signing in, the apps open one after another, each in its own zone."></picture>

ZoneKeeper starts with Windows and opens your apps one by one, each in its zone. You can switch this off at any time.

## Make it yours

<picture><source media="(max-width: 767px), (pointer: coarse)" srcset="page/effects-phone.avif"><img src="page/effects.avif" width="100%" alt="A window snaps into its corner five times, each time with another effect: edge light, ripple, corner glow, glint and lock in."></picture>

Choose from five snap effects and set their color, brightness and reach, or turn them off.

There's more in the settings: a light and dark theme, the gap between your windows, your own shortcuts, and whether ZoneKeeper starts with Windows and opens your apps for you.

## Good to know

- **Windows 11.** That's what ZoneKeeper is made for and tested on. It may run on Windows 10, but I haven't tested that.
- **Private.** No account, no ads, and nothing about you is collected. ZoneKeeper only goes online when you click the version number to look for an update, and then only to GitHub.
- **PowerToys FancyZones** also reacts to Shift + drag. While it's running, ZoneKeeper leaves that to FancyZones, so switch it off if you want to use ZoneKeeper's.
- **Apps that run as administrator** can't be moved, because Windows doesn't allow it.
- **A warning from Windows?** If you download the file yourself, Windows may say "Windows protected your PC". That's because ZoneKeeper is new and isn't signed with a paid certificate. If you got it from this page, click **More info**, then **Run anyway**, and the installation continues.
- **Removing it** works like with any other app: Windows Settings > Apps > Installed apps.

## Questions and ideas

Something doesn't work, or you have an idea? [Open an issue](https://github.com/NSBee/ZoneKeeper/issues). ZoneKeeper is my first app, so every bit of feedback helps.

## License

ZoneKeeper is free and open source under the [MIT license](LICENSE). You can use it at home and at work, read the code, change it and share it, as long as the copyright notice stays in.

<sub>The apps in the animations are made up. Lucky the cat is real. ZoneKeeper isn't connected to Microsoft or any other company.</sub>
