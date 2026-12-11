<#
.SYNOPSIS
    Provides the Ferrite converters with the tools they need, downloading portable copies into
    porting/tools when the system lacks them.

.DESCRIPTION
    Not a script to run: the converters in this folder dot-source it, after the platform file
    of the system they run on (win/FerritePlatform.ps1 or linux/FerritePlatform.ps1), which says
    what to download and where to look.

    The converters need three things that no SDK provides:

      - pwsh on .NET 11. The scripts load Ferrite's assemblies, which target net11.0, into their
        own process: a host on an older runtime cannot load them. When the script runs on a
        different host (Windows PowerShell 5.1, a pwsh on .NET 10, ...) a suitable pwsh is
        looked for on the system, then in porting/tools/<rid>/pwsh; if there is none, the
        official PowerShell archive is downloaded from GitHub and the script is relaunched with
        it. On Linux the launcher (Convert-*.sh) has already done this before starting the
        script.
      - the Microsoft.NETCore.App 11 runtime, whose assemblies are the base-library references
        for compiling. It is looked for where the platform installs .NET, then in
        porting/tools/<rid>/dotnet; if it is missing, the official Microsoft archive is
        downloaded.
      - DepotDownloader, which fetches from Steam only the server DLLs the converters need
        (see FerriteSdk.ps1). It is downloaded from its GitHub releases into
        porting/tools/<rid>/depotdownloader.

    All of them are portable: they are extracted into porting/tools and nothing is installed on
    the system. A download is checked against the hash its source publishes, when the source
    publishes one, before it is extracted.

    <rid> is the system the converter runs on, win-x64 or linux-x64: each tool is built for one
    system, so Windows and Linux working on the same project folder (WSL, dual boot, a network
    share) keep their own copies and never replace each other's.

    This file must stay readable and runnable by Windows PowerShell 5.1: it is what relaunches
    the script when the host is not suitable. No ternary operators, no '??', no '&&'.
#>

# Two blank lines between the help and the first function: with only one, Get-Help would
# attach the help to the function instead of the file.

function Test-FerriteHost
{
    # The runtime is what matters: Ferrite's assemblies ask for System.Runtime 11.
    return ($PSVersionTable.PSEdition -eq 'Core') -and ([Environment]::Version.Major -ge 11)
}

function Invoke-FerriteDownload
{
    param(
        [Parameter(Mandatory = $true)] [string]$Uri,
        [Parameter(Mandatory = $true)] [string]$OutFile
    )

    # Windows PowerShell 5.1 starts with TLS 1.0, which GitHub and Microsoft refuse.
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $previous = $ProgressPreference
    # The Invoke-WebRequest progress bar slows the download down by an order of magnitude.
    $ProgressPreference = 'SilentlyContinue'
    try
    {
        Invoke-WebRequest -Uri $Uri -OutFile $OutFile -UseBasicParsing -Headers @{ 'User-Agent' = 'rust-ferrite-port' }
    }
    finally
    {
        $ProgressPreference = $previous
    }
}

function Get-FerriteJson
{
    param([Parameter(Mandatory = $true)] [string]$Uri)

    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    return Invoke-RestMethod -Uri $Uri -UseBasicParsing -Headers @{ 'User-Agent' = 'rust-ferrite-port' }
}

function Get-FerritePlatformToolsDir
{
    # Folder of the portable tools of the system the converter runs on: <ToolsDir>/<rid>.
    param([Parameter(Mandatory = $true)] [string]$ToolsDir)

    return (Join-Path $ToolsDir (Get-FerritePlatform).Rid)
}

function Remove-FerriteStaleStaging
{
    <#
        Removes the staging folders (<destination>.partial-<process id>) that an interrupted
        run left next to $Destination, but not those of a run still going on at the same time.
        A folder that cannot be removed is left where it is: each run extracts into its own.
    #>
    param([Parameter(Mandatory = $true)] [string]$Destination)

    $parent = Split-Path $Destination -Parent
    $prefix = (Split-Path $Destination -Leaf) + '.partial'
    Get-ChildItem $parent -Directory -Force -ErrorAction SilentlyContinue |
            Where-Object { $_.Name.StartsWith($prefix) } |
            ForEach-Object {
                $owner = 0
                if ($_.Name -match '-(\d+)$') { $owner = [int]$Matches[1] }
                if ($owner -ne 0 -and $owner -ne $PID -and (Get-Process -Id $owner -ErrorAction SilentlyContinue)) { return }
                try { Remove-Item $_.FullName -Recurse -Force -ErrorAction Stop } catch { }
            }
}

