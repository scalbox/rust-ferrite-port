<#
.SYNOPSIS
    Fixes the sources of Oxide plugins written for Unity so that they compile on Ferrite, and
    verifies the result by compiling it against the Ferrite assemblies.

.DESCRIPTION
    Ferrite (Rust on .NET 11) contains no UnityEngine: it reproduces its API with the same type
    names in the Ferrite.* namespaces. When they load a plugin, Oxide and Carbon add
    'using Ferrite;' to it and run Ferrite's fixer, which turns qualified names
    (UnityEngine.Time, UnityEngine.Object.Destroy, ...) into Ferrite's. APIs with a different
    signature on Ferrite and types Ferrite lacks are left untouched, and so is the whole file
    when the fixer stops on it: the plugin does not compile.

    For each plugin, the script:

      0. Adds 'using Ferrite;' next to 'using UnityEngine;', as Oxide does on the server, but
         at the start of the line ('using Ferrite; using UnityEngine;'): Oxide looks for it
         only there, and would otherwise add it a second time.
      0b. Writes Ferrite in place of UnityEngine in the cref of the documentation comments
          (<see cref="UnityEngine.UI.Image"/>): on names of three parts or more, like this one,
          and on Unity names among a method's parameters, Ferrite's fixer stops with an
          InvalidCastException, here and on the server, and leaves the whole file unfixed.
      1. Passes the source to Ferrite's official fixer (Ferrite.Mods.ModFix.FixSource, from
         bin): it rewrites qualified UnityEngine.* names into their Ferrite.* twins.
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
           - a call to an extension that skips a parameter by naming a later argument, e.g.
             AddGroups("x", search: ...), when Convert-ExtensionToFerrite.ps1 moved that
             parameter's default to an overload  ->  the old default added as a named
             argument (comparison: StringComparison.OrdinalIgnoreCase), read from the
             [DefaultParameterValue] the extension converter left on the parameter.
           - GetComponent("Name")  ->  lookup by name among GetComponents<Component>().
           - Matrix4x4.LookAt(from, to, up)  ->  Matrix4x4.TRS(from, Quaternion.LookRotation(to - from, up), one).
           - FileStorage.server.Store(data, type, entity)  ->  StoreByCrc(entity, type, data),
             where the new StoreByCrc exists.
           - PhysicsScene methods  ->  the same methods of Ferrite.Physics (or the NonAlloc variant).
           - rb.automaticInertiaTensor = v;  ->  if (v) rb.ResetInertiaTensor();
           - joint.xDrive = d;  ->  FerriteLinearDrive.Set(joint, PxD6Drive.X, d);  (also yDrive,
             zDrive), and a read of joint.xDrive  ->  FerriteLinearDrive.Get(joint, PxD6Drive.X).
             Ferrite's ConfigurableJoint does not expose the linear drives, but its PhysX joint
             has them: FerriteLinearDrive, rebuilt in the plugin (see 3b), applies them with
             PxJoint.SetDrive, as Ferrite does for the angular drives.
         then compiles again, until nothing is left that it knows how to fix.

      3b. Rebuilds the types Ferrite lacks entirely, when an error names them:
           - IMultipartFormSection, MultipartFormDataSection, MultipartFormFileSection and
             FerriteMultipartForm.
           - DownloadHandlerScript, as a subclass of Ferrite's DownloadHandler. Its members stay
             protected, as on Unity, on Oxide and on Carbon alike, so the plugin's
             'protected override' needs no change.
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
             joint with PxJoint.SetDrive. The PhysX joint is the internal field Joint._px, read
             by reflection: it compiles the same on Oxide and on Carbon, and a Ferrite update
             that renames it makes the first drive set fail with MissingFieldException, never
             silently. A drive with no spring and no damper pushes nothing, as on Unity, and
             adds no component; a drive equal to the current one changes nothing. Ferrite rebuilds the native joint now
             and then without the linear drives, so while a drive pushes the component compares
             the native joint's handle with the last one at every physics step, and applies the
             drives again when it changed.
           - the subset of System.Drawing that plugins use (Bitmap, Graphics, Brush,
             ImageFormat, RotateFlip, bilinear resizing, FillEllipse), rebuilt on Ferrite's
             Texture2D and ImageConversion, because .NET 11 on Linux has no System.Drawing.Common.
             It is inserted only into files that have 'using System.Drawing;'. Color, Rectangle,
             Point and Size stay the real ones from System.Drawing.Primitives, which the runtime
             has.
          Their sources are in common/shims, one .cs file per group; common/shims/shims.json
          says which names insert each group.
          They live in a public static class named after the plugin (FerriteShims<Plugin>),
          appended after the last line of the file, formatted and preceded by a blank line and a
          comment that marks where the original ends: lines added below the last one shift
          nothing. Oxide compiles several plugins into the same assembly, so the name tied to the
          plugin keeps two identical types apart (CS0101). A 'using static' on the line of an
          existing 'using' imports them: next to 'using System.Drawing;' for the System.Drawing
          types, otherwise before the first 'using' of the file. Carbon also passes plugins the
          real System.Drawing.Common, which on Linux compiles and then throws: an alias on the
          same line (using Bitmap = global::FerriteShims<Plugin>.Bitmap;) picks the rebuilt type
          and keeps the name from being ambiguous (CS0104).
      3c. Writes '// Reference: JetBrains.Annotations' in the plugins that use JetBrains'
          attributes ([UsedImplicitly], [CanBeNull], ...) and lack the line. On Unity they came
          from UnityEngine.CoreModule; on Ferrite, Oxide and Carbon's current build pass
          JetBrains.Annotations.dll to every plugin, earlier builds of Carbon only to those that
          ask for it with that line. It goes on a blank line of the header, so no line moves, or
          else after the last line of the original.
      4. Compiles the result again as Carbon for Ferrite does, from the Carbon SDK (see
         -SdkDir): Ferrite's fixer with Carbon's defines (CARBON, OXIDE_PUBLICIZED, ...),
         Carbon's own translation of Oxide's names into Carbon's, and Carbon's references, where
         only the assemblies Carbon publicizes are publicized (Assembly-CSharp, Facepunch.*,
         Rust.*, Fleck: not Ferrite.*). The code under '#if CARBON' is checked here too. What
         the script writes is the same for both frameworks: one file loads on Oxide and on
         Carbon. Skipped with -SkipCarbon.
         On the lines where Carbon reports them, it rewrites the Oxide APIs that Carbon lacks or
         has with another signature into code both accept, then checks Oxide again. Carbon's
         current build has its own Get(), IsSteamId() and [OnlinePlayers]: with it in the SDK
         those are left alone, and the rules below for them serve earlier builds:
           - an Oxide method passed as a delegate (AddToGroup = permission.AddUserGroup;)  ->
             a lambda ((a, b) => permission.AddUserGroup(a, b)): on Carbon the method may take
             one more optional parameter, or return a value, and a method group does not adapt.
           - Interface.Oxide.PluginLoaded(p)  ->  (p != null && p.IsLoaded).
           - library.GetFunction("Name")  ->  library.GetType().GetMethod("Name").
             APPROXIMATION: Oxide looks the name up among the functions registered with
             [LibraryFunction], which may be named apart from their method.
           - player.userID.Get()  ->  (ulong)player.userID, and EncryptedValue<T>  ->  T: Ferrite
             no longer has EncryptedValue, Oxide adds a Get() to ulong and brings
             EncryptedValue<T> back, earlier builds of Carbon do not. Other Get() calls Oxide keeps that return
             their own receiver (serverEntities.entityList.Get()) are dropped; a method taking
             EncryptedValue<T> next to the same method for T is commented out line by line.
           - x.IsSteamId()  ->  FerriteSteamId.IsSteamId(x), the same check, rebuilt by the
             steam-id shim: earlier builds of Carbon still declare an IsSteamId for
             EncryptedValue<ulong>, which the game no longer has, and every call fails (CS7069).
           - [OnlinePlayers] on a Hash<BasePlayer, T> field: Oxide's RustPlugin fills it with
             one T per online player, earlier builds of Carbon have neither attribute nor code. The
             online-players shim rebuilds both, for Carbon only (#if CARBON), and a second
             declaration of the plugin's class, after the shims, adds three hooks with
             [HookMethod]: Init fills the field, OnPlayerConnected adds the player,
             OnPlayerDisconnected removes it on the next tick, as Oxide does. Carbon makes the
             plugin's class partial by itself, and calls the hooks of one name in alphabetical
             order: these, named Ferrite..., before the plugin's own.
      5. Writes the fixed source to -OutputPath and lists the errors that remain, for Oxide and
         for Carbon: they have no automatic equivalent and must be reviewed by hand.

    Every fix stays on the same line, and what is added as whole lines goes after the last line
    of the original: the original's lines keep their numbers, so the line numbers in server
    errors match those of the source. The script checks this and says so when it does not hold.

    The result is written for Ferrite: UnityEngine.* names become Ferrite.*, so the fixed file
    no longer compiles on a Unity server. Keep it in a separate folder, apart from the
    originals, and regenerate it whenever the original changes. That is why -OutputPath
    defaults to porting/ferrite-plugins in the project folder.

    Fixed third-party plugins remain modified copies of someone else's product: use them only
    on your own server.

    Start it with Convert-PluginToFerrite.ps1 on Windows or Convert-PluginToFerrite.sh on Linux,
    in the project folder: both take the parameters below, and both run this script, which
    lives in the common folder. The C# engine is in common/FerritePluginFixer.cs.

.PARAMETER Path
    One or more .cs files, or folders that contain them (not recursive, unless -Recurse).

.PARAMETER OutputPath
    Folder the fixed plugins are written to, under the same file names. Created if missing.
    It cannot be the folder of one of the sources. Default: porting/ferrite-plugins in the
    project folder.

.PARAMETER Recurse
    With a folder in -Path, also takes the .cs files in its subfolders.

.PARAMETER With
    Sources (.cs files, or folders) used to resolve the plugins declared with
    '// Requires: <Plugin>'. They are used only for verification: a plugin that requires
    another one does not compile without its types. Without -With, <Plugin>.cs is looked up in
    the plugin's own folder; when it is missing, errors on the required plugin's types are to
    be ignored, and the script reports it. What a required plugin requires in turn is looked
    up the same way and joins the verification too.

.PARAMETER Reference
    Extra DLLs to pass to the compiler, for plugins that declare '// Reference: <dll>'.

.PARAMETER FerriteRoot
    Root of a Ferrite server with Oxide installed: the folder that holds bin and the Oxide folder
    (oxide or .oxide). Default: the SDK in -SdkDir, downloaded there on first use.

.PARAMETER SdkDir
    Folder for the server assemblies the scripts download: the new-engine branch of Rust from
    Steam (DLLs only, through DepotDownloader), the Ferrite build of Oxide from
    downloads.oxidemod.com (oxide-ferrite-<platform>) and the Ferrite build of Carbon from its
    GitHub release, on its own copy of the Rust DLLs (carbon-ferrite-<platform>). Default:
    porting/sdk in the project folder. With -FerriteRoot only the Carbon SDK comes from here.

.PARAMETER UpdateSdk
    Brings the SDK in -SdkDir up to date before converting: Steam sends only the files that
    changed, and the Oxide and Carbon packages are downloaded again. Without it, an SDK already
    present is used as it is.

.PARAMETER SkipCarbon
    Does not check the result against Carbon, and does not download the Carbon SDK: for those
    who only use Oxide. Without it, a Carbon SDK that cannot be downloaded or loaded is reported
    and the check is skipped.

.PARAMETER RuntimeDir
    Folder of the .NET 11 runtime to compile the base class library against. Default: the most
    recent Microsoft.NETCore.App 11.* installed on the system, then the portable one in
    -ToolsDir; when neither exists, it is downloaded there. pwsh is self-contained, so its own
    folder will not do: it also holds the PowerShell assemblies and a different Roslyn.

.PARAMETER ToolsDir
    Folder for the portable tools: pwsh on .NET 11, the .NET 11 runtime and DepotDownloader,
    downloaded here on first use (pwsh and the runtime only when the system lacks them).
    Default: porting/tools in the project folder. Each system keeps its tools in a subfolder of
    its own, win-x64 or linux-x64, so Windows and Linux can share the same folder. When the
    script starts in a host that cannot load the Ferrite assemblies (Windows PowerShell 5.1, a
    pwsh on .NET 10), it relaunches itself with the right pwsh. On Linux,
    Convert-PluginToFerrite.sh also installs pwsh here, and the system libraries it needs,
    before starting.

.PARAMETER ServerPlatform
    Operating system of the server, Linux (default) or Windows: it decides which of the two
    Facepunch.Steamworks DLLs in bin is passed to the compiler. The server loads only one.

.PARAMETER ExtensionDir
    Folders with converted Oxide.Ext.*.dll extensions, usually porting/ferrite-dll (the output
    of Convert-ExtensionToFerrite.ps1), so that plugins using their types compile. The SDK the
    script downloads contains no third-party extensions. When -FerriteRoot points at a real
    server, the extensions found in its Oxide folder and in its extensions folder for the AIO
    Pterodactyl egg (.aio-ferrite/extensions) are passed to the compiler too, as Oxide does on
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
    ./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs

    The same on Linux: the first run also installs the system libraries pwsh needs, asking for
    sudo when it is not run as root, and writes porting/ferrite-plugins/MyPlugin.cs.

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

    [switch]$SkipCarbon,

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
# not set $PSScriptRoot in parameter default values. This script lives in common: the project
# folder, where porting goes, is its parent.
$projectRoot = Split-Path $PSScriptRoot -Parent
if (-not $OutputPath) { $OutputPath = [System.IO.Path]::Combine($projectRoot, 'porting', 'ferrite-plugins') }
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
    Write-Host "Unrecognized parameters: $($RemainingArguments -join ', '). Use -Help for usage." -ForegroundColor Red
    exit 1
}

