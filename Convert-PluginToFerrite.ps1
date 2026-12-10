<#
.SYNOPSIS
    Fixes the sources of Oxide plugins written for Unity so that they compile on Ferrite, and
    verifies the result by compiling it against the Ferrite assemblies.

.DESCRIPTION
    Ferrite (Rust on .NET 11) contains no UnityEngine: it reproduces its API with the same type
    names in the Ferrite.* namespaces. When it loads a plugin, Oxide adds 'using Ferrite;' to it
    and runs Ferrite's fixer in reduced mode: qualified names (UnityEngine.Time,
    UnityEngine.Object.Destroy, ...) and APIs with a different signature on Ferrite are left
    untouched, and the plugin does not compile.

    For each plugin, the script:

      0. Adds 'using Ferrite;' next to 'using UnityEngine;', as Oxide does on the server.
      1. Passes the source to Ferrite's official fixer (Ferrite.Mods.ModFix.FixSource, from
         bin) in full mode: it rewrites qualified UnityEngine.* names into their Ferrite.* twins.
      2. Compiles the result with Ferrite's Roslyn, against the Ferrite, Oxide and .NET 11
         runtime assemblies, with the defines Oxide uses on the server (OXIDE, RUST, FERRITE, ...).
         The references are first publicized with Oxide.Publicize, the same code Oxide runs on
         the server, and with the same rule: all of them except System*, Microsoft*, Unity*,
         Mono*, Oxide*, 0Harmony, mscorlib, netstandard and MySql.Data. Assembly-CSharp and
         Ferrite.Engine included: a plugin that touches a private member compiles there, so it
         compiles here too, and an override must be public where its base member became public.
      2b. Fixes the Harmony patches whose __instance parameter has a class unrelated to the
          patched one, e.g. [HarmonyPatch(typeof(TunnelDweller))] with 'ScientistNPC __instance'
          ->  'TunnelDweller __instance'. Harmony 2 on Unity accepted them; Harmony 3 on Ferrite
          refuses the patch when the plugin loads, while the compiler sees nothing wrong. The
          change is kept only if the plugin still compiles; otherwise the script reports it.
      2c. Fixes the reflection lookups that find nothing on Ferrite because the member is no
          longer public there, e.g. typeof(NPCAutoTurret).GetMethod("Ignore",
          BindingFlags.Public | BindingFlags.Instance), where Ignore became protected. The
          plugin compiles, because the references are publicized, but at run time reflection
          sees the real access, returns null, and Harmony stops with "Null method for ...".
          On the same line '| BindingFlags.NonPublic' is added, only when the plugin's flags
          find nothing in the real Ferrite assembly and the same flags plus NonPublic find
          exactly one member: a call that works today never changes, and no overload can be
          picked by mistake. GetMethod, GetField and GetProperty on typeof(...) with the name
          as a literal or nameof(...) are covered. With two candidates (reflection would throw
          AmbiguousMatchException), with none, or with no flags argument, the call is left
          alone and reported.
      2d. Rewrites the '// Reference: Unity.X' lines that name a Unity assembly Ferrite lacks,
          e.g. Unity.Mathematics or Unity.Burst. Oxide adds every such line to the plugin's
          compilation and, when the DLL does not exist, does not compile the plugin at all
          ("Assembly referenced by ... plugin does not exist"); ModFix has already turned the
          'using Unity.X;' into 'using Ferrite.X;'. The name becomes the Ferrite assembly of the
          same name (Ferrite.Mathematics), or else the only one that holds the namespace
          Ferrite.X (Unity.Burst -> Ferrite.Jobs, which holds Ferrite.Burst); without one the
          line is reported. UnityEngine.* lines are left alone, because Oxide ignores them.
      3. Fixes the errors it knows, looking at the actual type of the symbols involved:
           - UnityWebRequestTexture.GetTexture(url)  ->  GetTexture(url, false)
             Ferrite only has the two-parameter overload, with no default value.
           - X.FindObjectsOfType(typeof(T))  ->  Ferrite.Object.FindObjectsOfType<T>()
             Ferrite has no overload taking a Type. The result is still an Object[], as before;
             when T is not guaranteed to derive from Object, the full list is filtered with 'is T'.
           - Random.ColorHSV(...) with 0, 2, 4 or 6 arguments  ->  all 8 arguments, with Unity's
             defaults for the missing ones. Ferrite only has the full overload.
           - Vector3.fwd  ->  Vector3.forward.
           - ambiguous string.Join (CS0121)  ->  argument cast to IEnumerable<T>.
           - rb.maxLinearVelocity = v;  ->  FerriteMaxLinearVelocity.Set(rb, v);
             (also +=, -=, *=, /=), and a read of rb.maxLinearVelocity  ->
             FerriteMaxLinearVelocity.Get(rb).
             APPROXIMATION: Ferrite has no velocity cap. FerriteMaxLinearVelocity, rebuilt in
             the plugin (see 3b), keeps the cap and applies it before every physics step, while
             Unity applies it inside the solver: during one step the body can exceed the cap by
             what it gains in that step. The script reports it separately.
           - UnityWebRequest.Post with a multipart form or with a WWWForm that uses AddBinaryData
             ->  FerriteMultipartForm.Post, which builds the multipart body by hand.
           - UnityWebRequest.Post(url, Dictionary<string, string>)  ->  Post(url, WWWForm) with
             the same fields: Ferrite has no overload taking the dictionary.
           - 'out string x' where the parameter has another type  ->  'out var x' (Oxide's
             PluginErrors on Ferrite has HashSet<string> as its value type).
           - protected override of a member that became public on the server (CS0507)  ->  public.
           - ScriptableObject.CreateInstance(nameof(T))  ->  CreateInstance(typeof(T)).
           - GetComponent("Name")  ->  lookup by name among GetComponents<Component>().
           - Matrix4x4.LookAt(from, to, up)  ->  Matrix4x4.TRS(from, Quaternion.LookRotation(to - from, up), one).
           - FileStorage.server.Store(data, type, entity)  ->  StoreByCrc(entity, type, data),
             where the new StoreByCrc exists.
           - PhysicsScene methods  ->  the same methods of Ferrite.Physics (or the NonAlloc variant).
           - rb.automaticInertiaTensor = v;  ->  if (v) rb.ResetInertiaTensor();
           - joint.xDrive = d;  ->  FerriteLinearDrive.Set(joint, PxD6Drive.X, d);  (also yDrive,
             zDrive), and a read of joint.xDrive  ->  FerriteLinearDrive.Get(joint, PxD6Drive.X).
             Ferrite's ConfigurableJoint does not expose the linear drives, but its PhysX joint
             has them: FerriteLinearDrive, rebuilt in the plugin (see 3b), applies them through
             the members Ferrite itself uses for the angular drives. They are private, so a
             Ferrite update that renames them makes the plugin fail to compile, never silently.
         then compiles again, until nothing is left that it knows how to fix.

      3b. Rebuilds the types Ferrite lacks entirely, when an error names them:
           - IMultipartFormSection, MultipartFormDataSection, MultipartFormFileSection and
             FerriteMultipartForm.
           - DownloadHandlerScript, as a subclass of Ferrite's DownloadHandler.
           - NavMeshObstacle, as an empty MonoBehaviour with the same fields.
             APPROXIMATION: on Ferrite it does not carve the navmesh; the fields only let the
             plugin compile.
           - FerriteMaxLinearVelocity, a MonoBehaviour that stands in for
             Rigidbody.maxLinearVelocity: added to the body the first time a cap is set, then
             reused. At every physics step it reads the velocity, compares its square with the
             cap's, and writes it only when it is over. It is switched off while there is no
             cap (Unity's default, 1e16), so it costs nothing then, and setting the cap it
             already has changes nothing.
           - FerriteLinearDrive, a MonoBehaviour that stands in for ConfigurableJoint.xDrive,
             yDrive and zDrive: it keeps the three drives and applies them to the joint's PhysX
             joint (Joint._px) with Ferrite's own ConfigurableJoint.Drive. A drive with no
             spring and no damper pushes nothing, as on Unity, and adds no component; a drive
             equal to the current one changes nothing. Ferrite rebuilds the native joint now
             and then without the linear drives, so while a drive pushes the component compares
             the native joint's handle with the last one at every physics step, and applies the
             drives again when it changed.
           - the subset of System.Drawing that plugins use (Bitmap, Graphics, Brush,
             ImageFormat, RotateFlip, bilinear resizing, FillEllipse), rebuilt on Ferrite's
             Texture2D and ImageConversion, because .NET 11 on Linux has no System.Drawing.Common.
             It is inserted only into files that have 'using System.Drawing;'. Color, Rectangle,
             Point and Size stay the real ones from System.Drawing.Primitives, which the runtime
             has.
          They live in a public static class named after the plugin (FerriteShims<Plugin>),
          appended after the last line of the file, formatted and preceded by a blank line and a
          comment that marks where the original ends: lines added below the last one shift
          nothing. Oxide compiles several plugins into the same assembly, so the name tied to the
          plugin keeps two identical types apart (CS0101). A 'using static' on the line of an
          existing 'using' imports them: next to 'using System.Drawing;' for the System.Drawing
          types, otherwise before the first 'using' of the file.
      4. Writes the fixed source to -OutputPath and lists the errors that remain: they have no
         automatic equivalent and must be reviewed by hand.

    Every fix stays on the same line, and what is added as whole lines goes after the last line
    of the original: the original's lines keep their numbers, so the line numbers in server
    errors match those of the source. The script checks this and says so when it does not hold.

    The result is written for Ferrite: UnityEngine.* names become Ferrite.*, so the fixed file
    no longer compiles on a Unity server. Keep it in a separate folder, apart from the
    originals, and regenerate it whenever the original changes. That is why -OutputPath
    defaults to porting\ferrite-plugins in the project folder.

    Fixed third-party plugins remain modified copies of someone else's product: use them only
    on your own server.

.PARAMETER Path
    One or more .cs files, or folders that contain them (not recursive, unless -Recurse).

.PARAMETER OutputPath
    Folder the fixed plugins are written to, under the same file names. Created if missing.
    It cannot be the folder of one of the sources. Default: porting\ferrite-plugins in the
    project folder.

.PARAMETER Recurse
    With a folder in -Path, also takes the .cs files in its subfolders.

.PARAMETER With
    Sources (.cs files, or folders) used to resolve the plugins declared with
    '// Requires: <Plugin>'. They are used only for verification: a plugin that requires
    another one does not compile without its types. Without -With, <Plugin>.cs is looked up in
    the plugin's own folder; when it is missing, errors on the required plugin's types are to
    be ignored, and the script reports it.

.PARAMETER Reference
    Extra DLLs to pass to the compiler, for plugins that declare '// Reference: <dll>'.

.PARAMETER FerriteRoot
    Root of a Ferrite server with Oxide installed: the folder that holds bin and the Oxide folder
    (oxide or .oxide). Default: the SDK in -SdkDir, downloaded there on first use.

.PARAMETER SdkDir
    Folder for the server assemblies the scripts download: the new-engine branch of Rust from
    Steam (DLLs only, through DepotDownloader) and the Ferrite build of Oxide from
    downloads.oxidemod.com. Default: porting\sdk in the project folder. Ignored with -FerriteRoot.

.PARAMETER UpdateSdk
    Brings the SDK in -SdkDir up to date before converting: Steam sends only the files that
    changed, and the Oxide package is downloaded again. Without it, an SDK already present is
    used as it is.

.PARAMETER RuntimeDir
    Folder of the .NET 11 runtime to compile the base class library against. Default: the most
    recent Microsoft.NETCore.App 11.* installed on the system, then the portable one in
    -ToolsDir; when neither exists, it is downloaded there. pwsh is self-contained, so its own
    folder will not do: it also holds the PowerShell assemblies and a different Roslyn.

.PARAMETER ToolsDir
    Folder for the portable tools: pwsh on .NET 11, the .NET 11 runtime and DepotDownloader,
    downloaded here on first use (pwsh and the runtime only when the system lacks them).
    Default: porting\tools in the project folder. When the script starts in a host that cannot
    load the Ferrite assemblies (Windows PowerShell 5.1, a pwsh on .NET 10), it relaunches
    itself with the right pwsh.

.PARAMETER ServerPlatform
    Operating system of the server, Linux (default) or Windows: it decides which of the two
    Facepunch.Steamworks DLLs in bin is passed to the compiler. The server loads only one.

.PARAMETER ExtensionDir
    Folders with converted Oxide.Ext.*.dll extensions, usually porting\ferrite-dll (the output
    of Convert-ExtensionToFerrite.ps1), so that plugins using their types compile. The SDK the
    script downloads contains no third-party extensions. When -FerriteRoot points at a real
    server, the extensions found in its Oxide folder and in its extensions folder for the AIO
    Pterodactyl egg (.aio-ferrite\extensions) are passed to the compiler too, as Oxide does on
    the server, and the ones given here replace those with the same file name. The script warns
    when it finds extensions still built for Unity: a plugin that uses their types would fail
    here with CS0012 on UnityEngine.*, while it compiles on the server.

.PARAMETER NoModFix
    Skips Ferrite's official fixer and applies only the fixes of this script.

.PARAMETER Help
    Shows this help.

.EXAMPLE
    .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs

    Fixes MyPlugin and writes it to porting\ferrite-plugins\MyPlugin.cs.

.EXAMPLE
    .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -OutputPath D:\Ferrite\plugins

    Same as above, but writes it to D:\Ferrite\plugins\MyPlugin.cs.

.EXAMPLE
    .\Convert-PluginToFerrite.ps1 -Path D:\Plugins

    Fixes every .cs file in the folder, without its subfolders, and writes them to
    porting\ferrite-plugins.

.EXAMPLE
    .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -Recurse -OutputPath D:\Ferrite\plugins

    Fixes every .cs file in the folder and in its subfolders, and writes them to
    D:\Ferrite\plugins.

.EXAMPLE
    .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -With D:\Plugins\Libraries\MyLibrary.cs

    A plugin that requires MyLibrary: the library is compiled alongside it for verification,
    but it is neither fixed nor written.

.EXAMPLE
    .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs,D:\Plugins\MyOtherPlugin.cs -ExtensionDir porting\ferrite-dll

    Two plugins that use the types of Oxide.Ext.MyExtension.dll: they are verified against its
    converted copy in porting\ferrite-dll, the output of Convert-ExtensionToFerrite.ps1.

.EXAMPLE
    .\Convert-PluginToFerrite.ps1 -Path D:\Server\oxide\plugins -OutputPath D:\Ferrite\plugins -FerriteRoot D:\Server

    Fixes every plugin in a folder, using the assemblies of the real server.
#>
param(
    [string[]]$Path,

    [string]$OutputPath,

    [switch]$Recurse,

    [string[]]$With = @(),

    [string[]]$Reference = @(),

    [string]$FerriteRoot,

    [string]$RuntimeDir,

    [string]$ToolsDir,

    [string]$SdkDir,

    [switch]$UpdateSdk,

    [ValidateSet('Linux', 'Windows')]
    [string]$ServerPlatform = 'Linux',

    [string[]]$ExtensionDir = @(),

    [switch]$NoModFix,

    [Alias('h')]
    [switch]$Help,

    # Without this catch-all, a wrong parameter would make the PowerShell binder fail before
    # the script is even entered, with an unreadable error.
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$RemainingArguments
)

$ErrorActionPreference = 'Stop'

# The default paths are computed here and not in the param block: Windows PowerShell 5.1 does
# not set $PSScriptRoot in parameter default values.
$projectRoot = $PSScriptRoot
if (-not $OutputPath) { $OutputPath = Join-Path $projectRoot 'porting\ferrite-plugins' }
if (-not $ToolsDir) { $ToolsDir = Join-Path $projectRoot 'porting\tools' }
if (-not $SdkDir) { $SdkDir = Join-Path $projectRoot 'porting\sdk' }

if ($Help) {
    # Out-String applies the formatter: without it, the object returned by Get-Help would be
    # printed as a structure instead of readable text.
    Get-Help $PSCommandPath -Detailed | Out-String | Write-Host
    Write-Host "Full help: Get-Help `"$PSCommandPath`" -Full"
    exit 0
}

if ($RemainingArguments) {
    Write-Host "Unrecognized parameters: $($RemainingArguments -join ', '). Use -Help for usage." -ForegroundColor Red
    exit 1
}

if (-not $Path) {
    Write-Host 'Missing -Path: the plugins to fix. Use -Help for usage.' -ForegroundColor Red
    exit 1
}

# Up to this point the code must also run on Windows PowerShell 5.1: when the host cannot load
# the Ferrite assemblies, the script relaunches itself with a pwsh on .NET 11, fetched if missing.
. (Join-Path $PSScriptRoot 'lib\FerriteToolchain.ps1')
$ToolsDir = [System.IO.Path]::GetFullPath($ToolsDir)
$ferriteHost = Resolve-FerriteHost -ToolsDir $ToolsDir
if ($ferriteHost) {
    exit (Invoke-FerriteScriptInHost -PwshPath $ferriteHost -ScriptPath $PSCommandPath -Parameters $PSBoundParameters)
}

# A comma-separated path arrives as a single string when the script is launched with
# pwsh -File: it is split here, so -Path a,b works both ways.
function Split-PathList([string[]]$items) {
    $items | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ }
}

function Get-SourceFiles([string[]]$items, [bool]$recurse) {
    foreach ($item in (Split-PathList $items)) {
        if (Test-Path $item -PathType Container) {
            Get-ChildItem $item -Filter '*.cs' -File -Recurse:$recurse | ForEach-Object FullName
        }
        elseif (Test-Path $item -PathType Leaf) {
            (Resolve-Path $item).Path
        }
        else {
            Write-Host "Not found: $item" -ForegroundColor Red
            exit 1
        }
    }
}

$sources = @(Get-SourceFiles $Path $Recurse.IsPresent | Sort-Object -Unique)
if ($sources.Count -eq 0) {
    Write-Host 'No .cs files to fix.' -ForegroundColor Red
    exit 1
}

$OutputPath = [System.IO.Path]::GetFullPath($OutputPath)
foreach ($source in $sources) {
    if ((Split-Path $source -Parent) -ieq $OutputPath.TrimEnd('\')) {
        Write-Host "-OutputPath is the folder of $source`: the original must not be overwritten." -ForegroundColor Red
        exit 1
    }
}

