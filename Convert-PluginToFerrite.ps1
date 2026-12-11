<#
.SYNOPSIS
    Fixes the sources of Oxide plugins written for Unity so that they compile on Ferrite.

.DESCRIPTION
    The launcher for Windows: it runs common/Convert-PluginToFerrite.ps1 with the same
    parameters. On Linux, use Convert-PluginToFerrite.sh instead.

    For the parameters and the examples, run it with -Help.

.EXAMPLE
    .\Convert-PluginToFerrite.ps1 -Help

    Shows the full help.

.EXAMPLE
    .\Convert-PluginToFerrite.ps1 -Path D:\Plugins

    Fixes every .cs file in the folder and writes them to porting\ferrite-plugins.
#>

# It runs on Windows PowerShell 5.1 too: the script in common relaunches itself with pwsh on
# .NET 11 when needed. No param block: the parameters reach it as they were given.
& ([System.IO.Path]::Combine($PSScriptRoot, 'common', 'Convert-PluginToFerrite.ps1')) @args
exit $LASTEXITCODE