if (-not $Path) {
    Write-Host 'Missing -Path: the plugins to fix. Use -Help for usage.' -ForegroundColor Red
    exit 1
}

# Up to this point the code must also run on Windows PowerShell 5.1: when the host cannot load
# the Ferrite assemblies, the script relaunches itself with a pwsh on .NET 11, fetched if missing.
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

# Splits a text into lines of at most $width characters, at the spaces.
function Split-FerriteText([string]$text, [int]$width) {
    $lines = @()
    $current = ''
    foreach ($word in ($text -split ' ')) {
        if ($word -eq '') {
            continue
        }

        if ($current -eq '') {
            $current = $word
        }
        elseif ($current.Length + 1 + $word.Length -le $width) {
            $current += ' ' + $word
        }
        else {
            $lines += $current
            $current = $word
        }
    }

    if ($current -ne '') {
        $lines += $current
    }

    return $lines
}

# Writes one line in two colors. Two Write-Host calls with -NoNewline would split it in two
# lines in output saved with *>, so the second color is an ANSI code inside a single
# Write-Host: PowerShell removes it from output saved with *> or Start-Transcript. When the
# output itself goes to a file or a pipe, which would keep the code, the line is written in
# the first color only.
function Write-FerriteTwoColors([string]$first, [string]$firstColor, [string]$second, [string]$secondColor) {
    $codes = @{ Green = 92; Yellow = 93 }
    if ([Console]::IsOutputRedirected -or -not $codes.ContainsKey($secondColor)) {
        Write-Host ($first + $second) -ForegroundColor $firstColor
        return
    }

    $escape = [char]27
    Write-Host ('{0}{1}[{2}m{3}{1}[0m' -f $first, $escape, $codes[$secondColor], $second) -ForegroundColor $firstColor
}

