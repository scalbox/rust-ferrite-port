<#
.SYNOPSIS
    Converts Oxide extensions compiled against Unity (e.g. Oxide.Ext.MyExtension.dll) so they run on Ferrite.

.DESCRIPTION
    The launcher for Windows: it runs common/Convert-ExtensionToFerrite.ps1 with the same
    parameters. On Linux, use Convert-ExtensionToFerrite.sh instead.

    For the parameters and the examples, run it with -Help.

.EXAMPLE
    .\Convert-ExtensionToFerrite.ps1 -Help

    Shows the full help.

.EXAMPLE
    .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions

    Converts every Oxide.Ext.*.dll in the folder and writes them to porting\ferrite-dll.
#>

# It runs on Windows PowerShell 5.1 too: the script in common relaunches itself with pwsh on
# .NET 11 when needed. No param block: the parameters reach it as they were given.
& ([System.IO.Path]::Combine($PSScriptRoot, 'common', 'Convert-ExtensionToFerrite.ps1')) @args
exit $LASTEXITCODE
