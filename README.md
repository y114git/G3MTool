<!-- markdownlint-disable MD013 MD033 MD041 -->

<p align="center">
  <img src="G3MToolGUI/Assets/images/G3MTool_logo.png" alt="G3MTool logo" width="650">
</p>

<p align="center">
  <img src="https://img.shields.io/badge/CLI-1.4.0-3F8F3F?style=for-the-badge" alt="G3MTool CLI 1.4.0">
  <img src="https://img.shields.io/badge/GUI-1.1.0-3F8F3F?style=for-the-badge" alt="G3MTool GUI 1.1.0">
  <img src="https://img.shields.io/badge/.NET-10.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 10">
  <img src="https://img.shields.io/badge/Avalonia-12-8B44AC?style=for-the-badge" alt="Avalonia 12">
  <a href="https://github.com/y114git/G3MTool/releases"><img src="https://img.shields.io/github/downloads/y114git/G3MTool/total?style=for-the-badge" alt="Total downloads"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/y114git/G3MTool?style=for-the-badge" alt="License"></a>
  <img src="https://img.shields.io/badge/Desktop-Windows%20%7C%20macOS%20%7C%20Linux-4B5563?style=for-the-badge" alt="Desktop platforms">
  <img src="https://img.shields.io/badge/Mobile-Android%208%2B-4B5563?style=for-the-badge" alt="Android 8 and newer">
</p>

<h1 align="center">G3MTool</h1>
<p align="center">
  Cross-platform CLI and GUI tool for patching, merging, and inspecting GameMaker data files (.g3mpatch and .xdelta).
</p>

<p align="center">
  <a href="https://github.com/y114git/G3MTool/releases/latest">Download</a>
  ·
  <a href="https://g3m.gitbook.io/g3m-wiki/g3mtool">Wiki</a>
  ·
  <a href="https://github.com/y114git/G3MTool/issues">Issues</a>
  ·
  <a href="G3MToolCLI/CHANGELOG.md">CLI changelog</a>
  ·
  <a href="G3MToolGUI/CHANGELOG.md">GUI changelog</a>
  ·
  <a href="https://discord.gg/2MFdvFfD9a">Discord</a>
  ·
  <a href="https://t.me/y_hometg">Telegram</a>
</p>

<p align="center">
  <a href="https://g3m.gitbook.io/g3m-wiki/g3mtool/comparison">What is the difference between G3MTool, Delta Patcher, and UndertaleModCli?</a>
</p>

G3MTool provides command-line and graphical front ends for G3MLib. Both work with GameMaker data files and support `.g3mpatch` and XDelta workflows. It is the patching and merging engine used by G3M, Deltamod, and Simple FB3 Manager.

- **G3MTool CLI** is the command-line interface for automation, scripts, and interactive terminal use.
- **G3MTool GUI** is the cross-platform graphical interface for patching, merging, comparison, inspection, batch work, scripts, and external programs.

Choose a release for your application, operating system and processor. Desktop ZIPs contain the self-contained executable or the macOS GUI app bundle and license notices. On Android, the GUI comes as an APK and the CLI comes as a ZIP with its runtime files.

Supported data-file extensions are `.win`, `.ios`, `.droid`, and `.unx`.

## Android

64-bit phones and tablets with Android 8 or newer run both applications. Take the `Android-arm64` file on a phone or tablet, or `Android-x64` on a device or emulator with an Intel or AMD processor.