# Without -FerriteRoot the server assemblies come from porting\sdk: the new-engine branch of
# Rust from Steam and the Ferrite build of Oxide, downloaded on first use or with -UpdateSdk.
. (Join-Path $PSScriptRoot 'lib\FerriteSdk.ps1')
if (-not $FerriteRoot) {
    $FerriteRoot = Resolve-FerriteServerSdk -SdkDir ([System.IO.Path]::GetFullPath($SdkDir)) -ToolsDir $ToolsDir `
        -Platform $ServerPlatform.ToLowerInvariant() -Update:$UpdateSdk
}

$ferriteBin = Join-Path $FerriteRoot 'bin'
foreach ($required in 'Ferrite.Engine.dll', 'Ferrite.Mods.Fix.dll', 'Microsoft.CodeAnalysis.CSharp.dll') {
    if (-not (Test-Path (Join-Path $ferriteBin $required))) {
        Write-Host "$required not found in ${ferriteBin}: -FerriteRoot does not point at a Ferrite installation." -ForegroundColor Red
        exit 1
    }
}
$ferriteOxide = Get-FerriteOxideDir -FerriteRoot $FerriteRoot
if (-not $ferriteOxide) {
    Write-Host "Oxide.Core.dll not found under ${FerriteRoot}: Oxide is not installed there." -ForegroundColor Red
    exit 1
}

if (-not $RuntimeDir) {
    # The system first, then porting\tools; when both lack it, it is downloaded there.
    $RuntimeDir = Resolve-FerriteRuntimeDir -ToolsDir $ToolsDir
}

# Compiler references, in order of precedence: for the same assembly name the first one wins,
# so Ferrite and Oxide come before the runtime. The bin DLLs that redefine types of
# Oxide.References (Newtonsoft.Json, ZString, ...) are dropped by the engine: see $binReferences.
#
# bin holds Steamworks for both Windows and Linux, with the same types: the server loads only
# one, and keeping both makes every Steam type ambiguous (CS0433). The one for the server's
# platform is kept.
$otherSteamworks = if ($ServerPlatform -eq 'Linux') { 'Facepunch.Steamworks.Win64.dll' } else { 'Facepunch.Steamworks.Posix.dll' }
$binReferences = @(Get-ChildItem $ferriteBin -Filter '*.dll' | Where-Object Name -ne $otherSteamworks | ForEach-Object FullName)

# The extensions loaded by the server (Oxide.Ext.*.dll): Oxide passes them to the compiler
# of every plugin, and the plugins that use them do not compile without them.
$ferriteExtensions = Join-Path $FerriteRoot '.aio-ferrite\extensions'
$extensionReferences = @()
if (Test-Path $ferriteExtensions) {
    $extensionReferences = @(Get-ChildItem $ferriteExtensions -Filter 'Oxide.Ext.*.dll' | ForEach-Object FullName)
}

# -ExtensionDir replaces the server's extensions that have the same name, wherever they are.
$overrideExtensions = @(Split-PathList $ExtensionDir | ForEach-Object {
        if (-not (Test-Path $_ -PathType Container)) {
            Write-Host "-ExtensionDir not found: $_" -ForegroundColor Red
            exit 1
        }
        Get-ChildItem $_ -Filter 'Oxide.Ext.*.dll' | ForEach-Object FullName
    })
$overriddenNames = @($overrideExtensions | ForEach-Object { [System.IO.Path]::GetFileName($_) })
$oxideFolderReferences = @(Get-ChildItem $ferriteOxide -Filter '*.dll' | Where-Object Name -notin $overriddenNames | ForEach-Object FullName)
$extensionReferences = @($extensionReferences | Where-Object { [System.IO.Path]::GetFileName($_) -notin $overriddenNames })

# An extension still built for Unity is not the one that runs on the server: every plugin that
# uses its types would fail here with CS0012 (UnityEngine.UI, ...) and compile there.
function Get-UnityReferences([string]$dll) {
    $stream = [System.IO.File]::OpenRead($dll)
    try {
        $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
        if (-not $pe.HasMetadata) { return @() }
        $reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        foreach ($handle in $reader.AssemblyReferences) {
            $name = $reader.GetString($reader.GetAssemblyReference($handle).Name)
            if ($name -like 'UnityEngine*') { $name }
        }
    }
    catch { @() }
    finally { $stream.Dispose() }
}
$unityExtensions = @(@($oxideFolderReferences + $extensionReferences) |
        Where-Object { [System.IO.Path]::GetFileName($_) -like 'Oxide.Ext.*.dll' } |
        Where-Object { @(Get-UnityReferences $_).Count -gt 0 } |
        ForEach-Object { [System.IO.Path]::GetFileName($_) } | Sort-Object -Unique)
if ($unityExtensions.Count -gt 0) {
    Write-Host "Warning: extensions still built for Unity, unlike the ones on the server: $($unityExtensions -join ', ')." -ForegroundColor Yellow
    Write-Host '  Plugins that use their types will fail with CS0012 on UnityEngine.*: pass the converted ones with -ExtensionDir.' -ForegroundColor Yellow
}

$compileReferences = @(
    $binReferences
    $overrideExtensions
    $oxideFolderReferences
    $extensionReferences
    Split-PathList $Reference | ForEach-Object { (Resolve-Path $_).Path }
    Get-ChildItem $RuntimeDir -Filter '*.dll' | ForEach-Object FullName
)

# ModFix also accepts folders: the same two that Oxide passes to it on the server.
$modFixReferences = @((Resolve-Path $ferriteBin).Path, (Resolve-Path $ferriteOxide).Path)

# Oxide's defines on the server: OXIDE, OXIDEMOD and OXIDE_PUBLICIZED from Oxide.CSharp, RUST
# from Oxide.Rust, FERRITE from Oxide.Ferrite. The .NET ones (NET11_0, NETCOREAPP, ...) are
# added by ModFix.Defines, read from ferrite-game.json.
$defines = @('OXIDE', 'OXIDEMOD', 'OXIDE_PUBLICIZED', 'RUST', 'FERRITE')

# Index of the sources available for '// Requires:', by file name without extension.
$withIndex = @{}
foreach ($file in (Get-SourceFiles $With $true)) {
    $key = [System.IO.Path]::GetFileNameWithoutExtension($file)
    if (-not $withIndex.ContainsKey($key)) { $withIndex[$key] = $file }
}

. (Join-Path $PSScriptRoot 'lib\FerriteModFixHost.ps1')

# The engine is written in C# and uses Ferrite's Roslyn 5.12. Add-Type compiles it with pwsh's
# Roslyn, which is fine because the references are only metadata; but it would load it into the
# default context, where Microsoft.CodeAnalysis is pwsh's 5.9. That is why it is written to disk
# and loaded by hand into Ferrite's isolated context.
$engineSource = @'
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace RustFerritePort
{
    public sealed class PluginFix
    {
        public string Rule { get; set; }
        public int Line { get; set; }
        public string Before { get; set; }
        public string After { get; set; }
        public bool Approximate { get; set; }
    }

    public sealed class PluginError
    {
        public string Id { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public string Message { get; set; }
    }

    public sealed class PluginFixResult
    {
        public string Text { get; set; }
        public List<string> ModFixApplied { get; } = new List<string>();
        public List<string> ModFixLeft { get; } = new List<string>();
        public List<PluginFix> Fixes { get; } = new List<PluginFix>();
        public List<PluginError> Errors { get; } = new List<PluginError>();
        public List<string> Notes { get; } = new List<string>();
        public bool LinesPreserved { get; set; }
    }

    public sealed class FerritePluginFixer
    {
        // Each pass fixes the visible errors; fixing them can bring out others, hidden behind
        // the first ones. Beyond this limit something is going round in circles.
        private const int MaxPasses = 8;

        private static readonly string[] ColorHsvDefaults = { "0f", "1f", "0f", "1f", "0f", "1f", "1f", "1f" };

        private readonly List<MetadataReference> _references = new List<MetadataReference>();
        // The same assemblies as they really are, not publicized: what reflection sees at run
        // time. Read only to know the real access of a member, never compiled against.
        private readonly List<MetadataReference> _originalReferences = new List<MetadataReference>();
        private readonly HashSet<string> _publicizedAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private CSharpCompilation _originalCompilation;
        // Names of the assemblies the server has (bin, the Oxide folder, the extensions).
        private readonly HashSet<string> _serverAssemblies;
        private readonly string[] _modFixReferences;
        private readonly string[] _defines;
        private readonly CSharpParseOptions _parseOptions;
        private readonly CSharpCompilationOptions _compilationOptions;

        public List<string> Publicized { get; } = new List<string>();
        public List<string> Skipped { get; } = new List<string>();

        // Unity types Ferrite lacks, rebuilt in the plugin's file: key -> text, and missing type
        // name -> key. The text comes from the script, formatted, with '\n' line endings.
        private readonly Dictionary<string, string> _shimTexts = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _shimTriggers = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> _approximateShims = new HashSet<string>(StringComparer.Ordinal);
        // Key -> prefix of the 'using' the file must have for the type to be inserted: the
        // System.Drawing names (Image, Graphics, ...) are too common to be enough on their own.
        private readonly Dictionary<string, string> _shimRequiredUsing = new Dictionary<string, string>(StringComparer.Ordinal);

        public void AddShim(string key, string triggers, string text, bool approximate, string requiredUsing)
        {
            _shimTexts[key] = text;
            foreach (var trigger in triggers.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                _shimTriggers[trigger.Trim()] = key;
            if (approximate) _approximateShims.Add(key);
            if (!string.IsNullOrEmpty(requiredUsing)) _shimRequiredUsing[key] = requiredUsing;
        }

        /// <summary>
        /// First line of what the script appends after the end of the original file. Everything
        /// above it has the original's lines, at the original's line numbers.
        /// </summary>
        private const string AppendedMarker =
            "// ----- Added by Convert-PluginToFerrite.ps1: not part of the original plugin. The lines above keep their original numbers. -----";

        /// <summary>
        /// Static class holding the rebuilt types: one per plugin, because Oxide compiles several
        /// plugins into the same assembly. A class and not a namespace: a file with
        /// 'namespace X;' cannot declare a second one. It sits at the end of the file, so in the
        /// global namespace, or in the file-scoped one if the file has one.
        /// </summary>
        private static string ShimContainer(CompilationUnitSyntax root, out string fullName)
        {
            var file = System.IO.Path.GetFileNameWithoutExtension(root.SyntaxTree.FilePath ?? "Plugin");
            var name = "FerriteShims" + new string(file.Where(char.IsLetterOrDigit).ToArray());
            var fileScoped = root.Members.OfType<FileScopedNamespaceDeclarationSyntax>().FirstOrDefault();
            fullName = fileScoped != null ? fileScoped.Name + "." + name : name;
            return name;
        }

        public FerritePluginFixer(string[] referencePaths, string[] modFixReferences, string[] extraDefines,
            string[] publicizeIgnoredPrefixes, string[] searchDirectories, string[] yieldToOxideReferences)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Oxide.References embeds libraries (Newtonsoft.Json, ZString, ...) that Ferrite's
            // bin also has as standalone DLLs. Oxide compiles plugins against its own: with both,
            // every shared type would be ambiguous (CS0433). The bin DLLs that redefine even a
            // single public type of Oxide.References are dropped.
            var yielding = new HashSet<string>(yieldToOxideReferences, StringComparer.OrdinalIgnoreCase);
            var oxideReferences = referencePaths.FirstOrDefault(p =>
                string.Equals(System.IO.Path.GetFileName(p), "Oxide.References.dll", StringComparison.OrdinalIgnoreCase));
            var oxideTypes = oxideReferences != null ? PublicTypeNames(oxideReferences) : new HashSet<string>();

            foreach (var path in referencePaths)
            {
                string name;
                try
                {
                    name = AssemblyName.GetAssemblyName(path).Name;
                }
                catch (Exception)
                {
                    // Native DLL (coreclr, clrjit, ...): it cannot be a reference.
                    continue;
                }

                if (!names.Add(name)) continue;

                if (yielding.Contains(path) && oxideTypes.Overlaps(PublicTypeNames(path)))
                {
                    Skipped.Add(name);
                    continue;
                }

                // Like ReferenceFileCache in Oxide.CSharp: every reference whose file name does
                // not start with one of the excluded prefixes is publicized.
                var fileName = System.IO.Path.GetFileName(path);
                if (!publicizeIgnoredPrefixes.Any(p => fileName.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                {
                    // The same publicizer Oxide runs on the server, with the same exclusion
                    // rules: the plugin compiles here only if it compiles there.
                    var options = new Oxide.Publicize.PublicizeOptions { SearchDirectories = searchDirectories };
                    var image = Oxide.Publicize.Publicizer.Run(System.IO.File.ReadAllBytes(path), options, out var patched);
                    _references.Add(MetadataReference.CreateFromImage(image, filePath: path));
                    _originalReferences.Add(MetadataReference.CreateFromFile(path));
                    _publicizedAssemblies.Add(name);
                    Publicized.Add(name + (patched ? "" : " (nothing to change)"));
                    continue;
                }

                var reference = MetadataReference.CreateFromFile(path);
                _references.Add(reference);
                _originalReferences.Add(reference);
            }

            _serverAssemblies = names;
            _modFixReferences = modFixReferences;
            _defines = Ferrite.Mods.ModFix.Defines.Concat(extraDefines).Distinct().ToArray();
            _parseOptions = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.None,
                SourceCodeKind.Regular, _defines);

            // The assemblies are publicized above, as on the server. Ignoring access checks
            // everywhere instead would also expose the private members of the excluded libraries
            // (System.*, Oxide.*, ...), which stay private on the server. So the checks stay on.
            _compilationOptions = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                    allowUnsafe: true, nullableContextOptions: NullableContextOptions.Disable);
        }

        // What Oxide does on the server before calling ModFix (FerriteSourceFixer): when the
        // plugin imports UnityEngine and not Ferrite, it adds 'using Ferrite;' on the same line.
        private static readonly Regex UnityUsing = new Regex(@"^([ \t]*using[ \t]+UnityEngine[ \t]*;)", RegexOptions.Multiline);
        private static readonly Regex FerriteUsing = new Regex(@"^[ \t]*using[ \t]+Ferrite[ \t]*;", RegexOptions.Multiline);

        public PluginFixResult Fix(string fileName, string text, string[] extraSources, bool useModFix)
        {
            var result = new PluginFixResult();
            // Trailing blank lines do not count: nothing there can be the subject of an error.
            var originalLines = CountLines(text.TrimEnd());

            if (UnityUsing.IsMatch(text) && !FerriteUsing.IsMatch(text))
            {
                text = UnityUsing.Replace(text, "$1 using Ferrite;", 1);
                result.Notes.Add("added 'using Ferrite;' next to 'using UnityEngine;', as Oxide does on the server");
            }

            if (useModFix)
            {
                var options = new Ferrite.Mods.SourceFixOptions { ReferencesOnly = false, Defines = _defines.ToList() };
                foreach (var reference in _modFixReferences) options.References.Add(reference);

                var modFix = Ferrite.Mods.ModFix.FixSource(fileName, text, options);
                foreach (var pair in modFix.Fixed) result.ModFixApplied.Add(pair.Key + " x" + pair.Value);
                foreach (var finding in modFix.Left) result.ModFixLeft.Add(finding.ToString());

                if (modFix.Changed)
                {
                    if (CountLines(modFix.Text.TrimEnd()) == originalLines)
                        text = modFix.Text;
                    else
                        result.Notes.Add("ModFix changes discarded: they would move line numbers");
                }
            }

            var extraTrees = extraSources
                .Select((source, index) => CSharpSyntaxTree.ParseText(source, _parseOptions, "requires" + index + ".cs"))
                .ToList();

            // Types already inserted, per class: an error that still names them in the next
            // pass must not cause a second insertion.
            var injected = new HashSet<string>(StringComparer.Ordinal);

            for (var pass = 0; pass < MaxPasses; pass++)
            {
                var tree = CSharpSyntaxTree.ParseText(text, _parseOptions, fileName);
                var model = Compile(tree, extraTrees).GetSemanticModel(tree);
                var changes = new List<Change>();
                var errors = Errors(model).ToList();

                if (pass == 0) FixHarmonyInstances(text, tree, model, extraTrees, changes, result);
                if (pass == 0) FixReflectionVisibility(tree, model, changes, result);
                if (pass == 0) FixReferenceDirectives(text, changes, result);
                if (pass == 0 && errors.Count > 0) AddFerriteUsings(tree, model.Compilation, changes);
                InjectShims(errors, tree, model, changes, injected);
                foreach (var diagnostic in errors) TryFix(diagnostic, tree, model, changes);
                if (changes.Count == 0) break;

                text = Apply(text, changes, result);
            }

            var finalTree = CSharpSyntaxTree.ParseText(text, _parseOptions, fileName);
            foreach (var diagnostic in Errors(Compile(finalTree, extraTrees).GetSemanticModel(finalTree)))
            {
                var position = diagnostic.Location.GetLineSpan().StartLinePosition;
                result.Errors.Add(new PluginError
                {
                    Id = diagnostic.Id,
                    Line = position.Line + 1,
                    Column = position.Character + 1,
                    Message = diagnostic.GetMessage(CultureInfo.InvariantCulture)
                });
            }

            result.Text = text;
            // What the script appended after the end of the original does not shift anything:
            // only the part above the marker has to keep the original's line count.
            var marker = text.LastIndexOf(AppendedMarker, StringComparison.Ordinal);
            var originalPart = marker >= 0 ? text.Substring(0, marker) : text;
            result.LinesPreserved = CountLines(originalPart.TrimEnd()) == originalLines;
            return result;
        }

        private sealed class Change
        {
            public TextSpan Span;
            public string NewText;
            public string Rule;
            public bool Approximate;
        }

        private CSharpCompilation Compile(SyntaxTree tree, IEnumerable<SyntaxTree> extraTrees)
        {
            return CSharpCompilation.Create("FerritePluginCheck", new[] { tree }.Concat(extraTrees),
                _references, _compilationOptions);
        }

        private IEnumerable<Diagnostic> Errors(SemanticModel model)
        {
            return model.GetDiagnostics()
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .OrderBy(d => d.Location.SourceSpan.Start);
        }

        private static void TryFix(Diagnostic diagnostic, SyntaxTree tree, SemanticModel model, List<Change> changes)
        {
            var span = diagnostic.Location.SourceSpan;
            var node = tree.GetRoot().FindNode(span, getInnermostNodeForTie: true);

            // The relevant invocation is the one whose method name contains the error: an error
            // inside an argument belongs to the argument, not to the outer call.
            var invocation = node.AncestorsAndSelf().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => i.Expression.Span.Contains(span.Start));

            if (invocation != null && TryFixInvocation(diagnostic, invocation, model, changes)) return;

            // 'out string msg' where Ferrite wants another type (Oxide's PluginErrors on Ferrite
            // has HashSet<string> as its value type): with 'var' the parameter decides the type.
            if (diagnostic.Id == "CS1503"
                && node.AncestorsAndSelf().OfType<ArgumentSyntax>().FirstOrDefault() is ArgumentSyntax outArgument
                && outArgument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword)
                && outArgument.Expression is DeclarationExpressionSyntax declaration
                && !declaration.Type.IsVar)
            {
                Add(changes, declaration.Type.Span, "var", "out " + declaration.Type + " x -> out var x");
                return;
            }

            // Override with a different access level from its base: on the server Oxide's
            // publicizer makes Ferrite's protected members public, and the override must follow.
            if (diagnostic.Id == "CS0507")
            {
                var message = diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
                var marker = "overriding '";
                var at = message.IndexOf(marker, StringComparison.Ordinal);
                var member = node.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstOrDefault();
                if (at >= 0 && member != null)
                {
                    var access = message.Substring(at + marker.Length);
                    access = access.Substring(0, access.IndexOf('\''));
                    var modifiers = member.Modifiers.Where(m => m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword)
                                                                || m.IsKind(SyntaxKind.InternalKeyword) || m.IsKind(SyntaxKind.PrivateKeyword)).ToList();
                    if (modifiers.Count > 0)
                        Add(changes, TextSpan.FromBounds(modifiers.First().SpanStart, modifiers.Last().Span.End), access,
                            "override access -> " + access + ", as the base member on the server");
                }
                return;
            }

            // Error on an argument: the call is the one that owns the argument list.
            if (diagnostic.Id == "CS1503"
                && node.AncestorsAndSelf().OfType<ArgumentSyntax>().FirstOrDefault()?.Parent?.Parent is InvocationExpressionSyntax owner
                && TryFixArgument(owner, model, changes)) return;

            if (diagnostic.Id == "CS0200")
            {
                var property = node.AncestorsAndSelf().OfType<MemberAccessExpressionSyntax>().FirstOrDefault();
                if (property != null && property.Name.Identifier.Text == "automaticInertiaTensor"
                    && IsStatementAssignment(property, out var assignment))
                {
                    // On Ferrite it is read-only: it becomes explicit when inertiaTensor is
                    // assigned, and ResetInertiaTensor makes it automatic again. The block keeps
                    // an 'if' without braces from capturing the else of the outer one.
                    Add(changes, assignment.Parent.Span,
                        "{ if (" + assignment.Right + ") " + property.Expression + ".ResetInertiaTensor(); }",
                        "automaticInertiaTensor = v -> if (v) ResetInertiaTensor()");
                }
                return;
            }

            if (diagnostic.Id == "CS0234")
            {
                // In a type the error sits on the right-hand name (UnityEngine.[Object]); in an
                // expression it covers the whole access ([UnityEngine.Time]).
                var qualifiedName = node as SimpleNameSyntax
                                    ?? (node as MemberAccessExpressionSyntax)?.Name
                                    ?? (node as QualifiedNameSyntax)?.Right;
                if (qualifiedName != null) TryFixQualifier(qualifiedName, model, changes);
                return;
            }

            if (node is IdentifierNameSyntax identifier && (diagnostic.Id == "CS0117" || diagnostic.Id == "CS1061"))
                TryFixMember(identifier, model, changes);
        }

        private static bool TryFixInvocation(Diagnostic diagnostic, InvocationExpressionSyntax invocation,
            SemanticModel model, List<Change> changes)
        {
            var memberAccess = invocation.Expression as MemberAccessExpressionSyntax;
            var name = memberAccess != null
                ? memberAccess.Name.Identifier.Text
                : (invocation.Expression as SimpleNameSyntax)?.Identifier.Text;
            var receiver = memberAccess?.Expression.ToString() ?? "";
            var arguments = invocation.ArgumentList.Arguments;
            var closeParen = invocation.ArgumentList.CloseParenToken.SpanStart;

            switch (name)
            {
                case "GetTexture" when arguments.Count == 1 && receiver.EndsWith("UnityWebRequestTexture"):
                    Add(changes, new TextSpan(closeParen, 0), ", false", "GetTexture(url) -> GetTexture(url, false)");
                    return true;

                case "FindObjectsOfType" when arguments.Count == 1 && arguments[0].Expression is TypeOfExpressionSyntax typeOf:
                    return FixFindObjectsOfType(invocation, typeOf, model, changes);

                case "ColorHSV" when arguments.Count < 8 && arguments.Count % 2 == 0:
                    var missing = ColorHsvDefaults.Skip(arguments.Count);
                    Add(changes, new TextSpan(closeParen, 0), (arguments.Count == 0 ? "" : ", ") + string.Join(", ", missing),
                        "ColorHSV: Unity defaults for the missing arguments");
                    return true;

                case "Join" when diagnostic.Id == "CS0121" && arguments.Count == 2:
                    return FixAmbiguousJoin(arguments[1].Expression, model, changes);

                case "LookAt" when arguments.Count == 3 && TypeName(memberAccess?.Expression, model) == "Matrix4x4":
                    // This is Unity's definition: matrix at 'from', with the z axis towards 'to'.
                    var from = "(" + arguments[0].Expression + ")";
                    Add(changes, invocation.Span,
                        "global::Ferrite.Matrix4x4.TRS(" + from + ", global::Ferrite.Quaternion.LookRotation(("
                        + arguments[1].Expression + ") - " + from + ", " + arguments[2].Expression + "), global::Ferrite.Vector3.one)",
                        "Matrix4x4.LookAt(from, to, up) -> Matrix4x4.TRS(from, LookRotation(to - from, up), one)");
                    return true;

                case "Store" when arguments.Count == 3 && TypeName(memberAccess?.Expression, model) == "FileStorage"
                                  && HasMember(memberAccess.Expression, "StoreByCrc", model):
                    // The new FileStorage indexes by (entity, part): StoreByCrc uses the crc as
                    // the part, which is what Store(data, type, entity) used to do.
                    Add(changes, TextSpan.FromBounds(memberAccess.Name.SpanStart, invocation.Span.End),
                        "StoreByCrc(" + arguments[2] + ", " + arguments[1] + ", " + arguments[0] + ")",
                        "FileStorage.Store(data, type, entity) -> StoreByCrc(entity, type, data)");
                    return true;
            }

            // Ferrite's PhysicsScene has no queries: those of the default scene are in Physics,
            // with the same arguments; the variant with a results array is called *NonAlloc.
            if (memberAccess != null && TypeName(memberAccess.Expression, model) == "PhysicsScene")
            {
                foreach (var candidate in new[] { name, name + "NonAlloc" })
                {
                    var text = "global::Ferrite.Physics." + candidate + invocation.ArgumentList;
                    var info = model.GetSpeculativeSymbolInfo(invocation.SpanStart, SyntaxFactory.ParseExpression(text),
                        SpeculativeBindingOption.BindAsExpression);
                    if (info.Symbol is IMethodSymbol)
                    {
                        Add(changes, invocation.Span, text, "PhysicsScene." + name + " -> Physics." + candidate);
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool TryFixArgument(InvocationExpressionSyntax invocation, SemanticModel model, List<Change> changes)
        {
            var memberAccess = invocation.Expression as MemberAccessExpressionSyntax;
            var name = memberAccess != null
                ? memberAccess.Name.Identifier.Text
                : (invocation.Expression as SimpleNameSyntax)?.Identifier.Text;
            var arguments = invocation.ArgumentList.Arguments;

            switch (name)
            {
                case "Post" when arguments.Count == 2 && memberAccess != null
                                 && TypeName(memberAccess.Expression, model) == "UnityWebRequest":
                    var form = model.GetTypeInfo(arguments[1].Expression).Type;
                    if (form != null && IsStringDictionary(form))
                    {
                        // Post(url, Dictionary<string, string>) does not exist on Ferrite: the same
                        // urlencoded form comes from a WWWForm holding just the fields.
                        Add(changes, arguments[1].Span,
                            "((global::System.Func<global::System.Collections.Generic.IEnumerable<global::System.Collections.Generic.KeyValuePair<string, string>>, global::Ferrite.WWWForm>)"
                            + "(ferriteFields => { var ferriteForm = new global::Ferrite.WWWForm(); foreach (var ferriteField in ferriteFields) ferriteForm.AddField(ferriteField.Key, ferriteField.Value); return ferriteForm; }))("
                            + arguments[1].Expression + ")",
                            "UnityWebRequest.Post(url, Dictionary) -> Post(url, WWWForm with the same fields)");
                        return true;
                    }
                    if (form == null || (form.Name != "FerriteMultipartForm" && !form.ToDisplayString().Contains("IMultipartFormSection")))
                        return false;
                    Add(changes, memberAccess.Span, "FerriteMultipartForm.Post", "UnityWebRequest.Post(multipart) -> FerriteMultipartForm.Post");
                    return true;

                case "CreateInstance" when arguments.Count == 1:
                    var typeText = TypeFromString(arguments[0].Expression, invocation.SpanStart, model);
                    if (typeText == null) return false;
                    Add(changes, arguments[0].Span, "typeof(" + typeText + ")", "CreateInstance(\"T\") -> CreateInstance(typeof(T))");
                    return true;

                case "GetComponent" when arguments.Count == 1
                                         && model.GetTypeInfo(arguments[0].Expression).Type?.SpecialType == SpecialType.System_String:
                    // Ferrite does not look up components by name: the type name is compared,
                    // also in the Namespace.Outer/Nested form that plugins use.
                    var receiver = memberAccess != null ? memberAccess.Expression + "." : "";
                    var wanted = "(" + arguments[0].Expression + ")";
                    Add(changes, invocation.Span,
                        "global::System.Linq.Enumerable.FirstOrDefault(" + receiver + "GetComponents<global::Ferrite.Component>(), "
                        + "ferriteComponent => ferriteComponent.GetType().Name == " + wanted
                        + " || ferriteComponent.GetType().FullName == " + wanted
                        + " || ferriteComponent.GetType().FullName.Replace('+', '/') == " + wanted + ")",
                        "GetComponent(\"name\") -> first component whose type has that name");
                    return true;
            }

            return false;
        }

        /// <summary>The type named by <c>nameof(T)</c> or by a string literal, if it resolves.</summary>
        private static string TypeFromString(ExpressionSyntax expression, int position, SemanticModel model)
        {
            string text = null;
            if (expression is InvocationExpressionSyntax call && call.Expression.ToString() == "nameof"
                && call.ArgumentList.Arguments.Count == 1)
                text = call.ArgumentList.Arguments[0].Expression.ToString();
            else if (expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
                text = literal.Token.ValueText;
            if (string.IsNullOrWhiteSpace(text)) return null;

            var type = model.GetSpeculativeTypeInfo(position, SyntaxFactory.ParseTypeName(text),
                SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
            return type == null || type.TypeKind == TypeKind.Error ? null : text;
        }

        /// <summary>True if the type is, or implements, <c>IDictionary&lt;string, string&gt;</c>.</summary>
        private static bool IsStringDictionary(ITypeSymbol type)
        {
            var candidates = new[] { type }.Concat(type.AllInterfaces);
            return candidates.OfType<INamedTypeSymbol>().Any(t =>
                t.Name == "IDictionary" && t.TypeArguments.Length == 2
                && t.TypeArguments.All(a => a.SpecialType == SpecialType.System_String));
        }

        private static string TypeName(ExpressionSyntax expression, SemanticModel model)
        {
            if (expression == null) return "";
            var type = model.GetTypeInfo(expression).Type ?? model.GetSymbolInfo(expression).Symbol as ITypeSymbol;
            return type?.Name ?? "";
        }

        private static bool HasMember(ExpressionSyntax expression, string member, SemanticModel model)
        {
            var type = model.GetTypeInfo(expression).Type ?? model.GetSymbolInfo(expression).Symbol as ITypeSymbol;
            return type != null && type.GetMembers(member).Any();
        }

        private static bool IsStatementAssignment(MemberAccessExpressionSyntax memberAccess, out AssignmentExpressionSyntax assignment)
        {
            assignment = memberAccess.Parent as AssignmentExpressionSyntax;
            return assignment != null
                   && assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
                   && assignment.Left == memberAccess
                   && assignment.Parent is ExpressionStatementSyntax;
        }

        /// <summary>
        /// Inserts into the plugin the Unity types that Ferrite lacks and that the script can
        /// rebuild, when an error names them. They go in a public static class of the plugin's
        /// own, appended after the last line of the original, formatted: a top-level type would
        /// collide with the same type in another plugin, because Oxide compiles several plugins
        /// into one assembly, and lines added below the last one shift nothing. A 'using static'
        /// on the line of an existing 'using' imports them.
        /// </summary>
        private void InjectShims(List<Diagnostic> errors, SyntaxTree tree, SemanticModel model, List<Change> changes,
            HashSet<string> injected)
        {
            if (_shimTriggers.Count == 0) return;
            var root = (CompilationUnitSyntax)tree.GetRoot();
            var usings = root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Where(u => u.Alias == null && u.Name != null).ToList();
            var wantedInFile = new List<string>();
            string shimFullName;
            var shimContainer = ShimContainer(root, out shimFullName);

            foreach (var diagnostic in errors)
            {
                var start = diagnostic.Location.SourceSpan.Start;
                // In an expression the error covers the whole qualified name (System.Drawing.Graphics):
                // the name that matters is the rightmost one.
                var located = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
                var named = located as SimpleNameSyntax
                            ?? (located as MemberAccessExpressionSyntax)?.Name
                            ?? (located as QualifiedNameSyntax)?.Right;
                var token = named != null ? named.Identifier : root.FindToken(start);
                string trigger = null;

                // CS1069: the type exists only in an assembly the runtime lacks (System.Drawing.Common).
                if (diagnostic.Id == "CS0246" || diagnostic.Id == "CS0103" || diagnostic.Id == "CS1069")
                {
                    trigger = token.ValueText;
                }
                else if (diagnostic.Id == "CS1061" && token.Parent is IdentifierNameSyntax member
                         && member.Parent is MemberAccessExpressionSyntax access && access.Name == member)
                {
                    trigger = TypeName(access.Expression, model) + "." + member.Identifier.Text;
                }

                string key;
                if (trigger == null || !_shimTriggers.TryGetValue(trigger, out key)) continue;

                string requiredUsing;
                if (_shimRequiredUsing.TryGetValue(key, out requiredUsing)
                    && diagnostic.Id != "CS1069"
                    && !usings.Any(u => u.Name.ToString().StartsWith(requiredUsing, StringComparison.Ordinal)))
                    continue;

                // A qualified name (System.Drawing.Graphics, also inside an alias) must be
                // redirected to the plugin's container: the import alone does not reach it.
                if (requiredUsing != null && token.Parent is SimpleNameSyntax simple)
                {
                    SyntaxNode left = null;
                    if (simple.Parent is QualifiedNameSyntax qualified && qualified.Right == simple) left = qualified.Left;
                    else if (simple.Parent is MemberAccessExpressionSyntax memberAccess && memberAccess.Name == simple) left = memberAccess.Expression;
                    var leftText = left == null ? "" : string.Concat(left.ToString().Where(c => !char.IsWhiteSpace(c))).Replace("global::", "");
                    if (leftText.StartsWith(requiredUsing, StringComparison.Ordinal))
                        Add(changes, left.Span, "global::" + shimFullName, leftText + "." + simple.Identifier.Text + " -> " + shimFullName + "." + simple.Identifier.Text);
                }

                if (injected.Add("file|" + key)) wantedInFile.Add(key);
            }

            var source = root.SyntaxTree.GetText().ToString();
            var newline = source.Contains("\r\n") ? "\r\n" : "\n";
            var markerAt = source.IndexOf(AppendedMarker, StringComparison.Ordinal);
            var existing = markerAt < 0 ? null : root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(c => c.SpanStart > markerAt && c.Identifier.Text == shimContainer);

            if (wantedInFile.Count > 0)
            {
                var body = new StringBuilder();
                for (var i = 0; i < wantedInFile.Count; i++)
                {
                    if (i > 0) body.Append(newline);
                    foreach (var line in _shimTexts[wantedInFile[i]].Split('\n'))
                        body.Append(line.Length == 0 ? "" : "    " + line).Append(newline);
                }

                var rule = "types missing on Ferrite rebuilt in " + shimFullName + ", after the last line of the original: " + string.Join(", ", wantedInFile);
                var approximate = wantedInFile.Any(_approximateShims.Contains);
                if (existing != null)
                {
                    // An earlier pass already appended the container: the new types join it.
                    Add(changes, new TextSpan(existing.CloseBraceToken.SpanStart, 0), newline + body, rule, approximate);
                }
                else
                {
                    // After the very end of the file: lines added below the last one shift nothing.
                    // The marker tells the reader where the original ends, and Fix uses it to
                    // check exactly that.
                    var block = new StringBuilder();
                    if (source.Length > 0 && !source.EndsWith("\n", StringComparison.Ordinal)) block.Append(newline);
                    block.Append(newline).Append(AppendedMarker).Append(newline);
                    block.Append("public static class ").Append(shimContainer).Append(newline).Append('{').Append(newline);
                    block.Append(body);
                    block.Append('}').Append(newline);
                    Add(changes, new TextSpan(source.Length, 0), block.ToString(), rule, approximate);
                }
            }

            if (wantedInFile.Count == 0 && existing == null) return;

            // 'using static' imports the nested types of the container. It goes on the line of an
            // existing 'using', so no line moves: next to the one that looked for the types
            // (using System.Drawing;), otherwise before the first one of the file. It is looked
            // for in the text rather than remembered: a change at the same spot can push it out
            // of a pass, and the next pass must try again.
            var import = "global::" + shimFullName;
            if (root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Any(u => u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) && u.Name != null && u.Name.ToString() == import))
                return;

            UsingDirectiveSyntax after = null;
            foreach (var pair in _shimRequiredUsing)
            {
                if (!injected.Contains("file|" + pair.Key)) continue;
                after = usings.FirstOrDefault(u => u.Name.ToString().StartsWith(pair.Value, StringComparison.Ordinal));
                if (after != null) break;
            }

            if (after != null)
            {
                Add(changes, new TextSpan(after.Span.End, 0), " using static " + import + ";",
                    "using static " + shimFullName + "; next to using " + after.Name + ";");
                return;
            }

            var first = (SyntaxNode)root.Usings.FirstOrDefault()
                        ?? (SyntaxNode)usings.FirstOrDefault()
                        ?? (SyntaxNode)root.AttributeLists.FirstOrDefault()
                        ?? root.Members.FirstOrDefault();
            if (first != null)
                Add(changes, new TextSpan(first.SpanStart, 0), "using static " + import + "; ",
                    "using static " + shimFullName + "; before the first using of the file");
        }

        private static bool FixFindObjectsOfType(InvocationExpressionSyntax invocation, TypeOfExpressionSyntax typeOf,
            SemanticModel model, List<Change> changes)
        {
            var ferriteObject = model.Compilation.GetTypeByMetadataName("Ferrite.Object");
            if (ferriteObject == null) return false;

            var type = model.GetTypeInfo(typeOf.Type).Type;
            var typeText = typeOf.Type.ToString().Trim();

            // The cast to Object[] keeps the type Unity's overload returned: the code that follows
            // (assignments, element casts) stays valid as it is.
            var replacement = type != null && DerivesFrom(type, ferriteObject)
                ? "((global::Ferrite.Object[])global::Ferrite.Object.FindObjectsOfType<" + typeText + ">())"
                : "global::System.Linq.Enumerable.ToArray(global::System.Linq.Enumerable.Where("
                  + "global::Ferrite.Object.FindObjectsOfType<global::Ferrite.Object>(), ferriteFound => ferriteFound is "
                  + typeText + "))";

            Add(changes, invocation.Span, replacement, "FindObjectsOfType(typeof(T)) -> FindObjectsOfType<T>()");
            return true;
        }

        private static bool FixAmbiguousJoin(ExpressionSyntax argument, SemanticModel model, List<Change> changes)
        {
            var type = model.GetTypeInfo(argument).Type;
            var enumerable = model.Compilation.GetSpecialType(SpecialType.System_Collections_Generic_IEnumerable_T);
            if (type == null) return false;

            var element = new[] { type }.Concat(type.AllInterfaces)
                .OfType<INamedTypeSymbol>()
                .FirstOrDefault(t => SymbolEqualityComparer.Default.Equals(t.OriginalDefinition, enumerable));
            if (element == null) return false;

            var elementText = element.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            Add(changes, argument.Span,
                "(global::System.Collections.Generic.IEnumerable<" + elementText + ">)(" + argument + ")",
                "string.Join: ambiguous argument cast to IEnumerable<T>");
            return true;
        }

        private static void TryFixMember(IdentifierNameSyntax identifier, SemanticModel model, List<Change> changes)
        {
            if (!(identifier.Parent is MemberAccessExpressionSyntax memberAccess) || memberAccess.Name != identifier) return;

            var receiverType = model.GetTypeInfo(memberAccess.Expression).Type
                               ?? model.GetSymbolInfo(memberAccess.Expression).Symbol as ITypeSymbol;
            var receiverName = receiverType?.Name ?? "";

            if (identifier.Identifier.Text == "fwd" && receiverName == "Vector3")
            {
                Add(changes, identifier.Span, "forward", "Vector3.fwd -> Vector3.forward");
                return;
            }

            // Ferrite's ConfigurableJoint only exposes the angular drives, although its PhysX joint
            // has the linear ones: they go to the FerriteLinearDrive component rebuilt in the
            // plugin. Covered: the assignment as a statement of its own, and a plain read.
            var memberName = identifier.Identifier.Text;
            if ((memberName == "xDrive" || memberName == "yDrive" || memberName == "zDrive")
                && receiverName == "ConfigurableJoint")
            {
                string driveContainer;
                ShimContainer((CompilationUnitSyntax)identifier.SyntaxTree.GetRoot(), out driveContainer);
                var linearDrive = "global::" + driveContainer + ".FerriteLinearDrive";
                var axis = "global::Ferrite.PhysX.PxD6Drive." + char.ToUpperInvariant(memberName[0]);
                var joint = memberAccess.Expression.ToString();

                if (IsStatementAssignment(memberAccess, out var driveAssignment))
                {
                    Add(changes, driveAssignment.Span, linearDrive + ".Set(" + joint + ", " + axis + ", " + driveAssignment.Right + ")",
                        "ConfigurableJoint." + memberName + " = d -> FerriteLinearDrive.Set (linear drive of Ferrite's PhysX joint)");
                    return;
                }

                var driveWritten = (memberAccess.Parent is AssignmentExpressionSyntax anyDriveAssignment && anyDriveAssignment.Left == memberAccess)
                                   || (memberAccess.Parent is ArgumentSyntax driveArgument && !driveArgument.RefKindKeyword.IsKind(SyntaxKind.None));
                if (!driveWritten)
                    Add(changes, memberAccess.Span, linearDrive + ".Get(" + joint + ", " + axis + ")",
                        "ConfigurableJoint." + memberName + " read -> FerriteLinearDrive.Get");
                return;
            }

            // Ferrite's WWWForm has no files: the local variable switches to the multipart form
            // rebuilt in the plugin, and the Post that uses it follows in the next pass.
            if (memberName == "AddBinaryData" && receiverName == "WWWForm")
            {
                var local = model.GetSymbolInfo(memberAccess.Expression).Symbol as ILocalSymbol;
                var declarator = local?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() as VariableDeclaratorSyntax;
                if (declarator?.SyntaxTree == identifier.SyntaxTree
                    && declarator.Initializer?.Value is ObjectCreationExpressionSyntax creation
                    && declarator.Parent is VariableDeclarationSyntax declaration)
                {
                    Add(changes, creation.Type.Span, "FerriteMultipartForm", "new WWWForm() -> new FerriteMultipartForm() (files)");
                    if (!declaration.Type.IsVar)
                        Add(changes, declaration.Type.Span, "FerriteMultipartForm", "WWWForm -> FerriteMultipartForm (files)");
                }
                return;
            }

            // Ferrite has no linear velocity cap: the cap goes to the FerriteMaxLinearVelocity
            // component rebuilt in the plugin, which applies it at every physics step. Covered:
            // the assignment as a statement of its own (also +=, -=, *=, /=), and a plain read.
            // ++/--, an assignment used as a value and ref/out stay among the errors to review
            // by hand.
            if (memberName == "maxLinearVelocity" && receiverName == "Rigidbody")
            {
                string shimFullName;
                ShimContainer((CompilationUnitSyntax)identifier.SyntaxTree.GetRoot(), out shimFullName);
                var limiter = "global::" + shimFullName + ".FerriteMaxLinearVelocity";
                var body = memberAccess.Expression.ToString();

                if (memberAccess.Parent is AssignmentExpressionSyntax assignment
                    && assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && assignment.Left == memberAccess
                    && assignment.Parent is ExpressionStatementSyntax)
                {
                    Add(changes, assignment.Span, limiter + ".Set(" + body + ", " + assignment.Right + ")",
                        "maxLinearVelocity = v -> FerriteMaxLinearVelocity.Set (cap applied at every physics step)", approximate: true);
                    return;
                }

                if (memberAccess.Parent is AssignmentExpressionSyntax compound
                    && compound.Left == memberAccess
                    && compound.Parent is ExpressionStatementSyntax
                    && (compound.IsKind(SyntaxKind.AddAssignmentExpression) || compound.IsKind(SyntaxKind.SubtractAssignmentExpression)
                        || compound.IsKind(SyntaxKind.MultiplyAssignmentExpression) || compound.IsKind(SyntaxKind.DivideAssignmentExpression)))
                {
                    var op = compound.OperatorToken.Text.TrimEnd('=');
                    Add(changes, compound.Span,
                        limiter + ".Set(" + body + ", " + limiter + ".Get(" + body + ") " + op + " (" + compound.Right + "))",
                        "maxLinearVelocity " + op + "= v -> FerriteMaxLinearVelocity.Set (cap applied at every physics step)", approximate: true);
                    return;
                }

                var written = (memberAccess.Parent is AssignmentExpressionSyntax anyAssignment && anyAssignment.Left == memberAccess)
                              || memberAccess.Parent.IsKind(SyntaxKind.PreIncrementExpression)
                              || memberAccess.Parent.IsKind(SyntaxKind.PreDecrementExpression)
                              || memberAccess.Parent.IsKind(SyntaxKind.PostIncrementExpression)
                              || memberAccess.Parent.IsKind(SyntaxKind.PostDecrementExpression)
                              || (memberAccess.Parent is ArgumentSyntax argument && !argument.RefKindKeyword.IsKind(SyntaxKind.None));
                if (!written)
                    Add(changes, memberAccess.Span, limiter + ".Get(" + body + ")",
                        "maxLinearVelocity read -> FerriteMaxLinearVelocity.Get");
            }
        }

        private static HashSet<string> PublicTypeNames(string path)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            using (var stream = System.IO.File.OpenRead(path))
            using (var pe = new System.Reflection.PortableExecutable.PEReader(stream))
            {
                if (!pe.HasMetadata) return result;
                var metadata = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
                foreach (var handle in metadata.TypeDefinitions)
                {
                    var type = metadata.GetTypeDefinition(handle);
                    if (!type.GetDeclaringType().IsNil) continue;
                    if ((type.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public) continue;
                    result.Add(metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name));
                }
            }

            return result;
        }

        // Qualified UnityEngine.X, where X does not exist in UnityEngine but Ferrite.X does: this
        // is what ModFix does, redone here for the files ModFix cannot work on.
        private static void TryFixQualifier(SimpleNameSyntax name, SemanticModel model, List<Change> changes)
        {
            SyntaxNode left;
            if (name.Parent is QualifiedNameSyntax qualified && qualified.Right == name) left = qualified.Left;
            else if (name.Parent is MemberAccessExpressionSyntax access && access.Name == name) left = access.Expression;
            else return;

            var leftText = string.Concat(left.ToString().Where(c => !char.IsWhiteSpace(c)));
            var global = leftText.StartsWith("global::", StringComparison.Ordinal);
            if (global) leftText = leftText.Substring("global::".Length);
            if (leftText != "UnityEngine" && !leftText.StartsWith("UnityEngine.", StringComparison.Ordinal)) return;

            var ferriteNamespace = "Ferrite" + leftText.Substring("UnityEngine".Length);
            var arity = name is GenericNameSyntax generic ? "`" + generic.Arity : "";
            // GetTypeByMetadataName returns null when several assemblies declare the same name,
            // and Ferrite has several of them (the Stubs): it is enough for one to be public.
            var exists = model.Compilation.GetTypesByMetadataName(ferriteNamespace + "." + name.Identifier.Text + arity)
                             .Any(t => t.DeclaredAccessibility == Accessibility.Public)
                         || FindNamespace(model.Compilation, ferriteNamespace + "." + name.Identifier.Text) != null;
            if (!exists) return;

            Add(changes, left.Span, (global ? "global::" : "") + ferriteNamespace,
                "UnityEngine." + name.Identifier.Text + " -> Ferrite." + name.Identifier.Text);
        }

        // 'using UnityEngine.UI;' imports names that live in Ferrite.UI on Ferrite: the twin
        // import is added on the same line, as Oxide does for 'using UnityEngine;'.
        private static void AddFerriteUsings(SyntaxTree tree, Compilation compilation, List<Change> changes)
        {
            var root = (CompilationUnitSyntax)tree.GetRoot();
            var directives = root.DescendantNodes().OfType<UsingDirectiveSyntax>().ToList();
            var present = new HashSet<string>(directives.Where(u => u.Alias == null && u.StaticKeyword.IsKind(SyntaxKind.None))
                .Select(u => u.Name.ToString()));

            foreach (var directive in directives)
            {
                if (directive.Alias != null || !directive.StaticKeyword.IsKind(SyntaxKind.None) || directive.Name == null) continue;
                var text = directive.Name.ToString();
                if (!text.StartsWith("UnityEngine.", StringComparison.Ordinal)) continue;

                var ferrite = "Ferrite" + text.Substring("UnityEngine".Length);
                if (present.Contains(ferrite) || FindNamespace(compilation, ferrite) == null) continue;

                present.Add(ferrite);
                Add(changes, new TextSpan(directive.Span.End, 0), " using " + ferrite + ";",
                    "using " + text + "; -> also using " + ferrite + ";");
            }
        }

        // System.Reflection.BindingFlags values, as reflection reads them.
        private const int IgnoreCaseFlag = 1;
        private const int DeclaredOnlyFlag = 2;
        private const int InstanceFlag = 4;
        private const int StaticFlag = 8;
        private const int PublicFlag = 16;
        private const int NonPublicFlag = 32;
        private const int FlattenHierarchyFlag = 64;

        /// <summary>
        /// Oxide compiles plugins against publicized assemblies, so
        /// typeof(T).GetMethod("Name", BindingFlags.Public | ...) compiles even when the member
        /// is protected or private on Ferrite; at run time reflection sees the real access,
        /// returns null, and Harmony stops with "Null method for ...". When the plugin's flags
        /// find nothing in the real assembly and the same flags plus NonPublic find exactly one
        /// member, NonPublic is added on the same line: a call that works today never changes,
        /// and the member found is the only one there is. Two candidates would make reflection
        /// throw AmbiguousMatchException, none means the member is gone: both are only reported.
        /// A call without a flags argument is only reported too, because adding one could pick
        /// another overload.
        /// </summary>
        private void FixReflectionVisibility(SyntaxTree tree, SemanticModel model, List<Change> changes, PluginFixResult result)
        {
            foreach (var invocation in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var access = invocation.Expression as MemberAccessExpressionSyntax;
                var typeOf = access?.Expression as TypeOfExpressionSyntax;
                if (typeOf == null) continue;
                var kind = access.Name.Identifier.Text;
                if (kind != "GetMethod" && kind != "GetField" && kind != "GetProperty") continue;
                var arguments = invocation.ArgumentList.Arguments;
                if (arguments.Count < 1 || arguments.Count > 2) continue;

                // A literal or nameof(...): both are constants.
                var nameValue = model.GetConstantValue(arguments[0].Expression);
                if (!nameValue.HasValue || !(nameValue.Value is string name)) continue;

                // Without flags, GetMethod(string) looks for public instance and static members.
                var flags = InstanceFlag | StaticFlag | PublicFlag;
                if (arguments.Count == 2)
                {
                    if (model.GetTypeInfo(arguments[1].Expression).Type?.Name != "BindingFlags") continue;
                    var flagsValue = model.GetConstantValue(arguments[1].Expression);
                    if (!flagsValue.HasValue || flagsValue.Value == null) continue;
                    flags = Convert.ToInt32(flagsValue.Value, CultureInfo.InvariantCulture);
                }
                if ((flags & NonPublicFlag) != 0) continue;

                var target = OriginalType(model.GetTypeInfo(typeOf.Type).Type as INamedTypeSymbol);
                if (target == null) continue;
                if (ReflectionMatches(target, kind, name, flags) != 0) continue;

                var widened = ReflectionMatches(target, kind, name, flags | NonPublicFlag);
                var line = tree.GetLineSpan(invocation.Span).StartLinePosition.Line + 1;
                var call = kind + "(\"" + name + "\")";
                var member = target.Name + "." + name;
                if (widened == 1 && arguments.Count == 2)
                {
                    var flagsExpression = arguments[1].Expression;
                    var addition = " | global::System.Reflection.BindingFlags.NonPublic";
                    if (flagsExpression is ConditionalExpressionSyntax)
                    {
                        Add(changes, flagsExpression.Span, "(" + flagsExpression + ")" + addition,
                            call + " -> also NonPublic: " + member + " is not public on Ferrite, reflection would return null");
                    }
                    else
                    {
                        Add(changes, new TextSpan(flagsExpression.Span.End, 0), addition,
                            call + " -> also NonPublic: " + member + " is not public on Ferrite, reflection would return null");
                    }
                }
                else if (widened == 1)
                {
                    result.Notes.Add("line " + line + ": " + call + " looks only for public members and " + member
                                     + " is not public on Ferrite, so it returns null; not fixed, because adding a BindingFlags argument could pick another overload");
                }
                else if (widened > 1)
                {
                    result.Notes.Add("line " + line + ": " + call + " returns null on Ferrite, where " + member + " is not public; not fixed, because with NonPublic "
                                     + widened + " members match and reflection would throw AmbiguousMatchException");
                }
                else
                {
                    result.Notes.Add("line " + line + ": " + call + " returns null on Ferrite: " + target.Name + " has no such member");
                }
            }
        }

        /// <summary>
        /// The type as it really is, from the assembly before publicizing; null for the types of
        /// the plugin itself and of the assemblies that are not publicized, whose access is
        /// already the real one.
        /// </summary>
        private INamedTypeSymbol OriginalType(INamedTypeSymbol type)
        {
            if (type == null || type.TypeKind == TypeKind.Error || type.ContainingAssembly == null) return null;
            if (!_publicizedAssemblies.Contains(type.ContainingAssembly.Identity.Name)) return null;

            var originals = OriginalCompilation();
            foreach (var reference in originals.References)
            {
                var assembly = originals.GetAssemblyOrModuleSymbol(reference) as IAssemblySymbol;
                if (assembly == null || assembly.Identity.Name != type.ContainingAssembly.Identity.Name) continue;
                return assembly.GetTypeByMetadataName(MetadataFullName(type.OriginalDefinition));
            }
            return null;
        }

        /// <summary>
        /// An empty compilation over the real assemblies, used only to look up their symbols.
        /// </summary>
        private CSharpCompilation OriginalCompilation()
        {
            if (_originalCompilation == null)
                _originalCompilation = CSharpCompilation.Create("RustFerritePortOriginals", references: _originalReferences, options: _compilationOptions);
            return _originalCompilation;
        }

        // '// Reference: Name', the lines Oxide reads to add an assembly to the plugin's compilation.
        private static readonly Regex ReferenceDirective = new Regex(@"^[ \t]*//[ \t]*Reference[ \t]*:[ \t]*([\w\.\-]+)", RegexOptions.Multiline);

        /// <summary>
        /// Oxide adds every '// Reference: Name' to the plugin's compilation, and when the
        /// assembly is a Unity one Ferrite lacks (Unity.Mathematics, Unity.Burst) the plugin is not
        /// compiled at all ("Assembly referenced by X plugin does not exist"), while this script,
        /// which compiles against the whole of bin, sees nothing wrong. ModFix already turns the
        /// 'using Unity.X;' into 'using Ferrite.X;': the reference follows, to the Ferrite assembly
        /// of the same name, or else to the only one that holds the namespace Ferrite.X
        /// (Unity.Burst -> Ferrite.Jobs, which holds Ferrite.Burst). When it is already a default
        /// reference Oxide logs "Ignored unnecessary" and goes on. UnityEngine.* lines are left
        /// alone: Oxide ignores them by itself.
        /// </summary>
        private void FixReferenceDirectives(string text, List<Change> changes, PluginFixResult result)
        {
            foreach (Match match in ReferenceDirective.Matches(text))
            {
                var group = match.Groups[1];
                var name = group.Value.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                    ? group.Value.Substring(0, group.Value.Length - 4)
                    : group.Value;
                if (!name.StartsWith("Unity.", StringComparison.Ordinal) || _serverAssemblies.Contains(name)) continue;

                var ferriteName = "Ferrite." + name.Substring("Unity.".Length);
                string replacement = null;
                if (_serverAssemblies.Contains(ferriteName))
                {
                    replacement = ferriteName;
                }
                else
                {
                    var holders = NamespaceAssemblies(ferriteName);
                    if (holders.Count == 1) replacement = holders[0];
                }

                if (replacement == null)
                {
                    var line = text.Take(group.Index).Count(c => c == '\n') + 1;
                    result.Notes.Add("line " + line + ": '// Reference: " + group.Value + "' names an assembly Ferrite lacks and no Ferrite one replaces it;"
                                     + " Oxide will not compile the plugin while the line is there");
                    continue;
                }

                Add(changes, new TextSpan(group.Index, group.Length), replacement,
                    "// Reference: " + group.Value + " -> " + replacement + " (" + name + ".dll does not exist on Ferrite, Oxide would not compile the plugin)");
            }
        }

        /// <summary>
        /// The assemblies whose public types include some in the namespace fullName.
        /// </summary>
        private List<string> NamespaceAssemblies(string fullName)
        {
            INamespaceSymbol space = OriginalCompilation().GlobalNamespace;
            foreach (var part in fullName.Split('.'))
            {
                space = space.GetNamespaceMembers().FirstOrDefault(n => n.Name == part);
                if (space == null) return new List<string>();
            }

            return space.ConstituentNamespaces
                .Where(n => n.ContainingAssembly != null && n.GetTypeMembers().Any(t => t.DeclaredAccessibility == Accessibility.Public))
                .Select(n => n.ContainingAssembly.Identity.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static string MetadataFullName(INamedTypeSymbol type)
        {
            if (type.ContainingType != null) return MetadataFullName(type.ContainingType) + "+" + type.MetadataName;
            var space = type.ContainingNamespace;
            return space == null || space.IsGlobalNamespace ? type.MetadataName : space.ToDisplayString() + "." + type.MetadataName;
        }

        /// <summary>
        /// How many members Type.GetMethod/GetField/GetProperty(name, flags) would find, with the
        /// rules of reflection: public members need Public and the others NonPublic, instance
        /// members need Instance and static ones Static; inherited private members never count,
        /// inherited static ones only with FlattenHierarchy, and an override hides what it
        /// overrides. More than one is an AmbiguousMatchException at run time.
        /// </summary>
        private static int ReflectionMatches(INamedTypeSymbol type, string kind, string name, int flags)
        {
            var comparison = (flags & IgnoreCaseFlag) != 0 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var hidden = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            var count = 0;

            for (var current = type; current != null; current = current.BaseType)
            {
                var inherited = !SymbolEqualityComparer.Default.Equals(current, type);
                foreach (var member in current.GetMembers())
                {
                    if (!string.Equals(member.MetadataName, name, comparison)) continue;

                    ISymbol overridden = null;
                    if (kind == "GetMethod")
                    {
                        var method = member as IMethodSymbol;
                        if (method == null || method.MethodKind == MethodKind.Constructor || method.MethodKind == MethodKind.StaticConstructor) continue;
                        overridden = method.OverriddenMethod;
                    }
                    else if (kind == "GetField")
                    {
                        if (!(member is IFieldSymbol)) continue;
                    }
                    else
                    {
                        var property = member as IPropertySymbol;
                        if (property == null) continue;
                        overridden = property.OverriddenProperty;
                    }

                    if (hidden.Contains(member.OriginalDefinition)) continue;
                    var isPublic = member.DeclaredAccessibility == Accessibility.Public;
                    if ((flags & (isPublic ? PublicFlag : NonPublicFlag)) == 0) continue;
                    if ((flags & (member.IsStatic ? StaticFlag : InstanceFlag)) == 0) continue;
                    if (inherited && member.DeclaredAccessibility == Accessibility.Private) continue;
                    if (inherited && member.IsStatic && (flags & FlattenHierarchyFlag) == 0) continue;

                    count++;
                    for (var o = overridden; o != null; o = (o as IMethodSymbol)?.OverriddenMethod ?? (ISymbol)(o as IPropertySymbol)?.OverriddenProperty)
                        hidden.Add(o.OriginalDefinition);
                }
                if ((flags & DeclaredOnlyFlag) != 0) break;
            }
            return count;
        }

        /// <summary>
        /// Harmony 3, which Ferrite ships, checks the type of a patch's __instance parameter
        /// against the class of the patched method, and refuses the patch when the two classes
        /// are unrelated ("Unrelated classes cannot describe the same non-null object"). Harmony
        /// 2 on Unity did not check: a patch of TunnelDweller declaring 'ScientistNPC __instance'
        /// worked there, and on Ferrite it fails at load time with no compiler error. The
        /// parameter takes the patched type, written as in typeof(...). Each change is kept only
        /// if the plugin still compiles as before; a body that uses members only the declared
        /// type has is left alone and reported.
        /// </summary>
        private void FixHarmonyInstances(string text, SyntaxTree tree, SemanticModel model,
            List<SyntaxTree> extraTrees, List<Change> changes, PluginFixResult result)
        {
            int? errorsBefore = null;
            foreach (var method in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var instance = method.ParameterList.Parameters.FirstOrDefault(p => p.Identifier.Text == "__instance");
                if (instance == null || instance.Type == null || instance.Modifiers.Count > 0) continue;
                if (!(method.Parent is ClassDeclarationSyntax patchClass)) continue;

                // The method's own [HarmonyPatch(typeof(X), ...)] wins over the class's.
                var methodAttributes = HarmonyPatchAttributes(method.AttributeLists).ToList();
                var classAttributes = HarmonyPatchAttributes(patchClass.AttributeLists).ToList();
                var typeOf = PatchArgument<TypeOfExpressionSyntax>(methodAttributes)
                             ?? PatchArgument<TypeOfExpressionSyntax>(classAttributes);
                if (typeOf == null) continue;

                var target = model.GetTypeInfo(typeOf.Type).Type as INamedTypeSymbol;
                var declared = model.GetTypeInfo(instance.Type).Type as INamedTypeSymbol;
                if (target == null || declared == null || target.TypeKind != TypeKind.Class
                    || declared.TypeKind != TypeKind.Class) continue;

                // Harmony compares against the class that declares the patched member, which
                // may be a base of the typeof(...) one: related to either, the patch is valid.
                var owner = PatchedMemberOwner(target, PatchMemberName(methodAttributes.Concat(classAttributes))) ?? target;
                if (Related(declared, target) || Related(declared, owner)) continue;

                var replacement = typeOf.Type.ToString();
                var trial = SourceText.From(text).WithChanges(new TextChange(instance.Type.Span, replacement)).ToString();
                var trialTree = CSharpSyntaxTree.ParseText(trial, _parseOptions, tree.FilePath);
                if (errorsBefore == null) errorsBefore = Errors(model).Count();
                if (Errors(Compile(trialTree, extraTrees).GetSemanticModel(trialTree)).Count() > errorsBefore)
                {
                    var line = tree.GetLineSpan(instance.Span).StartLinePosition.Line + 1;
                    result.Notes.Add("line " + line + ": Harmony __instance is " + declared.Name + " but the patch targets "
                                     + target.Name + "; not fixed because the body uses members " + target.Name
                                     + " lacks. Harmony 3 will refuse this patch on the server");
                    continue;
                }

                Add(changes, instance.Type.Span, replacement,
                    "Harmony __instance " + declared.Name + " -> " + target.Name + ", the patched type (Harmony 3 refuses unrelated classes)");
            }
        }

        private static bool Related(INamedTypeSymbol first, INamedTypeSymbol second)
        {
            return DerivesFrom(first, second) || DerivesFrom(second, first);
        }

        private static IEnumerable<AttributeSyntax> HarmonyPatchAttributes(SyntaxList<AttributeListSyntax> lists)
        {
            return lists.SelectMany(list => list.Attributes).Where(attribute =>
            {
                var name = attribute.Name.ToString();
                var dot = name.LastIndexOf('.');
                if (dot >= 0) name = name.Substring(dot + 1);
                return name == "HarmonyPatch" || name == "HarmonyPatchAttribute";
            });
        }

        /// <summary>First argument of type T among the attributes' arguments, in order.</summary>
        private static T PatchArgument<T>(IEnumerable<AttributeSyntax> attributes) where T : ExpressionSyntax
        {
            return attributes.Where(a => a.ArgumentList != null)
                .SelectMany(a => a.ArgumentList.Arguments)
                .Select(argument => argument.Expression)
                .OfType<T>()
                .FirstOrDefault();
        }

        /// <summary>Name of the patched member: a string literal or nameof(...), if present.</summary>
        private static string PatchMemberName(IEnumerable<AttributeSyntax> attributes)
        {
            var arguments = attributes.Where(a => a.ArgumentList != null)
                .SelectMany(a => a.ArgumentList.Arguments)
                .Select(argument => argument.Expression)
                .ToList();

            var literal = arguments.OfType<LiteralExpressionSyntax>()
                .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression));
            if (literal != null) return literal.Token.ValueText;

            var nameOf = arguments.OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => i.Expression is IdentifierNameSyntax id && id.Identifier.Text == "nameof");
            var operand = nameOf?.ArgumentList.Arguments.FirstOrDefault()?.Expression;
            if (operand is MemberAccessExpressionSyntax access) return access.Name.Identifier.Text;
            if (operand is SimpleNameSyntax simple) return simple.Identifier.Text;
            return null;
        }

        /// <summary>The class, from <paramref name="type"/> up, that declares the member.</summary>
        private static INamedTypeSymbol PatchedMemberOwner(INamedTypeSymbol type, string memberName)
        {
            if (string.IsNullOrEmpty(memberName)) return null;
            for (var current = type; current != null; current = current.BaseType)
                if (current.GetMembers(memberName).Length > 0) return current;
            return null;
        }

        private static INamespaceSymbol FindNamespace(Compilation compilation, string dotted)
        {
            INamespaceSymbol current = compilation.GlobalNamespace;
            foreach (var part in dotted.Split('.'))
            {
                current = current.GetNamespaceMembers().FirstOrDefault(n => n.Name == part);
                if (current == null) return null;
            }

            return current;
        }

        private static bool DerivesFrom(ITypeSymbol type, INamedTypeSymbol baseType)
        {
            if (type is ITypeParameterSymbol parameter)
                return parameter.ConstraintTypes.Any(constraint => DerivesFrom(constraint, baseType));

            for (var current = type; current != null; current = current.BaseType)
                if (SymbolEqualityComparer.Default.Equals(current, baseType)) return true;

            return false;
        }

        private static void Add(List<Change> changes, TextSpan span, string newText, string rule, bool approximate = false)
        {
            // Two errors at the same spot must not produce two overlapping changes.
            if (changes.Any(c => c.Span.OverlapsWith(span) || c.Span == span)) return;
            changes.Add(new Change { Span = span, NewText = newText, Rule = rule, Approximate = approximate });
        }

        private static string Apply(string text, List<Change> changes, PluginFixResult result)
        {
            var source = SourceText.From(text);
            foreach (var change in changes)
            {
                result.Fixes.Add(new PluginFix
                {
                    Rule = change.Rule,
                    Line = source.Lines.GetLineFromPosition(change.Span.Start).LineNumber + 1,
                    Before = Shorten(source.ToString(change.Span)),
                    After = Shorten(change.NewText),
                    Approximate = change.Approximate
                });
            }

            // A replacement that takes fewer lines than the original (reordered arguments that
            // were on two lines) would shift every line below it: the missing newlines are
            // appended at the end, where C# accepts them as whitespace.
            var newline = text.Contains("\r\n") ? "\r\n" : "\n";
            return source.WithChanges(changes.Select(c =>
            {
                var missing = CountLines(source.ToString(c.Span)) - CountLines(c.NewText);
                var padded = missing > 0 ? c.NewText + string.Concat(Enumerable.Repeat(newline, missing)) : c.NewText;
                return new TextChange(c.Span, padded);
            })).ToString();
        }

        private static string Shorten(string text)
        {
            var single = string.Join(" ", text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));
            return single.Length <= 140 ? single : single.Substring(0, 137) + "...";
        }

        private static int CountLines(string text)
        {
            var count = 1;
            foreach (var c in text) if (c == '\n') count++;
            return count;
        }
    }
}
'@

