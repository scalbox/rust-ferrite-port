# Rust Ferrite Port

**English** | [Italiano](README.it.md)

Ports Oxide and Carbon plugins (`.cs`) and extensions (`.dll`) written for Unity-based Rust to
**Ferrite**, the .NET 11 engine of the Rust dedicated server.

- Each file is fixed, verified against Ferrite's own assemblies, and written to a separate
  folder, ready to copy to the server.
- The scripts run on **Windows** and on **Linux**, with the same parameters and the same
  results.
- Everything the scripts need is found on the system or downloaded on first use, as portable
  copies inside the project folder. On Linux, the few system libraries that are missing are
  installed with the distribution's package manager.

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
  - [Linux system packages](#linux-system-packages)
  - [Tools](#tools)
  - [Server SDK](#server-sdk)
  - [Using your own server instead](#using-your-own-server-instead)
- [Colors in the output](#colors-in-the-output)
- [Converting extensions](#converting-extensions)
- [Converting plugins](#converting-plugins)
  - [Reading the summary](#reading-the-summary)
  - [Why -ExtensionDir](#why--extensiondir)
- [Full workflow](#full-workflow)
  - [Everything in folders of your choice](#everything-in-folders-of-your-choice)
  - [Converting on a Linux server](#converting-on-a-linux-server)
- [Parameters](#parameters)
- [Carbon](#carbon)
- [Limitations](#limitations)
- [Releases](#releases)
- [Support and contributing](#support-and-contributing)
- [Third-party code](#third-party-code)
- [Credits](#credits)

## What it does

Ferrite has no `UnityEngine`. It reproduces Unity's API with the same type names under the
`Ferrite.*` namespaces: `Ferrite.Vector3`, `Ferrite.GameObject`,
`Ferrite.Networking.UnityWebRequest`, and so on.

When Oxide loads a plugin on Ferrite:

- it runs Ferrite's official fixer (ModFix) in a **reduced mode**;
- in practice, that only adds `using Ferrite;` next to `using UnityEngine;`;
- a plugin that needs more than that does not compile on the server.

The most common cases:

- **Unity names written in full.** The reduced mode leaves them as they are, and they do not
  exist on Ferrite:

  | In the plugin | On Ferrite |
  |---|---|
  | `UnityEngine.Time.time` | `Ferrite.Time.time` |
  | `using Object = UnityEngine.Object;` | `using Object = Ferrite.Object;` |

- **APIs with another signature on Ferrite.** ModFix does not fix them in any mode:

  | In the plugin | On Ferrite |
  |---|---|
  | `UnityWebRequestTexture.GetTexture(url)` | `UnityWebRequestTexture.GetTexture(url, false)` |
  | `FindObjectsOfType(typeof(MyComponent))` | `FindObjectsOfType<MyComponent>()` |

- **ModFix gives up on the file.** On some sources it stops with an internal error, and the
  server log says `ModFix couldn't check this file, which is compiled as it is`: apart from the
  `using Ferrite;` Oxide adds, the plugin is compiled with no fix at all.

These scripts close that gap. Each comes as a `.ps1` for Windows and a `.sh` for Linux:

- **`Convert-PluginToFerrite`**, for plugin sources (`.cs`):
  - runs ModFix in **full mode**, then fixes what ModFix does not know;
  - compiles the plugin against Ferrite the way Oxide does on the server, and works from the
    compiler's own errors, so it also fixes the files ModFix gave up on;
  - rebuilds inside the plugin the Unity types Ferrite lacks;
  - reports what is left.
- **`Convert-ExtensionToFerrite`**, for compiled extensions (`Oxide.Ext.*.dll`), which have
  the same problem and do not load:
  - rewrites the binary with Mono.Cecil, so every Unity reference points to its Ferrite twin;
  - checks that every reference resolves;
  - has Ferrite's fixer verify the result;
  - test-loads it on .NET 11.

> Never copy Unity DLLs to a Ferrite server to make an extension start: every plugin then
> stops compiling with `'Vector3' is an ambiguous reference between 'Ferrite.Vector3' and
> 'UnityEngine.Vector3'`.

## Requirements

- One of:
  - **Windows** 10 or 11, x64;
  - **Linux** x86_64 with glibc and bash: Debian, Ubuntu, Fedora, RHEL and its rebuilds (Rocky,
    Alma), openSUSE, Arch, and the distributions based on them.
- An internet connection on first use.
- About 500 MB of free disk space for the tools and the server SDK.
- On Linux, the first time only: root or `sudo`, if some system library is missing (see
  [Linux system packages](#linux-system-packages)).

Nothing has to be installed by hand:

- PowerShell 7 on .NET 11 and the .NET 11 runtime are used when present and downloaded
  otherwise (see [Automatic setup](#automatic-setup));
- on Windows the scripts can be started from Windows PowerShell 5.1 too: they relaunch
  themselves with the right PowerShell;
- on Linux the `.sh` launchers install the missing system libraries and PowerShell before
  starting.

## Getting the scripts

Download the zip of the latest version from the
[Releases](https://github.com/scalbox/rust-ferrite-port/releases) page and extract it, or clone
the repository:

```powershell
git clone https://github.com/scalbox/rust-ferrite-port.git
```

On **Windows**, the files of a downloaded zip are marked as coming from the internet, and
PowerShell may refuse to run them. Unblock them once, from the extracted folder:

```powershell
Get-ChildItem -Recurse | Unblock-File
```

On **Linux**, `unzip` keeps the launchers executable. If they lost the permission (after a copy
through Windows, for example), give it back from the extracted folder:

```bash
chmod +x Convert-ExtensionToFerrite.sh Convert-PluginToFerrite.sh
```

Keep the project outside synchronised folders such as Dropbox or OneDrive if you can: the
`porting` folder holds a few hundred MB of downloaded files.

## Quick start

From the project folder, on **Windows**:

```powershell
# Extensions first: plugins that use extension types are checked against the converted ones
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions

# Then the plugins
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -ExtensionDir porting\ferrite-dll
```

On **Linux**, the same with the `.sh` launchers:

```bash
# Extensions first: plugins that use extension types are checked against the converted ones
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions

# Then the plugins
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -ExtensionDir porting/ferrite-dll
```

The first run downloads what is missing (tools and server SDK) and says so. The converted
files end up in `porting/ferrite-dll` and `porting/ferrite-plugins`.

## Project layout

```
rust-ferrite-port/
├── Convert-PluginToFerrite.ps1     plugin converter, launcher for Windows
├── Convert-PluginToFerrite.sh      plugin converter, launcher for Linux
├── Convert-ExtensionToFerrite.ps1  extension converter, launcher for Windows
├── Convert-ExtensionToFerrite.sh   extension converter, launcher for Linux
├── common/                         what both systems share (not run directly)
│   ├── Convert-PluginToFerrite.ps1     the plugin converter: parameters, help, steps
│   ├── Convert-ExtensionToFerrite.ps1  the extension converter: parameters, help, steps
│   ├── FerritePluginFixer.cs       C# engine of the plugin converter (Roslyn)
│   ├── UnityToFerritePatcher.cs    C# engine of the extension converter (Mono.Cecil)
│   ├── shims/                      the Unity types rebuilt inside the plugins, one .cs per group,
│   │                               and shims.json, the names that insert each group
│   ├── FerriteToolchain.ps1        finds or downloads pwsh, the .NET runtime, DepotDownloader
│   ├── FerriteSdk.ps1              downloads the server assemblies
│   ├── FerriteModFixHost.ps1       loads Ferrite's official fixer in an isolated context
│   └── FerriteModFixContext.cs     the load context it uses
├── win/
│   └── FerritePlatform.ps1         what to download and where to look on Windows
├── linux/
│   ├── FerritePlatform.ps1         what to download and where to look on Linux
│   └── bootstrap.sh                installs the missing system libraries and pwsh
├── docs/
│   └── colors/                     the color squares of the legend in this README
└── porting/                        created on first use, ignored by git
    ├── ferrite-dll/                converted extensions (default output)
    ├── ferrite-plugins/            converted plugins (default output)
    ├── sdk/                        downloaded server assemblies
    └── tools/                      downloaded portable tools
```

- Start the converters from the launchers in the project folder. Both launchers of a converter
  run the same script in `common`, with the same parameters.
- The `common`, `win` and `linux` folders must stay next to the launchers.
- Do not edit the files in `porting/ferrite-*` by hand: the next conversion overwrites them.
  Change the original and run the script again.

## Automatic setup

- Each script looks for what it needs and downloads only what is missing, into `porting`.
- Nothing is installed on the system, apart from the Linux system libraries below.
- To start again from scratch, delete the `porting/tools` or `porting/sdk` folder.

### Linux system packages

PowerShell and .NET need a few libraries that most distributions have, but a minimal system or
a container may lack. At every start, except for the help, `linux/bootstrap.sh` checks for:

- the commands `curl`, `tar` and `gzip`, and the CA certificates;
- the libraries ICU, OpenSSL (3 or 1.1), zlib, libstdc++ and libgcc.

If something is missing, it installs it with the package manager it finds: `apt-get` (Debian,
Ubuntu), `dnf` or `yum` (Fedora, RHEL, Rocky, Alma), `zypper` (openSUSE) or `pacman` (Arch).

- It runs the package manager directly as root, otherwise through `sudo`, which may ask for your
  password.
- When nothing is missing it installs nothing and needs no privileges.
- If ICU cannot be installed, .NET runs without it, in globalization-invariant mode: the
  converters do not need it.
- Alpine and other musl-based systems are not supported: DepotDownloader has no build for them.

### Tools

| Tool | Why | Looked for in | When missing |
|---|---|---|---|
| **PowerShell 7 on .NET 11** | the scripts load Ferrite's assemblies, which target `net11.0` | the current host, `pwsh` on the system, `porting/tools/<system>/pwsh` | official PowerShell archive (7.7 or later) from GitHub, SHA-256 checked: the `.zip` on Windows, the `.tar.gz` on Linux |
| **.NET 11 runtime** | its assemblies are the base-library references for compiling | `DOTNET_ROOT`; `Program Files\dotnet` on Windows; `/usr/share/dotnet`, `/usr/lib/dotnet`, `/usr/lib64/dotnet`, `/opt/dotnet`, `~/.dotnet` on Linux; then `porting/tools/<system>/dotnet` | official Microsoft archive, SHA-512 checked |
| **DepotDownloader** | fetches from Steam only the server DLLs, not the whole server | `porting/tools/<system>/depotdownloader` | latest release from GitHub, for Windows or Linux (no published hash) |

`<system>` is `win-x64` on Windows and `linux-x64` on Linux. Each tool is built for one system,
so each system keeps its own: Windows and Linux can work on the same project folder (Linux in
WSL on the Windows disk, a dual boot, a network share) without replacing each other's tools.

### Server SDK

The converters compile and check against the real server assemblies. They are downloaded into
`porting/sdk`, the same way on Windows and on Linux:

| SDK | Contents | Source | Size | Used by |
|---|---|---|---|---|
| `ferrite-linux` | the DLLs of `bin` from the `new-engine` branch of the Rust dedicated server | Steam (app 258550), anonymous | ~70 MB | both scripts |
| | the Ferrite build of Oxide, extracted on top | `downloads.oxidemod.com` (no published hash) | ~6 MB | both scripts |
| `unity-linux` | the DLLs of `RustDedicated_Data/Managed` from the `public` branch | Steam (app 258550), anonymous | ~90 MB | extension script only |
| | the Unity build of Oxide (`release` branch), extracted on top | `downloads.oxidemod.com` (no published hash) | ~13 MB | extension script only |

- **Why Oxide for Unity is in the Unity SDK:** an extension built for Unity also cites Oxide for
  Unity types, such as its Newtonsoft converters. Without them the script cannot tell what those
  types are, and leaves them unresolved. An SDK downloaded without it gets it on the next run.
- **Other tools included:** Roslyn, Ferrite's fixer (`Ferrite.Mods.Fix.dll`), Mono.Cecil and
  `Oxide.Publicize` all come with these downloads.
- **Updates:** an SDK already present is used as it is. Rust and Oxide change often: add
  `-UpdateSdk` to bring it up to date. Steam then sends only the files that changed, and Oxide
  is downloaded again.

On **Windows**:

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -UpdateSdk
```

On **Linux**:

```bash
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -UpdateSdk
```

The plugin script follows `-ServerPlatform`, the system of the server and not the one the
script runs on: with `-ServerPlatform Windows` it uses a `ferrite-windows` SDK instead.

### Using your own server instead

To check against an installed server rather than the downloaded SDK, point the scripts at it.
Nothing is downloaded for what you provide.

On **Windows**:

```powershell
# Extensions: a Ferrite server with Oxide installed (the folder that holds bin and oxide),
# and the Managed folder of a Unity-based Rust server with Oxide installed
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions -FerriteRoot D:\Server -UnityManaged D:\UnityServer\RustDedicated_Data\Managed

# Plugins: the Ferrite server is enough
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -FerriteRoot D:\Server
```

On **Linux**, for a server installed on the same machine:

```bash
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions -FerriteRoot /home/rust/server -UnityManaged /home/rust/unity-server/RustDedicated_Data/Managed
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -FerriteRoot /home/rust/server
```

## Colors in the output

Both converters use the same colors, each with one meaning:

| Color | Meaning | Examples |
|---|---|---|
| ![](docs/colors/cyan.svg) Cyan | a file, a step or a group of ModFix reports starts | `=== MyPlugin.cs`, `Downloading ...`, `Relaunching with ...`, `fixed by the script: 3,` |
| ![](docs/colors/green.svg) Green | all good, nothing to do | `Compiles on Ferrite.`, `nothing to do`, `Written: ...`, `Loading on .NET 11 succeeded.` |
| ![](docs/colors/yellow.svg) Yellow | check by hand | `check these by hand`, `[APPROXIMATION]`, `Warning: ...`, a `Note:` about what the script could not fix |
| ![](docs/colors/red.svg) Red | an error: the file does not work, or the script stopped | `Remaining errors (N):`, `Unresolved references on Ferrite`, `Not found: ...` |
| ![](docs/colors/gray.svg) Gray | a detail | a fix of the script, a `Note:` about what it did, the rule and lines of a ModFix report |
| ![](docs/colors/darkgray.svg) Dark gray | a secondary detail | the text before (`-`) and after (`+`) a fix, `ModFix said: ...`, `Requires ...` |
| ![](docs/colors/darkcyan.svg) Dark cyan | a link | Facepunch's migration guide |

A plugin or an extension with nothing yellow or red needs nothing from you. Colors only show in
the terminal: output saved to a file (`*> log.txt`, `Start-Transcript`, `| tee log.txt`) has
none, so search it for the words in the Examples column, such as `to review`, `[APPROXIMATION]`
or `Remaining errors`.

## Converting extensions

On **Windows**:

```powershell
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions
```

On **Linux**:

```bash
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions
```

Takes every `Oxide.Ext.*.dll` in the folder (not its subfolders) and writes it, with the same
name, to `porting/ferrite-dll`. For each DLL the script:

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

At the end the script prints a table, one row per extension, and then two times, as hh:mm:ss:

```
Extension                      Outcome Ferrite        Loading   Degraded
---------                      ------- -------        -------   --------
Oxide.Ext.MyExtension.dll      written accepted as is succeeded        0
Oxide.Ext.MyOtherExtension.dll written accepted as is succeeded        3

Conversion time: 00:00:04
Total time:      00:00:31 (setup, downloads and conversion)
```

- **Outcome**: `written` when the converted DLL was written, `written, unresolved left` when
  `-AllowUnresolved` wrote it with references still unresolved, `not written` when unresolved
  references stopped it, `cannot convert` on errors. With `-VerifyOnly`: `ready` or `not ready`.
- **Ferrite**: the verdict of Ferrite's fixer, the check Oxide runs when it loads the
  extension: `accepted as is`, `fixed at load` (it would still change something), `refused`
  (the server will not load it), `not checked`.
- **Loading**: whether loading it on .NET 11 `succeeded` or `failed`.
- **Degraded**: the calls that have no Ferrite equivalent and became no-ops: the rest of the
  extension works, those functions do not.
- `Conversion time`: the time spent on the DLLs, from the first to the last. With
  `-VerifyOnly` it is `Verification time`.
- `Total time`: the whole run. It also counts the setup before the DLLs: finding or
  downloading the tools and the SDK, loading Mono.Cecil and Ferrite's fixer. On Linux it starts
  with the `.sh` launcher, so installing missing system packages counts too.

Neither time is printed when the script stops before working on the DLLs: with the help, a
wrong parameter, or a `-Path` that holds no DLL to convert.

More examples, on **Windows**:

```powershell
# Every extension in a folder, written to another folder
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions -OutputPath D:\Patch

# Several folders at once, separated by commas
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions,D:\MoreExtensions

# A single extension, to a file of your choice
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions\Oxide.Ext.MyExtension.dll -OutputPath D:\Patch\Oxide.Ext.MyExtension.dll

# Check the converted DLLs again, writing nothing
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path porting\ferrite-dll -VerifyOnly

# Write the extension even if some references stay unresolved: the code that uses them fails when it runs
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions\Oxide.Ext.MyExtension.dll -AllowUnresolved

# The Unity extensions left on an installed Ferrite server, checked against that server
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Server\oxide\.oxide -FerriteRoot D:\Server -OutputPath D:\Patch
```

The same on **Linux**:

```bash
# Every extension in a folder, written to another folder
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions -OutputPath /home/rust/patch

# Several folders at once, separated by commas
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions,/home/rust/more-extensions

# A single extension, to a file of your choice
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions/Oxide.Ext.MyExtension.dll -OutputPath /home/rust/patch/Oxide.Ext.MyExtension.dll

# Check the converted DLLs again, writing nothing
./Convert-ExtensionToFerrite.sh -Path porting/ferrite-dll -VerifyOnly

# Write the extension even if some references stay unresolved: the code that uses them fails when it runs
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions/Oxide.Ext.MyExtension.dll -AllowUnresolved

# The Unity extensions left on an installed Ferrite server, checked against that server
./Convert-ExtensionToFerrite.sh -Path /home/rust/server/oxide/.oxide -FerriteRoot /home/rust/server -OutputPath /home/rust/patch
```

## Converting plugins

On **Windows**:

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs
```

On **Linux**:

```bash
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs
```

Writes `porting/ferrite-plugins/MyPlugin.cs`. For each plugin the script:

1. Adds `using Ferrite;` next to `using UnityEngine;`, as Oxide does on the server, but at
   the start of the line (`using Ferrite; using UnityEngine;`): Oxide looks for it only there,
   and would otherwise add it a second time.
2. Runs Ferrite's official fixer (`ModFix.FixSource`), which rewrites qualified
   `UnityEngine.*` names into `Ferrite.*`.
3. Compiles the plugin against Ferrite and Oxide, with the references publicised exactly as
   Oxide does on the server and the same defines (`OXIDE`, `RUST`, `FERRITE`, ...).
4. Fixes the Harmony patches that Harmony 3, the version Ferrite ships, refuses at load time
   while the compiler sees nothing wrong.
   - *The case:* an `__instance` parameter whose class is unrelated to the patched one, such as
     `ScientistNPC __instance` in a patch of `TunnelDweller`. Harmony 2 on Unity accepted it.
   - *The fix:* the parameter becomes the patched class.
5. Fixes the reflection lookups that find nothing on Ferrite because the member is no longer
   public there.
   - *The case:* `typeof(NPCAutoTurret).GetMethod("Ignore", BindingFlags.Public | BindingFlags.Instance)`
     compiles, because the references are publicised, but returns `null` at run time, and
     Harmony stops with `Null method for ...`.
   - *The fix:* the script adds `| BindingFlags.NonPublic`, but only when the plugin's flags
     find nothing in the real Ferrite assembly and with `NonPublic` exactly one member matches.
     So a working call never changes, and no overload is picked by mistake.
   - *Other cases* (two candidates, none, no flags argument) are reported instead.
6. Points the `// Reference: Unity.Mathematics` and `// Reference: Unity.Burst` lines to the
   Ferrite assembly that holds the same namespace (`Ferrite.Mathematics`, `Ferrite.Jobs`). Those
   DLLs do not exist on Ferrite, and the lines stop Oxide from compiling the plugin.
7. Fixes the errors it recognises, looking at the real type of each symbol. For example:
   - `GetComponent("Name")`;
   - `UnityWebRequest.Post` with a dictionary or a multipart form;
   - `FindObjectsOfType(typeof(T))`;
   - `FileStorage.Store`;
   - `PhysicsScene` queries.
8. Rebuilds inside the plugin the types Ferrite does not have at all (their sources are in
   `common/shims`):
   - multipart form sections and `DownloadHandlerScript`;
   - `NavMeshObstacle`;
   - the subset of `System.Drawing` plugins use;
   - components that stand in for `Rigidbody.maxLinearVelocity` and for the linear drives of
     `ConfigurableJoint` (see *Limitations*).
9. Compiles again, as long as there is something left it knows how to fix, then writes the file
   and lists the remaining errors, which need a look by hand.

The converted file keeps **the original's lines at their original numbers**:

- line numbers in server errors match the source;
- each fix stays on the line it fixes;
- the types the script rebuilds (multipart forms, `DownloadHandlerScript`, `NavMeshObstacle`,
  `System.Drawing`, `FerriteMaxLinearVelocity`, `FerriteLinearDrive`) are the one block added
  as whole lines. They go after the last line of the original, formatted, below a comment that
  marks where the original ends;
- the script checks this and warns if it is not so.

More examples, on **Windows**:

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

# A plugin with '// Reference: MyLibrary': -Reference gives the DLL to compile against
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -Reference D:\Libraries\MyLibrary.dll

# Plugins for a server that runs on Windows (a ferrite-windows SDK is downloaded on first use)
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -ServerPlatform Windows

# Only the fixes of this script, without Ferrite's official fixer
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -NoModFix
```

The same on **Linux**:

```bash
# Several plugins at once, separated by commas
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs,/home/rust/plugins/MyOtherPlugin.cs

# Every plugin in a folder, not its subfolders
./Convert-PluginToFerrite.sh -Path /home/rust/plugins

# Every plugin in a folder and its subfolders
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -Recurse

# Every plugin in a folder, written to another folder
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -OutputPath /home/rust/ferrite/plugins

# A plugin that requires another one ('// Requires: MyLibrary')
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -With /home/rust/plugins/libraries/MyLibrary.cs

# A plugin that uses the types of an extension
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -ExtensionDir porting/ferrite-dll

# A plugin with '// Reference: MyLibrary'
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -Reference /home/rust/libraries/MyLibrary.dll

# Plugins for a server that runs on Windows
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -ServerPlatform Windows

# Only the fixes of this script, without Ferrite's official fixer
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -NoModFix
```

### Reading the summary

At the end the script prints a table, one row per plugin, and then two times, as hh:mm:ss:

```
Plugin           Fixes ModFix                              Approximate Errors
------           ----- ------                              ----------- ------
MyPlugin.cs          0                                               0      0
MyOtherPlugin.cs     7 FER2002 x2, FER2003 x2, FER2004 x11           3      0
MyThirdPlugin.cs    12                                               0      2

Conversion time: 00:00:58
Total time:      00:01:20 (setup, downloads and conversion)
```

- `Conversion time`: the time spent on the plugins, from the first to the last.
- `Total time`: the whole run. It also counts the setup before the plugins: finding or
  downloading the tools and the SDK, publicising the references, loading Ferrite's fixer. On
  Linux it starts with the `.sh` launcher, so installing missing system packages counts too.

Neither time is printed when the script stops before working on the plugins: with the help, a
wrong parameter, or a `-Path` that holds no plugin to convert.

**Who changes what.** Three parties are involved, and only two of them change code:

- **Ferrite**, the Rust dedicated server on .NET 11, by Facepunch: **does not change plugins.**
  - It only ships **ModFix**, its official fixer for code written for Unity
    (`bin/Ferrite.Mods.Fix.dll`), as a library that others call.
  - The server never runs it on plugins by itself.
- **Oxide**, the plugin framework running on the server: **changes plugins at every load.**
  - It calls Ferrite's ModFix in a **reduced mode**: in practice it adds `using Ferrite;` and
    little else.
  - It works in memory, on the code it compiles: the `.cs` file on disk stays as it is.
- **This script**, `Convert-PluginToFerrite`, run on your PC: **changes plugins once**,
  before they go to the server.
  - It calls the same ModFix of Ferrite in **full mode**, which changes much more.
  - It adds fixes of its own that neither Ferrite nor Oxide make.
  - It writes the converted file.

So the summary counts the script's work only, in two columns:

- *ModFix*: what Ferrite's fixer changed when the script called it;
- *Fixes*: the script's own changes.

What Oxide does on the server comes on top, at load time, and in a converted plugin finds little
or nothing left to change.

The columns:

- **Plugin:** the converted file.
- **Fixes:** changes made by the script itself:
  - Harmony patches and reflection lookups;
  - `// Reference:` lines;
  - the compile errors it recognises;
  - the types rebuilt at the end of the file (the block and its `using static` count one each);
  - the qualified `UnityEngine.*` names Ferrite's fixer left.

  These fixes exist only in the converted file. If the original, unconverted plugin is put on
  the server, Oxide makes none of them: that is why such a plugin often fails to compile there.
- **ModFix:** changes made by Ferrite's fixer, called by the script in full mode, grouped by
  rule. `FER2004 x11` means that rule was applied 11 times. Empty when there was nothing to
  change, or when the fixer gave up on the file (the detail says so).
- **Approximate:** how many of the *Fixes* compile but do not behave exactly as on Unity (see
  *Limitations*). Check them in game.
- **Errors:** compile errors left after the conversion. Above 0, the plugin does not compile yet
  and needs a look by hand, and the script ends with exit code 1.

The rules of Ferrite's fixer seen most often:

| Rule | What it changes | Before | After |
|---|---|---|---|
| FER2002 | a `using` of a Unity namespace gets the Ferrite one next to it | `using UnityEngine.UI;` | `using UnityEngine.UI; using Ferrite.UI;` |
| FER2003 | an alias of a Unity type points to the Ferrite one | `using Random = UnityEngine.Random;` | `using Random = Ferrite.Random;` |
| FER2004 | a Unity name written in full | `UnityEngine.Time.time` | `Ferrite.Time.time` |

In the example:

- `MyPlugin.cs` needed nothing: it compiles on Ferrite as it is.
- `MyOtherPlugin.cs` got 15 changes from Ferrite's fixer (2 + 2 + 11) and 7 from the script,
  3 of which are approximations. It compiles; test the approximations in game.
- `MyThirdPlugin.cs` got 12 changes from the script, none from Ferrite's fixer, and still has 2
  errors: it does not compile yet. A frequent cause is a plugin declared with `// Requires:`
  that the script did not find: pass it with `-With`.

Above the table, a block starting with `=== MyPlugin.cs` gives the detail of each plugin:

- `Requires MyLibrary -> D:\Plugins\MyLibrary.cs`: the required plugins used for the check,
  also those they require in turn (`Requires MyBase (through MyLibrary) -> ...`);
- `ModFix Ferrite: FER2004 x11`: the rules Ferrite's fixer applied;
- `ModFix Ferrite reports: N, M to review`: what Ferrite's fixer reported without changing it
  (see below);
- `ModFix couldn't check this file`: it gave up on the file. The script's own fixes still run;
- every fix of the script: its line, what it does, `[APPROXIMATION]` where it applies, the text
  it removed (`-`) and the text it put in its place (`+`). Only the changed text is shown, not
  the whole line; a fix that only adds text says `- (nothing removed)`, one that only removes
  says `+ (nothing added)`. The report leaves out the `global::` the script writes in the file
  before the names it adds, and cuts a text longer than 160 characters with `...`: the file
  keeps the full text;
- `Note:` lines: in gray what the script did, for example when `using Ferrite;` was added; in
  yellow what it could not fix, for example a reflection call that returns null on Ferrite;
- `Compiles on Ferrite.`, or `Remaining errors (N):` with line, column, code and message of each.

ModFix looks at the original plugin, before the script's own fixes, so some of what it reports
is already settled in the converted file. The script checks each report there, on its line, and
sorts the reports into groups:

```
=== MyPlugin.cs
    ModFix Ferrite reports: 3, 1 to review
      to review: 1, check these by hand
        ModFix warns this code may not work, or may work differently, on Ferrite.
        FER2028, line 930
          ModFix said: An exception thrown in this async void method ends the server process on
          .NET; Mono only logged it. Catch exceptions inside it: wrap its body, or each iteration
          of its loop, in try/catch and log.
          https://github.com/Facepunch/Ferrite/blob/master/docs/mods/migration-guide.md#...
      already on Ferrite's server (Ferrite.Engine): 2, nothing to do
        ModFix thinks these are missing, but the server has them and the lines compile.
        FER2011 WWWForm.AddField, lines 120, 121
          ModFix said: 'WWWForm.AddField' isn't on Ferrite's server: post a string
          (UnityWebRequest.Post( uri, postData, contentType )) or use System.Net.Http.HttpClient
          https://github.com/Facepunch/Ferrite/blob/master/docs/mods/migration-guide.md#...
```

- The first line counts the reports and those still to review: green when none is left, yellow
  otherwise.
- Each group opens with its outcome and count (cyan), then what to do: `check these by hand`
  (yellow) or `nothing to do` (green). The line below explains it, in the same yellow or
  green. Groups to review come first:
  - **to review** (yellow): ModFix warns about code that may not work, or may behave
    differently, on .NET. Read the message and check the code by hand.
  - **fixed by the script** (green): ModFix only reported these real problems, without changing
    the code; the script fixed them, rewriting that code or rebuilding the type it uses. Nothing
    to do.
  - **already on Ferrite's server** (green): ModFix says the name is missing, but the server has
    it, in the assembly in brackets, and the line compiles. Nothing to do.
- Under each group, the rule and the lines it was found on (gray). Reports with the same rule
  and message are written once, followed by every line they were found on.
- Then `ModFix said:` and ModFix's own message (dark gray), and the link to Facepunch's
  migration guide (dark cyan), so its advice is always there.

### Why -ExtensionDir

- The downloaded SDK holds Rust and Oxide only, no third-party extensions.
- A plugin that uses an extension's types does not compile without it.
- So `-ExtensionDir` passes the extensions that really run on the server, normally the converted
  ones in `porting/ferrite-dll`.

With `-FerriteRoot` pointing at a real server:

- the extensions found there are passed too, and those in `-ExtensionDir` replace the ones with
  the same name;
- if an extension on that server is still a Unity build, every plugin that uses its types fails
  with `CS0012` on `UnityEngine.*`. The script warns when it finds one.

## Full workflow

On **Windows**:

```powershell
# 1. Extensions
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions

# 2. Plugins, checked against the extensions just converted
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -With D:\Plugins\Libraries -ExtensionDir porting\ferrite-dll
```

On **Linux**:

```bash
# 1. Extensions
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions

# 2. Plugins, checked against the extensions just converted
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -With /home/rust/plugins/libraries -ExtensionDir porting/ferrite-dll
```

Then, on the server:

- the content of `porting/ferrite-dll` goes where the server keeps its extensions: the Oxide
  folder, next to `Oxide.Core.dll`, or `.aio-ferrite/extensions` on the AIO Pterodactyl egg;
- the content of `porting/ferrite-plugins` goes into Oxide's plugins folder.

On Linux the scripts can also run on the server machine itself: see
[Converting on a Linux server](#converting-on-a-linux-server).

### Everything in folders of your choice

By default everything goes into the `porting` folder of the project. To keep the converted
files, the server SDK and the tools somewhere else, give every path in the command:

- `-Path`: the original files to convert, a file or a folder, or several separated by commas;
- `-OutputPath`: where the converted files are written;
- `-ExtensionDir`: the extensions converted in step 1, to check the plugins against;
- `-SdkDir` and `-ToolsDir`: where the server SDK and the tools are downloaded, and looked for
  on the next runs.

On **Windows**:

```powershell
# 1. Extensions
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions -OutputPath D:\Ferrite\output\ferrite-dll -SdkDir D:\Ferrite\output\sdk -ToolsDir D:\Ferrite\output\tools

# 2. Plugins, checked against the extensions just converted
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -OutputPath D:\Ferrite\output\ferrite-plugins -ExtensionDir D:\Ferrite\output\ferrite-dll -SdkDir D:\Ferrite\output\sdk -ToolsDir D:\Ferrite\output\tools
```

On **Linux**:

```bash
# 1. Extensions
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions -OutputPath /home/rust/ferrite/output/ferrite-dll -SdkDir /home/rust/ferrite/output/sdk -ToolsDir /home/rust/ferrite/output/tools

# 2. Plugins, checked against the extensions just converted
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -OutputPath /home/rust/ferrite/output/ferrite-plugins -ExtensionDir /home/rust/ferrite/output/ferrite-dll -SdkDir /home/rust/ferrite/output/sdk -ToolsDir /home/rust/ferrite/output/tools
```

Windows and Linux can share the same folders (Linux in WSL working on the Windows disk, for
example). In `-ToolsDir` each system keeps its tools in a subfolder of its own, `win-x64` or
`linux-x64`. The SDK holds only DLLs, the same for both, so one `-SdkDir` serves both and is
downloaded only once.

### Converting on a Linux server

On the Linux machine of a Ferrite server with Oxide, the scripts can work on the server's own
folders:

- `-FerriteRoot` checks everything against the server itself, so nothing is downloaded for it,
  and the plugins compile against the extensions the server really has;
- `-OutputPath` writes the converted files where Oxide loads them.

Keep the Unity originals in a folder of their own, outside the server: the converted files take
their place.

```bash
# 1. Extensions, written next to Oxide.Core.dll
./Convert-ExtensionToFerrite.sh -Path /home/rust/unity/extensions -FerriteRoot /home/rust/server -OutputPath /home/rust/server/oxide/.oxide

# 2. Plugins, checked against the server and the extensions just written, into Oxide's plugins folder
./Convert-PluginToFerrite.sh -Path /home/rust/unity/plugins -With /home/rust/unity/plugins/libraries -FerriteRoot /home/rust/server -OutputPath /home/rust/server/oxide/plugins
```

Oxide loads extensions only when the server starts: restart it after step 1.

## Parameters

The parameters are the same for the `.ps1` and the `.sh` launcher of each script.

- Their names ignore case, and their first letters are enough when no other parameter starts
  the same way: `-outputpath` is `-OutputPath`, `-h` is `-Help`.
- On Linux, the `.sh` launchers also take the GNU style: `--output-path /x` or
  `--output-path=/x` for `-OutputPath /x`, `--help` for `-Help`.

| Parameter | Script | Meaning |
|---|---|---|
| `-Path` | both | files or folders to convert; several entries separated by commas |
| `-OutputPath` | both | where to write; default `porting/ferrite-dll` or `porting/ferrite-plugins` |
| `-FerriteRoot` | both | a Ferrite server with Oxide, instead of the downloaded SDK |
| `-SdkDir` | both | where the server SDK is downloaded; default `porting/sdk` |
| `-UpdateSdk` | both | brings the downloaded SDK up to date before converting |
| `-ToolsDir` | both | where portable tools are downloaded; default `porting/tools` |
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

The full help of each script, with every fix rule, on **Windows**:

```powershell
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Help
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Help
```

On **Linux**:

```bash
./Convert-ExtensionToFerrite.sh --help
./Convert-PluginToFerrite.sh --help
```

The help changes nothing on the system: it installs no package and downloads nothing, on Linux
too.

## Carbon

- Carbon runs Oxide plugins and Oxide extensions, so the files these scripts produce are
  expected to work on Carbon for Ferrite too.
- Testing on Carbon and the related development are being finished.
- Until then the scripts download and compile against Oxide for Ferrite only, not against
  Carbon.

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
- **Supported systems.** The scripts run on Windows x64 and on x86_64 Linux with glibc. macOS,
  ARM processors and musl-based distributions such as Alpine are not supported. The server the
  converted files run on can be Linux or Windows, whichever system converts them.

## Releases

Every version gets its own git tag, `vMAJOR.MINOR.PATCH`. Each tag pushed to GitHub starts the
`Release` workflow, which:

- packs the launchers, the `common`, `win`, `linux` and `docs` folders and the READMEs into
  `rust-ferrite-port-<tag>.zip`, one zip for both systems;
- attaches it to a GitHub release with the same name;
- writes the release description: first what is new in that version, from
  `.github/changelog/<tag>.md` (also the message of the annotated tag), then
  `.github/release-notes.md`, the part that is the same for every version.

A tag deleted and pushed again rebuilds its release from scratch.

## Support and contributing

- **Problems or questions:** open an [issue](https://github.com/scalbox/rust-ferrite-port/issues),
  with the command you ran and the output of the script.
- **Private contact:** message **Scalbox** on Discord: <https://scalbox.com/discord>.
- **Contributing:** volunteers for testing and development are welcome. Get in touch through an
  issue or on Discord.

## Third-party code

Converted plugins and extensions are modified copies of someone else's product:

- use them on your own server only;
- do not redistribute them;
- convert them again whenever the original is updated.

## Credits

Developed with the help of [Claude Code](https://claude.com/claude-code).
