# Changelog

## [1.1.0] - 2026-12-31

### Added

- **Updates** checks GitHub for a newer GUI at startup or on request. You can include prereleases, update now, skip a version or decide later. On Android the app opens the installer.
- Paths can lead into archives and APKs, for example `game.apk/assets/game.droid` or `mods/pack.7z(password)/data.win`. A missing password and the file to open are asked in a window. Output paths inside a `.zip` or `.apk` change that file, and an APK is signed again, with your RSA or EC key or a local one. Files can be dropped on the path boxes.
- G3MTool GUI runs on Android 8 and newer as an app (`.apk`), on phones and tablets. Patches, merges, compares, batches, scripts and xdelta patches work as on a computer. **Run a program** starts only programs of the device, and xdelta patches that use FGK compression are refused.

### Changed

- Updated to G3MLib 1.2.1: a compare or patch no longer lists every sprite and sound as changed when the files next to a data file are missing, copied scripts and objects work in the game, and calls to a script reach a function that a mod adds to it later.
- The window stays responsive while an operation writes many log lines.

### Fixed

- Patches that add creation code to rooms or instances could fail to apply.
- Xdelta patches work with file names and folders in any language and with long paths on Windows.

## [1.0.10] - 2026-12-11

### Added

- An **Advanced** area with your own xdelta program, a time limit for scripts and where the detailed merge report is written.
- **Run a script** can save exports to an output folder without writing the data file.
- **Inspect a file** shows the same report as the `info` command. **Full resource listing** saves the whole listing to a text file in the temporary folder and shows its path.

### Changed

- Updated to G3MLib 1.1.10: mods converted from xdelta keep their sounds in audio group files, merging many mods keeps the audio, events and code of every mod, and a file that is not a data file (a ZIP, a patch, an xdelta file, a program) is named in plain words with the file to pick instead.
- Batches run on the same service as the CLI: identical patch jobs are reused instead of applied twice, and outputs are named like the CLI's.

### Fixed

- A cancelled batch lists the files it finished.
- A trailing comma in a merge set no longer fails the batch.
- A relative merge report path is saved next to the merged output.
- **Inspect a file** uses the cache folder for patches too.
- An xdelta program chosen for one run is not used for the next run after the field is cleared.

## [1.0.9] - 2026-12-04

### Changed

- Updated to G3MLib 1.1.9: an open data file holds less memory, reading is faster, and patches that delete resources still used by other deleted resources apply.

## [1.0.8] - 2026-11-28

### Changed

- Updated to G3MLib 1.1.8.

## [1.0.7] - 2026-11-25

### Added

- File dialogs open in the folder you used last, also after a restart.

### Changed

- Updated to G3MLib 1.1.7.

### Fixed

- Merging patches keeps another patch's edit when one patch deletes an object, and sounds in external audio groups keep their audio number.

## [1.0.6] - 2026-11-25

### Changed

- Updated to G3MLib 1.1.6.

### Added

- An **Open in G3MStudio** button appears next to the original and modified data file once the path points to an existing `.win`, `.ios`, `.droid` or `.unx` file. It opens the file in G3MStudio through the `g3mstudio://` link, and the log explains what to do when the link is not registered.

### Fixed

- The diff view no longer lists hundreds of untouched sprites and textures as changed. Merging patches one after another keeps the audio of every new sound.

## [1.0.5] - 2026-11-20

### Fixed

- Cancelling Apply a patch with an XDelta or script input no longer replaces the output file once the input was converted.
- A failed file pick or log save, for example into a read-only folder, adds an Error line to Activity instead of closing the window.

## [1.0.4] - 2026-11-19

### Changed

- Updated to G3MLib 1.1.4: data files, patches and project files are written through a temporary file, so a failed write keeps the old file.
- Scripts run through the G3MLib script runner. A script that uses `#load` sees edits to the loaded files on the next run. File pickers receive the script's filter.
- Closing the window during an operation cancels it first, then closes.

### Fixed

- Cancel also ends a script that is waiting in a dialog or picker.
- Cancel now stops scripts, XDelta operations, and external programs. XDelta and program processes are killed with their children, and a half-written XDelta output is removed.
- A batch apply or merge keeps its progress and log between items instead of completing the progress bar after each one.
- The bundled xdelta is extracted when an operation needs it, not at startup, so a platform without one can still open the window. Scripts that use xdelta through the library get it too.

## [1.0.3] - 2026-11-15

### Changed

- Updated to G3MLib 1.1.3: patches that each add global scripts, tags, feature flags or rooms keep all of them when merged with property merge on, and patching and merging write data files faster.
- Updated Avalonia to 12.1.6 and Roslyn scripting to 5.12.0.

## [1.0.2] - 2026-11-04

### Changed

- Updated to G3MLib 1.1.2.
- Inspect reads the cache folder when one is set, and accepts .zip patches.

### Fixed

- Cancel now stops patch create, validate, and inspect.
- A cancelled batch reports Cancelled with the files made so far, not a failed item.
- A temporary folder that cannot be deleted no longer turns a finished operation into an error.
- The error for a missing patch file names the file.
- A long log no longer freezes the window; it is trimmed in chunks.

## [1.0.1] - 2026-11-01

### Added

- Cancel button for running operations.

### Changed

- Updated to G3MLib 1.1.0.

## [1.0.0] - 2026-09-12

### Added

- First release of the cross-platform graphical interface for G3MTool.
- Patch, merge, comparison, inspection, validation, batch, XDelta, script, and external-program workflows powered by G3MLib.
- Live progress and selectable colour-coded activity logs.
- Script questions, text input, and native file and folder pickers.
- Validated data-file writes with recovery when replacing output files fails.
- Operation-specific form resets, correct merge output selection, and file-picker support for batch merge sets.
