<p align="center"><img src="docs/logo.png" width="96" alt="Sweepora logo"></p>
<h1 align="center">Sweepora</h1>
<p align="center">A free PC cleaner for Windows. It shows what fills your drives and lets you clear it safely.</p>
<p align="center"><a href="../../releases/latest"><b>Download the latest version</b></a></p>

![Health check](docs/health-check.png)

## What it does

- **Clean junk:** temp files, browser caches, Windows Update leftovers and crash files, on every drive
- **Projects:** caches of Unity, Unreal, Godot, Android, Flutter, Node.js, .NET and Rust projects, with the date you last worked on each one
- **Free up space:** what kinds of files fill a drive, and the size of every folder
- **Large files, downloads and duplicates:** find them, move them to another drive, or send them to the Recycle Bin
- **Apps:** uninstall together with leftover folders and registry entries, also when an app's own uninstaller is broken
- **Startup:** see what starts with the PC and turn off what you do not need
- **App updates, memory and temperature** in one place
- **Tools:** start and shutdown times, restore point, Windows repair, drive check

| Light | Dark |
|---|---|
| ![Projects, light](docs/projects.png) | ![Settings, dark](docs/settings-dark.png) |

## Made to be careful

- Nothing is removed until you choose it and confirm.
- **View files** lists exactly what will be deleted.
- **Never touch these folders:** folders you add in Settings are left alone on every page.
- The Windows folder, Program Files and your main personal folders are always refused.
- Large files, downloads and duplicates go to the Recycle Bin. **Clean junk deletes permanently.**
- Registry entries are backed up before they are removed.

## Install

1. Download `Sweepora.exe` from [Releases](../../releases/latest). There is no installer.
2. Open it. It needs administrator rights to clean Windows folders and uninstall apps.

Windows may show **"Windows protected your PC"**, because the file is not signed with a paid certificate. If you downloaded it from this page, choose **More info**, then **Run anyway**. To be sure you have the right file, compare its SHA-256 with the one in the release notes:

```
certutil -hashfile Sweepora.exe SHA256
```

**Needs:** Windows 10 or 11, 64-bit.

## First steps

1. Open **About** and choose **Run self-check**. It tries the app on its own test files, so you know it works on your PC.
2. Open **Settings** and protect the folders that matter most to you.
3. Have a backup of important files before you use any cleaner.

## Privacy

No account, no ads, no tracking. Sweepora sends nothing about you or your files. Going online is left to Windows' own tools: App updates uses `winget`, and Windows repair may download files from Microsoft.

## Build it yourself

Double-click `build.bat`. It uses the C# compiler that comes with Windows, so nothing has to be installed.

- `src`: the app (C#, Windows Forms, .NET Framework 4.5 or later)
- `tests/CheckOnWindows.cs`: runs the self-check on Windows. GitHub does this on every change
- `tests/Tests.cs`: the full tests, made for Mono on Linux

## Help and problems

Press F1 in the app, open an [issue](../../issues), or write to support@getsolveit.com. Add the text from **About > Copy details**.

## License

[GPL-3.0](LICENSE). Copyright (C) 2026 GetSolveit. You may use, share and change it. If you share a changed version, share its source code under the same license. It comes without warranty.
