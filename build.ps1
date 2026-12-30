param([string]$Binary, [switch]$PackageOnly, [switch]$QA)
$ErrorActionPreference='Stop'
$base=$PSScriptRoot
$work=Join-Path $base 'dist'
[void][IO.Directory]::CreateDirectory($work)
$csc=(Get-ChildItem -Path 'C:\Program Files*\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe' -File | Select-Object -First 1).FullName
if(!$csc){throw 'Install the Visual Studio MSBuild tools with .NET Framework 4.8'}
$env:SMOOTH_ISWEEP_EXE=$null
if(!(Test-Path -LiteralPath "$work\Glint-LIZE-Setup-1.1.0-r2-x64.exe" -PathType Leaf)){throw 'Build the Glint installer first (Glint/BUILD.md)'}
if(!$Binary) {
    Push-Location "$base\Smooth"
    try {
        $env:CARGO_TARGET_DIR="$work\rust"
        $cargoHome=if($env:CARGO_HOME){$env:CARGO_HOME}else{"$env:USERPROFILE\.cargo"}
        $env:CARGO_ENCODED_RUSTFLAGS="--remap-path-prefix=$cargoHome=/registry$([char]31)--remap-path-prefix=$pwd=/smooth$([char]31)--remap-path-prefix=$env:CARGO_TARGET_DIR=/build"
        cargo build --locked --release
        if($LASTEXITCODE){throw 'Rust build failed'}
        $Binary="$work\rust\release\smooth.exe"
    } finally {Pop-Location}
}
$Binary=(Resolve-Path $Binary).Path
function Confirm-BuildResult {if($LASTEXITCODE -ne 0){throw "Build failed ($LASTEXITCODE)"}}
Push-Location $work
try {
    & "$base\Menu\Build.ps1"
    Copy-Item -LiteralPath $Binary -Destination smooth.exe -Force
    Copy-Item -LiteralPath "$base\Smooth\crates\shell\res\smooth.ico" -Destination smooth.ico -Force
    Copy-Item -LiteralPath "$base\Smooth\LICENSE" -Destination LICENSE.txt -Force
    $utf8=[Text.UTF8Encoding]::new($true)
    [IO.File]::WriteAllText("$work\Readme.txt", [IO.File]::ReadAllText("$base\Readme.txt").Replace([string][char]13,'').Replace([string][char]10,([string][char]13+[char]10)),$utf8)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $sources=@('Smooth','Menu','Glint','defaults.toml','THIRD-PARTY','Readme.txt','BUILD.md','Package.cs','Setup.cs','Setup.xaml','Setup.manifest','build.ps1','README.md','sign.ps1','LICENSE','.gitignore') | ForEach-Object {Join-Path $base $_}
    if ($PackageOnly) {$sources=$sources|Where-Object{ Test-Path -LiteralPath $_ }}
    if(Test-Path -LiteralPath "$work\source.zip"){Remove-Item -LiteralPath "$work\source.zip"}
    $z=[IO.Compression.ZipFile]::Open("$work\source.zip",[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($item in $sources) {
            $src=Get-Item -LiteralPath $item -Force
            $files=if($src.PSIsContainer) {Get-ChildItem -LiteralPath $src.FullName -File -Recurse -Force} else {$src}
            foreach ($file in $files) {
                $key=[IO.Path]::GetRelativePath($base,$file.FullName).Replace('\','/')
                if($key -match '^Smooth/(target|\.git)/'){continue}
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z,$file.FullName,$key,[IO.Compression.CompressionLevel]::Optimal)
            }
        }
    } finally {$z.Dispose()}
    @'
.OPTION EXPLICIT
.Set CabinetNameTemplate=smooth.cab
.Set DiskDirectoryTemplate=.
.Set Cabinet=on
.Set Compress=on
.Set CompressionType=MSZIP
.Set MaxDiskSize=0
"smooth.exe" SmoothApp
"LICENSE.txt" License
"Readme.txt" Guide
"source.zip" Source
"SmoothMenu.exe" MenuApp
"Glint-LIZE-Setup-1.1.0-r2-x64.exe" GlintSetup
'@ | Set-Content payload.ddf -Encoding ASCII
    makecab.exe /F payload.ddf | Select-Object -Last 2
    Confirm-BuildResult
    & $csc /nologo /target:exe /optimize+ /platform:x64 /deterministic /out:Package.exe "$base\Package.cs"
    Confirm-BuildResult
    & .\Package.exe
    Confirm-BuildResult
    if($QA){& .\Package.exe test;Confirm-BuildResult}
    if (!$PackageOnly) {
        $fw="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
        $refs=@("System.Xaml.dll","WindowsBase.dll","PresentationFramework.dll","PresentationCore.dll") | ForEach-Object {if(Test-Path "$fw\WPF\$_"){"/r:$fw\WPF\$_"}else{"/r:$fw\$_"}}
        $res=@('/resource:SmoothLIZE.msi,app','/resource:smooth.ico,icon',"/resource:$base\Setup.xaml,ui",'/resource:LICENSE.txt,license',"/resource:$base\defaults.toml,defaults")
        $options=@('/nologo','/target:winexe','/optimize+','/platform:x64','/deterministic',"/win32manifest:$base\Setup.manifest",'/win32icon:smooth.ico','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/codepage:65001')
        & $csc @options @refs @res /out:Smooth-LIZE-Setup-0.7.4-x64.exe "$base\Setup.cs"
        Confirm-BuildResult
        if ($QA) {
            $res[0]='/resource:qa.msi,app'
            & $csc @options @refs @res /define:QA /out:Wizard-QA.exe "$base\Setup.cs"
            Confirm-BuildResult
        }
        Get-FileHash .\Smooth-LIZE-Setup-0.7.4-x64.exe
    }
} finally {Pop-Location}
