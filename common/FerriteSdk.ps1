<#
.SYNOPSIS
    Downloads the server assemblies the Ferrite converters compile and check against, into
    porting/sdk.

.DESCRIPTION
    Not a script to run: the converters in this folder dot-source it, after
    FerriteToolchain.ps1, and only once the script runs on pwsh with .NET 11.

    <platform> is the server's, not the one the converter runs on: both are downloaded the same
    way from Windows and from Linux.

    Two SDKs, each in its own folder under porting/sdk:

      ferrite-<platform>/   the new-engine branch of the Rust dedicated server (Steam app
                            258550), DLLs of bin only, plus the Ferrite build of Oxide from
                            downloads.oxidemod.com extracted over it. Both converters need it.
      unity-<platform>/     the public branch of the same app, DLLs of
                            RustDedicated_Data/Managed only, plus the Unity build of Oxide
                            (release branch) extracted over it. Only the extension converter
                            needs it, to see what the original types were: an extension
                            compiled for Unity cites Oxide for Unity too (its Newtonsoft
                            converters, for example), and without Oxide there nothing tells
                            what those types are.

    The Steam files come through DepotDownloader with a file list, so only the DLLs are
    downloaded (tens of MB) instead of the whole server (more than 10 GB). Steam is accessed
    anonymously: the dedicated server needs no account.

    An SDK already present is used as it is, and Oxide is added to it if it lacks it. With
    -Update, DepotDownloader sends only the files that changed since the last download, and the
    Oxide package is downloaded again.

    Carbon is not downloaded yet: the converters build on Oxide.
#>

# Two blank lines between the help and the first function: with only one, Get-Help would
# attach the help to the function instead of the file.

$script:RustAppId = 258550
# Branches of the official Oxide build artifacts: 'ferrite' is Oxide for Ferrite, 'release' the
# current stable Oxide for Unity.
$script:OxideArtifactsUrl = 'https://downloads.oxidemod.com/artifacts/Oxide.Rust'

function Get-FerriteOxideDir
{
    <#
        Folder of a Ferrite installation that holds Oxide.Core.dll: oxide or .oxide (the name
        the AIO Pterodactyl egg uses), otherwise the first folder below the root that has it.
        $null when Oxide is not installed there.
    #>
    param([Parameter(Mandatory = $true)] [string]$FerriteRoot)

    foreach ($name in 'oxide', '.oxide')
    {
        $candidate = Join-Path $FerriteRoot $name
        if (Test-Path (Join-Path $candidate 'Oxide.Core.dll')) { return (Resolve-Path $candidate).Path }
    }

    # -Force: on Linux a folder whose name starts with a dot is hidden, and the Oxide package
    # puts Oxide in oxide/.oxide.
    $found = Get-ChildItem $FerriteRoot -Recurse -Force -Filter 'Oxide.Core.dll' -File -ErrorAction SilentlyContinue |
            Select-Object -First 1
    if ($found) { return $found.DirectoryName }
    return $null
}

