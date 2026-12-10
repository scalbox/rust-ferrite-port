# Rust Ferrite Port

Ports Oxide and Carbon plugins (`.cs`) and extensions (`.dll`) written for Unity-based Rust to
**Ferrite**, the .NET 11 engine of the Rust dedicated server. Each file is fixed, verified
against Ferrite's own assemblies, and written to a separate folder, ready to copy to the server.
Everything the scripts need is found on the system or downloaded on first use, as portable
copies inside the project folder.

> **Status:** Ferrite and its modding frameworks are under active development, and so is this
> project.
> - **Oxide** for Ferrite: working.
> - **Carbon** for Ferrite: testing and development are being finished.

## Contents

- [What it does](#what-it-does)
- [Requirements](#requirements)
- [Getting the scripts](#getting-the-scripts)
- [Quick start](#quick-start)
- [Project layout](#project-layout)
- [Automatic setup](#automatic-setup)
  - [Tools](#tools)
  - [Server SDK](#server-sdk)
  - [Using your own server instead](#using-your-own-server-instead)
- [Converting extensions](#converting-extensions)
- [Converting plugins](#converting-plugins)
  - [Why -ExtensionDir](#why--extensiondir)
- [Full workflow](#full-workflow)
- [Parameters](#parameters)
- [Carbon](#carbon)
- [Limitations](#limitations)
- [Releases](#releases)
- [Support and contributing](#support-and-contributing)
- [Third-party code](#third-party-code)
- [Credits](#credits)

## What it does

Ferrite has no `UnityEngine`. It reproduces Unity's API with the same type names under the
`Ferrite.*` namespaces (`Ferrite.Vector3`, `Ferrite.GameObject`,
`Ferrite.Networking.UnityWebRequest`, ...). When Oxide loads a plugin on Ferrite, it fixes only
the simplest cases by itself. Anything else does not compile (plugins) or does not load
(extensions). These scripts close that gap:

| Script | Input | What it does |
|---|---|---|
| `Convert-PluginToFerrite.ps1` | plugin sources (`.cs`) | Runs Ferrite's official fixer, compiles the plugin against Ferrite the way Oxide does on the server, fixes the errors it recognises, rebuilds inside the plugin the Unity types Ferrite lacks, and reports what is left |
| `Convert-ExtensionToFerrite.ps1` | compiled extensions (`Oxide.Ext.*.dll`) | Rewrites the binary with Mono.Cecil so every Unity reference points to its Ferrite twin, checks every reference resolves, has Ferrite's fixer verify the result, and test-loads it on .NET 11 |

> Never copy Unity DLLs to a Ferrite server to make an extension start: every plugin then
> stops compiling with `'Vector3' is an ambiguous reference between 'Ferrite.Vector3' and
> 'UnityEngine.Vector3'`.

## Requirements

- Windows 10 or 11, x64.
- An internet connection on first use.
- About 500 MB of free disk space for the tools and the server SDK.

Nothing has to be installed by hand. PowerShell 7 on .NET 11 and the .NET 11 runtime are used
when present and downloaded otherwise (see [Automatic setup](#automatic-setup)). The scripts
can be started from Windows PowerShell 5.1 too: they relaunch themselves with the right
PowerShell.

## Getting the scripts

Download the zip of the latest version from the
[Releases](https://github.com/scalbox/rust-ferrite-port/releases) page and extract it, or clone
the repository:

```powershell
git clone https://github.com/scalbox/rust-ferrite-port.git
```

Windows marks the files of a downloaded zip as coming from the internet, and PowerShell may
refuse to run them. Unblock them once, from the extracted folder:

```powershell
Get-ChildItem -Recurse | Unblock-File
```

Keep the project outside synchronised folders such as Dropbox or OneDrive if you can: the
`porting` folder holds a few hundred MB of downloaded files.

## Quick start

From the project folder:

```powershell
# Extensions first: plugins that use extension types are checked against the converted ones
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions

# Then the plugins
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -ExtensionDir porting\ferrite-dll
```

The first run downloads what is missing (tools and server SDK) and says so. The converted
files end up in `porting\ferrite-dll` and `porting\ferrite-plugins`.

## Project layout

```
rust-ferrite-port/
├── Convert-PluginToFerrite.ps1     plugin converter
├── Convert-ExtensionToFerrite.ps1  extension converter
├── lib/                            helpers, dot-sourced by the converters (not run directly)
│   ├── FerriteToolchain.ps1        finds or downloads pwsh, the .NET runtime, DepotDownloader
│   ├── FerriteSdk.ps1              downloads the server assemblies
│   └── FerriteModFixHost.ps1       loads Ferrite's official fixer in an isolated context
└── porting/                        created on first use, ignored by git
    ├── ferrite-dll/                converted extensions (default output)
    ├── ferrite-plugins/            converted plugins (default output)
    ├── sdk/                        downloaded server assemblies
    └── tools/                      downloaded portable tools
```

The `lib` folder must stay next to the two converters. Do not edit the files in
`porting\ferrite-*` by hand: the next conversion overwrites them. Change the original and run
the script again.

## Automatic setup

Each script looks for what it needs and downloads only what is missing, into `porting`.
Nothing is installed on the system. To start again from scratch, delete the `porting\tools`
or `porting\sdk` folder.

### Tools

| Tool | Why | Looked for in | When missing |
|---|---|---|---|
| **PowerShell 7 on .NET 11** | the scripts load Ferrite's assemblies, which target `net11.0` | the current host, `pwsh` on the system, `porting\tools\pwsh` | official PowerShell zip (7.7 or later) from GitHub, SHA-256 checked |
| **.NET 11 runtime** | its assemblies are the base-library references for compiling | `Program Files\dotnet`, `porting\tools\dotnet` | official Microsoft zip, SHA-512 checked |
| **DepotDownloader** | fetches from Steam only the server DLLs, not the whole server | `porting\tools\depotdownloader` | latest release from GitHub (no published hash) |

### Server SDK

The converters compile and check against the real server assemblies. They are downloaded into
`porting\sdk`:

| SDK | Contents | Source | Size | Used by |
|---|---|---|---|---|
| `ferrite-linux` | the DLLs of `bin` from the `new-engine` branch of the Rust dedicated server | Steam (app 258550), anonymous | ~70 MB | both scripts |
| | the Ferrite build of Oxide, extracted on top | `downloads.oxidemod.com` (no published hash) | ~6 MB | both scripts |
| `unity-linux` | the DLLs of `RustDedicated_Data\Managed` from the `public` branch | Steam (app 258550), anonymous | ~90 MB | extension script only |
| | the Unity build of Oxide (`release` branch), extracted on top | `downloads.oxidemod.com` (no published hash) | ~13 MB | extension script only |

Oxide for Unity is part of the Unity SDK because an extension built for Unity also cites Oxide
for Unity types, such as its Newtonsoft converters: without them the script cannot tell what
those types are, and leaves them unresolved. An SDK downloaded without it gets it on the next
run.

Roslyn, Ferrite's fixer (`Ferrite.Mods.Fix.dll`), Mono.Cecil and `Oxide.Publicize` all come
with these downloads.

An SDK already present is used as it is. Rust and Oxide change often: add `-UpdateSdk` to
bring it up to date. Steam then sends only the files that changed, and Oxide is downloaded
again.

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -UpdateSdk
```

The plugin script follows `-ServerPlatform`: with `-ServerPlatform Windows` it uses a
`ferrite-windows` SDK instead.

### Using your own server instead

To check against an installed server rather than the downloaded SDK, point the scripts at it.
Nothing is downloaded for what you provide.

```powershell
# A Ferrite server with Oxide installed: the folder that holds bin and oxide
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -FerriteRoot D:\Server

# The extension script also needs the Managed folder of a Unity-based Rust server with Oxide installed
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions -FerriteRoot D:\Server -UnityManaged D:\UnityServer\RustDedicated_Data\Managed
```

## Converting extensions

```powershell
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions
```

Takes every `Oxide.Ext.*.dll` in the folder (not its subfolders) and writes it, with the same
name, to `porting\ferrite-dll`. For each DLL the script:

1. Moves to the top level the types an obfuscator nested inside `<Module>`: Mono accepts them,
   .NET 11 refuses the whole file.
2. Points every Unity reference to the equivalent Ferrite type. Unity types with no Ferrite
   twin become `System.Object`, and the calls that use them become no-ops.
3. Retargets base-library types that live in a different assembly on .NET 11 than on Mono.
4. Checks that every type and member reference left resolves against Ferrite, Oxide and .NET 11.
5. Adds `IgnoresAccessChecksTo` where the extension uses non-public game members: it was
   compiled against a publicised Assembly-CSharp, and .NET 11 enforces access rules.
6. Has Ferrite's official fixer (`ModFix.FixAssembly`) check the result, the same call Oxide
   makes when it loads an extension.
7. Loads it for real on .NET 11, to catch the errors only loading reveals.

In the final summary, the **Degraded** column counts the calls that have no Ferrite equivalent
and became no-ops: the rest of the extension works, those functions do not.

More examples:

```powershell
# Every extension in a folder, written to another folder
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions -OutputPath D:\Patch

# Several folders at once, separated by commas
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions,D:\MoreExtensions

# A single extension, to a file of your choice
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions\Oxide.Ext.MyExtension.dll -OutputPath D:\Patch\Oxide.Ext.MyExtension.dll

# Check the converted DLLs again, writing nothing
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path porting\ferrite-dll -VerifyOnly
```

## Converting plugins

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs
```

Writes `porting\ferrite-plugins\MyPlugin.cs`. For each plugin the script:

1. Adds `using Ferrite;` next to `using UnityEngine;`, as Oxide does on the server.
2. Runs Ferrite's official fixer (`ModFix.FixSource`), which rewrites qualified
   `UnityEngine.*` names into `Ferrite.*`.
3. Compiles the plugin against Ferrite and Oxide, with the references publicised exactly as
   Oxide does on the server and the same defines (`OXIDE`, `RUST`, `FERRITE`, ...).
4. Fixes the Harmony patches that Harmony 3, the version Ferrite ships, refuses at load time
   while the compiler sees nothing wrong: an `__instance` parameter whose class is unrelated to
   the patched one, such as `ScientistNPC __instance` in a patch of `TunnelDweller`, becomes
   the patched class. Harmony 2 on Unity accepted it.
5. Fixes the reflection lookups that find nothing on Ferrite because the member is no longer
   public there: `typeof(NPCAutoTurret).GetMethod("Ignore", BindingFlags.Public | BindingFlags.Instance)`
   compiles, because the references are publicised, but returns `null` at run time, and Harmony
   stops with `Null method for ...`. The script adds `| BindingFlags.NonPublic` only when the
   plugin's flags find nothing in the real Ferrite assembly and with `NonPublic` exactly one
   member matches, so a working call never changes and no overload is picked by mistake. Other
   cases (two candidates, none, no flags argument) are reported instead. In the same way the
   `// Reference: Unity.Mathematics` and `// Reference: Unity.Burst` lines, which stop Oxide from
   compiling the plugin because those DLLs do not exist on Ferrite, are pointed to the Ferrite
   assembly that holds the same namespace (`Ferrite.Mathematics`, `Ferrite.Jobs`).
6. Fixes the errors it recognises, looking at the real type of each symbol: for example
   `GetComponent("Name")`, `UnityWebRequest.Post` with a dictionary or a multipart form,
   `FindObjectsOfType(typeof(T))`, `FileStorage.Store`, `PhysicsScene` queries.
7. Rebuilds inside the plugin the types Ferrite does not have at all: multipart form sections,
   `DownloadHandlerScript`, `NavMeshObstacle`, the subset of `System.Drawing` plugins use, and
   components that stand in for `Rigidbody.maxLinearVelocity` and for the linear drives of
   `ConfigurableJoint` (see *Limitations*).
8. Compiles again, as long as there is something left it knows how to fix, then writes the file
   and lists the remaining errors, which need a look by hand.

The converted file keeps **the original's lines at their original numbers**: line numbers in
server errors match the source. Each fix stays on the line it fixes. The types Ferrite lacks
and the script rebuilds (multipart forms, `DownloadHandlerScript`, `NavMeshObstacle`,
`System.Drawing`, `FerriteMaxLinearVelocity`, `FerriteLinearDrive`) are the one block added as
whole lines: they go
after the last line of the original, formatted, below a comment that marks where the original
ends. The script checks this and warns if it is not so.

More examples:

```powershell
# Several plugins at once, separated by commas
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs,D:\Plugins\MyOtherPlugin.cs

# Every plugin in a folder, not its subfolders
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins

# Every plugin in a folder and its subfolders
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -Recurse

# Every plugin in a folder, written to another folder
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -OutputPath D:\Ferrite\plugins

# A plugin that requires another one ('// Requires: MyLibrary'): -With says where to find it.
# It is only used for the check; the required plugin is not written
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -With D:\Plugins\Libraries\MyLibrary.cs

# A plugin that uses the types of an extension (a UI the extension provides, for example)
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -ExtensionDir porting\ferrite-dll
```

### Why -ExtensionDir

The downloaded SDK holds Rust and Oxide only, no third-party extensions. A plugin that uses an
extension's types does not compile without it, so `-ExtensionDir` passes the extensions that
really run on the server, normally the converted ones in `porting\ferrite-dll`.

With `-FerriteRoot` pointing at a real server, the extensions found there are passed too, and
those in `-ExtensionDir` replace the ones with the same name. If an extension on that server is
still a Unity build, every plugin that uses its types fails with `CS0012` on `UnityEngine.*`:
the script warns when it finds one.

## Full workflow

```powershell
# 1. Extensions
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions

# 2. Plugins, checked against the extensions just converted
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -With D:\Plugins\Libraries -ExtensionDir porting\ferrite-dll
```

Then, on the server:

- the content of `porting\ferrite-dll` goes where the server keeps its extensions: the Oxide
  folder, next to `Oxide.Core.dll`, or `.aio-ferrite/extensions` on the AIO Pterodactyl egg;
- the content of `porting\ferrite-plugins` goes into Oxide's plugins folder.

## Parameters

| Parameter | Script | Meaning |
|---|---|---|
| `-Path` | both | files or folders to convert; several entries separated by commas |
| `-OutputPath` | both | where to write; default `porting\ferrite-dll` or `porting\ferrite-plugins` |
| `-FerriteRoot` | both | a Ferrite server with Oxide, instead of the downloaded SDK |
| `-SdkDir` | both | where the server SDK is downloaded; default `porting\sdk` |
| `-UpdateSdk` | both | brings the downloaded SDK up to date before converting |
| `-ToolsDir` | both | where portable tools are downloaded; default `porting\tools` |
| `-RuntimeDir` | both | a .NET 11 runtime folder to use instead of the one found automatically |
| `-Recurse` | plugins | with a folder in `-Path`, includes its subfolders |
| `-With` | plugins | where to find the plugins declared with `// Requires:` |
| `-ExtensionDir` | plugins | converted extensions to compile against |
| `-Reference` | plugins | extra DLLs, for plugins with `// Reference:` |
| `-ServerPlatform` | plugins | `Linux` (default) or `Windows`: which Steamworks build and which SDK to use |
| `-NoModFix` | plugins | skips Ferrite's official fixer |
| `-UnityManaged` | extensions | the `Managed` folder of a Unity-based server with Oxide, instead of the downloaded one |
| `-VerifyOnly` | extensions | analyses without writing anything |
| `-AllowUnresolved` | extensions | writes the file even if unresolved references remain |

The full help of each script, with every fix rule:

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Help
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Help
```

## Carbon

Carbon runs Oxide plugins and Oxide extensions, so the files these scripts produce are expected
to work on Carbon for Ferrite too. Testing on Carbon and the related development are being
finished. Until then the scripts download and compile against Oxide for Ferrite only, not
against Carbon.

## Limitations

- **Compiling is not working.** The scripts prove that a plugin compiles and that an extension
  loads, not that they behave as they did on Unity. The real verdict comes from the server.
- **Approximations.** A few fixes have no exact equivalent, and the summary lists them in the
  *Approximate* column:
  - `maxLinearVelocity`: Ferrite has no velocity cap, so a small component added to the body,
    `FerriteMaxLinearVelocity`, applies the cap at every physics step.
    - *Difference from Unity:* Unity applies the cap inside the physics solver. Here, during a
      single step the body can go faster than the cap by what it gains in that step; the next
      step brings it back.
    - *Component kept:* it is added the first time a cap is set, then kept in a table. A
      plugin that sets the cap at every update, as many do, never looks for it or adds it
      again.
    - *Same cap, no work:* setting the cap the body already has changes nothing.
    - *Cost:* one read and one comparison per physics step for each body with a cap. Bodies
      without a cap cost nothing: the component stays switched off.
  - `NavMeshObstacle` is an empty component that does not carve the navmesh: Ferrite has no
    way to change the navmesh while the server runs.
- **Linear drives of `ConfigurableJoint`.** Ferrite's `ConfigurableJoint` does not expose
  `xDrive`, `yDrive` and `zDrive`, but its PhysX joint has them. A small component added to the
  joint, `FerriteLinearDrive`, applies them with the same code Ferrite uses for the angular
  drives, so they behave as on Unity.
  - *Private members:* that code is private to Ferrite (`Joint._px`, `ConfigurableJoint.Drive`).
    If a Ferrite update renames it, the converted plugin stops compiling and says so; it never
    fails silently. Converting it again picks up the change once the script supports it.
  - *Rebuilt joints:* Ferrite now and then rebuilds the native joint without the linear drives,
    for example when the connected body changes. While a drive pushes, the component notices it
    at the next physics step and applies the drives again.
  - *No push, no work:* a drive with no spring and no damper pushes nothing, as on Unity, and
    adds no component. Setting the drive the joint already has changes nothing.
  - *Cost:* one comparison per physics step for each joint with a drive that pushes, and a call
    to the physics engine only when a drive changes or the joint is rebuilt.
- **Features gone from the game.** If the game no longer has a feature, there is nothing to
  convert: for example a plugin that changes workbench experimenting, which the game removed.
- **Windows only.** The scripts and the tools they download target Windows x64. The server the
  converted files run on can be Linux or Windows.

## Releases

Every version gets its own git tag, `vMAJOR.MINOR.PATCH`. Each tag pushed to GitHub starts the
`Release` workflow, which packs the scripts, `lib` and this README into
`rust-ferrite-port-<tag>.zip` and attaches it to a GitHub release with the same name. The
release description starts with what is new in that version, from
`.github/changelog/<tag>.md`, which is also the message of the annotated tag, followed by
`.github/release-notes.md`, the part that is the same for every version. A tag deleted and
pushed again rebuilds its release from scratch.

## Support and contributing

- **Problems or questions:** open an [issue](https://github.com/scalbox/rust-ferrite-port/issues),
  with the command you ran and the output of the script.
- **Private contact:** message **Scalbox** on Discord: <https://scalbox.com/discord>.
- **Contributing:** volunteers for testing and development are welcome. Get in touch through an
  issue or on Discord.

## Third-party code

Converted plugins and extensions are modified copies of someone else's product. Use them on
your own server only, do not redistribute them, and convert them again whenever the original is
updated.

## Credits

Developed with the help of [Claude Code](https://claude.com/claude-code).