# What ModFix reported without changing it, checked against the converted file: a count, then
# one group per outcome (to review first, then the resolved ones). Each group opens with its
# name and count (cyan) and what to do, then a line that explains it: green when there is
# nothing to do, yellow when the reports need a look. Reports with
# the same rule and message are written once, with every line they were found on (gray), then
# ModFix's own message (dark gray) and its link (dark cyan).
function Write-ModFixFindings($findings) {
    $all = @($findings)
    if ($all.Count -eq 0) {
        return
    }

    $toReview = @($all | Where-Object { -not $_.Resolved }).Count
    $color = 'Green'
    if ($toReview -gt 0) {
        $color = 'Yellow'
    }
    Write-Host "    ModFix Ferrite reports: $($all.Count), $toReview to review" -ForegroundColor $color

    $outcomes = @('')
    $outcomes += @($all | Where-Object { $_.Resolved } | ForEach-Object { $_.Resolved } | Select-Object -Unique)
    foreach ($outcome in $outcomes) {
        $members = @($all | Where-Object { [string]$_.Resolved -eq $outcome })
        if ($members.Count -eq 0) {
            continue
        }

        $groupColor = 'Green'
        $title = $outcome
        $verdict = 'nothing to do'
        if ($outcome -eq '') {
            $groupColor = 'Yellow'
            $title = 'to review'
            $verdict = 'check these by hand'
            $meaning = 'ModFix warns this code may not work, or may work differently, on Ferrite.'
        }
        elseif ($outcome.StartsWith('fixed by the script')) {
            $meaning = 'ModFix only reported these real problems: the script fixed them (the changes are listed below).'
        }
        else {
            $meaning = 'ModFix thinks these are missing, but the server has them and the lines compile.'
        }
        Write-FerriteTwoColors "      ${title}: $($members.Count), " Cyan $verdict $groupColor
        foreach ($line in (Split-FerriteText $meaning 100)) {
            Write-Host "        $line" -ForegroundColor $groupColor
        }

        $groups = $members | Group-Object -Property Rule, Name, Message, HelpLink
        foreach ($group in $groups) {
            $first = $group.Group[0]
            $sameLine = @($group.Group | Group-Object Line | Where-Object { $_.Count -gt 1 } | ForEach-Object { [int]$_.Name })
            $places = @($group.Group | Sort-Object Line, Column | ForEach-Object {
                if ($sameLine -contains $_.Line) {
                    "$($_.Line):$($_.Column)"
                }
                else {
                    "$($_.Line)"
                }
            })

            $word = 'line'
            if ($places.Count -gt 1) {
                $word = 'lines'
            }

            $heading = $first.Rule
            if ($first.Name) {
                $heading += ' ' + $first.Name
            }
            Write-Host "        $heading, $word $($places -join ', ')" -ForegroundColor Gray

            foreach ($line in (Split-FerriteText ('ModFix said: ' + $first.Message) 92)) {
                Write-Host "          $line" -ForegroundColor DarkGray
            }

            if ($first.HelpLink) {
                Write-Host "          $($first.HelpLink)" -ForegroundColor DarkCyan
            }
        }
    }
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
    if ((Split-Path $source -Parent) -ieq $OutputPath.TrimEnd([System.IO.Path]::DirectorySeparatorChar)) {
        Write-Host "-OutputPath is the folder of $source`: the original must not be overwritten." -ForegroundColor Red
        exit 1
    }
}