# Unity types Ferrite lacks, rebuilt in the file of the plugin that names them. Triggers lists the
# names that get them inserted: a missing type (CS0246/CS0103), or a missing Type.member (CS1061).
# Each text is appended, as written here, inside a public static class after the last line of
# the plugin, so it is formatted like a normal source file and its types are public. The
# comments stay in the generated plugin, so they are written in English.
$shims = @(
    @{
        Key         = 'multipart'
        Triggers    = 'IMultipartFormSection,MultipartFormDataSection,MultipartFormFileSection,WWWForm.AddBinaryData'
        Approximate = $false
        Text        = @'
// Ferrite lacks Unity's multipart support (IMultipartFormSection, WWWForm.AddBinaryData):
// rebuilt by Convert-PluginToFerrite.ps1.

public interface IMultipartFormSection
{
    string sectionName { get; }
    byte[] sectionData { get; }
    string fileName { get; }
    string contentType { get; }
}

public sealed class MultipartFormDataSection : IMultipartFormSection
{
    public string sectionName { get; }
    public byte[] sectionData { get; }
    public string fileName => null;
    public string contentType { get; }

    public MultipartFormDataSection(string name, byte[] data, string contentType)
    {
        sectionName = name;
        sectionData = data ?? new byte[0];
        this.contentType = contentType;
    }

    public MultipartFormDataSection(string name, byte[] data) : this(name, data, null)
    {
    }

    public MultipartFormDataSection(string name, string data) : this(name, global::System.Text.Encoding.UTF8.GetBytes(data ?? string.Empty), null)
    {
    }

    public MultipartFormDataSection(byte[] data) : this(null, data, null)
    {
    }

    public MultipartFormDataSection(string data) : this(null, data)
    {
    }
}

public sealed class MultipartFormFileSection : IMultipartFormSection
{
    public string sectionName { get; }
    public byte[] sectionData { get; }
    public string fileName { get; }
    public string contentType { get; }

    public MultipartFormFileSection(string name, byte[] data, string fileName, string contentType)
    {
        sectionName = string.IsNullOrEmpty(name) ? "file" : name;
        sectionData = data ?? new byte[0];
        this.fileName = string.IsNullOrEmpty(fileName) ? "file.dat" : fileName;
        this.contentType = string.IsNullOrEmpty(contentType) ? "application/octet-stream" : contentType;
    }

    public MultipartFormFileSection(string name, string data, global::System.Text.Encoding dataEncoding, string fileName)
        : this(name, (dataEncoding ?? global::System.Text.Encoding.UTF8).GetBytes(data ?? string.Empty), fileName, "text/plain; charset=" + (dataEncoding ?? global::System.Text.Encoding.UTF8).WebName)
    {
    }

    public MultipartFormFileSection(string data, global::System.Text.Encoding dataEncoding, string fileName) : this(null, data, dataEncoding, fileName)
    {
    }

    public MultipartFormFileSection(string data, string fileName) : this(null, data, null, fileName)
    {
    }

    public MultipartFormFileSection(string fileName, byte[] data) : this(null, data, fileName, null)
    {
    }
}

public sealed class FerriteMultipartForm
{
    private readonly global::System.Collections.Generic.List<IMultipartFormSection> _sections = new global::System.Collections.Generic.List<IMultipartFormSection>();

    public void AddField(string fieldName, string value)
    {
        _sections.Add(new MultipartFormDataSection(fieldName, value));
    }

    public void AddField(string fieldName, int value)
    {
        AddField(fieldName, value.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }

    public void AddBinaryData(string fieldName, byte[] contents, string fileName = null, string mimeType = null)
    {
        _sections.Add(new MultipartFormFileSection(fieldName, contents, fileName, mimeType));
    }

    public static global::Ferrite.Networking.UnityWebRequest Post(string uri, FerriteMultipartForm form)
    {
        return Post(uri, form._sections);
    }

    public static global::Ferrite.Networking.UnityWebRequest Post(string uri, global::System.Collections.Generic.List<IMultipartFormSection> sections)
    {
        var boundary = "FerriteBoundary" + global::System.Guid.NewGuid().ToString("N");
        var utf8 = global::System.Text.Encoding.UTF8;
        var body = new global::System.IO.MemoryStream();

        foreach (var section in sections)
        {
            var header = new global::System.Text.StringBuilder();
            header.Append("--").Append(boundary).Append("\r\n");
            header.Append("Content-Disposition: form-data; name=\"").Append(string.IsNullOrEmpty(section.sectionName) ? "field" : section.sectionName).Append('"');
            if (section.fileName != null)
            {
                header.Append("; filename=\"").Append(section.fileName).Append('"');
            }

            header.Append("\r\n");
            if (!string.IsNullOrEmpty(section.contentType))
            {
                header.Append("Content-Type: ").Append(section.contentType).Append("\r\n");
            }

            header.Append("\r\n");

            var headerBytes = utf8.GetBytes(header.ToString());
            body.Write(headerBytes, 0, headerBytes.Length);

            var data = section.sectionData ?? new byte[0];
            body.Write(data, 0, data.Length);
            body.Write(new byte[] { 13, 10 }, 0, 2);
        }

        var closing = utf8.GetBytes("--" + boundary + "--\r\n");
        body.Write(closing, 0, closing.Length);

        var upload = new global::Ferrite.Networking.UploadHandlerRaw(body.ToArray());
        upload.contentType = "multipart/form-data; boundary=" + boundary;

        var request = new global::Ferrite.Networking.UnityWebRequest(uri, "POST", new global::Ferrite.Networking.DownloadHandlerBuffer(), upload);
        request.SetRequestHeader("Content-Type", upload.contentType);
        return request;
    }
}
'@
    },
    @{
        Key         = 'navmesh-obstacle'
        Triggers    = 'NavMeshObstacle,NavMeshObstacleShape'
        Approximate = $true
        Text        = @'
// Ferrite lacks NavMeshObstacle: an empty component with the same fields, which does not carve
// the navmesh. Rebuilt by Convert-PluginToFerrite.ps1.

public sealed class NavMeshObstacle : global::Ferrite.MonoBehaviour
{
    public global::Ferrite.Vector3 center;
    public global::Ferrite.Vector3 size;
    public global::Ferrite.Vector3 velocity;
    public float radius;
    public float height;
    public bool carving;
    public bool carveOnlyStationary;
    public float carvingMoveThreshold;
    public float carvingTimeToStationary;
    public NavMeshObstacleShape shape;
}

public enum NavMeshObstacleShape
{
    Capsule = 0,
    Box = 1
}
'@
    },
    @{
        # The plugin's lines that set the cap are the approximation, and the summary counts
        # them: the component itself is not counted a second time.
        Key         = 'max-linear-velocity'
        Triggers    = 'Rigidbody.maxLinearVelocity'
        Approximate = $false
        Text        = @'
// Ferrite lacks Rigidbody.maxLinearVelocity: this component keeps the cap and applies it before
// every physics step. Unity applies it inside the solver, so during a single step the body can
// exceed the cap by what it gains in that step, and the next step brings it back. While there is
// no cap the component is switched off, and a cap equal to the current one changes nothing.
// Rebuilt by Convert-PluginToFerrite.ps1.

public sealed class FerriteMaxLinearVelocity : global::Ferrite.MonoBehaviour
{
    // Unity's default for Rigidbody.maxLinearVelocity: in practice, no cap.
    public const float NoLimit = 1e16f;

    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Ferrite.Rigidbody, FerriteMaxLinearVelocity> Limiters =
        new global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Ferrite.Rigidbody, FerriteMaxLinearVelocity>();

    private global::Ferrite.Rigidbody _body;

    private float _limit = NoLimit;

    private float _limitSquared = NoLimit * NoLimit;

    public static float Get(global::Ferrite.Rigidbody body)
    {
        var limiter = Find(body);
        if (limiter == null)
        {
            return NoLimit;
        }

        return limiter._limit;
    }

    public static void Set(global::Ferrite.Rigidbody body, float limit)
    {
        if (limit < 0f)
        {
            limit = 0f;
        }

        var limiter = Find(body);
        if (limiter == null)
        {
            if (limit >= NoLimit)
            {
                return;
            }

            limiter = body.gameObject.AddComponent<FerriteMaxLinearVelocity>();
            limiter._body = body;
            Limiters.AddOrUpdate(body, limiter);
        }

        if (limiter._limit == limit)
        {
            return;
        }

        limiter._limit = limit;
        limiter._limitSquared = limit * limit;
        limiter.enabled = limit < NoLimit;
    }

    private static FerriteMaxLinearVelocity Find(global::Ferrite.Rigidbody body)
    {
        FerriteMaxLinearVelocity limiter;
        if (Limiters.TryGetValue(body, out limiter) && limiter != null)
        {
            return limiter;
        }

        return null;
    }

    private void FixedUpdate()
    {
        if (_body == null)
        {
            global::Ferrite.Object.Destroy(this);
            return;
        }

        if (_body.isKinematic)
        {
            return;
        }

        var velocity = _body.linearVelocity;
        if (velocity.sqrMagnitude > _limitSquared)
        {
            _body.linearVelocity = velocity.normalized * _limit;
        }
    }
}
'@
    },
    @{
        Key         = 'linear-drive'
        Triggers    = 'ConfigurableJoint.xDrive,ConfigurableJoint.yDrive,ConfigurableJoint.zDrive'
        Approximate = $false
        Text        = @'
// Ferrite's ConfigurableJoint lacks xDrive, yDrive and zDrive, although its PhysX joint has the
// linear drives: this component applies them through ConfigurableJoint.Drive, the method Ferrite
// uses for the angular drives. Ferrite rebuilds the native joint now and then (a new connected
// body, the object enabled again) without them, so while a drive pushes, the component checks
// at every physics step whether the native joint changed, and applies the drives again. A drive
// with no spring and no damper pushes nothing, as on Unity, and adds no component; a drive equal
// to the current one changes nothing. Rebuilt by Convert-PluginToFerrite.ps1.

public sealed class FerriteLinearDrive : global::Ferrite.MonoBehaviour
{
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Ferrite.ConfigurableJoint, FerriteLinearDrive> Drives =
        new global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Ferrite.ConfigurableJoint, FerriteLinearDrive>();

    private global::Ferrite.ConfigurableJoint _joint;

    private global::Ferrite.JointDrive _x;

    private global::Ferrite.JointDrive _y;

    private global::Ferrite.JointDrive _z;

    // Native joint the drives were last applied to: a different one means Ferrite rebuilt it.
    private global::System.IntPtr _appliedTo;

    public static global::Ferrite.JointDrive Get(global::Ferrite.ConfigurableJoint joint, global::Ferrite.PhysX.PxD6Drive axis)
    {
        var drives = Find(joint);
        if (drives == null)
        {
            return global::Ferrite.ConfigurableJoint.NewDrive;
        }

        return drives.Read(axis);
    }

    public static void Set(global::Ferrite.ConfigurableJoint joint, global::Ferrite.PhysX.PxD6Drive axis, global::Ferrite.JointDrive drive)
    {
        var drives = Find(joint);
        if (drives == null)
        {
            if (IsIdle(drive))
            {
                return;
            }

            drives = joint.gameObject.AddComponent<FerriteLinearDrive>();
            drives._joint = joint;
            drives._x = global::Ferrite.ConfigurableJoint.NewDrive;
            drives._y = global::Ferrite.ConfigurableJoint.NewDrive;
            drives._z = global::Ferrite.ConfigurableJoint.NewDrive;
            Drives.AddOrUpdate(joint, drives);
        }

        if (Same(drives.Read(axis), drive))
        {
            return;
        }

        drives.Write(axis, drive);
        drives.Apply(axis);
        drives.enabled = !IsIdle(drives._x) || !IsIdle(drives._y) || !IsIdle(drives._z);
    }

    private static FerriteLinearDrive Find(global::Ferrite.ConfigurableJoint joint)
    {
        FerriteLinearDrive drives;
        if (Drives.TryGetValue(joint, out drives) && drives != null)
        {
            return drives;
        }

        return null;
    }

    private static bool IsIdle(global::Ferrite.JointDrive drive)
    {
        return drive.positionSpring == 0f && drive.positionDamper == 0f;
    }

    private static bool Same(global::Ferrite.JointDrive a, global::Ferrite.JointDrive b)
    {
        return a.positionSpring == b.positionSpring
               && a.positionDamper == b.positionDamper
               && a.maximumForce == b.maximumForce
               && a.useAcceleration == b.useAcceleration;
    }

    private global::Ferrite.JointDrive Read(global::Ferrite.PhysX.PxD6Drive axis)
    {
        if (axis == global::Ferrite.PhysX.PxD6Drive.X)
        {
            return _x;
        }

        if (axis == global::Ferrite.PhysX.PxD6Drive.Y)
        {
            return _y;
        }

        return _z;
    }

    private void Write(global::Ferrite.PhysX.PxD6Drive axis, global::Ferrite.JointDrive drive)
    {
        if (axis == global::Ferrite.PhysX.PxD6Drive.X)
        {
            _x = drive;
        }
        else if (axis == global::Ferrite.PhysX.PxD6Drive.Y)
        {
            _y = drive;
        }
        else
        {
            _z = drive;
        }
    }

    // One axis on the current native joint, or all three if Ferrite rebuilt it meanwhile.
    // Without a native joint yet, FixedUpdate applies them once it exists.
    private void Apply(global::Ferrite.PhysX.PxD6Drive axis)
    {
        var native = _joint._px;
        if (!native.IsValid)
        {
            return;
        }

        if (native.Handle != _appliedTo)
        {
            ApplyAll(native);
            return;
        }

        global::Ferrite.ConfigurableJoint.Drive(native, axis, Read(axis));
    }

    private void ApplyAll(global::Ferrite.PhysX.PxJoint native)
    {
        global::Ferrite.ConfigurableJoint.Drive(native, global::Ferrite.PhysX.PxD6Drive.X, _x);
        global::Ferrite.ConfigurableJoint.Drive(native, global::Ferrite.PhysX.PxD6Drive.Y, _y);
        global::Ferrite.ConfigurableJoint.Drive(native, global::Ferrite.PhysX.PxD6Drive.Z, _z);
        _appliedTo = native.Handle;
    }

    private void FixedUpdate()
    {
        if (_joint == null)
        {
            global::Ferrite.Object.Destroy(this);
            return;
        }

        var native = _joint._px;
        if (native.IsValid && native.Handle != _appliedTo)
        {
            ApplyAll(native);
        }
    }
}
'@
    },
    @{
        Key         = 'download-handler-script'
        Triggers    = 'DownloadHandlerScript'
        Approximate = $false
        Text        = @'
// Ferrite lacks DownloadHandlerScript: its base, DownloadHandler, is extended the same way
// (protected ReceiveData). Rebuilt by Convert-PluginToFerrite.ps1.

public class DownloadHandlerScript : global::Ferrite.Networking.DownloadHandler
{
    public DownloadHandlerScript()
    {
    }

    public DownloadHandlerScript(byte[] preallocatedBuffer)
    {
    }
}
'@
    },
    @{
        # Color, Rectangle, Point and Size stay the real ones: they live in
        # System.Drawing.Primitives, which the runtime has.
        Key           = 'system-drawing'
        Triggers      = 'Image,Bitmap,Graphics,Brush,SolidBrush,ImageFormat,PixelFormat,ImageAttributes,WrapMode,GraphicsUnit,RotateFlipType,CompositingMode,CompositingQuality,InterpolationMode,SmoothingMode,PixelOffsetMode'
        Approximate   = $false
        RequiredUsing = 'System.Drawing'
        Text          = @'
// Ferrite on Linux lacks System.Drawing.Common: the subset plugins use, rebuilt on Texture2D
// by Convert-PluginToFerrite.ps1. Pixels are stored top to bottom, as in System.Drawing.

public enum PixelFormat
{
    Undefined = 0,
    DontCare = 0,
    Format24bppRgb = 137224,
    Format32bppRgb = 139273,
    Format32bppArgb = 2498570,
    Format32bppPArgb = 925707
}

public enum WrapMode
{
    Tile,
    TileFlipX,
    TileFlipY,
    TileFlipXY,
    Clamp
}

public enum GraphicsUnit
{
    World,
    Display,
    Pixel,
    Point,
    Inch,
    Document,
    Millimeter
}

public enum RotateFlipType
{
    RotateNoneFlipNone = 0,
    Rotate90FlipNone = 1,
    Rotate180FlipNone = 2,
    Rotate270FlipNone = 3,
    RotateNoneFlipX = 4,
    Rotate90FlipX = 5,
    Rotate180FlipX = 6,
    Rotate270FlipX = 7,
    RotateNoneFlipY = 6,
    Rotate90FlipY = 7,
    Rotate180FlipY = 4,
    Rotate270FlipY = 5,
    RotateNoneFlipXY = 2,
    Rotate90FlipXY = 3,
    Rotate180FlipXY = 0,
    Rotate270FlipXY = 1
}

public enum CompositingMode
{
    SourceOver,
    SourceCopy
}

public enum CompositingQuality
{
    Invalid = -1,
    Default,
    HighSpeed,
    HighQuality,
    GammaCorrected,
    AssumeLinear
}

public enum InterpolationMode
{
    Invalid = -1,
    Default,
    Low,
    High,
    Bilinear,
    Bicubic,
    NearestNeighbor,
    HighQualityBilinear,
    HighQualityBicubic
}

public enum SmoothingMode
{
    Invalid = -1,
    Default,
    HighSpeed,
    HighQuality,
    None,
    AntiAlias
}

public enum PixelOffsetMode
{
    Invalid = -1,
    Default,
    HighSpeed,
    HighQuality,
    None,
    Half
}

public sealed class ImageFormat
{
    private readonly string _name;

    private ImageFormat(string name)
    {
        _name = name;
    }

    public static ImageFormat Png { get; } = new ImageFormat("Png");
    public static ImageFormat Jpeg { get; } = new ImageFormat("Jpeg");
    public static ImageFormat Bmp { get; } = new ImageFormat("Bmp");
    public static ImageFormat Gif { get; } = new ImageFormat("Gif");

    public override string ToString()
    {
        return _name;
    }
}

public sealed class ImageAttributes : global::System.IDisposable
{
    public void SetWrapMode(WrapMode mode)
    {
    }

    public void Dispose()
    {
    }
}

public abstract class Brush : global::System.IDisposable
{
    internal abstract global::System.Drawing.Color FillColor { get; }

    public void Dispose()
    {
    }
}

public sealed class SolidBrush : Brush
{
    public SolidBrush(global::System.Drawing.Color color)
    {
        Color = color;
    }

    public global::System.Drawing.Color Color { get; set; }

    internal override global::System.Drawing.Color FillColor => Color;
}

public abstract class Image : global::System.IDisposable
{
    internal int width;
    internal int height;
    internal global::Ferrite.Color32[] pixels = new global::Ferrite.Color32[0];

    public int Width => width;
    public int Height => height;
    public global::System.Drawing.Size Size => new global::System.Drawing.Size(width, height);
    public float HorizontalResolution { get; private set; } = 96f;
    public float VerticalResolution { get; private set; } = 96f;

    public void SetResolution(float xDpi, float yDpi)
    {
        HorizontalResolution = xDpi;
        VerticalResolution = yDpi;
    }

    public void Dispose()
    {
    }

    public static Image FromStream(global::System.IO.Stream stream)
    {
        return new Bitmap(stream);
    }

    public void Save(global::System.IO.Stream stream, ImageFormat format)
    {
        var bytes = Encode(format);
        stream.Write(bytes, 0, bytes.Length);
    }

    public void Save(string filename, ImageFormat format)
    {
        global::System.IO.File.WriteAllBytes(filename, Encode(format));
    }

    internal byte[] Encode(ImageFormat format)
    {
        var texture = new global::Ferrite.Texture2D(width, height, global::Ferrite.TextureFormat.RGBA32, false);
        try
        {
            var flipped = new global::Ferrite.Color32[pixels.Length];
            for (var y = 0; y < height; y++)
            {
                global::System.Array.Copy(pixels, y * width, flipped, (height - 1 - y) * width, width);
            }

            texture.SetPixels32(flipped);
            texture.Apply();

            return format == ImageFormat.Jpeg
                ? global::Ferrite.ImageConversion.EncodeToJPG(texture, 90)
                : global::Ferrite.ImageConversion.EncodeToPNG(texture);
        }
        finally
        {
            global::Ferrite.Object.Destroy(texture);
        }
    }

    internal void Decode(byte[] bytes)
    {
        var texture = new global::Ferrite.Texture2D(2, 2);
        try
        {
            if (bytes == null || !global::Ferrite.ImageConversion.LoadImage(texture, bytes))
            {
                throw new global::System.ArgumentException("Parameter is not valid.");
            }

            width = texture.width;
            height = texture.height;

            var raw = texture.GetPixels32();
            pixels = new global::Ferrite.Color32[raw.Length];
            for (var y = 0; y < height; y++)
            {
                global::System.Array.Copy(raw, (height - 1 - y) * width, pixels, y * width, width);
            }
        }
        finally
        {
            global::Ferrite.Object.Destroy(texture);
        }
    }

    public void RotateFlip(RotateFlipType type)
    {
        var value = (int)type;
        for (var turn = 0; turn < (value & 3); turn++)
        {
            var rotated = new global::Ferrite.Color32[pixels.Length];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    rotated[x * height + (height - 1 - y)] = pixels[y * width + x];
                }
            }

            pixels = rotated;
            var swap = width;
            width = height;
            height = swap;
        }

        if (value >= 4)
        {
            for (var y = 0; y < height; y++)
            {
                global::System.Array.Reverse(pixels, y * width, width);
            }
        }
    }
}

public sealed class Bitmap : Image
{
    public Bitmap(int width, int height) : this(width, height, PixelFormat.Format32bppArgb)
    {
    }

    public Bitmap(int width, int height, PixelFormat format)
    {
        this.width = width;
        this.height = height;
        pixels = new global::Ferrite.Color32[width * height];

        if (format == PixelFormat.Format24bppRgb || format == PixelFormat.Format32bppRgb)
        {
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new global::Ferrite.Color32(0, 0, 0, 255);
            }
        }
    }

    public Bitmap(global::System.IO.Stream stream)
    {
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        using (var copy = new global::System.IO.MemoryStream())
        {
            stream.CopyTo(copy);
            Decode(copy.ToArray());
        }
    }

    public Bitmap(string filename)
    {
        Decode(global::System.IO.File.ReadAllBytes(filename));
    }

    public Bitmap(Image original) : this(original, original.Width, original.Height)
    {
    }

    public Bitmap(Image original, int width, int height) : this(width, height)
    {
        using (var graphics = Graphics.FromImage(this))
        {
            graphics.DrawImage(original, new global::System.Drawing.Rectangle(0, 0, width, height));
        }
    }

    public global::System.Drawing.Color GetPixel(int x, int y)
    {
        var c = pixels[y * width + x];
        return global::System.Drawing.Color.FromArgb(c.a, c.r, c.g, c.b);
    }

    public void SetPixel(int x, int y, global::System.Drawing.Color color)
    {
        pixels[y * width + x] = new global::Ferrite.Color32(color.R, color.G, color.B, color.A);
    }
}

