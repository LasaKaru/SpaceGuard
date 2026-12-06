# Publishing SpaceGuard to winget

The release workflow writes winget manifests for every tagged release and attaches them as
`winget-manifests-<version>.zip`. There are two packages:

| Package | Installs | Command |
|---|---|---|
| `HelaO2.SpaceGuard` | The app (portable, from `SpaceGuard-<version>-win-x64.zip`) | `spaceguard-app` |
| `HelaO2.SpaceGuard.CLI` | The command-line tool (from `spaceguard-cli-<version>-win-x64.zip`) | `spaceguard` |

Each manifest already contains the release's download URL and SHA-256, so it only has to be submitted.

## Before the first submission

- **License.** The manifests say `License: Proprietary`. If SpaceGuard gets an open-source licence, add a
  `LICENSE` file to the repository and change the `License:` line (and add `LicenseUrl:`) in
  `.github/scripts/winget-manifests.ps1`.
- **Identifiers.** `HelaO2.SpaceGuard` and `HelaO2.SpaceGuard.CLI` are free to choose but can't be renamed later
  without a new package, so settle them before the first submission.

## Submitting a release

1. Push a tag (for example `v1.1.0`) and wait for the **Release** workflow to finish.
2. Download `winget-manifests-1.1.0.zip` from the release and unzip it. It contains two folders,
   `HelaO2/SpaceGuard/1.1.0` and `HelaO2/SpaceGuard/CLI/1.1.0`, with three YAML files each.
3. On a Windows PC, check them:

   ```powershell
   winget validate --manifest .\HelaO2\SpaceGuard\1.1.0
   ```

   ```powershell
   winget install --manifest .\HelaO2\SpaceGuard\1.1.0
   ```

   The second command needs `winget settings --enable LocalManifestFiles` (run as administrator) once.
4. Fork [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs), copy each folder to
   `manifests/h/HelaO2/…` in the fork, and open a pull request. Microsoft's bots validate and install the
   package; a moderator merges it, usually within a few days.

   Instead of steps 2–4 you can use [wingetcreate](https://github.com/microsoft/winget-create), which forks,
   commits and opens the pull request for you:

   ```powershell
   wingetcreate submit --token <github-token> .\HelaO2\SpaceGuard\1.1.0
   ```

Once a package is in winget, users install and upgrade with:

```powershell
winget install HelaO2.SpaceGuard
```

```powershell
winget upgrade HelaO2.SpaceGuard
```

For later versions, `wingetcreate update HelaO2.SpaceGuard --version 1.2.0 --urls <zip url> --submit`
also works, without using the attached manifests.