# Without -FerriteRoot the server assemblies come from porting/sdk: the new-engine branch of
# Rust from Steam and the Ferrite build of Oxide, downloaded on first use or with -UpdateSdk.
. (Join-Path $PSScriptRoot 'FerriteSdk.ps1')
if (-not $FerriteRoot) {
    $FerriteRoot = Resolve-FerriteServerSdk -SdkDir ([System.IO.Path]::GetFullPath($SdkDir)) -ToolsDir $ToolsDir `
        -Platform $ServerPlatform.ToLowerInvariant() -Update:$UpdateSdk
}

# The Carbon SDK always comes from porting/sdk. Without it the check against Carbon is skipped,
# and the conversion goes on: what it writes does not depend on it.
$carbonRoot = $null
if (-not $SkipCarbon) {
    try {
        $carbonRoot = Resolve-CarbonServerSdk -SdkDir ([System.IO.Path]::GetFullPath($SdkDir)) -ToolsDir $ToolsDir `
            -Platform $ServerPlatform.ToLowerInvariant() -Update:$UpdateSdk
    }
    catch {
        Write-Host "The Carbon SDK is not available ($($_.Exception.Message)): the result is checked on Oxide only." -ForegroundColor Yellow
    }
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
    # The system first, then porting/tools; when both lack it, it is downloaded there.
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
$ferriteExtensions = [System.IO.Path]::Combine($FerriteRoot, '.aio-ferrite', 'extensions')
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