public sealed class Graphics : global::System.IDisposable
{
    private readonly Image _target;

    private Graphics(Image target)
    {
        _target = target;
    }

    public CompositingMode CompositingMode { get; set; }
    public CompositingQuality CompositingQuality { get; set; }
    public InterpolationMode InterpolationMode { get; set; }
    public SmoothingMode SmoothingMode { get; set; }
    public PixelOffsetMode PixelOffsetMode { get; set; }

    public static Graphics FromImage(Image image)
    {
        return new Graphics(image);
    }

    public void Dispose()
    {
    }

    public void Clear(global::System.Drawing.Color color)
    {
        var c = ToColor32(color);
        for (var i = 0; i < _target.pixels.Length; i++)
        {
            _target.pixels[i] = c;
        }
    }

    public void DrawImage(Image image, int x, int y)
    {
        DrawImage(image, new global::System.Drawing.Rectangle(x, y, image.Width, image.Height));
    }

    public void DrawImage(Image image, int x, int y, int width, int height)
    {
        DrawImage(image, new global::System.Drawing.Rectangle(x, y, width, height));
    }

    public void DrawImage(Image image, global::System.Drawing.Rectangle destRect)
    {
        DrawImage(image, destRect, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, null);
    }

    public void DrawImage(Image image, global::System.Drawing.Rectangle destRect, int srcX, int srcY, int srcWidth, int srcHeight, GraphicsUnit srcUnit, ImageAttributes imageAttr)
    {
        if (destRect.Width <= 0 || destRect.Height <= 0 || srcWidth <= 0 || srcHeight <= 0 || image.width <= 0 || image.height <= 0)
        {
            return;
        }

        for (var dy = 0; dy < destRect.Height; dy++)
        {
            var sy = srcY + (dy + 0.5f) * srcHeight / destRect.Height - 0.5f;
            for (var dx = 0; dx < destRect.Width; dx++)
            {
                var sx = srcX + (dx + 0.5f) * srcWidth / destRect.Width - 0.5f;
                Blend(destRect.X + dx, destRect.Y + dy, Sample(image, sx, sy, srcX, srcY, srcWidth, srcHeight));
            }
        }
    }

