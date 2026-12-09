<#
.SYNOPSIS
    Loads Ferrite's official fixer (Ferrite.Mods.Fix.dll) in an isolated load context.

.DESCRIPTION
    Not a script to run: Convert-PluginToFerrite.ps1 and Convert-ExtensionToFerrite.ps1
    dot-source it from the lib folder.

    Ferrite ships in bin the fixer that Oxide runs when it loads a plugin or an extension:
    Ferrite.Mods.ModFix, with FixSource for sources and FixAssembly for DLLs. It runs on
    Roslyn 5.12 and Mono.Cecil 0.11.6, both in bin.

    pwsh 7 is self-contained and carries its own Roslyn (5.9) among the platform assemblies: in
    the default context that one always wins, and Ferrite.Mods.Fix fails with
    FileNotFoundException on Microsoft.CodeAnalysis 5.12. So everything in bin is loaded into a
    dedicated AssemblyLoadContext, which looks in bin first and leaves to the default context
    only what bin does not have, that is the .NET base library.

    The contextual reflection scope is entered as well: Roslyn Workspaces loads its MEF
    services with Assembly.Load by name, and without that scope those loads would land in the
    default context. Close it with Close-FerriteModFix when done, or it stays active in the
    session that ran the script.
#>

# Two blank lines between the help and the first function: with only one, Get-Help would
# attach the help to the function instead of the file.

function Initialize-FerriteModFix
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$FerriteBin,

        # Folders searched after bin: the Oxide folder, for Oxide.Publicize and Oxide.References.
        [string[]]$ProbeFolders = @()
    )

    if (-not (Test-Path (Join-Path $FerriteBin 'Ferrite.Mods.Fix.dll')))
    {
        throw "Ferrite.Mods.Fix.dll not found in $FerriteBin"
    }

    $folders = @((Resolve-Path $FerriteBin).Path) + @($ProbeFolders | Where-Object { Test-Path $_ } | ForEach-Object { (Resolve-Path $_).Path })

    # The type stays defined for the whole session: running the script a second time must not
    # compile it again, because Add-Type refuses a type that already exists.
    if (-not ('RustFerritePort.FerriteModFixContext' -as [type]))
    {
        Add-Type -TypeDefinition @'
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace RustFerritePort
{
    // Context that resolves from Ferrite's folders (bin, then the Oxide folder) before anything else.
    public sealed class FerriteModFixContext : AssemblyLoadContext
    {
        private readonly string[] _folders;

        public FerriteModFixContext(string[] folders) : base("ferrite-modfix", false)
        {
            _folders = folders;
        }

        protected override Assembly Load(AssemblyName name)
        {
            // Neither folder holds copies of the base library (checked: the only System.*.dll
            // files in bin are System.Composition.*, System.ClientModel, System.IO.Hashing and
            // System.Memory.Data, which .NET does not have): whatever is missing goes to the default.
            foreach (var folder in _folders)
            {
                string path = Path.Combine(folder, name.Name + ".dll");
                if (File.Exists(path)) return LoadFromAssemblyPath(path);
            }

            return null;
        }
    }
}
'@
    }

    $context = [RustFerritePort.FerriteModFixContext]::new([string[]]$folders)
    $scope = $context.EnterContextualReflection()
    $assembly = $context.LoadFromAssemblyPath((Join-Path (Resolve-Path $FerriteBin).Path 'Ferrite.Mods.Fix.dll'))

    return [pscustomobject]@{
        Context  = $context
        Scope    = $scope
        Assembly = $assembly
        ModFix   = $assembly.GetType('Ferrite.Mods.ModFix', $true)
        Bin      = (Resolve-Path $FerriteBin).Path
    }
}

function Close-FerriteModFix
{
    param($ModFixHost)

    if ($ModFixHost -and $ModFixHost.Scope)
    {
        $ModFixHost.Scope.Dispose()
    }
}

function Invoke-FerriteAssemblyCheck
{
    <#
        Passes a DLL to ModFix.FixAssembly, the same call Oxide makes on Ferrite when it loads an
        extension. Returns Ferrite's result as it is: Refused true means the server will not load
        it, Changed true that it will load it only after fixing it itself (and will say so in the
        log with a warning).
    #>
    param(
        [Parameter(Mandatory = $true)] $ModFixHost,
        [Parameter(Mandatory = $true)] [string]$Path,
        [string[]]$References = @()
    )

    $optionsType = $ModFixHost.Assembly.GetType('Ferrite.Mods.AssemblyFixOptions', $true)
    $options = [Activator]::CreateInstance($optionsType)
    foreach ($reference in $References)
    {
        if (Test-Path $reference) { $options.References.Add((Resolve-Path $reference).Path) }
    }

    $method = $ModFixHost.ModFix.GetMethods() |
            Where-Object { $_.Name -eq 'FixAssembly' -and $_.GetParameters().Count -eq 2 }
    $bytes = [System.IO.File]::ReadAllBytes((Resolve-Path $Path).Path)

    # @(,$bytes) keeps PowerShell from unrolling the byte array into one argument per byte.
    return $method.Invoke($null, @(, $bytes) + @($options))
}