. (Join-Path $PSScriptRoot 'FerriteModFixHost.ps1')

# The engine is written in C#, in FerritePluginFixer.cs, and uses Ferrite's Roslyn 5.12. Add-Type
# compiles it with pwsh's Roslyn, which is fine because the references are only metadata; but it
# would load it into the default context, where Microsoft.CodeAnalysis is pwsh's 5.9. That is why
# it is written to disk and loaded by hand into Ferrite's isolated context.
$engineSource = [System.IO.File]::ReadAllText((Join-Path $PSScriptRoot 'FerritePluginFixer.cs'))

# Unity types Ferrite lacks, rebuilt in the file of the plugin that names them. The list is in
# common/shims/shims.json, which Oxide.Ext.FerritePort reads too. For each group: Triggers lists
# the names that get it inserted, a missing type (CS0246/CS0103) or a missing Type.member
# (CS1061); Approximate says whether it only imitates Unity; RequiredUsing, when present, is the
# 'using' the file must have for the group to be inserted. File is the source in common/shims: it
# is appended, as written there, inside a public static class after the last line of the plugin,
# so it is formatted like a normal source file and its types are public. The comments stay in the
# generated plugin, so they are written in English.
$shims = @(Get-Content -Raw ([System.IO.Path]::Combine($PSScriptRoot, 'shims', 'shims.json')) | ConvertFrom-Json)