    public void FillEllipse(Brush brush, int x, int y, int width, int height)
    {
        FillEllipse(brush, (float)x, (float)y, (float)width, (float)height);
    }

    public void FillEllipse(Brush brush, float x, float y, float width, float height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var c = ToColor32(brush.FillColor);
        var rx = width / 2f;
        var ry = height / 2f;
        var cx = x + rx;
        var cy = y + ry;

        for (var py = (int)global::System.Math.Floor(y); py < (int)global::System.Math.Ceiling(y + height); py++)
        {
            for (var px = (int)global::System.Math.Floor(x); px < (int)global::System.Math.Ceiling(x + width); px++)
            {
                var nx = (px + 0.5f - cx) / rx;
                var ny = (py + 0.5f - cy) / ry;
                if (nx * nx + ny * ny <= 1f)
                {
                    Blend(px, py, c);
                }
            }
        }
    }

    public void FillRectangle(Brush brush, int x, int y, int width, int height)
    {
        var c = ToColor32(brush.FillColor);
        for (var py = y; py < y + height; py++)
        {
            for (var px = x; px < x + width; px++)
            {
                Blend(px, py, c);
            }
        }
    }

    private static global::Ferrite.Color32 ToColor32(global::System.Drawing.Color color)
    {
        return new global::Ferrite.Color32(color.R, color.G, color.B, color.A);
    }

