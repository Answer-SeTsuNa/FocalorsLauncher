#Requires -Version 7.2
using namespace System.Security.Cryptography

<#
.SYNOPSIS
    Authenticate only the three pinned official plugin modules, entirely offline.
.DESCRIPTION
    First maintainer setup: -InitializeKey creates the current user's nonexportable
    Windows CNG signing key and writes its public SPKI. Never rotate implicitly.
    After reviewing the pinned distribution: -Sign writes detached signatures under
    artifacts/plugin-signing. No arbitrary input path or signing of the desktop tree.
    -Verify checks those signatures. -VerifyPayload checks the final installer tree.
    -DeployTo installs verified binaries and signatures to an existing desktop build.
    Verification and deployment don't need the private key.
#>
[CmdletBinding(DefaultParameterSetName='Verify')]
param(
    [Parameter(Mandatory,ParameterSetName='Initialize')][switch]$InitializeKey,
    [Parameter(Mandatory,ParameterSetName='Sign')][switch]$Sign,
    [Parameter(ParameterSetName='Verify')][switch]$Verify,
    [Parameter(Mandatory,ParameterSetName='Payload')][switch]$VerifyPayload,
    [Parameter(Mandatory,ParameterSetName='Deploy')][string]$DeployTo
)
$ErrorActionPreference = 'Stop'
$publicFile = Join-Path $PSScriptRoot 'FufuLauncher/Services/PluginTrust/OfficialPluginPublicKey.txt'
$keyName = 'FocalorsLauncher.OfficialPlugin.v1'
$provider = [CngProvider]::MicrosoftSoftwareKeyStorageProvider
$moduleNames = 'Launcher.dll','Launcher_2.exe','Plugins/FuFuPlugin/FufuLauncher.UnlockerIsland.dll'
$staging = Join-Path $PSScriptRoot 'artifacts/plugin-signing'
$payload = Join-Path $PSScriptRoot 'artifacts/installer/Payload'
$distribution = Join-Path (Split-Path $PSScriptRoot) 'FocalorsLauncher-Plugins'
$hashAlgorithm = [HashAlgorithmName]::SHA256
$padding = [RSASignaturePadding]::Pss

function Assert-NoPluginLinks([string]$FilePath) {
    for ($path = $FilePath; $path; $path = Split-Path -Parent $path) {
        $item = Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected reparse point in official plugin path: $path"
        }
    }
}

function Get-PluginDigest([string]$Name, [IO.Stream]$Stream) {
    $hasher = [IncrementalHash]::CreateHash($hashAlgorithm)
    try {
        $hasher.AppendData([Text.Encoding]::UTF8.GetBytes("FocalorsLauncher.Plugin.v1`n$Name`n"))
        $buffer = [byte[]]::new(65536)
        while (($read = $Stream.Read($buffer, 0, $buffer.Length)) -gt 0) {
            $hasher.AppendData($buffer, 0, $read)
        }
        return ,$hasher.GetHashAndReset()
    } finally { $hasher.Dispose() }
}

Assert-NoPluginLinks $publicFile
if ($InitializeKey) {
    if ([IO.File]::Exists($publicFile) -or [CngKey]::Exists($keyName, $provider)) {
        throw 'An official public key or signing key already exists. Refusing key replacement.'
    }
    [void][IO.Directory]::CreateDirectory((Split-Path $publicFile))
    $parameters = [CngKeyCreationParameters]::new()
    $parameters.Provider = $provider
    $parameters.ExportPolicy = [CngExportPolicies]::None
    $parameters.KeyUsage = [CngKeyUsages]::Signing
    $parameters.Parameters.Add([CngProperty]::new('Length', [BitConverter]::GetBytes([int]3072), [CngPropertyOptions]::None))
    $key = [CngKey]::Create([CngAlgorithm]::Rsa, $keyName, $parameters)
    try {
        $rsa = [RSACng]::new($key)
        $encoded = [Convert]::ToBase64String($rsa.ExportSubjectPublicKeyInfo())
        $file = [IO.File]::Open($publicFile, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
        try { $file.Write([Text.Encoding]::ASCII.GetBytes($encoded + "`n")) }
        finally { $file.Dispose() }
    } finally {
        if ($rsa) { $rsa.Dispose() }
        $key.Dispose()
    }
    Write-Output 'Official plugin key initialized. Only the public SPKI was written.'
    return
}

$pin = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'repositories.lock.json') -Raw |
    ConvertFrom-Json).'FocalorsLauncher-Plugins'
Assert-NoPluginLinks $distribution
$head = git --no-replace-objects -C $distribution rev-parse --verify HEAD
if ($LASTEXITCODE -or $pin -notmatch '^[a-f0-9]{40}$' -or $head -cne $pin) {
    throw 'Plugin distribution does not match repositories.lock.json.'
}
$dirty = git --no-replace-objects -C $distribution status --porcelain --untracked-files=all
if ($LASTEXITCODE -or $dirty) { throw 'Plugin distribution must be clean.' }

