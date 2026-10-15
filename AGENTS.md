# Stagecraft working and release flows

## Scope and defaults

This repository is Stagecraft, a scripted demo-video tool for Windows built with
.NET, Avalonia and SkiaSharp (see `README.md` and `docs/specs/`). Preserve existing
changes when working in a dirty checkout. Build scripts live at the repository
root; Forge is the sibling `../Forge` project used to build the installer. clockt
(`../clockt`) is a reference for the same stack and release flow, not Stagecraft's
release target.

The release scripts (`version.ps1`, `build.ps1`, `installer.ps1`) and `forge.toml`
are phase 1 deliverables, modelled on clockt's (spec 00 §4, spec 02 §11 slice 1).
Until they exist, a RELEASE cannot run: say so instead of improvising the steps.

## Commit messages

Use a normal commit title and body only. Do not add `Co-Authored-By` trailers or
AI/assistant attribution (including Claude or Codex) to commits or release notes.
For multiline messages or messages containing quotes, write a temporary UTF-8
message file and use `git commit -F <file>`. Check the exit code and verify the
resulting commit before tagging; PowerShell 5.1 can split inline quoted messages.

## RELEASE workflow

Only an explicit request to **RELEASE** triggers the complete publishing flow.
Ordinary fixes, builds, and installer requests do not imply a version bump,
commit, push, tag, or GitHub release. When RELEASE is requested, perform these
steps in order and stop/report any failure before proceeding:

1. Run `./version.ps1 -Bump patch` by default, or `-Set x.y.z` for a requested
   version. Clarify conflicting/ambiguous version instructions. The script keeps
   `Directory.Build.props`, the CLI and Studio projects, the Forge app version,
   the wizard strings, and the registry Version synchronized. Run `./version.ps1`
   to verify.
2. Run `./build.ps1` to build, test, and publish the self-contained CLI
   (`stagecraft.exe`) and Studio into `dist/win-x64`. Do not skip tests for a
   release. Tests in `Category=RealScreen` move the real mouse and are never part
   of the release build. Replacing this output closes Stagecraft processes running
   from it (an in-progress recording would be aborted). Report this effect and
   respect authorization already given.
3. Run `./installer.ps1 -SkipBuild` immediately afterward. Forge requires sibling
   `../Forge/build/forge.exe` and `uninstall.exe`, produced by `gobake build` in
   Forge. Verify `dist/installer/Stagecraft-Setup-<version>.exe` and surface that
   exact path for testing. During RELEASE, launch this new Setup executable for
   the user to install/test; an existing installed copy remains old until Setup
   is run. Keep its option to launch the new app after installation enabled
   rather than restarting the old installed executable. Honor any requested test
   gate. If this session runs inside an app the installer replaces, build Setup
   here but launch it last, after step 6.
4. Review and commit the intended changes without attribution, using a message
   file. Verify the commit landed and record its hash before the next steps.
5. Push the commit to Stagecraft's configured remote/release branch (normally
   `origin main`). Inspect `git remote -v` and the branch first. Never use
   clockt's or Hisashi's remote, infer a missing remote, or force-push. If no
   remote is configured yet, stop and ask the user to create the repository.
6. Create the matching `vX.Y.Z` tag on the verified commit, push it, and create a
   GitHub release with `gh release create vX.Y.Z`, attaching only the matching
   `dist/installer/Stagecraft-Setup-X.Y.Z.exe` installer asset. Use title
   `Stagecraft vX.Y.Z`; notes start with `## Stagecraft vX.Y.Z`, followed by
   `### ✨ <feature>` sections and bullets. Supply notes through `--notes-file`
   to avoid PowerShell multiline argument splitting. Verify the published asset.

## Build and installer maintenance

- Keep `forge.toml` on the Mica wizard theme, using Stagecraft's icon and identity.
- Ship the CLI, the Studio, bundled assets (cursors, fonts, themes, presets,
  backgrounds, icon sets) and licenses (including third-party notices for fonts
  and icon sets). FFmpeg is an external prerequisite unless the user decides
  otherwise (spec 00 §9); the installer must not silently download it.
- Preserve user data under `%APPDATA%/fezcode/Stagecraft` unless the user chooses
  the installer's option to remove settings/data. Never touch users' project
  folders, takes or renders.
- Fail on inconsistent versions, failed tests/publishing, missing payload, or
  non-GUI Setup executables. Never report an old installer as a new success.
- Check GUI Forge process exit codes with `Start-Process -Wait -PassThru`.
  Quote arguments containing spaces and keep background build processes hidden.
- Scope build cleanup and process shutdown to the selected repository output;
  preserve other installations and unrelated `dist` files. Keep `dist` tidy: it
  holds `win-x64/` and `installer/`, and `installer/` keeps only the current
  `Stagecraft-Setup-<version>.exe` plus its `logs/`. `installer.ps1` prunes
  superseded installers once the new one is verified — each is already published
  as its own GitHub release — unless `-KeepOldInstallers` is passed for one not
  yet released.

## Demo and recording hygiene

- Anything recorded for sharing must contain no personal data: record only the
  declared window/monitor, use neutral folders and names, review frames before
  publishing (spec 00 §6.1).
- Real-screen runs move the user's mouse: announce them, launch once, and never
  stop processes the run did not start.

These flows adapt the user's release and no-attribution notes from Hisashi and
clockt to Stagecraft.