    private static global::Ferrite.Color32 Sample(Image image, float x, float y, int minX, int minY, int w, int h)
    {
        var maxX = global::System.Math.Min(minX + w, image.width) - 1;
        var maxY = global::System.Math.Min(minY + h, image.height) - 1;
        minX = global::System.Math.Max(minX, 0);
        minY = global::System.Math.Max(minY, 0);
        x = global::System.Math.Max(minX, global::System.Math.Min(maxX, x));
        y = global::System.Math.Max(minY, global::System.Math.Min(maxY, y));

        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = global::System.Math.Min(x0 + 1, maxX);
        var y1 = global::System.Math.Min(y0 + 1, maxY);
        var fx = x - x0;
        var fy = y - y0;

        var a = image.pixels[y0 * image.width + x0];
        var b = image.pixels[y0 * image.width + x1];
        var c = image.pixels[y1 * image.width + x0];
        var d = image.pixels[y1 * image.width + x1];

        return new global::Ferrite.Color32(
            Lerp(a.r, b.r, c.r, d.r, fx, fy),
            Lerp(a.g, b.g, c.g, d.g, fx, fy),
            Lerp(a.b, b.b, c.b, d.b, fx, fy),
            Lerp(a.a, b.a, c.a, d.a, fx, fy));
    }