$publicKey = [Convert]::FromBase64String([IO.File]::ReadAllText($publicFile))
$verifier = [RSA]::Create()
$key = $null
$signer = $null
try {
    $consumed = 0
    $verifier.ImportSubjectPublicKeyInfo($publicKey, [ref]$consumed)
    if ($verifier.KeySize -ne 3072 -or $consumed -ne $publicKey.Length) {
        throw 'Invalid official public key.'
    }
    if ($Sign) {
        $key = [CngKey]::Open($keyName, $provider)
        $signer = [RSACng]::new($key)
        if ($key.ExportPolicy -ne [CngExportPolicies]::None -or $key.KeyUsage -ne [CngKeyUsages]::Signing -or
            [Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo()) -cne [Convert]::ToBase64String($publicKey)) {
            throw 'The installed key does not match the official signing key or its policy.'
        }
    }
    $signatures = @{}
    $digests = @{}
    foreach ($name in $moduleNames) {
        $relative = "LocalV1.1/$name"
        $official = Join-Path $distribution $relative
        Assert-NoPluginLinks $official
        # Keep the snapshot locked through both the Git blob check and digest calculation.
        $stream = [IO.File]::OpenRead($official)
        try {
            $blob = git --no-replace-objects -C $distribution rev-parse --verify "${pin}:$relative"
            if ($LASTEXITCODE -or !$blob) { throw "Missing pinned module: $name" }
            $actual = git --no-replace-objects -C $distribution hash-object --no-filters -- $relative
            if ($LASTEXITCODE -or $actual -cne $blob) { throw "Pinned file mismatch: $name" }
            $digest = Get-PluginDigest $name $stream
        } finally { $stream.Dispose() }
        if ($VerifyPayload) {
            $target = Join-Path $payload $name
            Assert-NoPluginLinks $target
            $stream = [IO.File]::OpenRead($target)
            try { $payloadDigest = Get-PluginDigest $name $stream }
            finally { $stream.Dispose() }
            if ([Convert]::ToHexString($payloadDigest) -cne [Convert]::ToHexString($digest)) {
                throw "Installer file mismatch: $name"
            }
        }
        $sigRoot = if ($VerifyPayload) { $payload } else { $staging }
        $sidecar = Join-Path $sigRoot "$name.sig"
        Assert-NoPluginLinks $sidecar
        if ($Sign) {
            $signature = $signer.SignHash($digest, $hashAlgorithm, $padding)
            $signatures[$sidecar] = $signature
        } else {
            if ((Get-Item -LiteralPath $sidecar -ErrorAction SilentlyContinue).Length -ne 384) {
                throw "Missing or malformed official signature: $name.sig. Review pinned artifacts before using -Sign."
            }
            $signature = [IO.File]::ReadAllBytes($sidecar)
        }
        if (!$verifier.VerifyHash($digest, $signature, $hashAlgorithm, $padding)) {
            throw "Invalid signature on $name"
        }
        $digests[$name] = [Convert]::ToHexString($digest)
    }
    foreach ($sidecar in $signatures.Keys) {
        [void][IO.Directory]::CreateDirectory((Split-Path $sidecar))
        $temporary = $sidecar + '.' + [Guid]::NewGuid().ToString('N')
        [IO.File]::WriteAllBytes($temporary, $signatures[$sidecar])
        [IO.File]::Move($temporary, $sidecar, $true)
    }
    if ($DeployTo) {
        $destination = (Resolve-Path -LiteralPath $DeployTo).ProviderPath
        if (!(Test-Path -LiteralPath (Join-Path $destination 'FufuLauncher.exe') -PathType Leaf)) {
            throw 'The deployment target must be a published launcher.'
        }
        foreach ($name in $moduleNames) {
            $target = Join-Path $destination $name
            $sidecar = "$target.sig"
            if ($name.StartsWith('Plugins/')) {
                $variants = @($target, "$target.disabled", [IO.Path]::ChangeExtension($target, 'disabled'))
                $existing = @($variants | Where-Object { [IO.File]::Exists($_) })
                if ($existing.Count -gt 1) { throw 'Conflicting active and disabled copies of the main plugin.' }
                if ($existing.Count -eq 1) { $target = $existing[0] }
            }
            Assert-NoPluginLinks $target
            Assert-NoPluginLinks $sidecar
            [void][IO.Directory]::CreateDirectory((Split-Path $target))
            [IO.File]::Copy((Join-Path $distribution "LocalV1.1/$name"), $target, $true)
            [IO.File]::Copy((Join-Path $staging "$name.sig"), $sidecar, $true)
            $stream = [IO.File]::OpenRead($target)
            try { $copied = Get-PluginDigest $name $stream }
            finally { $stream.Dispose() }
            if ([Convert]::ToHexString($copied) -cne $digests[$name] -or
                !$verifier.VerifyHash($copied, [IO.File]::ReadAllBytes($sidecar), $hashAlgorithm, $padding)) {
                throw "Desktop plugin verification failed: $name"
            }
        }
    }
    Write-Output 'All 3 official plugin signatures verified against the pinned distribution.'
} finally {
    if ($signer) { $signer.Dispose() }
    if ($key) { $key.Dispose() }
    $verifier.Dispose()
}
