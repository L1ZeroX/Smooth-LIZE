# Smooth LIZE 0.7.5

This independent Windows build is based on Smooth v0.7.2 at
https://github.com/fursonek/smooth/tree/ab01cff09f4b0603bb0640538bc5282001fb2d7b.
The upstream documentation under Smooth describes the original release.

The 2027-01-02 customization includes the two-column launcher, Run dialog with user-scoped DPAPI history,
AI shortcuts, rise and hover motion, guarded taskbar reveal, overflow drag
and drop, optional Glint integration, menu companion and Japanese setup.
The community installer ships paired builds. Updates use this fork’s signed GitHub releases.
Smooth, modifications, Menu and the setup source are GPL-3.0-only.
See Smooth/LICENSE. THIRD-PARTY contains crate sources and notices.
Smooth/Cargo.lock records the registry checksums.

## Building

Use Windows 11 x64, PowerShell 7, .NET Framework 4.8, Visual Studio 2022
MSBuild tools with Roslyn, Windows 10/11 SDK with UnionMetadata, Windows
Installer and makecab. Install Rust and the matching C++ or MinGW tools
in PATH. The distributed binary was built for x86_64-pc-windows-gnu.

From the source root, run ./build.ps1. This builds the locked Rust project
under Smooth using cargo, compiles Menu/Build.ps1 and creates the per-user
MSI and setup wizard. With a prebuilt matching shell, pass -Binary followed
by its path. The output for distribution is dist/Smooth-LIZE-Setup-0.7.5-x64.exe.
Use -QA to create an additional test product with isolated installer identity
and defaults. To run the unit tests, use cargo test --locked --release
-p smooth-core -p smooth-shell -p smooth-platform under Smooth. The default configuration embedded
in Setup is defaults.toml and matches the shell's LIZE_DEFAULTS.

The menu helper runs alongside smooth.exe in normal mode and exits with it.
It watches Explorer popup notifications. Direct opening also uses a low-level
mouse hook on its own message loop. It passes through the original press and
supplements an unmodified desktop release with Shift via SendInput. Right
drags, other windows and injected input pass through. It installs no keyboard
hook and stores no click history. The direct route skips swapped buttons
and an existing per-user classic menu override. Turning the direct setting
off removes the mouse hook and disables the XAML fallback.
No separate startup task, account, profile backup, wallpaper or absolute
build environment paths are required. A build on another PC may differ in bytes.

For a local preview of per-app distances, use
`smooth.exe --render settings-bar preview.png ja app-distances`. Add
`light` for a light preview. Sample values never change the user profile.

## Release process

Bump the workspace and lockfile versions, update the installer versions and
generate fresh production and QA ProductCodes in both Package.cs and Setup.cs.
Keep the manifest version in sync with Setup.cs. The wizard compares the installed
file version to its assembly version so every older LIZE build can upgrade.
Keep UpgradeCodes and component IDs stable. Test a previous installation with
the QA installer. Use sign.ps1 on the signing machine after the final build.
There is no key material for signing in this repository. The client pins the
P-256 public key in Smooth/crates/shell/src/release-public.bin. Forks need their
own key, repository slug and unique MSI identities.

Publish the installer, its .sig and .sha256 together in a stable GitHub release
tagged vMAJOR.MINOR.PATCH. The signature is raw P1363 ECDSA P-256/SHA-256 over
three UTF-8 lines (LF including final LF): Smooth-LIZE/vMAJOR.MINOR.PATCH,
lowercase SHA-256 of the installer and decimal length in bytes. This signature
is for the application updater. Windows Authenticode is separate.
Run smooth.exe --verify-package FILE to validate the local pair for that build,
or smooth.exe --verify-release to check the latest online package without running it.

## Input language indicator

Use --render with ime, ime-ascii, ime-unavailable, keyboard-ime and keyboard-en to preview the menu and status bar.
The input_language flag in the bar section defaults to true on existing profiles.
The bar reads the foreground thread's language ID while visible and does not record keystrokes.

## Optional integrations

The desktop companion no longer creates folder icons or intercepts folder opens.
App grouping in the dock is tested in smooth-core and smooth-shell.
Use Wizard-QA.exe qa-defaults in a fresh test folder to validate the embedded
settings without installing the package. This command writes qa-profile/config.toml.

Menu/Build.ps1 -TestModern runs isolated WPF and UI Automation tests.
Explorer's XAML popup is scoped by process, desktop foreground, class and
window lifetime. Only a visible, enabled, uniquely identified expansion
command is eligible. A short series of checks on desktop releases covers missed
SHOW events. The checks are cancelled by subsequent clicks or completed
classic rendering. TestModern includes delayed UI Automation availability,
a missing notification and reuse of one WPF fixture window.
Unknown menus remain native. Test the desktop on a
standard Windows 11 installation as well as a legacy menu installation.

The optional Glint LIZE setup is built from Glint v1.1.0 plus Glint/lize.patch.
It is licensed separately under Glint/LICENSE. See Glint/BUILD.md.
Prepare dist/Glint-LIZE-Setup-1.1.0-r2-x64.exe before running build.ps1.
The MSI places that file in INSTALLFOLDER only when GLINTKIT=1. The wizard
opens the folder on request. The user starts Glint setup separately.
In-app updates leave the Glint application alone. Keep the Japanese catalog
and its notice in Smooth/crates/platform/src/glint-ja.po. Update the
standalone asset link in Smooth/crates/shell/src/acts.rs on future releases.
