# Releasing Terraforming Reloaded

Workshop item `3805529206` (About.xml `<WorkshopHandle>`). Run from the repo root, in a worktree off `main`.

1. **Bump the version in three places**, to the same value: `<Version>` in `src/TerraformingReloaded.csproj`,
   `PluginVersion` in `src/Plugin.cs`, `<Version>` in `About/About.xml`. `build.ps1` refuses a mismatch.
2. **CHANGELOG.md**: rename `## Unreleased` to `## x.y.z` (add `(prototype)` while the version is one).
3. **About.xml `<ChangeLog>`**: add `vx.y.z` and one or two plain player-facing lines at the top (newest first,
   XML-escaped, the whole block under 8000 characters; drop the oldest versions to fit). It is the Workshop's
   change note source. When `_alpha\tools\changelog-about.ps1` exists, use it instead of editing by hand.
4. **Release build**: `pwsh -NoProfile -File build.ps1`. It checks the version, builds against the installed
   game, runs the patch check (the game must still match what the mod patches) and stages `package\`
   plus `package.stamp`.
5. **Deploy to the local mods folder** (only when LU's game is closed and a local test is wanted):
   `pwsh -NoProfile -File build.ps1 -DeployOnly`. It copies only the package from step 4 and refuses if the
   package is not from HEAD or the tree changed since. It takes the bt game lock for the copy
   (`STATIONEERS_GAME_LOCK`; `-LockHeld` inside a run that already holds it, `-NoLock` on a machine with none).
6. **Commit, merge to `main`**, then from `_alpha`:
   `publish.ps1 -Mod TerraformingReloaded -Version x.y.z -DryRun`, read what it would send, then the same with
   `-Public`.

Game runs (LiveCheck, Stage8, CometShot) refuse on the host and go through a VM rig (P62).
