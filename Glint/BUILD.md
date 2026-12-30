# Glint LIZE for Smooth LIZE 0.7.4

Glint 1.1.0 by Shadi Sadi, with the LIZE changes in lize.patch. MIT.
Use PowerShell 7, x64 MSVC with Windows SDK, Rust stable MSVC, Node and NSIS 3.11.
From the Smooth LIZE repository root, use a clean checkout.

```powershell
$root = $PWD.Path
git clone https://github.com/shadijhade/glint.git dist/glint-src
Set-Location dist/glint-src
git checkout --detach 1b9e687ab1cfa1ec26f2318f313bce433cf400f3
git apply --check "$root/Glint/lize.patch"
git apply "$root/Glint/lize.patch"
node scripts/fetch-tools.mjs
$env:CARGO_PROFILE_RELEASE_LTO = 'off'
$env:CARGO_PROFILE_RELEASE_OPT_LEVEL = '1'
$env:CARGO_PROFILE_RELEASE_DEBUG = '0'
$env:CARGO_TARGET_DIR = "$PWD/target/ship"
$env:CARGO_ENCODED_RUSTFLAGS = ("-Ctarget-feature=+crt-static","--remap-path-prefix=$env:USERPROFILE=/user","--remap-path-prefix=$env:CARGO_HOME=/tools/cargo","--remap-path-prefix=$PWD=/glint" -join [char]31)
cargo build --locked --release -p glint --config "profile.release.package.glint-kit.codegen-units=32" --config "profile.release.package.glint-explorer.codegen-units=32" --config "profile.release.package.glint-views.codegen-units=32" --config "profile.release.package.glint-ui.codegen-units=32" --config "profile.release.package.glint-core.codegen-units=32"
node scripts/gpui-installer.mjs --no-service --no-build --out "$root/dist/Glint-LIZE-Setup-1.1.0-r2-x64.exe"
Set-Location $root
```

Use a separate shell for Smooth. No index service or user configuration is packaged.
The Windows import list includes the critical section and TLS functions and ws2_32 ordinal 18 (select).
The package preserves Glint's install identity. Installing it can replace a standard copy.