    private static byte Lerp(byte a, byte b, byte c, byte d, float fx, float fy)
    {
        var top = a + (b - a) * fx;
        var bottom = c + (d - c) * fx;
        return (byte)global::System.Math.Max(0, global::System.Math.Min(255, (int)global::System.Math.Round(top + (bottom - top) * fy)));
    }

    private void Blend(int x, int y, global::Ferrite.Color32 source)
    {
        if (x < 0 || y < 0 || x >= _target.width || y >= _target.height)
        {
            return;
        }

        var i = y * _target.width + x;
        if (CompositingMode == CompositingMode.SourceCopy || source.a == 255)
        {
            _target.pixels[i] = source;
            return;
        }

        var target = _target.pixels[i];
        var sa = source.a / 255f;
        var da = target.a / 255f * (1f - sa);
        var oa = sa + da;
        if (oa <= 0f)
        {
            _target.pixels[i] = new global::Ferrite.Color32(0, 0, 0, 0);
            return;
        }

        _target.pixels[i] = new global::Ferrite.Color32(
            Mix(source.r, target.r, sa, da, oa),
            Mix(source.g, target.g, sa, da, oa),
            Mix(source.b, target.b, sa, da, oa),
            (byte)global::System.Math.Round(oa * 255f));
    }

    private static byte Mix(byte s, byte t, float sa, float da, float oa)
    {
        return (byte)global::System.Math.Max(0, global::System.Math.Min(255, (int)global::System.Math.Round((s * sa + t * da) / oa)));
    }
}
'@
    }
)

