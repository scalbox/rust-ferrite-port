<#
.SYNOPSIS
    What the Ferrite converters download and look for on Windows.

.DESCRIPTION
    Not a script to run: the converters in the common folder dot-source it when they run on
    Windows, before common/FerriteToolchain.ps1, which uses it to choose the portable tools:
    the win-x64 builds of PowerShell, of the .NET runtime and of DepotDownloader.

    This file must stay readable and runnable by Windows PowerShell 5.1: it is loaded before
    the script relaunches itself with pwsh on .NET 11. No ternary operators, no '??', no '&&'.
#>

# Two blank lines between the help and the first function: with only one, Get-Help would
# attach the help to the function instead of the file.

function Get-FerritePlatform
{
    $dotnetRoots = @()
    if ($env:DOTNET_ROOT) { $dotnetRoots += $env:DOTNET_ROOT }
    if ($env:ProgramFiles) { $dotnetRoots += (Join-Path $env:ProgramFiles 'dotnet') }

    return [pscustomobject]@{
        Name                 = 'Windows'
        Rid                  = 'win-x64'
        ExecutableSuffix     = '.exe'
        # Asset of the PowerShell releases on GitHub, and name of the .NET runtime in Microsoft's
        # release metadata, which lists other packs (apphost, ...) under the same rid.
        PwshAsset            = 'PowerShell-*-win-x64.zip'
        RuntimeArchive       = 'dotnet-runtime-*.zip'
        DepotDownloaderAsset = 'DepotDownloader-windows-x64.zip'
        # Folders where .NET is installed system-wide: the runtime is looked for in their
        # shared/Microsoft.NETCore.App before porting/tools/dotnet.
        DotnetRoots          = $dotnetRoots
    }
}

function Set-FerriteExecutable
{
    # Nothing to do on Windows: an .exe runs as it is extracted.
    param([Parameter(Mandatory = $true)] [string]$Path)
}
