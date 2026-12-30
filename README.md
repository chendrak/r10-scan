# R10 Scan

[![Build](https://github.com/chendrak/r10-scan/actions/workflows/build.yml/badge.svg)](https://github.com/chendrak/r10-scan/actions/workflows/build.yml)

A scan app for the Canon imageFORMULA R10, for Mac and Windows. It works without Canon's own app.

![The R10 Scan window with three scanned pages](docs/window.png)

*The pages in this picture are made up.*

> **Written by AI.** This app was entirely written by Claude, Anthropic's AI model, with human input. A person
> decided what it should do, tried it with a real scanner, and said what to change.

## Why this exists

The R10 is a good little scanner. The app that comes with it was the problem.

On the Mac this was written on, Canon's CaptureOnTouch Lite often hung and scanned nothing. The scanner
itself was fine. We looked into why, and found this:

- The R10 has no normal scanner connection. It shows up as a small USB drive. Two files on that drive
  work as mailboxes: commands go into one, answers come out of the other.
- The scanner's name sits in the same spot where commands are written. If Canon's app crashes, an old
  command stays there and the name is gone.
- From then on Canon's app looks for the name, does not find it, and says "Device not found". That lasts
  until the scanner is plugged in again.

Once it was clear how the mailboxes work, a new app made more sense than working around the old one.
These are the ideas behind it:

- **It should recover by itself.** R10 Scan finds the scanner by its settings file, not by the name that
  can get lost. When it is done, it puts the name back, so Canon's app works too.
- **Your pages stay with you.** Text is read on your own computer. Nothing is sent anywhere.
- **One app for Mac and Windows.** Both are built from the same C# code, so a fix for one is a fix for both.
- **It should run natively on new Macs.** The Canon app we looked at is made for Intel Macs.
- **Scanning should be testable without paper.** The app can record a scan and play it back. Tests use a
  pretend scanner.

## What it does

- Scans both sides at once and leaves out blank sides
- Straightens and crops pages, and turns them upright
- Makes gray-looking paper white, and can hide ink that shines through from the back
- Color, gray, or black and white
- 100, 150, 200, 300, 400 or 600 dpi
- Saves PDF, JPEG, PNG or TIFF
- Makes PDFs you can search
- Lets you turn, crop, move and delete pages before you save
- Keeps your favorite settings as shortcuts
- Comes with a command, `r10scan`, for scripts

## Does it work for me?

| | State |
|---|---|
| Mac with Apple chip, macOS 14 or newer | **Works.** Used with a real scanner and real paper. 300 dpi is the most tried. |
| Mac with Intel chip | No download. |
| Windows, 64-bit | **Not tried with a real scanner yet.** Every build runs the tests on Windows and starts the app there. |

If you try it on Windows, please [open an issue](https://github.com/chendrak/r10-scan/issues) and say how it went.

Only the R10 is supported. Other Canon scanners are not.

## Install

Get the download from the [Releases page](https://github.com/chendrak/r10-scan/releases). If there is
none yet, open the newest green run on the [Actions page](https://github.com/chendrak/r10-scan/actions)
and take it from the bottom of that page. You have to be signed in to GitHub for that.

You don't need to install anything else. Quit Canon's CaptureOnTouch before you scan: only one program can
talk to the scanner at a time.

### Mac

1. Unpack `R10-Scan-Mac.zip` and move `R10 Scan.app` to your Applications folder.
2. Open it. macOS will stop it, because the app is not registered with Apple.
3. Open System Settings, then Privacy & Security. Scroll down and click **Open Anyway**.
4. macOS asks if the app may use a removable drive. Say yes. That drive is the scanner.

### Windows

1. Unpack `R10-Scan-Windows.zip`.
2. Start `R10 Scan.exe`.
3. Windows may show a blue warning, because the app is not signed. Click **More info**, then **Run anyway**.

## Use it

1. Plug in the scanner, open its lid and put paper in.
2. Click **Scan**.
3. Look through the pages and fix what you want.
4. Click **Save**.

### The command

It sits next to the app. Mac:

```bash
"/Applications/R10 Scan.app/Contents/MacOS/r10scan" --status
```

Windows (PowerShell, in the unpacked folder):

```powershell
.\r10scan.exe --status
```

More examples. They are the same on both, once you put the path from above in front:

```text
r10scan                               scan everything to the desktop
r10scan --dpi 600 --gray photo.pdf    sharp and gray, into photo.pdf
r10scan --front --format png scans    front sides only, as PNG, into the folder "scans"
r10scan --help                        all options
```

## If something goes wrong

| What you see | What to do |
|---|---|
| The scanner is not found | Close the lid, open it again, and wait a few seconds. If that does not help, plug it in again. |
| It is still not found on a Mac | In System Settings, Privacy & Security, Files & Folders, allow R10 Scan to use removable volumes. |
| Another program is using the scanner | Quit CaptureOnTouch. |

## Work on it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

| | Mac | Windows |
|---|---|---|
| Start the app | `dotnet run --project src/R10.App` | `dotnet run --project src\R10.App` |
| Test the scanning | `dotnet run --project tests/R10.Tests` | `dotnet run --project tests\R10.Tests` |
| Test the window | `dotnet run --project tests/R10.App.Tests` | `dotnet run --project tests\R10.App.Tests` |
| Build the download | `./package.sh mac` | `./package.sh windows` (in Git Bash) |

On a Mac, `./package.sh` builds both downloads. They land in `dist`.

GitHub runs the tests and builds both downloads for every change. Pushing a tag such as `v1.0.0` also puts
them on the Releases page.

### Without paper

`r10scan --record scan.r10` writes down everything the scanner sends. `r10scan --replay scan.r10 out.pdf`
plays it back. That way the pictures can be improved without scanning again.

**A recording holds your real pages. Don't share one unless you are fine with that.** Git ignores `.r10` files.

You can also take pictures of the window without opening it. They show made-up pages.

Mac:

```bash
mkdir -p shots && R10_SHOTS=$PWD/shots dotnet run --project tests/R10.App.Tests
```

Windows (PowerShell):

```powershell
mkdir -Force shots; $env:R10_SHOTS="$PWD\shots"; dotnet run --project tests\R10.App.Tests
```

### Where things are

| Folder | What it does |
|---|---|
| `src/R10.Core/Device` | Talks to the scanner. `FileMailbox.cs` explains the mailboxes. |
| `src/R10.Core/Imaging` | Evens out the light, straightens, crops, changes colors. |
| `src/R10.Core/Text` | Reads text. |
| `src/R10.Core/Output` | Writes PDF, JPEG, PNG and TIFF. |
| `src/R10.App` | The window, made with Avalonia. `MainModel.cs` holds what it can do, `Theme.axaml` how it looks. |
| `src/R10.Cli` | The `r10scan` command. |

The sensor only reads at 300 or 600 dpi. The other sizes are made from those.

## License

[MIT](LICENSE). It also uses the work of others, listed in [licenses](licenses/README.md).

This project is not made, checked or supported by Canon. Canon and imageFORMULA are trademarks of their
owners. How the scanner talks was worked out by studying it. No Canon code or files are in here. Use it at
your own risk.
