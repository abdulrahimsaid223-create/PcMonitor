# Publishing a release

This document describes how to review and publish the prepared repository. It
does not assume any automation has run against a GitHub account yet.

## 1. Confirm the repository owner

The repository links point at `abdulrahimsaid223-create`. If you fork or move
the project, update the owner in:

- `README.md`
- `docs/INSTALL.md`
- `CHANGELOG.md`
- `installer/PcMonitor.iss`
- `PcMonitor.csproj` (`RepositoryUrl`)

```powershell
# Preview the affected lines
Select-String -Path README.md,docs\INSTALL.md,CHANGELOG.md,installer\PcMonitor.iss,PcMonitor.csproj -Pattern abdulrahimsaid223-create
```

## 2. Build and test locally

Prerequisites:

- .NET 8 SDK (`dotnet --info`)
- Inno Setup 6.3 or newer (`ISCC.exe` on `PATH`, or in the default install
  folder)

```powershell
dotnet build .\PcMonitor.csproj -c Release
dotnet test .\tests\PcMonitor.Tests\PcMonitor.Tests.csproj -c Release

# Self-contained app in publish\win-x64
.\scripts\publish.ps1 -Version 1.0.0

# Installer in artifacts\installer\PcMonitor-Setup.exe
.\scripts\build-installer.ps1 -Version 1.0.0
```

`scripts\build-release.ps1 -Version 1.0.0` runs both steps.

Review checklist:

- `publish\win-x64\PcMonitor.exe` launches on a machine without the SDK.
- `artifacts\installer\PcMonitor-Setup.exe` installs, creates shortcuts, and
  launches the app.
- Uninstall removes the program but keeps `%LOCALAPPDATA%\PcMonitor`.
- Installing the new setup over the old version preserves settings, including
  when PcMonitor is still running (Setup asks it to exit cleanly).
- Tag version, executable `FileVersion`, installer version and release title
  all match.

## 3. Create the GitHub repository

The working copy is prepared as a Git repository with files staged but not
committed. Confirm nothing unwanted is staged:

```powershell
git status --short
git diff --cached --stat
```

Binaries, `publish/`, `artifacts/`, databases, logs and personal settings are
excluded by `.gitignore`.

Set your identity, commit and push:

```powershell
git config user.name "Your Name"
git config user.email "you@example.com"
git commit -m "Prepare PcMonitor 1.0.0 public release"
git remote add origin https://github.com/abdulrahimsaid223-create/PcMonitor.git
git push -u origin main
```

Create the repository on GitHub without a README or license, then push.

## 4. Publish the first release

The workflow runs on version tags and creates a GitHub Release with
`PcMonitor-Setup.exe` and its SHA-256 file:

```powershell
git tag -a v1.0.0 -m "PcMonitor 1.0.0"
git push origin v1.0.0
```

The workflow performs these steps in order and stops on the first failure:

1. check out the tagged commit,
2. install the .NET 8 SDK,
3. restore dependencies,
4. build in Release,
5. run the xUnit tests,
6. publish the self-contained win-x64 app,
7. verify the executable version and bundled runtime,
8. install Inno Setup,
9. compile `PcMonitor-Setup.exe`,
10. generate a SHA-256 checksum,
11. upload a workflow artifact,
12. create or update the GitHub Release with both assets.

If a step fails, no release is created. Fix the problem, delete the tag, and
push it again:

```powershell
git tag -d v1.0.0
git push origin :refs/tags/v1.0.0
# fix, commit, then tag again
```

## 5. Versioning

Semantic versioning:

| Change | Example |
| --- | --- |
| First public release | `1.0.0` |
| Bug fixes only | `1.0.1` |
| New features, backwards compatible | `1.1.0` |
| Breaking or major changes | `2.0.0` |

For every release:

1. Update `<Version>` in `PcMonitor.csproj`.
2. Move the changelog entries from *Unreleased* to the new version and date.
3. Commit.
4. Create and push a matching `vX.Y.Z` tag.

The workflow rejects tags that are not exactly `v` plus three numeric parts.
The tag drives the assembly version, file version, installer version and GitHub
Release title, so they cannot drift apart.

## 6. Code signing (optional)

An unsigned installer triggers SmartScreen. To sign it, add a code-signing
certificate as repository secrets and sign `publish\win-x64\PcMonitor.exe` and
`artifacts\installer\PcMonitor-Setup.exe` after the publish/compile steps, using
`signtool` with a timestamp server. Do not commit certificates or passwords.

## 7. What not to commit

- `bin/`, `obj/`, `publish/`, `artifacts/`
- `PcMonitor-Setup.exe` or any other compiled binary
- `%LOCALAPPDATA%\PcMonitor` data, `monitor.db`, `app.log`, `settings.json`
- certificates, `.pfx`, passwords, tokens