function Install-FerritePortableArchive
{
    <#
        Downloads a .zip or .tar.gz archive, checks its hash and extracts it into $Destination.
        It is extracted into a temporary folder next to it and renamed only at the end: an
        interrupted download never leaves a half-written folder that would look valid the next
        time. The temporary folder is named after the process, so that two runs started at the
        same time do not extract into the same one.
    #>
    param(
        [Parameter(Mandatory = $true)] [string]$Uri,
        [Parameter(Mandatory = $true)] [string]$Destination,
        [Parameter(Mandatory = $true)] [string]$Description,
        [string]$HashAlgorithm,
        [string]$ExpectedHash
    )

    $isTar = $Uri -like '*.tar.gz'
    $extension = '.zip'
    if ($isTar) { $extension = '.tar.gz' }

    $parent = Split-Path $Destination -Parent
    New-Item -ItemType Directory -Force $parent | Out-Null
    $archive = Join-Path $parent ("download-{0}{1}" -f [guid]::NewGuid().ToString('N'), $extension)
    $staging = "$Destination.partial-$PID"
    Remove-FerriteStaleStaging -Destination $Destination

    Write-Host "Downloading $Description into $Destination ..." -ForegroundColor Cyan
    Write-Host "  from $Uri"
    try
    {
        Invoke-FerriteDownload -Uri $Uri -OutFile $archive

        if ($ExpectedHash)
        {
            $actual = (Get-FileHash -Path $archive -Algorithm $HashAlgorithm).Hash
            if ($actual -ne $ExpectedHash)
            {
                throw "Hash mismatch for ${Uri}: expected $ExpectedHash, got $actual"
            }
            Write-Host "  $HashAlgorithm hash verified"
        }
        else
        {
            Write-Host "  the source publishes no hash: download not verified" -ForegroundColor Yellow
        }

        if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
        if ($isTar)
        {
            # tar keeps the executable bit of the files, which a .tar.gz for Linux relies on.
            New-Item -ItemType Directory -Force $staging | Out-Null
            & tar -xzf $archive -C $staging
            if ($LASTEXITCODE -ne 0)
            {
                throw "tar could not extract $archive (exit code $LASTEXITCODE)"
            }
        }
        else
        {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            [System.IO.Compression.ZipFile]::ExtractToDirectory($archive, $staging)
        }

        if (Test-Path $Destination) { Remove-Item $Destination -Recurse -Force }
        Rename-Item $staging (Split-Path $Destination -Leaf)
    }
    finally
    {
        if (Test-Path $archive) { Remove-Item $archive -Force }
        if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
    }
}

function Get-FerriteGitHubAssetHash
{
    # SHA-256 of a GitHub release asset, from the 'digest' field GitHub fills in for newer
    # releases; $null when the release predates it.
    param($Asset)

    if ($Asset.digest -and $Asset.digest -like 'sha256:*')
    {
        return $Asset.digest.Substring(7).ToUpperInvariant()
    }
    return $null
}

function Get-FerritePwshRuntimeMajor
{
    # Major version of the runtime a pwsh runs on, or 0 if it does not start.
    param([Parameter(Mandatory = $true)] [string]$PwshPath)

    try
    {
        $output = & $PwshPath -NoProfile -NonInteractive -Command '[Environment]::Version.Major' 2>$null
        return [int]($output | Select-Object -Last 1)
    }
    catch
    {
        return 0
    }
}

function Install-FerritePwsh
{
    param([Parameter(Mandatory = $true)] [string]$ToolsDir)

    $platform = Get-FerritePlatform

    # The latest stable release: from 7.7 on, PowerShell runs on .NET 11. It is checked again
    # after extraction anyway, because the version number alone does not guarantee it.
    $releases = Get-FerriteJson 'https://api.github.com/repos/PowerShell/PowerShell/releases?per_page=30'
    $candidates = foreach ($release in $releases)
    {
        if ($release.prerelease -or $release.draft) { continue }
        $version = $null
        if (-not [version]::TryParse(($release.tag_name -replace '^v', ''), [ref]$version)) { continue }
        if ($version -lt [version]'7.7') { continue }
        $asset = $release.assets | Where-Object { $_.name -like $platform.PwshAsset } | Select-Object -First 1
        if ($asset) { [pscustomobject]@{ Version = $version; Asset = $asset } }
    }
    $chosen = $candidates | Sort-Object Version -Descending | Select-Object -First 1
    if (-not $chosen)
    {
        throw "No stable PowerShell 7.7+ release with a $($platform.PwshAsset) archive found on GitHub"
    }

    $destination = Join-Path (Get-FerritePlatformToolsDir $ToolsDir) 'pwsh'
    Install-FerritePortableArchive -Uri $chosen.Asset.browser_download_url -Destination $destination `
        -Description "portable PowerShell $($chosen.Version)" -HashAlgorithm 'SHA256' `
        -ExpectedHash (Get-FerriteGitHubAssetHash $chosen.Asset)

    $pwsh = Join-Path $destination ('pwsh' + $platform.ExecutableSuffix)
    Set-FerriteExecutable $pwsh
    if ((Get-FerritePwshRuntimeMajor $pwsh) -lt 11)
    {
        throw "The downloaded PowerShell $($chosen.Version) does not run on .NET 11"
    }
    return $pwsh
}