$roslynReferences = @(
    'Microsoft.CodeAnalysis.dll', 'Microsoft.CodeAnalysis.CSharp.dll', 'Ferrite.Mods.Fix.dll'
) | ForEach-Object { Join-Path (Resolve-Path $ferriteBin).Path $_ }
$roslynReferences += Join-Path (Resolve-Path $ferriteOxide).Path 'Oxide.Publicize.dll'

# With -ReferencedAssemblies, Add-Type no longer adds the base references: they must be listed.
$engineReferences = $roslynReferences + @(
    'System.Runtime', 'System.Collections', 'System.Collections.Immutable', 'System.Linq',
    'System.Runtime.Loader', 'System.Reflection.Metadata', 'System.Text.RegularExpressions', 'netstandard')

$engineFolder = Join-Path ([System.IO.Path]::GetTempPath()) 'RustFerritePort-FerritePluginFixer'
New-Item -ItemType Directory -Force $engineFolder | Out-Null

# A new name on every run: a DLL loaded by an earlier run in the same session stays locked and
# cannot be overwritten. The old ones are cleaned up when possible.
Get-ChildItem $engineFolder -Filter '*.dll' | ForEach-Object {
    try { Remove-Item $_.FullName -Force -ErrorAction Stop } catch { }
}
$engineDll = Join-Path $engineFolder ("FerritePluginFixer-{0}.dll" -f [guid]::NewGuid().ToString('N'))
# -IgnoreWarnings is needed for CS1701: Roslyn 5.12 is built against System.Runtime 10, and here
# it is 11. The runtime unifies the versions on its own, but Add-Type treats the warning as an error.
Add-Type -TypeDefinition $engineSource -ReferencedAssemblies $engineReferences -OutputAssembly $engineDll `
        -OutputType Library -IgnoreWarnings -WarningAction SilentlyContinue

$modFixHost = Initialize-FerriteModFix -FerriteBin $ferriteBin -ProbeFolders $ferriteOxide
$exitCode = 0

try {
    $engine = $modFixHost.Context.LoadFromAssemblyPath($engineDll)
    $fixerType = $engine.GetType('RustFerritePort.FerritePluginFixer', $true)

    Write-Host "Ferrite:   $FerriteRoot"
    Write-Host "Runtime:   $RuntimeDir"
    Write-Host "Output:    $OutputPath"
    Write-Host ''

    # Oxide publicizes every reference except these prefixes: they are those of
    # Oxide.CompilerServices.PublicizerDefaults.IgnoredAssemblies, in Oxide.Common.dll. On the
    # server, the log lines '[Publicizer] Made N members of X public' confirm it.
    $publicizeIgnoredPrefixes = @('0Harmony', 'System', 'Microsoft', 'mscorlib', 'Unity', 'Mono', 'netstandard', 'Oxide', 'MySql.Data')
    $fixer = [Activator]::CreateInstance($fixerType, [object[]]@(
            [string[]]$compileReferences, [string[]]$modFixReferences, [string[]]$defines,
            [string[]]$publicizeIgnoredPrefixes, [string[]]$modFixReferences, [string[]]$binReferences))
    foreach ($shim in $shims) {
        # Appended after the end of the file, where extra lines shift nothing: it keeps its
        # formatting. The engine indents it and uses the plugin's own line endings.
        $shimText = ($shim.Text -split '\r?\n' | ForEach-Object { $_.TrimEnd() }) -join "`n"
        $fixer.AddShim($shim.Key, $shim.Triggers, $shimText, $shim.Approximate, [string]$shim.RequiredUsing)
    }
    foreach ($item in $fixer.Publicized) { Write-Host "Publicized: $item" }
    if ($fixer.Skipped.Count -gt 0) {
        Write-Host "Excluded because already inside Oxide.References: $($fixer.Skipped -join ', ')"
    }
    Write-Host ''

    # A required plugin is fixed too before it joins the verification, otherwise its Unity
    # types do not resolve and every call between the two looks wrong. It is fixed only once
    # per run, and it is not written.
    $requiredCache = @{}

    New-Item -ItemType Directory -Force $OutputPath | Out-Null
    $summary = @()

    foreach ($source in $sources) {
        $fileName = Split-Path $source -Leaf
        Write-Host "=== $fileName" -ForegroundColor Cyan

        $bytes = [System.IO.File]::ReadAllBytes($source)
        $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
        $text = [System.IO.File]::ReadAllText($source)

        # Sources of the required plugins, for verification only.
        $extra = @()
        foreach ($match in [regex]::Matches($text, '(?m)^\s*//\s*Requires:\s*(\w+)')) {
            $required = $match.Groups[1].Value
            $requiredPath = $withIndex[$required]
            if (-not $requiredPath) {
                $candidate = Join-Path (Split-Path $source -Parent) "$required.cs"
                if (Test-Path $candidate) { $requiredPath = $candidate }
            }
            if ($requiredPath) {
                if (-not $requiredCache.ContainsKey($requiredPath)) {
                    $requiredResult = $fixer.Fix((Split-Path $requiredPath -Leaf), [System.IO.File]::ReadAllText($requiredPath),
                            [string[]]@(), -not $NoModFix)
                    $requiredCache[$requiredPath] = $requiredResult
                }
                $requiredResult = $requiredCache[$requiredPath]
                $extra += $requiredResult.Text
                Write-Host "    Requires $required -> $requiredPath (fixed for verification, errors of its own: $($requiredResult.Errors.Count))" -ForegroundColor DarkGray
            }
            else {
                Write-Host "    Requires $required not found (use -With): errors on its types are expected." -ForegroundColor Yellow
            }
        }

        $result = $fixer.Fix($fileName, $text, [string[]]$extra, -not $NoModFix)

        foreach ($item in $result.ModFixApplied) { Write-Host "    ModFix Ferrite: $item" }
        foreach ($item in $result.ModFixLeft) { Write-Host "    ModFix Ferrite, to review: $item" -ForegroundColor Yellow }
        foreach ($fix in $result.Fixes) {
            $color = if ($fix.Approximate) { 'Yellow' } else { 'Gray' }
            $tag = if ($fix.Approximate) { ' [APPROXIMATION]' } else { '' }
            Write-Host ("    {0,6}: {1}{2}" -f $fix.Line, $fix.Rule, $tag) -ForegroundColor $color
            Write-Host ("            - {0}" -f $fix.Before) -ForegroundColor DarkGray
            Write-Host ("            + {0}" -f $fix.After) -ForegroundColor DarkGray
        }
        foreach ($note in $result.Notes) { Write-Host "    Note: $note" -ForegroundColor Yellow }
        if (-not $result.LinesPreserved) {
            Write-Host '    The line count changed: the server line numbers no longer match the source.' -ForegroundColor Yellow
        }

        $outputFile = Join-Path $OutputPath $fileName
        [System.IO.File]::WriteAllText($outputFile, $result.Text, [System.Text.UTF8Encoding]::new($hasBom))

        if ($result.Errors.Count -gt 0) {
            Write-Host "    Remaining errors ($($result.Errors.Count)):" -ForegroundColor Red
            foreach ($errorItem in $result.Errors) {
                Write-Host ("    {0,6}:{1,-4} {2} {3}" -f $errorItem.Line, $errorItem.Column, $errorItem.Id, $errorItem.Message) -ForegroundColor Red
            }
            $exitCode = 1
        }
        else {
            Write-Host '    Compiles on Ferrite.' -ForegroundColor Green
        }
        Write-Host ''

        $summary += [pscustomobject]@{
            Plugin      = $fileName
            Fixes       = $result.Fixes.Count
            ModFix      = ($result.ModFixApplied -join ', ')
            Approximate = @($result.Fixes | Where-Object Approximate).Count
            Errors      = $result.Errors.Count
        }
    }

    $summary | Format-Table -AutoSize | Out-String -Width 220 | Write-Host
}
finally {
    Close-FerriteModFix $modFixHost
}

exit $exitCode