- **GUI:** open `G3MTool-GUI-Android-arm64-<version>.apk` on the device and allow installing from that source. The first start asks for access to all files, so the app can read and write your data files and patches.
- **CLI:** install [Termux](https://github.com/termux/termux-app), run `termux-setup-storage` and unpack the zip in the Termux home folder:

```bash
unzip ~/storage/downloads/G3MTool-CLI-Android-arm64-1.4.0.zip -d ~/g3mtool
~/g3mtool/G3MTool/G3MTool --version
```

Xdelta patches run without the xdelta program there, so patches with FGK compression are refused and `execute xdelta` needs `--xdelta-path`.

## A Closer Look

<details open>
<summary><strong>Show or hide the screenshots</strong></summary>

<p align="center">
  <img src="screenshots/merge-patches.png" alt="Merging three patches in the G3MTool GUI" width="900">
  <br>
  <em>Merging three patches in priority order, with live progress and a colour-coded activity log.</em>
</p>

</details>

## GUI

G3MTool GUI exposes G3MLib-based patch, merge, comparison, inspection, validation, batch, XDelta, script, and external-program workflows without command-line arguments. It shows live progress and selectable, colour-coded activity logs.

Open `G3MToolGUI.exe` on Windows, `G3MToolGUI` on Linux or `G3MToolGUI.app` on macOS.

Open **Updates** under the version number to check GitHub or change the settings. The GUI checks at startup by default. You can include prereleases, install an update, leave it for later or skip that version. A manual check shows skipped versions too. After the download passes its SHA-256 check, the GUI restarts on a computer or opens the Android installer on a phone.

## CLI - Commands

```bash
G3MTool [command] [options]
```

CLI release archives contain `G3MTool.exe` on Windows and `G3MTool` on Linux and macOS.

When no arguments are provided, G3MTool CLI starts an interactive prompt. Output paths are optional for most commands; when omitted, files are written next to the executable or to the command-specific default directory.

Global options:

| Option | Meaning |
| --- | --- |
| `-v`, `--verbose` | Print verbose command output |
| `-l`, `--log <path>` | Write a log file. Use `--log default` for `logs/{command}_{timestamp}.log` next to the executable |
| `--json` | Machine-readable JSON output for `patch`, `diff`, `xpatch`, `execute`, `info`, and `update` |
| `--xdelta-path <path>` | Use this xdelta executable instead of the bundled one |
| `--key <file>`, `--key-alias <name>`, `--key-password <password>` | Choose the key used when writing an APK |
| `--version`, `-V` | Print the application version |

### Archives and APKs

DATA, patch and script paths can lead into an archive, for example `game.apk/assets/game.droid`, `mods/pack.zip/folder/data.win` or `outer.zip/inner.apk/assets/game.droid`. Supported input formats are ZIP, APK, APKM, XAPK, APKS, JAR, 7z, RAR, TAR, TAR.GZ, TAR.BZ2, TAR.XZ and GZ. A DATA path that stops at the archive selects its sole matching DATA file. See [Archives and APKs](https://g3m.gitbook.io/g3m-wiki/g3mtool/commands#archives-and-apks) for exceptions and output paths.

A password goes after the archive name, `pack.zip(password)/data.win`, and ends at the first `)` followed by a separator or the end of the path. Without it, the terminal asks. A path that exists on disk as written is used as it is.

An output path inside a ZIP, JAR, APK, APKM, XAPK, APKS, 7z, TAR, TAR.GZ or TAR.BZ2 adds or replaces that file. A merge with no output named saves its patch beside the archive. Encrypted archives and other formats are not written. A changed APK is signed with `--key <file>` (`--key-alias`, password from `G3MTOOL_KEY_PASSWORD` or the prompt, a separate password of the key itself from `G3MTOOL_KEY_ENTRY_PASSWORD` or the prompt) or else with a local key, so an installed app signed with another key must be uninstalled first.

The GUI takes the same paths. It asks for a missing password and for the file to open in a window, has the signing key under **Advanced**, and accepts dropped files.

## update

```bash
G3MTool update [--check] [--prerelease] [-y|--yes] [--json]
```

Only `update` checks GitHub for a newer CLI. It asks before installing. Use `--check` to check only, `--prerelease` to include prereleases and `--yes` to install without asking. With `--json` it checks only unless you add `--yes`. The result gives the current version, the available version (or `null`) and whether it was installed.

On Windows, Linux and macOS the CLI checks the SHA-256 digest and replaces only its executable. The folder must be writable. In Termux, use `--check` and unpack the Android CLI zip yourself.

## patch

Create, apply, validate, or merge `.g3mpatch` files.

### patch create

```bash
G3MTool patch create <original> <input> [output] [--xdelta] [--xdelta-fallback] [--cache <dir>] [--xdelta-path <path>]
```

`input` can be `.g3mpatch`, `.xdelta`, `.vcdiff`, `.csx`, or a data file. G3MTool CLI materializes the input against `original` and validates the resulting data before creating the patch.

The default output is `.g3mpatch`. `--xdelta` creates `.xdelta` instead. `--xdelta-fallback` embeds an xdelta fallback inside `.g3mpatch`; it cannot be combined with `--xdelta`.

`--cache <dir>` reads and writes `.g3mcache` analysis files for real data-file inputs. The cache stores reusable metadata, resource hashes, duplicate-name counts, and order-sensitive resource names. It does not replace resource payloads and is ignored when the source file size or stored MD5 no longer matches.

### patch apply

```bash
G3MTool patch apply <data> <patch> [output] [--xdelta-fallback] [--xdelta-path <path>]
```

`patch` can be `.g3mpatch`, `.xdelta`, `.vcdiff`, `.csx`, or a data file. A `.csx` script receives `data` through `ScriptGlobals.Data`. G3MTool CLI saves and reopens the script result before using it.

For `.g3mpatch` input, the default order is normal `.g3mpatch` apply first, then the embedded xdelta copy if normal apply fails and the patch contains one. With `--xdelta-fallback`, G3MTool CLI tries the embedded xdelta copy first; if that fails, it continues with normal `.g3mpatch` apply.

### patch validate

```bash
G3MTool patch validate <patch> [--data <data-file>]
```

Validates the `.g3mpatch` file and manifest. With `--data`, also checks compatibility information against a data file when available.
`--cache <dir>` can reuse cached data-file identity when checking `--data`.

### patch merge

```bash
G3MTool patch merge <original> <patch1> <patch2> [patch3...] [options]
```

Merges two or more inputs using `original` as context. Input order is low to high priority. Every input is derived independently from the same original before resource merge.

Options:

| Option | Meaning |
| --- | --- |
| `-a`, `--apply <path>` | Write the merged data file |
| `-o`, `--out <path>` | Also keep the merged `.g3mpatch` |
| `--code` | Enable 3-way merge for GML code files |
| `--properties` | Enable deep merge for JSON property files |
| `--sequential` | Use the low-memory merge pipeline (cannot be combined with `--code` or `--properties`) |
| `-r`, `--report <path>` | Write a Markdown merge report |
| `--cache <dir>` | Reuse `.g3mcache` analysis files while converting data-file or `.xdelta` inputs |

Without `--apply`, G3MTool CLI writes a merged `.g3mpatch`. Use `--out` to choose its path and `--apply` to write the merged data file.

When it finishes, the command prints the output path, the number of merged patches, and the conflict and auto-merged counts. `--json` reports the same data.

### patch batch

Batch commands run multiple independent patch jobs against the same original data file. They hash inputs before work starts, skip repeated identical jobs, and copy the already-produced output under the next generated name.

```bash
G3MTool patch batch apply <original> <patches...> --out-dir <dir> [--cache <dir>] [--continue-on-error] [--xdelta-fallback]
G3MTool patch batch create <original> <modified...> --out-dir <dir> [--xdelta] [--cache <dir>] [--continue-on-error] [--xdelta-fallback]
G3MTool patch batch merge <original> <sets...> [--apply <data-dir>] [--out <patch-dir>] [--cache <dir>] [--continue-on-error] [--code] [--properties] [--report]
```

`batch apply` applies each supported input independently to the original data file. `batch create` creates one `.g3mpatch` per input, or one `.xdelta` per input with `--xdelta`. `batch merge` runs independent mixed-format merge jobs; each set is a quoted comma-separated list in low-to-high priority order:

Batch jobs run sequentially in the CLI process. Patch normalization and resource analysis may use bounded parallelism inside G3MLib; merge priority and data mutations remain ordered.

```bash
G3MTool patch batch merge game.win "base_patch.xdelta,ui_patch.g3mpatch" "mod_a.win,mod_b.xdelta,mod_c.g3mpatch" --apply data --out patches
```

Batch merge writes patched data outputs using the original file extension. By default those files go to the current directory; use `--apply <data-dir>` to choose the data output folder. Add `--out <patch-dir>` when you also want to keep each merged `.g3mpatch`. Use `--code`, `--properties`, and `--report` to apply those merge options to every set.

## diff

```bash
G3MTool diff <file1> <file2> [output-dir] [--full] [--cache <dir>]
```

Compares data files and/or `.g3mpatch` files and writes a Markdown report.

Default mode reports resource-level changes, changed text-file counts, resource counts, asset-order/index differences, sprite frame differences, and selected reference checks without unified text/code/JSON hunks. `--full` includes the exact text/code/JSON diffs for changed files and deeper TPI/reference/asset-order detail; it is slower and can produce much larger reports.

For data-vs-data reports, `--cache <dir>` can skip repeated resource hash analysis when matching `.g3mcache` files already exist.

With global `--json`, `diff` writes a single JSON object to stdout with output path, mode, total difference counts, per-resource-type counts, text-diff count, and warnings. The Markdown report is still written to disk.

## info

```bash
G3MTool info <target> [-v] [--json] [--cache <dir>]
```

Shows metadata for a data file or `.g3mpatch`.

Without `-v`, data-file output includes resource counts, GeneralInfo, and short breakdowns. With `-v`, it prints detailed per-resource listings. For `.g3mpatch`, verbose output includes resource counts by type from the manifest.
For data files, `--cache <dir>` stores and reuses the standard non-verbose info snapshot. Verbose mode still reads the data file because it prints full resource listings.

## xpatch

```bash
G3MTool xpatch create <original> <modified> [output]
G3MTool xpatch apply <original> <patch> [output]
```

Creates or applies binary xdelta patches. This is separate from `.g3mpatch`. With `--json`, each command writes one JSON object to stdout, errors included.
Pass `--xdelta-path <path>` to use a specific xdelta executable instead of the bundled one. This is useful on systems where the bundled binary is blocked or incompatible.

## execute

```bash
G3MTool execute <target> [args]
G3MTool execute <script.csx> [args] --data <data-file> --output <file>
G3MTool execute <script.csx> --data <data-file> --output <folder>/
G3MTool execute <script.csx> --data <data-file> --input <directory> [--timeout <seconds>]
G3MTool execute xdelta -- <args>
```

Runs an external program, a `.csx` script, or xdelta. For `.csx` scripts, `--data` loads a data file and `--input` passes an input directory as the first script argument. `--timeout <seconds>` stops a script that runs too long, and Ctrl+C cancels it.

`--data`, `--output`, `--input` and `--timeout` apply to scripts only; other targets reject them. With `--data` and no file path the command prints a one-line note that the data file was not saved. `--json` reports scripts, programs, and xdelta as one JSON object (a program's output is collected into it).

`--output` decides where results go:

| `--output` | Script exports (`OutputDir`) | Data file |
| --- | --- | --- |
| a folder: an existing one, a path ending with `/` or `\`, or a path without an extension | that folder, created when missing | not written |
| any other path | the folder of that path | written to that path |
| omitted | the current folder | not written |

Put `--` before external-program or xdelta arguments so their options are passed through unchanged. When the `target` is `xdelta`, place `--xdelta-path <path>` before the separator to use a specific xdelta executable.

Bundled scripts are in `G3MToolCLI/Assets/scripts`.

GUI scripts can ask questions, request text, and open file or folder pickers. Cancelled dialogs return no selection. Script work runs outside the UI thread. Cancel stops a running script, xdelta call, or external program, and closing the main window cancels the running operation first.

## Build

```bash
dotnet publish G3MToolCLI -c Release -r <runtime>
dotnet publish G3MToolGUI -c Release -r <runtime>
```

Common runtimes: `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`, and `linux-bionic-arm64` or `linux-bionic-x64` for the CLI in Termux. The Android app needs the Android workload (`dotnet workload install android`):

```bash
dotnet build G3MToolGUI.Android -c Release -p:RuntimeIdentifier=android-arm64
```

The `Build and Release G3MTool` workflow is manual. It can build CLI, GUI, or both; publishing is optional. When publishing, its tag defaults to the current UTC date in `YYYY.MM.DD` form, unless a custom tag is supplied.

## Notes

`.g3mpatch` is G3MLib's resource-aware patch format, used by both G3MTool applications. It stores resource changes so patches can be inspected, applied to compatible data files, and merged. It does not guarantee byte-identical output for every data file. For exact binary fallback behavior, create patches with `--xdelta-fallback`; this increases patch size and depends on the input data matching the xdelta requirements.

## Legal

- [`LICENSE`](LICENSE)
- [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)
- [`SECURITY.md`](SECURITY.md)
