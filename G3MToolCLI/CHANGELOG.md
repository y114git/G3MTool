# Changelog

## [1.4.0] - 2026-12-31

### Added

- `update` checks GitHub for a newer CLI and installs it on Windows, Linux and macOS. Use `--check` to check only, `--prerelease` to include prereleases or `--yes` to install without asking.
- Paths can lead into archives and APKs, for example `game.apk/assets/game.droid` or `mods/pack.7z(password)/data.win`. Output paths inside a `.zip` or `.apk` change that file, and an APK is signed again, with your RSA or EC key (`--key`) or a local one.
- G3MTool runs on Android in Termux, with a zip for ARM (`Android-arm64`) and one for Intel processors (`Android-x64`). Patches, merges, compares, scripts and xdelta patches work as on a computer. Xdelta patches that use FGK compression are refused there, and `execute xdelta` needs `--xdelta-path`.

### Changed

- Updated to G3MLib 1.2.1: a compare or patch no longer lists every sprite and sound as changed when the files next to a data file are missing, copied scripts and objects work in the game, and calls to a script reach a function that a mod adds to it later.
- `ImportRooms.csx` and `ExportRooms.csx` keep the effects of room layers and filters.

### Fixed

- Patches that add creation code to rooms or instances could fail to apply.
- A bundled script that fails says why without `--verbose`.
- `ImportSprites.csx` keeps the size and margins of frames and imports them in the same order on every system.
- Xdelta patches work with file names and folders in any language and with long paths on Windows.

## [1.3.10] - 2026-12-11

### Changed

- Updated to G3MLib 1.1.10: mods converted from xdelta keep their sounds in audio group files, merging many mods keeps the audio, events and code of every mod, and a file that is not a data file (a ZIP, a patch, an xdelta file, a program) is named in plain words with the file to pick instead.
- UndertaleModTool scripts can load helper files with `#load`, use Newtonsoft.Json and run other scripts from their Scripts folder.

### Fixed

- Output redirected to a file or another program is written as UTF-8, so names with non-English letters arrive intact.
- A message, warning or error no longer lands on the same line as the progress percentage.
- `patch validate` on an xdelta file says plainly that it takes a `.g3mpatch`.
- `diff` reports written in the same second get a number instead of overwriting each other.
- A script that keeps asking for input stops at Ctrl+C or at its `--timeout`.
- `patch batch apply` applies a `.zip` patch like a `.g3mpatch` instead of copying it as a data file.

## [1.3.9] - 2026-12-04

### Changed

- Updated to G3MLib 1.1.9: an open data file holds less memory, reading is faster, and patches that delete resources still used by other deleted resources apply.

## [1.3.8] - 2026-11-28

### Changed

- Updated to G3MLib 1.1.8.

## [1.3.7] - 2026-11-25

### Changed

- Updated to G3MLib 1.1.7.

### Fixed

- Merging patches keeps another patch's edit when one patch deletes an object, and sounds in external audio groups keep their audio number.

## [1.3.6] - 2026-11-25

### Changed

- Updated to G3MLib 1.1.6.

### Fixed

- `diff` no longer lists hundreds of untouched sprites and textures as changed, and a repacked texture atlas or moved audio slot is not a change. Merging patches one after another keeps the audio of every new sound.

## [1.3.5] - 2026-11-20

### Changed

- Updated to G3MLib 1.1.5.
- `info -v` no longer builds the cache snapshot that it does not use.

### Fixed

- An error that no command handles, for example a missing original file in `patch batch`, prints `Error: <message>` and exits with 1 (a JSON error with `--json`). It used to print a stack trace.
- `info --json` on a `.g3mpatch` or `.zip` without a readable manifest prints a JSON error and exits with 1. It used to print text.
- Ctrl+C during `info` ends with `Cancelled.` and exit code 130 instead of an error message.
- Ctrl+C during `patch apply` and `patch batch apply` with an xdelta or script input no longer replaces the output file once the input was converted.
- `patch create --xdelta` prints `Patch created successfully` instead of `Patch applied successfully`.
- The interactive prompt keeps an empty quoted argument (`""`).

## [1.3.4] - 2026-11-19

### Added

- `execute --timeout <seconds>` stops a script that runs too long. Ctrl+C now also stops a running script and a program started with `execute`.
- `patch merge` prints the output path, the number of merged patches, and the conflict and auto-merged counts.
- `info -v` names the chunk that decided the LTS branch.
- `execute --json` reports scripts and programs too. `--data`, `--output`, `--input` and `--timeout` are rejected for programs and xdelta. With `--data` and no file path, a note says the data file was not saved.

### Changed

- Updated to G3MLib 1.1.4: data files, patches and project files are written through a temporary file, so a failed write keeps the old file.
- Scripts run through the G3MLib script runner. A script that uses `#load` sees edits to the loaded files on the next run.
- `execute` with a folder as `--output` (an existing one, or a path ending with a separator) writes the script's exports there and creates it when missing; it no longer writes the data file. With a file path the data file is saved there as before. Without `--output` the exports go to the current folder and no data file is written, where it used to be copied next to the executable. A path that does not exist and has no extension counts as a folder.
- The CLI uses the invariant culture for numbers in its output.

### Fixed

- The bundled xdelta is extracted only for commands that can run it. `--help`, `--version` and `info` no longer extract it, and a build without a bundled xdelta for the platform reports it clearly instead of failing.
- `xpatch create`, `xpatch apply` and `execute xdelta` honour `--json` and report errors as JSON.
- Ctrl+C stops xdelta (the process and its children are killed, a half-written output is removed); xdelta runs end after 5 minutes.
- `--xdelta-path` and the extracted xdelta no longer carry over to the next command in interactive mode.
- A temporary folder that cannot be deleted no longer fails a finished `patch apply`.
- The nested script path error says "script directory" instead of "mod directory".

## [1.3.3] - 2026-11-15

### Changed

- Updated to G3MLib 1.1.3: patches that each add global scripts, tags, feature flags or rooms keep all of them when merged with `--properties`, and patching and merging write data files faster.
- Updated System.CommandLine to 3.0.0 and Roslyn scripting to 5.12.0.
- The G3MLib package version is set in one place (`G3MLibVersion` in `Directory.Build.props`). `-p:G3MLibProject=<path to G3MLib.csproj>` builds the CLI and the GUI against a local G3MLib checkout.

## [1.3.2] - 2026-11-04

### Changed

- Updated to G3MLib 1.1.2.

### Fixed

- Ctrl+C also cancels patch create, patch validate, and info. A second Ctrl+C ends the program at once.
- Batch create stops on Ctrl+C and exits with 130 instead of reporting failed items.
- A temporary folder that cannot be deleted no longer fails a finished command.
- Batch runs treat paths that differ only by case as different files on Linux and macOS.

## [1.3.1] - 2026-11-01

### Changed

- Updated to G3MLib 1.1.0 and System.CommandLine 2.0.14.
- Ctrl+C cancels patch apply, merge, compare, and batch runs. Existing outputs stay untouched, temporary files are removed, and the exit code is 130.

## [1.3.0] - 2026-09-12

### Changed

- Moved patching, merging, diffing, cache handling, and data-file operations to G3MLib. The CLI manages batch jobs and scripts.
- Reduced self-contained single-file release size while retaining platform-specific XDelta support.
- Updated bundled scripts to the G3MLib API and routed their diagnostics through the host.
- Added validated data-file writes and preservation of previous batch outputs.
- Kept default output files beside the published executable and preserved data, patches, and reports across repeated batch merges.
- Fixed nested script execution when the main script is launched with a relative path.
