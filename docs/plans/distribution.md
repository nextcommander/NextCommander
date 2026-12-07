# Distribution through package managers and stores (put off, 7 December 2026)

The user wants NextCommander to be installed through winget, the Microsoft Store, Homebrew and Launchpad (Ubuntu PPA).
This note gathers the prerequisites; the work itself was put off by the user (7 December 2026).

## What is there already
- The repository and its GitHub releases are public (`github.com/nextcommander/NextCommander`); `build/release.ps1`
  uploads every package and `SHA256SUMS` to a release with stable addresses.
- Windows: the Inno Setup program (per user: `PrivilegesRequired=lowest`, a fixed `AppId`, silent with `/VERYSILENT`),
  zip and portable zip. Signed only with the self-made `CN=NextCommander` certificate (trusted nowhere else). MSIX was
  dropped on 15 November 2026.
- macOS: `.app`, `.dmg`, `.zip` for arm64 and x64; ad-hoc signed today. `publish.ps1` already signs with a Developer ID
  and notarizes when `MACOS_SIGN_IDENTITY` and `MACOS_NOTARY_PROFILE` are set.
- Linux: `.deb`, `.rpm`, `.tar.gz`; `nfpm.yaml` says `license: Proprietary`, the repository has no LICENSE file.
- The update check only tells about a newer GitHub release (no self-update), so it does not clash with store rules.

## Prerequisites per channel

### Common
1. A license decision: winget and Homebrew manifests need a license field ("Proprietary" is accepted); a PPA or
   Flathub expects free software / a build from source. A LICENSE / EULA file.
2. A privacy policy page (required by the Microsoft Store: the program goes online and may send data to AI services);
   could be `/privacy` on the web site, in English and Turkish.
3. Stable download addresses: the GitHub releases give them; keep the package file names in the same form.

### winget
- A GitHub account; free.
- Installer at a public HTTPS address, silent switches, per-user scope, a fixed product code: all there.
- Signing is not required, but an unsigned installer meets SmartScreen / Defender warnings and fails Microsoft's
  automatic checks more often. A real code signing certificate is advised: Azure Trusted Signing (~10 $ a month,
  identity validation, not open to individuals everywhere) or an OV certificate from a CA (~200-400 $ a year).
- A pull request to `microsoft/winget-pkgs` (id e.g. `NextCommander.NextCommander`: installer, locale and version
  YAML). Every release needs a new one: `wingetcreate update` with a GitHub token from `release.ps1`.

### Microsoft Store
- A Partner Center developer account (free for individuals since 2024; a one-time fee for companies).
- Two ways:
  - (a) the existing Inno installer as a Win32 app: it must be signed with a certificate of a CA in Microsoft's trusted
    root program, with a versioned HTTPS address that does not change, silent install; the program runs as today.
  - (b) MSIX again: the Store signs it (no certificate to buy), but the packaged-app limits come back (AppData
    redirected, elevated processes under the package identity, the closed-time disk cleanup task, shell menu): needs
    a thorough test.
- Age rating questionnaire, privacy policy address, screenshots (`docs/screenshots`), descriptions per language.
  The first review may take days.

### Homebrew
- No account. The real requirement: Apple Developer Program (99 $ a year), a Developer ID Application certificate and
  notarization. Homebrew is removing casks that fail Gatekeeper from the official repository, and even in an own tap
  an unnotarized app is quarantined ("damaged"). `publish.ps1` supports it (`MACOS_SIGN_IDENTITY`, and
  `MACOS_NOTARY_PROFILE` = a `notarytool store-credentials` profile).
- Own tap (`nextcommander/homebrew-tap`, `Casks/nextcommander.rb`; `brew install nextcommander/tap/nextcommander`): no
  conditions; version and sha256 updated per release from `release.ps1`. The official `homebrew/cask` wants
  notability (stars, forks): start with the own tap.
- arm64 and x64 through `on_arm` / `on_intel`.

### Launchpad PPA (Ubuntu)
- A Launchpad account, a GPG key, the signed Code of Conduct.
- Not practical today: a PPA takes no binary `.deb`; Launchpad builds the source package itself without network, so the
  .NET 10 SDK use and every NuGet package would have to be vendored, with Ubuntu's dotnet packages and a `debian/`
  packaging written from scratch; free PPAs also expect a free license.
- Realistic ways to remove App Center's "not from a repository" warning:
  - an own APT / RPM repository on GitHub Pages or the web site, signed with GPG, serving the existing `.deb` / `.rpm`
    (the user adds it once, then `apt upgrade` brings updates): the recommended one;
  - Snap Store (free, closed source accepted, but a file manager needs classic confinement: a manual review);
  - Flathub (needs `--filesystem=host`; Flathub's review).

## What the user has to provide
1. Apple Developer Program membership, a Developer ID Application certificate, a notarytool profile.
2. A Windows code signing certificate (Azure Trusted Signing or OV), unless the Store goes the MSIX way.
3. A Partner Center account.
4. The license / EULA decision and approval of a privacy policy text.
5. A GitHub token able to open pull requests to `winget-pkgs` and the tap (for the automation).

## The work, in the proposed order (each on its own branch)
1. Own Homebrew tap: the cask; a step in `release.ps1` updating version, sha256 and addresses and pushing to the tap
   repository (needs notarization first).
2. winget: manifest templates under `build/winget/`; `release.ps1 -Winget` opening the new-version pull request with
   `wingetcreate`; the first submission by hand.
3. Own APT / RPM repository: `build/linux/repo.py` (Packages / Release / InRelease, repodata, GPG signatures), a path in
   the Pages workflow, install commands in the guide.
4. Microsoft Store by the chosen way: the signed Win32 installer (once there is a certificate) or MSIX again; store
   texts and the privacy page (`web/`, both languages).
5. README and the install guide: each channel's install command; `docs/remaining-work.md`.

## Verification
- winget: `winget validate`, `winget install --manifest build/winget/...` on Windows.
- Homebrew: `brew audit --cask --strict`, `brew install --cask ./Casks/nextcommander.rb`, `spctl -a -vv`.
- APT / RPM: add the repository in clean Ubuntu and Fedora containers, `apt install nextcommander` /
  `dnf install nextcommander`, signatures checked.
- Store: Partner Center's package validation; for Win32 `signtool verify /pa` of the chain.
