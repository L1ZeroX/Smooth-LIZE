# Maintainer only. Never export or package the signing key.
param([string]$KeyName='Smooth-LIZE.Update.1')
$ErrorActionPreference='Stop'
$ver=([regex]::Match([IO.File]::ReadAllText("$PSScriptRoot\Smooth\Cargo.toml"),'(?m)^version = "(\d+\.\d+\.\d+)"')).Groups[1].Value
if(!$ver){throw 'No version'}
$name="Smooth-LIZE-Setup-$ver-x64.exe"
$file=Get-Item -LiteralPath "$PSScriptRoot\dist\$name"
if($file.Length -gt 64MB){throw 'Package exceeds update limit'}
$hash=(Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()
$message=[Text.Encoding]::UTF8.GetBytes("Smooth-LIZE/v$ver"+[char]10+$hash+[char]10+$file.Length+[char]10)
$key=[Security.Cryptography.CngKey]::Open($KeyName,[Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider)
$signer=[Security.Cryptography.ECDsaCng]::new($key)
try {
    $expected=[IO.File]::ReadAllBytes("$PSScriptRoot\Smooth\crates\shell\src\release-public.bin")
    $public=$key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
    if([Convert]::ToBase64String($expected) -cne [Convert]::ToBase64String($public)){throw 'Wrong public key'}
    $sha=[Security.Cryptography.HashAlgorithmName]::SHA256
    $sig=$signer.SignData($message,$sha)
    if($sig.Length -ne 64 -or !$signer.VerifyData($message,$sig,$sha)){throw 'Signature failed'}
    [IO.File]::WriteAllBytes($file.FullName+'.sig',$sig)
    [IO.File]::WriteAllText($file.FullName+'.sha256',"$hash  $name"+[char]10,[Text.Encoding]::ASCII)
    Write-Output "$name   $hash"
} finally {
    $signer.Dispose()
    $key.Dispose()
}
