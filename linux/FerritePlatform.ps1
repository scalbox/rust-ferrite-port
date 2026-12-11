<#
.SYNOPSIS
    What the Ferrite converters download and look for on Linux.

.DESCRIPTION
    Not a script to run: the converters in the common folder dot-source it when they run on
    Linux, before common/FerriteToolchain.ps1, which uses it to choose the portable tools: the
    linux-x64 builds of PowerShell, of the .NET runtime and of DepotDownloader.

    The system libraries those tools need (ICU, OpenSSL, ...) and pwsh itself are seen to by
    linux/bootstrap.sh, which the Convert-*.sh launchers run before starting the converter.
#>

# Two blank lines between the help and the first function: with only one, Get-Help would
# attach the help to the function instead of the file.

function Get-FerritePlatform
{
    $architecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    if ($architecture -ne [System.Runtime.InteropServices.Architecture]::X64)
    {
        throw "Only x86_64 Linux is supported, this system is $architecture"
    }

    # The usual places of a system-wide .NET: Microsoft's packages and script, the distribution
    # packages (Debian/Ubuntu, Fedora/RHEL, Arch) and a per-user install.
    $dotnetRoots = @()
    if ($env:DOTNET_ROOT) { $dotnetRoots += $env:DOTNET_ROOT }
    $dotnetRoots += '/usr/share/dotnet', '/usr/lib/dotnet', '/usr/lib64/dotnet', '/opt/dotnet'
    if ($env:HOME) { $dotnetRoots += (Join-Path $env:HOME '.dotnet') }

    return [pscustomobject]@{
        Name                 = 'Linux'
        Rid                  = 'linux-x64'
        ExecutableSuffix     = ''
        # Asset of the PowerShell releases on GitHub, and name of the .NET runtime in Microsoft's
        # release metadata, which lists other packs (apphost, ...) under the same rid.
        PwshAsset            = 'powershell-*-linux-x64.tar.gz'
        RuntimeArchive       = 'dotnet-runtime-*.tar.gz'
        DepotDownloaderAsset = 'DepotDownloader-linux-x64.zip'
        DotnetRoots          = $dotnetRoots
    }
}

function Set-FerriteExecutable
{
    # A zip does not always carry the executable bit: it is set here, as chmod +x would.
    param([Parameter(Mandatory = $true)] [string]$Path)

    $mode = [System.IO.File]::GetUnixFileMode($Path)
    $execute = [System.IO.UnixFileMode]::UserExecute -bor [System.IO.UnixFileMode]::GroupExecute -bor [System.IO.UnixFileMode]::OtherExecute
    [System.IO.File]::SetUnixFileMode($Path, $mode -bor $execute)
}
