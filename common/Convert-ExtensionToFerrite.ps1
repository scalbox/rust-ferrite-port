<#
.SYNOPSIS
    Converts Oxide extensions compiled against Unity (e.g. Oxide.Ext.MyExtension.dll) so they run on Ferrite.

.DESCRIPTION
    Ferrite (Rust on .NET 11) does not contain UnityEngine: it reproduces the same APIs with the
    same type names, but in other assemblies and namespaces. UnityEngine.Vector3 becomes
    Ferrite.Vector3 in Ferrite.Engine.Math, UnityWebRequest becomes
    Ferrite.Networking.UnityWebRequest in Ferrite.Engine, Unity.Mathematics.float3 becomes
    Ferrite.Mathematics.float3, and so on.

    An extension compiled for Unity therefore does not load on Ferrite: its calls into the game
    look for signatures with UnityEngine types that do not exist there. Copying the Unity DLLs to
    the server does not help: it introduces a second Vector3, breaks the compilation of every
    plugin ("'Vector3' is an ambiguous reference"), and the game still does not accept it.

    The script works on the binary with Mono.Cecil, without sources:

      0. Moves to the top level the types an obfuscator has nested inside <Module>, the global
         type. Mono accepts them; CoreCLR rejects the whole assembly at load time ("Enclosing
         type(s) not found"). This happens to the original too, and Ferrite's fixer does not
         repair it. Several commercial extensions are obfuscated this way.
      1. Retargets every UnityEngine.* / Unity.* type reference to the Ferrite counterpart with
         the same name. When there is more than one candidate, the one in the matching
         namespace wins, then the one Ferrite's Assembly-CSharp uses, then the one outside the
         Stubs assemblies. The signatures of the game's methods follow on their own, because
         they point to the same type references.
      2. Neutralizes the Unity types Ferrite does not have: they become System.Object, and every
         call involving them becomes a no-op (it pops the arguments off the stack and returns
         the default value). The feature that used them stays degraded, and the script lists it.
         Unity's multipart forms are the exception: IMultipartFormSection,
         MultipartFormDataSection, MultipartFormFileSection and the UnityWebRequest methods that
         take them are rebuilt inside the extension, on Ferrite's own UnityWebRequest, with the
         same constructors and the same request body as Unity. An extension that sends files or
         messages to a Discord webhook this way keeps doing it.
      3. Aligns the version of the references with the assemblies present on Ferrite (Oxide.*,
         Facepunch.*, ...), and retargets the .NET library types that live in a different
         assembly on .NET 11 than on Mono: ValueWebSocketReceiveResult, looked up in System,
         lives in System.Net.WebSockets on Ferrite's runtime, and System.dll does not forward it.
      4. Checks that EVERY remaining type and member reference resolves against the Ferrite and
         Oxide assemblies and the .NET 11 runtime. Those that do not resolve are listed and
         block the write, unless -AllowUnresolved is given.
         It then adds IgnoresAccessChecksTo for every assembly whose non-public types or
         members the extension uses: it was compiled against Oxide's publicized Assembly-CSharp
         on Unity, and Mono does not check access. CoreCLR does, and without the attribute it
         rejects a type that implements an internal game interface, or a method that touches a
         private member.
         Last, it makes public the overrides of the game's non-public members in the assemblies
         Carbon publicizes when the server starts (Assembly-CSharp, Facepunch.*, Rust.*,
         Fleck): on Carbon their base member is public, an override that stays protected
         reduces access, and CoreCLR refuses the whole type ("Derived method ... cannot reduce
         access"). An override may widen access, so public works on Oxide too.
         It also moves to overloads the default values of .NET enums (StringComparison
         comparison = ...). Carbon rewrites each extension with Mono.Cecil when it loads it,
         without looking in .NET's own folder, and stops on such a default ("Failed to resolve
         System.StringComparison"). The parameter loses its default, and an overload without it
         calls the method with the same value: a plugin that leaves the argument out calls the
         overload, on Oxide and on Carbon. The old default stays on the parameter as
         [DefaultParameterValue(number)], which compilers ignore: Convert-PluginToFerrite.ps1
         reads it to complete a call that skips the parameter by naming a later argument.
         Virtual, generic and 'params' methods are left as they are and reported.
         It also moves to CSPlugin the calls of Plugin.AddCovalenceCommand and
         Plugin.AddUniversalCommand made by a class that derives from CSPlugin. Some Carbon
         builds have them in RustPlugin, not in Plugin ("Method not found: ...
         Plugin.AddCovalenceCommand"), and map CSPlugin to RustPlugin; on Oxide the call finds
         them in Plugin, the base class of CSPlugin.
         It removes the explicit override entries that name HandleAddedToManager or
         HandleRemovedFromManager of Plugin, CSPlugin or CSharpPlugin. Carbon has these methods
         only in RustPlugin, and CoreCLR refuses the whole extension ("Method not found: ...
         CSPlugin.HandleAddedToManager"). The method overrides by name anyway, so nothing
         changes on Oxide.
         It makes the calls that add a handler to an Oxide event, such as
         Plugin.OnRemovedFromManager, go through a helper that does not name the event's type:
         Carbon cannot load it ("Could not load type 'Oxide.Core.Event`2'"). Other uses of the
         event types are left as they are and reported.
         It makes the calls of ExtensionManager.RegisterLibrary go through a helper too. Carbon
         drops those calls, and the plugins that ask for the library get an empty object
         (NullReferenceException). The helper calls RegisterLibrary on Oxide, and on Carbon puts
         the library where GetLibrary looks for it.
      5. Passes the written file to Ferrite's official fixer (ModFix.FixAssembly, in
         Ferrite.Mods.Fix.dll), the same call Oxide makes on the server when it loads an
         extension, and reports its verdict: if it refuses the file (Refused), the server will
         not load it; if it still changes it (Changed), the server will load it only after
         fixing it itself.
      6. Loads the file into pwsh's .NET 11 runtime with LoadFromStream, as Oxide does on the
         server: the fixer looks only at references, and accepts even a file that CoreCLR then
         rejects.

    On its own, the official fixer refuses the more complex extensions: it stops on exactly what
    this script handles (Profiling.Recorder, neutralized; multipart sections, rebuilt;
    HashSetConverter, removed; the float2/float3 operators, relocated). The server already fixes
    the simpler extensions by itself at load time; converting them here makes them native and
    removes the warning from the log.

    No line of this block may start with a dot followed by a letter: Get-Help would take it for
    an unknown keyword and ignore the whole help. The .\ that opens each example is safe.

    The checks prove that the file loads and that every call finds its target, not that the
    target behaves as it does in Unity. The real verdict comes from using the extension on the
    server.

    The patched extension is a modified copy of a third-party product: use it only on your own
    server, never redistribute it. Regenerate it after every update of the original.

    Start it with Convert-ExtensionToFerrite.ps1 on Windows or Convert-ExtensionToFerrite.sh on
    Linux, in the project folder: both take the parameters below, and both run this script,
    which lives in the common folder. The C# engine is in common/UnityToFerritePatcher.cs.

.PARAMETER Path
    One or more DLLs to convert, compiled against Unity, or folders that contain them: from a
    folder, the Oxide.Ext.*.dll files are taken.

.PARAMETER OutputPath
    Folder to write to, keeping the same file name: Oxide loads extensions as Oxide.Ext.*.dll,
    and the name must be preserved. Default: porting/ferrite-dll in the project folder, created
    if missing. With a single input DLL it can also be the path of the file to write. It cannot
    be the original file.

.PARAMETER FerriteRoot
    Root of a Ferrite server with Oxide installed: the folder that holds bin and the Oxide folder
    (oxide or .oxide). Its bin folder also provides Mono.Cecil. Default: the Oxide SDK for
    Ferrite in -SdkDir, downloaded there on first use.

.PARAMETER UnityManaged
    Managed folder of a Unity-based Rust server with Oxide installed: it tells what the original
    types were (struct, interface, enum, Newtonsoft converter of Oxide), and it is the fallback
    source of Mono.Cecil when the Ferrite bin folder lacks it. Without Oxide there, a converter
    that only Oxide for Unity has (HashSetConverter, for example) stays unresolved and the
    extension is not written. Default: the Unity SDK in -SdkDir, downloaded there on first use
    (the public branch of Rust from Steam, DLLs only, plus Oxide for Unity).

.PARAMETER SdkDir
    Folder for the server assemblies the script downloads: the new-engine and public branches of
    Rust from Steam (DLLs only, through DepotDownloader), and the Ferrite and Unity builds of
    Oxide from downloads.oxidemod.com, in oxide-ferrite-linux and oxide-unity-linux. Default:
    porting/sdk in the project folder. Not used for what -FerriteRoot and -UnityManaged already
    provide.

.PARAMETER UpdateSdk
    Brings the SDK in -SdkDir up to date before converting: Steam sends only the files that
    changed, and the Oxide package is downloaded again. Without it, an SDK already present is
    used as it is.

.PARAMETER RuntimeDir
    Folder of the .NET runtime Ferrite runs on, used to check the calls into the base class
    library. Default: the most recent Microsoft.NETCore.App 11.* installed on the system, then
    the portable one in -ToolsDir; if neither exists, it is downloaded there.

.PARAMETER ToolsDir
    Folder for the portable tools: pwsh on .NET 11, the .NET 11 runtime and DepotDownloader,
    downloaded here on first use when the system lacks them. Default: porting/tools in the
    project folder. Each system keeps its tools in a subfolder of its own, win-x64 or
    linux-x64, so Windows and Linux can share the same folder. If the script starts under a
    host that cannot load the Ferrite assemblies (Windows PowerShell 5.1, a pwsh on .NET 10), it
    relaunches itself under the right pwsh. On Linux, Convert-ExtensionToFerrite.sh also
    installs pwsh here, and the system libraries it needs, before starting.

.PARAMETER VerifyOnly
    Analyzes and reports without writing anything. Run on a file already converted, it confirms
    that no Unity references and no unresolved members are left.

.PARAMETER AllowUnresolved
    Writes the file even if unresolved references remain. The code that uses them fails at
    runtime with MissingMethodException when it runs; the rest may work.

.PARAMETER Help
    Shows this help.

.EXAMPLE
    .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions

    Converts every Oxide.Ext.*.dll in the folder, without its subfolders, and writes them to
    porting\ferrite-dll, ready to copy to the server.

.EXAMPLE
    ./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions

    The same on Linux: the first run also installs the system libraries pwsh needs, asking for
    sudo when it is not run as root, and writes to porting/ferrite-dll.

.EXAMPLE
    .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions -OutputPath D:\Patch

    Same as above, but writes them to D:\Patch.

.EXAMPLE
    .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions,D:\MoreExtensions -OutputPath D:\Patch

    Converts the extensions of two folders together and writes them to D:\Patch.

.EXAMPLE
    .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions\Oxide.Ext.MyExtension.dll -OutputPath D:\Patch\Oxide.Ext.MyExtension.dll

    Converts MyExtension only, writing the file given.

.EXAMPLE
    .\Convert-ExtensionToFerrite.ps1 -Path porting\ferrite-dll -VerifyOnly

    Checks the converted files again: no Unity references, no unresolved members, and
    Ferrite's fixer has nothing to change.

.EXAMPLE
    .\Convert-ExtensionToFerrite.ps1 -Path D:\Server\oxide\.oxide\Oxide.Ext.MyExtension.dll -FerriteRoot D:\Server -OutputPath D:\Patch

    Converts using the assemblies of a real server instead of those of the SDK in porting\sdk.
#>
param(
    [string[]]$Path,

    [string]$OutputPath,

    [string]$FerriteRoot,

    [string]$UnityManaged,

    [string]$RuntimeDir,

    [string]$ToolsDir,

    [string]$SdkDir,

    [switch]$UpdateSdk,

    [switch]$VerifyOnly,

    [switch]$AllowUnresolved,

    [Alias('h')]
    [switch]$Help,

    # Without this catch-all, a wrong parameter would make the PowerShell binder fail before
    # the script is even entered, with an unreadable error.
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$RemainingArguments
)

$ErrorActionPreference = 'Stop'

# The default paths are computed here and not in the param block: Windows PowerShell 5.1 does
# not set $PSScriptRoot in parameter default values. This script lives in common: the project
# folder, where porting goes, is its parent.
$projectRoot = Split-Path $PSScriptRoot -Parent
if (-not $OutputPath) { $OutputPath = [System.IO.Path]::Combine($projectRoot, 'porting', 'ferrite-dll') }
if (-not $ToolsDir) { $ToolsDir = [System.IO.Path]::Combine($projectRoot, 'porting', 'tools') }
if (-not $SdkDir) { $SdkDir = [System.IO.Path]::Combine($projectRoot, 'porting', 'sdk') }

# --help and /? are not PowerShell parameters: they are taken for -Help, for whoever is used to
# them. --help lands in RemainingArguments; /? does not start with a dash, so PowerShell binds
# it to -Path, the first positional parameter.
if (@(@($RemainingArguments) + @($Path) | Where-Object { $_ -in '--help', '--h', '/?' }).Count -gt 0) {
    $Help = [switch]$true
}

if ($Help) {
    # Out-String applies the formatter: without it, the object returned by Get-Help would be
    # printed as a structure instead of readable text.
    Get-Help $PSCommandPath -Detailed | Out-String | Write-Host
    Write-Host "Full help: Get-Help `"$PSCommandPath`" -Full"
    exit 0
}

if ($RemainingArguments) {
    Write-Host "Unrecognized parameters: $($RemainingArguments -join ', '). Use -Help for help." -ForegroundColor Red
    exit 1
}

if (-not $Path) {
    Write-Host 'Missing -Path: the DLLs to convert. Use -Help for help.' -ForegroundColor Red
    exit 1
}

# Up to here the code must run on Windows PowerShell 5.1 too: if the host cannot load the
# Ferrite assemblies, the script relaunches itself under a pwsh on .NET 11, obtained if missing.
# The platform file says which builds of the tools to fetch. $IsLinux does not exist on 5.1,
# which only runs on Windows.
$platformFolder = 'win'
if ($IsLinux) { $platformFolder = 'linux' }
elseif ($IsMacOS) {
    Write-Host 'macOS is not supported: use Windows or Linux.' -ForegroundColor Red
    exit 1
}
. ([System.IO.Path]::Combine($projectRoot, $platformFolder, 'FerritePlatform.ps1'))
. (Join-Path $PSScriptRoot 'FerriteToolchain.ps1')
$runStart = Get-FerriteRunStart
$ToolsDir = [System.IO.Path]::GetFullPath($ToolsDir)
$ferriteHost = Resolve-FerriteHost -ToolsDir $ToolsDir
if ($ferriteHost) {
    exit (Invoke-FerriteScriptInHost -PwshPath $ferriteHost -ScriptPath $PSCommandPath -Parameters $PSBoundParameters -RunStart $runStart)
}

# A comma-separated list arrives as a single string when the script is started with
# pwsh -File: it is split here, so -Path a,b works both ways.
$inputs = @(
    foreach ($item in ($Path | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
        if (Test-Path $item -PathType Container) {
            Get-ChildItem $item -Filter 'Oxide.Ext.*.dll' -File | ForEach-Object FullName
        }
        elseif (Test-Path $item -PathType Leaf) {
            (Resolve-Path $item).Path
        }
        else {
            Write-Host "Not found: $item" -ForegroundColor Red
            exit 1
        }
    }
) | Sort-Object -Unique

if ($inputs.Count -eq 0) {
    Write-Host 'No DLLs to convert.' -ForegroundColor Red
    exit 1
}

$outputIsFile = $OutputPath -and $OutputPath -like '*.dll'
if ($outputIsFile -and $inputs.Count -gt 1) {
    Write-Host "-OutputPath names a file, but there are $($inputs.Count) DLLs to convert: give a folder." -ForegroundColor Red
    exit 1
}

# Output path of each DLL, decided and checked before anything is touched.
$outputs = @{}
if (-not $VerifyOnly) {
    # $dll and not $input: $input is a PowerShell automatic variable.
    foreach ($dll in $inputs) {
        $target = if ($outputIsFile) { $OutputPath }
                  else { Join-Path $OutputPath (Split-Path $dll -Leaf) }
        $target = [System.IO.Path]::GetFullPath($target)
        if ($target -ieq $dll) {
            Write-Host "The output is the original file ($dll): the original is never overwritten." -ForegroundColor Red
            exit 1
        }
        $outputs[$dll] = $target
    }
}

# Without -FerriteRoot and -UnityManaged the assemblies come from porting/sdk: the new-engine
# and public branches of Rust from Steam, and the Ferrite and Unity builds of Oxide, downloaded
# on first use or with -UpdateSdk. The platform does not matter here: both depots hold the same managed code.
. (Join-Path $PSScriptRoot 'FerriteSdk.ps1')
$SdkDir = [System.IO.Path]::GetFullPath($SdkDir)
if (-not $FerriteRoot) {
    $FerriteRoot = Resolve-FerriteServerSdk -SdkDir $SdkDir -ToolsDir $ToolsDir -Platform 'linux' -Update:$UpdateSdk
}
if (-not $UnityManaged) {
    $UnityManaged = Resolve-UnityServerSdk -SdkDir $SdkDir -ToolsDir $ToolsDir -Platform 'linux' -Update:$UpdateSdk
}

$ferriteBin = Join-Path $FerriteRoot 'bin'
if (-not (Test-Path (Join-Path $ferriteBin 'Ferrite.Engine.dll'))) {
    Write-Host "Ferrite.Engine.dll not found in ${ferriteBin}: -FerriteRoot does not point to a Ferrite installation." -ForegroundColor Red
    exit 1
}
$ferriteOxide = Get-FerriteOxideDir -FerriteRoot $FerriteRoot
if (-not $ferriteOxide) {
    Write-Host "Oxide.Core.dll not found under ${FerriteRoot}: Oxide is not installed there." -ForegroundColor Red
    exit 1
}

# Mono.Cecil ships with Ferrite itself, in bin; the Unity Managed folder is the fallback.
$cecilDir = @($ferriteBin, $UnityManaged) | Where-Object {
    (Test-Path (Join-Path $_ 'Mono.Cecil.dll')) -and (Test-Path (Join-Path $_ 'Mono.Cecil.Rocks.dll'))
} | Select-Object -First 1
if (-not $cecilDir) {
    Write-Host "Mono.Cecil.dll / Mono.Cecil.Rocks.dll not found in $ferriteBin or $UnityManaged" -ForegroundColor Red
    exit 1
}
$cecil = Join-Path $cecilDir 'Mono.Cecil.dll'
$rocks = Join-Path $cecilDir 'Mono.Cecil.Rocks.dll'
if (-not (Test-Path (Join-Path $UnityManaged 'UnityEngine.CoreModule.dll'))) {
    Write-Host "UnityEngine.CoreModule.dll not found in ${UnityManaged}: -UnityManaged must be the Managed folder of a Unity server." -ForegroundColor Red
    exit 1
}
if (-not (Test-Path (Join-Path $UnityManaged 'Oxide.References.dll'))) {
    # Not fatal: an extension that cites no type of Oxide for Unity converts all the same.
    Write-Host "Oxide.References.dll not found in ${UnityManaged}: Oxide is not installed there, so references to types only Oxide for Unity has (its Newtonsoft converters) will stay unresolved." -ForegroundColor Yellow
}

if (-not $RuntimeDir) {
    # The system first, then porting/tools; if it is missing from both, it is downloaded there.
    $RuntimeDir = Resolve-FerriteRuntimeDir -ToolsDir $ToolsDir
}

# Search order: the Ferrite assemblies win over everything, the .NET runtime comes last.
$searchDirs = @(
    $ferriteBin,
    $ferriteOxide,
    (Join-Path $FerriteRoot '.aio-ferrite'),
    ([System.IO.Path]::Combine($FerriteRoot, '.aio-ferrite', 'extensions')),
    $RuntimeDir
) | Where-Object { Test-Path $_ }

Add-Type -Path $cecil
Add-Type -Path $rocks

# The core is in C#, in UnityToFerritePatcher.cs: manipulating IL from PowerShell would be slow
# and, above all, would not allow implementing IAssemblyResolver.
$source = [System.IO.File]::ReadAllText((Join-Path $PSScriptRoot 'UnityToFerritePatcher.cs'))

# With -ReferencedAssemblies, Add-Type no longer adds the base references: they must be listed.
# mscorlib and netstandard are needed because Cecil is compiled for .NET Framework.
$references = @($cecil, $rocks, 'System.Runtime', 'System.Collections', 'System.Linq', 'System.IO', 'mscorlib', 'netstandard')
Add-Type -TypeDefinition $source -ReferencedAssemblies $references -WarningAction SilentlyContinue

function Write-Section([string]$title, $items, [string]$color = 'Gray') {
    if (-not $items -or $items.Count -eq 0) { return }
    Write-Host "--- $title ($($items.Count))" -ForegroundColor $color
    $items | Sort-Object -Unique | ForEach-Object { Write-Host "    $_" -ForegroundColor $color }
    Write-Host ''
}

Write-Host "Ferrite:   $FerriteRoot"
Write-Host "Runtime:   $RuntimeDir"
Write-Host ''

# The official fixer is needed only for the final check: if it is missing (an older Ferrite,
# without Ferrite.Mods.Fix.dll) the conversion goes ahead anyway, without that verdict.
. (Join-Path $PSScriptRoot 'FerriteModFixHost.ps1')
$modFixHost = $null
try {
    $modFixHost = Initialize-FerriteModFix -FerriteBin $ferriteBin -ProbeFolders $ferriteOxide
}
catch {
    Write-Host "Check with Ferrite's fixer not available: $($_.Exception.Message)" -ForegroundColor Yellow
    Write-Host ''
}
$checkReferences = @($ferriteBin, $ferriteOxide)

$summary = @()
$exitCode = 0

# The conversion (or verification) time counts the DLLs only: setup, downloads and loading
# the tools are in the total time.
$workStart = Get-FerriteClock
try {
    foreach ($dll in $inputs) {
        $target = $outputs[$dll]
        Write-Host "=== $(Split-Path $dll -Leaf)" -ForegroundColor Cyan
        Write-Host "Source:    $dll"
        if (-not $VerifyOnly) { Write-Host "Output:    $target" }
        Write-Host ''

        $report = [RustFerritePort.UnityToFerritePatcher]::Run($dll, $target, [string[]]$searchDirs, $ferriteBin,
                $UnityManaged, $RuntimeDir, -not $VerifyOnly, $AllowUnresolved.IsPresent)

        Write-Section 'Unity types remapped to Ferrite' $report.Mapped
        Write-Section 'Unity types with no counterpart, neutralized' $report.Neutralized 'Yellow'
        Write-Section 'Calls turned into no-ops (degraded features)' $report.Stubbed 'Yellow'
        Write-Section 'Calls Ferrite lacks, moved to code rebuilt in the extension' $report.Rebuilt
        Write-Section 'Conversion operators moved to the type that declares them in Ferrite' $report.Relocated
        Write-Section 'Members Rust for Ferrite simplified (EncryptedValue dropped, properties turned into fields)' $report.Simplified
        Write-Section '.NET types that live in another assembly on .NET 11, retargeted' $report.Retargeted
        Write-Section 'Assemblies whose non-public types or members it uses (IgnoresAccessChecksTo added)' $report.AccessGranted
        Write-Section 'Overrides made public, because Carbon publicizes their base member' $report.OverridesWidened
        Write-Section 'Default values of .NET enums moved to overloads, which Carbon can load' $report.DefaultsSplit
        Write-Section 'Default values of .NET enums left as they are (Carbon will not load the extension)' $report.DefaultsKept 'Yellow'
        Write-Section 'Plugin commands called on CSPlugin, where Carbon has them' $report.PluginCallsRetargeted
        Write-Section 'Explicit override entries removed, because Carbon lacks the method they name' $report.OverrideEntriesDropped
        Write-Section 'Handlers added to Oxide events without naming the event type, which Carbon cannot load' $report.EventsRetargeted
        Write-Section 'Oxide event types still used (they work on Oxide, Carbon cannot load them)' $report.EventsLeft 'Yellow'
        Write-Section 'Libraries registered in a way that works on Carbon too, which drops RegisterLibrary' $report.LibrariesRetargeted
        Write-Section 'Oxide/Unity JSON converters removed (Newtonsoft 13 handles the type itself)' $report.Dropped
        Write-Section 'Attributes fixed' $report.AttributeFixes
        Write-Section 'Reference versions aligned' $report.VersionUpdates
        Write-Section 'Unity references removed' $report.RemovedReferences
        Write-Section 'Strings that name Unity (reflection? check by hand)' $report.StringHits 'Yellow'
        Write-Section 'Resources that look like embedded assemblies (not converted)' $report.Resources 'Yellow'
        Write-Section 'Unresolved references on Ferrite' $report.Unresolved 'Red'
        Write-Section 'Errors' $report.Errors 'Red'

        if ($report.Unnested -gt 0) {
            Write-Host ("--- Types nested in <Module> moved to the top level: {0} (<Module> members made internal: {1})" -f `
                    $report.Unnested, $report.Opened)
            Write-Host '    CoreCLR rejects an assembly with types nested in <Module>: it is the mark of an obfuscator.'
            Write-Host ''
        }

        Write-Host ("Checked: {0} type references, {1} member references. Unity types found: {2}." -f `
                $report.TypeReferencesChecked, $report.MemberReferencesChecked, $report.UnityReferencesFound)

        # Outcome of the conversion, and file to have Ferrite's fixer check.
        $checkTarget = $null
        if ($report.Errors.Count -gt 0) {
            $outcome = 'cannot convert'
            Write-Host 'Cannot convert: fix the errors above.' -ForegroundColor Red
        }
        elseif ($VerifyOnly) {
            $checkTarget = $dll
            if ($report.Unresolved.Count -gt 0 -or $report.UnityReferencesFound -gt 0 -or $report.Unnested -gt 0) {
                $outcome = 'not ready'
                Write-Host 'The file is not ready for Ferrite.' -ForegroundColor Red
            }
            else {
                $outcome = 'ready'
                Write-Host 'No Unity references, no unresolved members.' -ForegroundColor Green
            }
        }
        elseif (-not $report.Written) {
            $outcome = 'not written'
            Write-Host 'Nothing written: unresolved references remain. -AllowUnresolved writes anyway, and the code that uses them will fail at runtime.' -ForegroundColor Red
        }
        else {
            $checkTarget = $target
            if ($report.Unresolved.Count -gt 0) {
                $outcome = 'written, unresolved left'
                Write-Host "Written with unresolved references: $target" -ForegroundColor Yellow
            }
            else {
                $outcome = 'written'
                Write-Host "Written: $target" -ForegroundColor Green
            }
        }

        # Verdict of the fixer the server runs at load time.
        $verdict = 'not checked'
        if ($checkTarget -and $modFixHost) {
            $check = Invoke-FerriteAssemblyCheck -ModFixHost $modFixHost -Path $checkTarget -References $checkReferences
            if ($check.Refused) {
                $verdict = 'refused'
                Write-Host 'Ferrite''s fixer REFUSES it: the server will not load it. Missing:' -ForegroundColor Red
                $check.Missing | ForEach-Object { Write-Host "    $_" -ForegroundColor Red }
            }
            elseif ($check.Changed) {
                $verdict = 'fixed at load'
                $fixed = ($check.Fixed.GetEnumerator() | ForEach-Object { "$($_.Key) x$($_.Value)" }) -join ', '
                Write-Host "Ferrite's fixer would still change it at load time ($fixed)." -ForegroundColor Yellow
            }
            else {
                $verdict = 'accepted as is'
                Write-Host 'Ferrite''s fixer has nothing to change.' -ForegroundColor Green
            }
            $check.Warnings | ForEach-Object { Write-Host "    Ferrite warning: $_" -ForegroundColor Yellow }
        }

        # Real loading, in this pwsh's .NET 11 runtime: it is the same LoadFromStream Oxide uses
        # on the server. Ferrite's fixer looks only at references, and accepts even a file that
        # CoreCLR then rejects (as happened with the types nested in <Module>).
        $loading = 'not tried'
        if ($checkTarget) {
            $context = [System.Runtime.Loader.AssemblyLoadContext]::new("ferrite-load-check", $true)
            try {
                $stream = [System.IO.MemoryStream]::new([System.IO.File]::ReadAllBytes($checkTarget))
                $null = $context.LoadFromStream($stream)
                $loading = 'succeeded'
                Write-Host 'Loading on .NET 11 succeeded.' -ForegroundColor Green
            }
            catch {
                $loading = 'failed'
                $inner = $_.Exception
                while ($inner.InnerException) { $inner = $inner.InnerException }
                Write-Host "Loading on .NET 11 FAILED: $($inner.GetType().Name): $($inner.Message)" -ForegroundColor Red
            }
            finally {
                $context.Unload()
            }
        }

        $ok = $outcome -in 'written', 'ready' -and $verdict -notin 'refused', 'fixed at load' -and $loading -ne 'failed'
        if (-not $ok) { $exitCode = 1 }

        $summary += [pscustomobject]@{
            Extension = Split-Path $dll -Leaf
            Outcome   = $outcome
            Ferrite   = $verdict
            Loading   = $loading
            Degraded  = @($report.Stubbed).Count
        }
        Write-Host ''
    }
}
finally {
    Close-FerriteModFix $modFixHost
}
$workEnd = Get-FerriteClock

$summary | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
$workName = 'conversion'
if ($VerifyOnly) { $workName = 'verification' }
Write-FerriteRunTimes -RunStart $runStart -WorkStart $workStart -WorkEnd $workEnd -WorkName $workName
exit $exitCode