function Resolve-FerriteHost
{
    <#
        Returns $null if the current host is suitable, otherwise the path of a pwsh on .NET 11
        to relaunch the script with: the system one, the one in porting/tools/<rid>/pwsh, or
        one downloaded there for the purpose.
    #>
    param([Parameter(Mandatory = $true)] [string]$ToolsDir)

    if (Test-FerriteHost) { return $null }

    Write-Host "This host ($($PSVersionTable.PSEdition) $($PSVersionTable.PSVersion), .NET $([Environment]::Version)) cannot load Ferrite's assemblies: pwsh on .NET 11 is needed." -ForegroundColor Yellow

    $platform = Get-FerritePlatform
    $candidates = @()
    $system = Get-Command 'pwsh' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($system) { $candidates += $system.Source }
    $portable = [System.IO.Path]::Combine((Get-FerritePlatformToolsDir $ToolsDir), 'pwsh', 'pwsh' + $platform.ExecutableSuffix)
    if (Test-Path $portable) { $candidates += $portable }

    foreach ($candidate in $candidates)
    {
        if ((Get-FerritePwshRuntimeMajor $candidate) -ge 11) { return $candidate }
    }

    return Install-FerritePwsh -ToolsDir $ToolsDir
}

function Invoke-FerriteScriptInHost
{
    <#
        Relaunches the script with the given pwsh and the same parameters, and returns its exit
        code. Lists are passed joined with commas: the scripts split them themselves.
    #>
    param(
        [Parameter(Mandatory = $true)] [string]$PwshPath,
        [Parameter(Mandatory = $true)] [string]$ScriptPath,
        [Parameter(Mandatory = $true)] $Parameters,
        [long]$RunStart = 0
    )

    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $ScriptPath)
    foreach ($name in $Parameters.Keys)
    {
        $value = $Parameters[$name]
        if ($value -is [System.Management.Automation.SwitchParameter])
        {
            if ($value.IsPresent) { $arguments += "-$name" }
        }
        elseif ($value -is [array])
        {
            $arguments += "-$name"
            $arguments += ($value -join ',')
        }
        else
        {
            $arguments += "-$name"
            $arguments += [string]$value
        }
    }

    Write-Host "Relaunching with $PwshPath" -ForegroundColor Cyan
    Write-Host ''
    # The child counts its total time from this script's start. The variable is set only around
    # the call: this process may be the user's own PowerShell, which must not keep it.
    $previousStart = $env:FERRITE_CONVERT_START
    if ($RunStart -gt 0) { $env:FERRITE_CONVERT_START = [string]$RunStart }
    try
    {
        # Out-Host: otherwise the child's output would become this function's return value,
        # along with the exit code.
        & $PwshPath @arguments | Out-Host
        $exitCode = $LASTEXITCODE
    }
    finally
    {
        $env:FERRITE_CONVERT_START = $previousStart
    }
    return $exitCode
}

function Get-FerriteRunStart
{
    <#
        When the run started, in Unix milliseconds: now, or the start passed in
        FERRITE_CONVERT_START by the Linux launcher (which first installs what is missing) or by
        the script that relaunched this one.
    #>
    $now = Get-FerriteClock
    $passed = [long]0
    if ([long]::TryParse([string]$env:FERRITE_CONVERT_START, [ref]$passed) -and $passed -gt 0 -and $passed -le $now)
    {
        return $passed
    }
    return $now
}