function Invoke-FerriteDepotSync
{
    <#
        Downloads from Steam the files of one branch of the Rust dedicated server whose path
        matches $FileRegex, into $Destination. DepotDownloader keeps its manifests in
        $Destination\.DepotDownloader, which is how a later run fetches only what changed.
    #>
    param(
        [Parameter(Mandatory = $true)] [string]$ToolsDir,
        [Parameter(Mandatory = $true)] [string]$Branch,
        [Parameter(Mandatory = $true)] [string]$Platform,
        [Parameter(Mandatory = $true)] [string]$Destination,
        [Parameter(Mandatory = $true)] [string]$FileRegex
    )

    $depotDownloader = Resolve-FerriteDepotDownloader -ToolsDir $ToolsDir
    New-Item -ItemType Directory -Force $Destination | Out-Null

    # The file list sits next to the download, not inside it: DepotDownloader would otherwise
    # see it as a stray file of the depot.
    $fileList = "$Destination.filelist.txt"
    Set-Content -Path $fileList -Value "regex:$FileRegex" -Encoding ascii

    Write-Host "Downloading Rust ($Branch, $Platform) from Steam into $Destination ..." -ForegroundColor Cyan
    & $depotDownloader -app $script:RustAppId -branch $Branch -os $Platform -osarch 64 `
        -dir $Destination -filelist $fileList | Out-Host
    if ($LASTEXITCODE -ne 0)
    {
        throw "DepotDownloader failed with exit code $LASTEXITCODE while downloading Rust $Branch"
    }
}

function Install-FerriteOxidePackage
{
    # Downloads a build of Oxide (the artifacts branch: 'ferrite' or 'release') and extracts it
    # over the server root, as a server installation does.
    param(
        [Parameter(Mandatory = $true)] [string]$Root,
        [Parameter(Mandatory = $true)] [string]$Platform,
        [Parameter(Mandatory = $true)] [string]$Branch,
        [Parameter(Mandatory = $true)] [string]$Description
    )

    $name = 'Oxide.Rust.zip'
    if ($Platform -eq 'linux') { $name = 'Oxide.Rust-linux.zip' }
    $uri = "$script:OxideArtifactsUrl/$Branch/$name"
    $archive = Join-Path (Split-Path $Root -Parent) ("download-{0}.zip" -f [guid]::NewGuid().ToString('N'))

    Write-Host "Downloading $Description into $Root ..." -ForegroundColor Cyan
    Write-Host "  from $uri"
    Write-Host '  the source publishes no hash: download not verified' -ForegroundColor Yellow
    try
    {
        Invoke-FerriteDownload -Uri $uri -OutFile $archive

        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [System.IO.Compression.ZipFile]::OpenRead($archive)
        try
        {
            $hasCore = @($zip.Entries | Where-Object { $_.Name -eq 'Oxide.Core.dll' }).Count -gt 0
        }
        finally
        {
            $zip.Dispose()
        }
        if (-not $hasCore)
        {
            throw "The Oxide package $uri contains no Oxide.Core.dll"
        }

        [System.IO.Compression.ZipFile]::ExtractToDirectory($archive, $Root, $true)
    }
    finally
    {
        if (Test-Path $archive) { Remove-Item $archive -Force }
    }
}

function Resolve-FerriteServerSdk
{
    <#
        Root of the Ferrite SDK in porting/sdk/ferrite-<platform>: bin with the server DLLs and
        the Oxide folder. Downloaded when missing, refreshed with -Update.
    #>
    param(
        [Parameter(Mandatory = $true)] [string]$SdkDir,
        [Parameter(Mandatory = $true)] [string]$ToolsDir,
        [ValidateSet('linux', 'windows')] [string]$Platform = 'linux',
        [switch]$Update
    )

    $root = Join-Path $SdkDir "ferrite-$Platform"
    $engine = [System.IO.Path]::Combine($root, 'bin', 'Ferrite.Engine.dll')

    $synced = $false
    if ($Update -or -not (Test-Path $engine))
    {
        Invoke-FerriteDepotSync -ToolsDir $ToolsDir -Branch 'new-engine' -Platform $Platform `
            -Destination $root -FileRegex '^bin[\\/][^\\/]+\.dll$'
        if (-not (Test-Path $engine))
        {
            throw "The Steam download left no bin/Ferrite.Engine.dll in $root"
        }
        $synced = $true
    }

    # After a Steam download Oxide goes back on top: its package may replace files of bin.
    if ($synced -or -not (Get-FerriteOxideDir -FerriteRoot $root))
    {
        Install-FerriteOxidePackage -Root $root -Platform $Platform -Branch 'ferrite' -Description 'Oxide for Ferrite'
        if (-not (Get-FerriteOxideDir -FerriteRoot $root))
        {
            throw "The Oxide package left no Oxide.Core.dll in $root"
        }
    }

    return $root
}

function Resolve-UnityServerSdk
{
    <#
        RustDedicated_Data/Managed of the Unity SDK in porting/sdk/unity-<platform>, with the
        DLLs of the public branch and Oxide for Unity. Downloaded when missing, refreshed with
        -Update.
    #>
    param(
        [Parameter(Mandatory = $true)] [string]$SdkDir,
        [Parameter(Mandatory = $true)] [string]$ToolsDir,
        [ValidateSet('linux', 'windows')] [string]$Platform = 'linux',
        [switch]$Update
    )

    $root = Join-Path $SdkDir "unity-$Platform"
    $managed = [System.IO.Path]::Combine($root, 'RustDedicated_Data', 'Managed')

    $synced = $false
    if ($Update -or -not (Test-Path (Join-Path $managed 'UnityEngine.CoreModule.dll')))
    {
        Invoke-FerriteDepotSync -ToolsDir $ToolsDir -Branch 'public' -Platform $Platform `
            -Destination $root -FileRegex '^RustDedicated_Data[\\/]Managed[\\/][^\\/]+\.dll$'
        if (-not (Test-Path (Join-Path $managed 'UnityEngine.CoreModule.dll')))
        {
            throw "The Steam download left no RustDedicated_Data/Managed/UnityEngine.CoreModule.dll in $root"
        }
        $synced = $true
    }

    # Oxide for Unity installs itself into Managed. An SDK downloaded before Oxide was part of
    # it gets Oxide here, without downloading Rust again.
    $oxideReferences = Join-Path $managed 'Oxide.References.dll'
    if ($synced -or -not (Test-Path $oxideReferences))
    {
        Install-FerriteOxidePackage -Root $root -Platform $Platform -Branch 'release' -Description 'Oxide for Unity'
        if (-not (Test-Path $oxideReferences))
        {
            throw "The Oxide package left no RustDedicated_Data/Managed/Oxide.References.dll in $root"
        }
    }

    return $managed
}