$roslynReferences = @(
    'Microsoft.CodeAnalysis.dll', 'Microsoft.CodeAnalysis.CSharp.dll', 'Ferrite.Mods.Fix.dll', 'Mono.Cecil.dll'
) | ForEach-Object { Join-Path (Resolve-Path $ferriteBin).Path $_ }
$roslynReferences += Join-Path (Resolve-Path $ferriteOxide).Path 'Oxide.Publicize.dll'

# With -ReferencedAssemblies, Add-Type no longer adds the base references: they must be listed.
$engineReferences = $roslynReferences + @(
    'System.Runtime', 'System.Collections', 'System.Collections.Immutable', 'System.Linq',
    'System.Runtime.Loader', 'System.Reflection.Metadata', 'System.Text.RegularExpressions', 'netstandard')

# A folder of the user's own: on Linux the temporary folder (/tmp) is shared by every user, and
# a folder another user created there is not writable.
$engineFolder = Join-Path ([System.IO.Path]::GetTempPath()) ('RustFerritePort-FerritePluginFixer-' + [Environment]::UserName)
New-Item -ItemType Directory -Force $engineFolder | Out-Null

# A new name on every run: a DLL loaded by an earlier run in the same session stays locked and
# cannot be overwritten. The name starts with the process id: the old DLLs are cleaned up when
# possible, but not those of a run going on at the same time, which may not have loaded its own
# yet (on Linux nothing would stop the removal).
Get-ChildItem $engineFolder -Filter 'FerritePluginFixer-*.dll' | ForEach-Object {
    $owner = 0
    if ($_.BaseName -match '^FerritePluginFixer-(\d+)-') { $owner = [int]$Matches[1] }
    if ($owner -ne 0 -and $owner -ne $PID -and (Get-Process -Id $owner -ErrorAction SilentlyContinue)) { return }
    try { Remove-Item $_.FullName -Force -ErrorAction Stop } catch { }
}
$engineDll = Join-Path $engineFolder ("FerritePluginFixer-{0}-{1}.dll" -f $PID, [guid]::NewGuid().ToString('N'))
# -IgnoreWarnings is needed for CS1701: Roslyn 5.12 is built against System.Runtime 10, and here
# it is 11. The runtime unifies the versions on its own, but Add-Type treats the warning as an error.
Add-Type -TypeDefinition $engineSource -ReferencedAssemblies $engineReferences -OutputAssembly $engineDll `
        -OutputType Library -IgnoreWarnings -WarningAction SilentlyContinue

# Carbon's folders come after Oxide's: the check loads Carbon.Oxide.dll, Carbon's own translator
# of Oxide names, and what it needs (Carbon.Common, ...).
$probeFolders = @($ferriteOxide)
if ($carbonRoot) {
    $carbonManaged = [System.IO.Path]::Combine($carbonRoot, 'carbon', 'managed')
    $probeFolders += @($carbonManaged, (Join-Path $carbonManaged 'lib'), (Join-Path $carbonManaged 'packages'))
}
$modFixHost = Initialize-FerriteModFix -FerriteBin $ferriteBin -ProbeFolders $probeFolders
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
        # formatting. The engine indents it and uses the plugin's own line endings, so the file
        # is passed with '\n' only, and without the newline that ends it.
        $shimSource = [System.IO.File]::ReadAllText([System.IO.Path]::Combine($PSScriptRoot, 'shims', $shim.File)).TrimEnd()
        $shimText = ($shimSource -split '\r?\n' | ForEach-Object { $_.TrimEnd() }) -join "`n"
        $fixer.AddShim($shim.Key, ($shim.Triggers -join ','), $shimText, [bool]$shim.Approximate, [string]$shim.RequiredUsing)
    }
    foreach ($item in $fixer.Publicized) { Write-Host "Publicized: $item" }
    if ($fixer.Skipped.Count -gt 0) {
        Write-Host "Excluded because already inside Oxide.References: $($fixer.Skipped -join ', ')"
    }

    # The same extensions the Oxide compilation gets: on Carbon they sit in carbon/extensions.
    if ($carbonRoot) {
        $carbonExtensions = @(@($overrideExtensions + $oxideFolderReferences + $extensionReferences) |
                Where-Object { [System.IO.Path]::GetFileName($_) -like 'Oxide.Ext.*.dll' })
        $runtimeFiles = @(Get-ChildItem $RuntimeDir -Filter '*.dll' | ForEach-Object FullName)
        try {
            $carbonType = $engine.GetType('RustFerritePort.CarbonCheck', $true)
            # Every argument is cast: Activator does not unwrap the PSObject that Join-Path and
            # the comparison would pass, and would not find the constructor.
            $fixer.Carbon = [Activator]::CreateInstance($carbonType, [object[]]@(
                    [string[]]$runtimeFiles, [string](Join-Path $carbonRoot 'bin'), [string]$carbonManaged,
                    [string[]]$carbonExtensions, [bool]($ServerPlatform -eq 'Windows')))
            Write-Host "Carbon:    $carbonRoot (Carbon $($fixer.Carbon.CarbonVersion))"
            foreach ($note in $fixer.Carbon.Notes) { Write-Host "Carbon: $note" -ForegroundColor Yellow }
        }
        catch {
            $reason = $_.Exception
            while ($reason.InnerException) { $reason = $reason.InnerException }
            Write-Host "The Carbon SDK could not be loaded ($($reason.Message)): the result is checked on Oxide only." -ForegroundColor Yellow        }
    }
    Write-Host ''

    # A required plugin is fixed too before it joins the verification, otherwise its Unity
    # types do not resolve and every call between the two looks wrong. It is fixed only once
    # per run, and it is not written. What it requires in turn joins too, as on the server:
    # a required plugin is checked with its own requirements, not alone.
    $requiredCache = @{}

    function Find-RequiredPlugin([string]$name, [string]$fromPath) {
        $path = $withIndex[$name]
        if (-not $path) {
            $candidate = Join-Path (Split-Path $fromPath -Parent) "$name.cs"
            if (Test-Path $candidate) { $path = $candidate }
        }
        return $path
    }

    # The plugins a source requires, directly and through the ones it requires, each once:
    # Name, Path (empty when not found), Through (the plugin that requires it, empty when direct).
    function Get-RequiredPlugins([string]$text, [string]$path) {
        $list = @()
        $seen = @{}
        $seen[$path] = $true
        $pending = New-Object System.Collections.Queue
        $pending.Enqueue(@($text, $path, ''))
        while ($pending.Count -gt 0) {
            $current = $pending.Dequeue()
            foreach ($match in [regex]::Matches($current[0], '(?m)^\s*//\s*Requires:\s*(\w+)')) {
                $name = $match.Groups[1].Value
                $found = Find-RequiredPlugin $name $current[1]
                $key = if ($found) { $found } else { "?$name" }
                if ($seen.ContainsKey($key)) { continue }
                $seen[$key] = $true
                $list += [pscustomobject]@{ Name = $name; Path = $found; Through = $current[2] }
                if ($found) { $pending.Enqueue(@([System.IO.File]::ReadAllText($found), $found, $name)) }
            }
        }
        return $list
    }

    # A required plugin, fixed with the sources of what it requires in turn. $stack holds the
    # plugins being fixed above it, so that a circular requirement does not loop.
    function Get-RequiredFix([string]$path, [string[]]$stack) {
        if ($requiredCache.ContainsKey($path)) { return $requiredCache[$path] }
        $text = [System.IO.File]::ReadAllText($path)
        $own = @()
        foreach ($item in (Get-RequiredPlugins $text $path)) {
            if (-not $item.Path) { continue }
            if ($stack -contains $item.Path) {
                # A circular requirement: that plugin is being fixed above this one, so its
                # source joins as it is.
                $own += [System.IO.File]::ReadAllText($item.Path)
            }
            else {
                $own += (Get-RequiredFix $item.Path ($stack + $path)).Text
            }
        }
        $fixed = $fixer.Fix((Split-Path $path -Leaf), $text, [string[]]$own, -not $NoModFix)
        $requiredCache[$path] = $fixed
        return $fixed
    }

    New-Item -ItemType Directory -Force $OutputPath | Out-Null
    $summary = @()

    # The conversion time counts the plugins only: setup, downloads and loading the fixer are
    # in the total time.
    $workStart = Get-FerriteClock
    foreach ($source in $sources) {
        $fileName = Split-Path $source -Leaf
        Write-Host "=== $fileName" -ForegroundColor Cyan

        $bytes = [System.IO.File]::ReadAllBytes($source)
        $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
        $text = [System.IO.File]::ReadAllText($source)

        # Sources of the required plugins, and of what they require in turn, for verification only.
        $extra = @()
        foreach ($item in (Get-RequiredPlugins $text $source)) {
            $through = if ($item.Through) { " (through $($item.Through))" } else { '' }
            if ($item.Path) {
                $requiredResult = Get-RequiredFix $item.Path @($source)
                $extra += $requiredResult.Text
                Write-Host "    Requires $($item.Name)$through -> $($item.Path) (fixed for verification, errors of its own: $($requiredResult.Errors.Count))" -ForegroundColor DarkGray
            }
            else {
                Write-Host "    Requires $($item.Name)$through not found (use -With): errors on its types are expected." -ForegroundColor Yellow
            }
        }

        $result = $fixer.Fix($fileName, $text, [string[]]$extra, -not $NoModFix)

        foreach ($item in $result.ModFixApplied) { Write-Host "    ModFix Ferrite: $item" }
        Write-ModFixFindings $result.ModFixFindings
        foreach ($fix in $result.Fixes) {
            $color = if ($fix.Approximate) { 'Yellow' } else { 'Gray' }
            $tag = if ($fix.Approximate) { ' [APPROXIMATION]' } else { '' }
            Write-Host ("    {0,6}: {1}{2}" -f $fix.Line, $fix.Rule, $tag) -ForegroundColor $color
            # A fix that only inserts, or only removes, has no text on one side: say so rather
            # than leave the line empty.
            $before = $fix.Before
            if ([string]::IsNullOrEmpty($before)) {
                $before = '(nothing removed)'
            }
            $after = $fix.After
            if ([string]::IsNullOrEmpty($after)) {
                $after = '(nothing added)'
            }
            Write-Host ("            - {0}" -f $before) -ForegroundColor DarkGray
            Write-Host ("            + {0}" -f $after) -ForegroundColor DarkGray
        }
        # Gray: what the script did, nothing to check. Yellow: what it could not fix.
        foreach ($note in $result.InfoNotes) { Write-Host "    Note: $note" -ForegroundColor Gray }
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

        # Carbon's errors that Oxide does not have too: those are already listed above. A line
        # 0 is one Carbon's translator added, with no line of its own in the file.
        $oxideKeys = @($result.Errors | ForEach-Object { "$($_.Line)|$($_.Id)|$($_.Message)" })
        $carbonOnly = @($result.CarbonErrors | Where-Object { $oxideKeys -notcontains "$($_.Line)|$($_.Id)|$($_.Message)" })
        if ($carbonOnly.Count -gt 0) {
            Write-Host "    Errors on Carbon only ($($carbonOnly.Count)):" -ForegroundColor Red
            foreach ($errorItem in $carbonOnly) {
                Write-Host ("    {0,6}:{1,-4} {2} {3}" -f $errorItem.Line, $errorItem.Column, $errorItem.Id, $errorItem.Message) -ForegroundColor Red
            }
            $exitCode = 1
        }

        $works = @()
        $fails = @()
        if ($result.Errors.Count -eq 0) { $works += 'Oxide' } else { $fails += 'Oxide' }
        if ($result.CarbonChecked) {
            if ($result.CarbonErrors.Count -eq 0) { $works += 'Carbon' } else { $fails += 'Carbon' }
        }
        if ($fails.Count -eq 0) {
            Write-Host "    Compiles on Ferrite ($($works -join ', '))." -ForegroundColor Green
        }
        elseif ($works.Count -gt 0) {
            Write-Host "    Compiles on Ferrite with $($works -join ', '), not with $($fails -join ', ')." -ForegroundColor Yellow
        }
        Write-Host ''

        $carbonColumn = '-'
        if ($result.CarbonChecked) { $carbonColumn = $result.CarbonErrors.Count }
        $summary += [pscustomobject]@{
            Plugin          = $fileName
            Fixes           = $result.Fixes.Count
            ModFix          = ($result.ModFixApplied -join ', ')
            Approximate     = @($result.Fixes | Where-Object Approximate).Count
            Errors          = $result.Errors.Count
            'Carbon errors' = $carbonColumn
        }
    }
    $workEnd = Get-FerriteClock

    $summary | Format-Table -AutoSize | Out-String -Width 220 | Write-Host
}
finally {
    Close-FerriteModFix $modFixHost
}

Write-FerriteRunTimes -RunStart $runStart -WorkStart $workStart -WorkEnd $workEnd -WorkName 'conversion'
exit $exitCode
