# Releasing Nava Player

Windows releases are built from source by GitHub Actions, never on a personal PC, so every file can be traced back to a tag.

## Every release

1. Set the new version in **both** `src/NavaPlayer/NavaPlayer.csproj` (`<Version>`) and `installer/NavaPlayer.iss` (`AppVersion`).
2. Optionally write the release notes in `docs/release-notes/<version>.md` (Markdown; used as the release text).
3. Push a branch and open a pull request. Wait for **CI**, **Checks**, **Android** and **Pages and versions**, then tag that commit and push the tag. The READMEs already point at the new files, so merge the pull request only **after** the release is published:

   ```powershell
   git tag v2.2.0
   git push origin v2.2.0
   ```

4. The **Release** workflow then:
   - downloads the pinned third-party files and checks each SHA-256 (`.github/scripts/fetch-deps.ps1`);
   - publishes the program (self-contained, ReadyToRun, no debug symbols, deterministic paths);
   - code-signs it, when SignPath is set up (below);
   - builds the installer, the portable ZIP and `SHA256SUMS-<version>.txt`;
   - records [build provenance](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations) for both files;
   - writes the winget manifests (kept as a workflow artifact);
   - leaves a **draft** release with the files attached.
5. Review the draft and press **Publish release**.

The app's **Settings → About → Check for Nava updates** reads the latest published release. It installs an update only when the file matches the SHA-256 that GitHub shows for it. Once releases are signed, it also requires a valid signature.

The same build runs locally:

```powershell
.github/scripts/fetch-deps.ps1 -Tools -Inno
.github/scripts/build-release.ps1 -Version 2.2.0
```

Before a tag, `node .github/scripts/check-release.mjs --live` compares the versions in the source, the notes and the documents with each other and with GitHub.

## Nava for Android

The Android app has its own version numbers, and its packages are signed with a permanent key that never enters this repository. They are therefore built on the owner's computer, not by GitHub Actions.

1. Set `versionCode` (always higher) and `versionName` in `android/app/build.gradle.kts`. Write `docs/release-notes/android-<version>.md`.
2. Build with the key configured (see [android/README.md](../android/README.md)), run the unit tests, `android/tools/check_texts.py` and `android/tools/ui_test.py`, and check every package with `apksigner verify --print-certs`. The fingerprint must be the one in [docs/ANDROID.md](ANDROID.md#check-your-download).
3. Publish under the tag `android-v<version>`, **never as the latest release**: the Windows app looks for its updates in the latest release.

   ```powershell
   gh release create android-v1.2.0 --target <commit> --latest=false --title "Nava for Android 1.2.0" --notes-file docs/release-notes/android-1.2.0.md <packages> SHA256SUMS.txt
   ```

4. Check that `releases/latest` still shows the Windows version.

## Website, links and counts

Versions, sizes, dates and checksums on the website come from GitHub's newest releases when it is built, and again in the visitor's browser. Nothing has to be typed.

- **Refresh download links** runs after every release. It rebuilds the website, and puts new links into the READMEs and the Android guides on the `refresh-downloads` branch, if they aren't there yet.
- To see the site before a release, write the new files into `site/releases.json` and serve it:

  ```powershell
  node .github/scripts/releases.mjs local site/releases.json windows 2.5.2 dist
  node .github/scripts/releases.mjs local site/releases.json android 1.2.0 android/dist
  .github/scripts/build-site.ps1 -Out _site
  node .github/scripts/serve-site.mjs _site
  ```

- A new `.avif` picture needs a `.webp` of the same name beside it, for browsers that can't read AVIF. The check of the site says which one is missing.
- The download badges of the README are three small files of the website (Windows, Android and their sum), written once a day. Visits and clicks: [tools/insights](../tools/insights/README.md).

## Code signing (SignPath Foundation, free for open source)

Unsigned installers make Windows SmartScreen warn on first run. [SignPath Foundation](https://signpath.org) signs open-source projects for free, using a certificate it issues and holds.

1. Apply at <https://signpath.org/apply> with this repository. Only the project owner can do this, and SignPath reviews the project.
2. In SignPath, create a project `nava-player` with:
   - a signing policy `release-signing`, linked to this repository's GitHub Actions as the trusted build system;
   - two artifact configurations, ready to paste:
     - `app`: [packaging/signpath/app.xml](../packaging/signpath/app.xml) signs `NavaPlayer.exe` and `NavaPlayer.dll`;
     - `installer`: [packaging/signpath/installer.xml](../packaging/signpath/installer.xml) signs `NavaPlayer-Setup-<version>.exe`.
3. In GitHub → **Settings → Secrets and variables → Actions**, add:
   - the variable `SIGNPATH_ORGANIZATION_ID`;
   - optionally the variables `SIGNPATH_PROJECT_SLUG` and `SIGNPATH_POLICY_SLUG`, if your names differ from the ones above;
   - the secret `SIGNPATH_API_TOKEN`.

The Release workflow signs automatically once these exist. Without them it builds unsigned files, as before.

## Windows Package Manager (winget)

After the first winget version is accepted, `winget install Nava.NavaPlayer` works for everyone.

1. **First version, by hand:** download the `winget-manifests-<version>` artifact from the Release run, then open a pull request to [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) with it. The easiest way:

   ```powershell
   winget install wingetcreate
   wingetcreate submit --token <your token> <path to manifests\n\Nava\NavaPlayer\<version>>
   ```

2. **Later versions, automatically:**
   - fork `microsoft/winget-pkgs` with your account;
   - create a classic personal access token with the `public_repo` scope;
   - store it as the repository secret `WINGET_TOKEN`.

   The **winget** workflow then proposes every published (non-draft, non-prerelease) release.

## Pinned third-party files

`.github/scripts/fetch-deps.ps1` lists the URL and SHA-256 of libmpv, yt-dlp, QuickJS-NG, ffmpeg (used only for the test clips) and Inno Setup. To update one, change its URL, file name and SHA-256 together. GitHub shows each release file's SHA-256 on the release page.


## Publication checklist

Include a screenshot or short demo of the main improvement in the version notes. The draft template adds the cover, installer, portable ZIP and verification links. After publication, **Refresh download links** compares the links with the newest releases. If some are old, it puts new ones on the `refresh-downloads` branch, because main only accepts commits whose checks passed. Open the pull request linked in the run summary, unless the links were already updated by hand. Run that workflow manually after repairing missing assets or changing which release is latest. Update the editorial highlights separately when a new tour or feature ships.

The 1280 × 640 repository social preview is in [images/social.jpg](images/social.jpg).