function Get-FerriteClock
{
    <#
        Now, in Unix milliseconds: the unit of the run's start.
    #>
    return [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
}

function Format-FerriteDuration
{
    <#
        A duration in milliseconds as hh:mm:ss.
    #>
    param(
        [Parameter(Mandatory = $true)] [long]$Milliseconds
    )

    $duration = [TimeSpan]::FromMilliseconds([Math]::Max(0, $Milliseconds))
    return ('{0:00}:{1:00}:{2:00}' -f [Math]::Floor($duration.TotalHours), $duration.Minutes, $duration.Seconds)
}

function Write-FerriteRunTimes
{
    <#
        Prints, below the summary, the time spent on the files (conversion or verification) and
        the time of the whole run, setup and downloads included, as hh:mm:ss.
    #>
    param(
        [Parameter(Mandatory = $true)] [long]$RunStart,
        [Parameter(Mandatory = $true)] [long]$WorkStart,
        [Parameter(Mandatory = $true)] [long]$WorkEnd,
        [Parameter(Mandatory = $true)] [string]$WorkName
    )

    $workLabel = $WorkName.Substring(0, 1).ToUpperInvariant() + $WorkName.Substring(1) + ' time:'
    $totalLabel = 'Total time:'
    $width = [Math]::Max($workLabel.Length, $totalLabel.Length)
    Write-Host ('{0} {1}' -f $workLabel.PadRight($width), (Format-FerriteDuration ($WorkEnd - $WorkStart)))
    Write-Host ('{0} {1} (setup, downloads and {2})' -f $totalLabel.PadRight($width),
        (Format-FerriteDuration ((Get-FerriteClock) - $RunStart)), $WorkName)
}

function Resolve-FerriteRuntimeDir
{
    <#
        Folder of Microsoft.NETCore.App 11.* to use as references: the one installed on the
        system, then the portable one in porting/tools/<rid>/dotnet, otherwise it is downloaded
        there.
    #>
    param([Parameter(Mandatory = $true)] [string]$ToolsDir)

    $platform = Get-FerritePlatform
    $destination = Join-Path (Get-FerritePlatformToolsDir $ToolsDir) 'dotnet'
    $roots = @($platform.DotnetRoots) + @($destination)
    foreach ($root in $roots)
    {
        if (-not $root) { continue }
        $shared = [System.IO.Path]::Combine($root, 'shared', 'Microsoft.NETCore.App')
        $found = Get-ChildItem $shared -Directory -Filter '11.*' -ErrorAction SilentlyContinue |
                Sort-Object { [version]($_.Name -replace '-.*$', '') } -Descending |
                Select-Object -First 1 -ExpandProperty FullName
        if ($found) { return $found }
    }

    Write-Host 'Microsoft.NETCore.App 11 runtime not found on the system nor in porting/tools.' -ForegroundColor Yellow
    $metadata = Get-FerriteJson 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/11.0/releases.json'
    $latest = [string]$metadata.'latest-runtime'
    $release = $metadata.releases | Where-Object { $_.runtime -and $_.runtime.version -eq $latest } | Select-Object -First 1
    $file = $null
    if ($release)
    {
        $file = $release.runtime.files |
                Where-Object { $_.rid -eq $platform.Rid -and $_.name -like $platform.RuntimeArchive } |
                Select-Object -First 1
    }
    if (-not $file)
    {
        throw "No $($platform.Rid) archive ($($platform.RuntimeArchive)) for .NET runtime $latest in the release metadata"
    }

    Install-FerritePortableArchive -Uri $file.url -Destination $destination -Description "portable .NET runtime $latest" `
        -HashAlgorithm 'SHA512' -ExpectedHash ([string]$file.hash).ToUpperInvariant()

    $found = [System.IO.Path]::Combine($destination, 'shared', 'Microsoft.NETCore.App', $latest)
    if (-not (Test-Path $found))
    {
        throw "The downloaded .NET runtime has no shared/Microsoft.NETCore.App/$latest folder"
    }
    return $found
}

function Resolve-FerriteDepotDownloader
{
    <#
        Path of DepotDownloader in porting/tools/<rid>/depotdownloader, downloaded there from
        the latest GitHub release when missing. The build for each platform is self-contained:
        it needs no .NET runtime of its own.
    #>
    param([Parameter(Mandatory = $true)] [string]$ToolsDir)

    $platform = Get-FerritePlatform
    $destination = Join-Path (Get-FerritePlatformToolsDir $ToolsDir) 'depotdownloader'
    $exe = Join-Path $destination ('DepotDownloader' + $platform.ExecutableSuffix)
    if (Test-Path $exe) { return $exe }

    $release = Get-FerriteJson 'https://api.github.com/repos/SteamRE/DepotDownloader/releases/latest'
    $asset = $release.assets | Where-Object { $_.name -eq $platform.DepotDownloaderAsset } | Select-Object -First 1
    if (-not $asset)
    {
        throw "No $($platform.DepotDownloaderAsset) in the DepotDownloader release $($release.tag_name)"
    }

    Install-FerritePortableArchive -Uri $asset.browser_download_url -Destination $destination `
        -Description "DepotDownloader $($release.tag_name)" -HashAlgorithm 'SHA256' `
        -ExpectedHash (Get-FerriteGitHubAssetHash $asset)

    if (-not (Test-Path $exe))
    {
        throw "The downloaded DepotDownloader has no $(Split-Path $exe -Leaf)"
    }
    Set-FerriteExecutable $exe
    return $exe
}
