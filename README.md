# Rust Ferrite Port

**English** | [Italiano](README.it.md)

> **Related projects, 100% compatible with Oxide and with Carbon for Ferrite:**
>
> - **[Rust All-in-One Pterodactyl Egg](https://github.com/scalbox/rust-all-in-one-ferrite-pterodactyl-egg)**:
>   a single Pterodactyl egg for classic Rust servers and for Ferrite (the `new-engine` branch),
>   with Vanilla, Oxide and Carbon, and a Docker image made for Ferrite. It installs, updates and
>   repairs the server and the chosen framework by itself, and on Ferrite keeps the most used
>   extensions up to date without manual uploads.
> - **[Oxide.Ext.FerritePort](https://github.com/scalbox/Oxide.Ext.FerritePort)**: the extension
>   to install on the server, with two DLLs, `Oxide.Ext.FerritePort.dll` for Oxide and
>   `Carbon.Ext.FerritePort.dll` for Carbon, which applies the fixes of these scripts, with the
>   same engines, while the server loads plugins and extensions. Copy the original files to the
>   server as they are: the extension fixes them in memory, without changing them, and steps in
>   only where Ferrite's official fixer (ModFix) falls short.
>
> The scripts of this project stay useful to convert and check the files on your PC before
> uploading them, and for servers where you would rather not add an extension.

Ports Oxide and Carbon plugins (`.cs`) and extensions (`.dll`) written for Unity-based Rust to
**Ferrite**, the .NET 11 engine of the Rust dedicated server.

- Each file is fixed, verified against the assemblies of Ferrite and Oxide (plugins against
  Carbon's too), and written to a separate folder, ready to copy to the server, with Oxide or
  with Carbon.
- The scripts run on **Windows** and on **Linux**, with the same parameters and the same
  results.
- Everything the scripts need is found on the system or downloaded on first use, as portable
  copies inside the project folder. On Linux, the few system libraries that are missing are
  installed with the distribution's package manager.

> **Status:** Ferrite, Oxide and Carbon are updated often, and the scripts follow their updates
> (see `-UpdateSdk`).
> - **Oxide** for Ferrite: 100% compatible.
> - **Carbon** for Ferrite: 100% compatible, as Oxide is.

> **Volunteers wanted!** If you run a Ferrite server with Oxide or Carbon and want to help test
> plugins and extensions, or if you code in C# or PowerShell and want to help with the
> development, get in touch: open an [issue](https://github.com/scalbox/rust-ferrite-port/issues)
> or message me on Discord, **Scalbox**: <https://scalbox.com/discord>. See
> [Contributing](#contributing).

## Plugins or extensions that do not work

If a converted plugin or extension still does not compile or does not work, even with the latest
version of the scripts:

1. open an [issue](https://github.com/scalbox/rust-ferrite-port/issues) on this repository;
2. attach:
   - the command you ran;
   - the output of the script, saved to a file (for example with `*> log.txt` in PowerShell or
     `| tee log.txt` on Linux: see [Colors in the output](#colors-in-the-output));
   - the error the server gives, from the Oxide or Carbon log;
   - the version of the scripts, that is the release you downloaded;
3. instead of the plugin or extension, give its name, its version and the link to the page you
   downloaded it from.

**Never upload the plugin or extension in an issue, nor its converted files**, above all if it is a
paid one: an issue is public, and the file belongs to its author.

If the original is needed for the tests, we ask you for it privately:

- if you opened an issue, we contact you there to have it sent privately;
- if you wrote to us on Discord, with a private message on Discord.

> **The file is used for the tests only, and then deleted.**

For questions, or if you would rather not open an issue, message **Scalbox** on Discord:
<https://scalbox.com/discord>.

To find out by yourself what happens, see [Reading the summary](#reading-the-summary) and
[Common errors on the server](#common-errors-on-the-server).

## Contents

- [Plugins or extensions that do not work](#plugins-or-extensions-that-do-not-work)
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
- [Common errors on the server](#common-errors-on-the-server)
- [Parameters](#parameters)
- [Carbon](#carbon)
- [Limitations](#limitations)
- [Releases](#releases)
- [Support and contributing](#support-and-contributing)
  - [A plugin or an extension does not work or does not compile](#a-plugin-or-an-extension-does-not-work-or-does-not-compile)
  - [Questions and private contact](#questions-and-private-contact)
  - [Contributing](#contributing)
- [Third-party code](#third-party-code)
- [License](#license)
- [Credits](#credits)

## What it does

Ferrite has no `UnityEngine`. It reproduces Unity's API with the same type names under the
`Ferrite.*` namespaces: `Ferrite.Vector3`, `Ferrite.GameObject`,
`Ferrite.Networking.UnityWebRequest`, and so on.

When Oxide or Carbon loads a plugin on Ferrite, it runs Ferrite's official fixer (ModFix), which
turns Unity's names into Ferrite's, in the same way on both:

| In the plugin | After ModFix |
|---|---|
| `using UnityEngine;` | `using UnityEngine; using Ferrite;` |
| `UnityEngine.Time.time` | `Ferrite.Time.time` |
| `using Object = UnityEngine.Object;` | `using Object = Ferrite.Object;` |

For many plugins this is enough. A plugin that needs more is not compiled on the server, or
compiles and then fails while it runs. The most common cases:

- **APIs with another signature on Ferrite.** ModFix does not fix them:

  | In the plugin | On Ferrite |
  |---|---|
  | `UnityWebRequestTexture.GetTexture(url)` | `UnityWebRequestTexture.GetTexture(url, false)` |
  | `FindObjectsOfType(typeof(MyComponent))` | `FindObjectsOfType<MyComponent>()` |

- **ModFix gives up on the file.** On some sources it stops with an internal error, and the server
  log says `ModFix couldn't check this file, which is compiled as it is`: apart from the
  `using Ferrite;` Oxide and Carbon add, the plugin is compiled with no fix at all, so even its
  `UnityEngine.Time.time` stays as it is. The most common cause is a documentation comment with a
  Unity name of three parts or more, such as `/// <see cref="UnityEngine.UI.Image"/>`, or with one
  among a method's parameters, such as `/// <see cref="Paint(UnityEngine.Color)"/>`.

These scripts close that gap. Each comes as a `.ps1` for Windows and a `.sh` for Linux:

- **`Convert-PluginToFerrite`**, for plugin sources (`.cs`):
  - runs ModFix, as the server does, then fixes what ModFix does not know;
  - compiles the plugin against Ferrite the way Oxide and Carbon do on the server, and works
    from the compiler's own errors, so it also fixes the files ModFix gave up on;
  - fixes what compiles but would fail when the plugin runs: Harmony patches Ferrite refuses,
    reflection lookups that find nothing;
  - rebuilds inside the plugin the Unity types Ferrite lacks;
  - reports what is left.
- **`Convert-ExtensionToFerrite`**, for compiled extensions (`Oxide.Ext.*.dll`), which have
  the same problem and do not load:
  - rewrites the binary with Mono.Cecil, so every Unity reference points to its Ferrite twin;
  - rebuilds inside the extension Unity's multipart forms, used to send messages and files to
    Discord webhooks;
  - checks that every reference resolves;
  - avoids what Carbon would refuse or drop at load time, so one DLL works on Oxide and on Carbon;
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
- About 600 MB of free disk space for the tools and the server SDK.
- On Linux, the first time only: root or `sudo`, if some system library is missing (see
  [Linux system packages](#linux-system-packages)).

Nothing has to be installed by hand:

- PowerShell 7 on .NET 11 and the .NET 11 runtime are used when present and downloaded
  otherwise (see [Automatic setup](#automatic-setup));
- on Windows the scripts can be started from Windows PowerShell 5.1 too: they relaunch
  themselves with the right PowerShell. The examples in this README use `pwsh`, that is
  PowerShell 7; without it, start the script with
  `powershell -NoProfile -ExecutionPolicy Bypass -File .\Convert-PluginToFerrite.ps1 -Path ...`:
  the script downloads PowerShell 7 and relaunches itself;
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
files end up in `porting/ferrite-dll` and `porting/ferrite-plugins`, and are the same for Oxide
and for Carbon: where to copy them on the server is in [Full workflow](#full-workflow).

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
│   ├── FerriteSdk.ps1              downloads the assemblies of the server, Oxide and Carbon
│   ├── FerriteModFixHost.ps1       loads Ferrite's official fixer in an isolated context
│   └── FerriteModFixContext.cs     the load context it uses
├── win/
│   └── FerritePlatform.ps1         what to download and where to look on Windows
├── linux/
│   ├── FerritePlatform.ps1         what to download and where to look on Linux
│   └── bootstrap.sh                installs the missing system libraries and pwsh
├── docs/
│   └── colors/                     the color squares of the legend in this README
├── README.md                       the documentation, in English
├── README.it.md                    the same documentation, in Italian
├── LICENSE                         the MIT license
└── porting/                        created on first use, ignored by git
    ├── ferrite-dll/                converted extensions (default output)
    ├── ferrite-plugins/            converted plugins (default output)
    ├── sdk/                        downloaded assemblies of the server, Oxide and Carbon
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
| **PowerShell 7 on .NET 11** | the scripts load Ferrite's assemblies, which target `net11.0` | the current host, `pwsh` on the system, `porting/tools/<system>/pwsh` | official PowerShell archive (7.7 or later) from GitHub, SHA-256 checked when GitHub publishes the hash: the `.zip` on Windows, the `.tar.gz` on Linux |
| **.NET 11 runtime** | its assemblies are the base-library references for compiling | `DOTNET_ROOT`; `Program Files\dotnet` on Windows; `/usr/share/dotnet`, `/usr/lib/dotnet`, `/usr/lib64/dotnet`, `/opt/dotnet`, `~/.dotnet` on Linux; then `porting/tools/<system>/dotnet` | official Microsoft archive, SHA-512 checked |
| **DepotDownloader** | fetches from Steam only the server DLLs, not the whole server | `porting/tools/<system>/depotdownloader` | latest release from GitHub, for Windows or Linux, SHA-256 checked when GitHub publishes the hash (today it does not for DepotDownloader, and the script says so) |

`<system>` is `win-x64` on Windows and `linux-x64` on Linux. Each tool is built for one system,
so each system keeps its own: Windows and Linux can work on the same project folder (Linux in
WSL on the Windows disk, a dual boot, a network share) without replacing each other's tools.

### Server SDK

The converters compile and check against the real server assemblies. They are downloaded into
`porting/sdk`, the same way on Windows and on Linux:

| SDK | Contents | Source | Size | Used by |
|---|---|---|---|---|
| `oxide-ferrite-linux` | the DLLs of `bin` from the `new-engine` branch of the Rust dedicated server | Steam (app 258550), anonymous | ~70 MB | both scripts |
| | the Ferrite build of Oxide, extracted on top | `downloads.oxidemod.com` (no published hash) | ~6 MB | both scripts |
| `carbon-ferrite-linux` | the same DLLs of `bin`, as Steam ships them | Steam (app 258550), anonymous | ~70 MB | plugin script only |
| | the Ferrite build of Carbon (its `carbon` folder) | Carbon's GitHub release, SHA-256 checked when GitHub publishes the hash | ~35 MB | plugin script only |
| `oxide-unity-linux` | the DLLs of `RustDedicated_Data/Managed` from the `public` branch | Steam (app 258550), anonymous | ~90 MB | extension script only |
| | the Unity build of Oxide (`release` branch), extracted on top | `downloads.oxidemod.com` (no published hash) | ~13 MB | extension script only |

- **Why two copies of `bin`:** the Oxide package replaces some DLLs of `bin` with its own
  (`Assembly-CSharp` with Oxide's hooks, for example), while Carbon works on the original ones.
  Each SDK has the copy its framework expects.
- **Why Oxide for Unity is in the Unity SDK:** an extension built for Unity also cites Oxide for
  Unity types, such as its Newtonsoft converters. Without them the script cannot tell what those
  types are, and leaves them unresolved. An SDK downloaded without it gets it on the next run.
- **Other tools included:** Roslyn, Ferrite's fixer (`Ferrite.Mods.Fix.dll`), Mono.Cecil and
  `Oxide.Publicize` all come with these downloads.
- **Updates:** an SDK already present is used as it is. Rust, Oxide and Carbon change often: add
  `-UpdateSdk` to bring it up to date. Steam then sends only the files that changed, and Oxide
  and Carbon are downloaded again. **Coming from v1.2.4 or earlier, run it once:** those versions
  downloaded Carbon from a release that no longer exists.
- **Earlier versions** named the folders `ferrite-linux` (or `ferrite-windows`) and
  `unity-linux`: the scripts rename them, without downloading them again.
- **Only Oxide:** with `-SkipCarbon` the plugin script does not download the Carbon SDK.

On **Windows**:

```powershell
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -UpdateSdk
```

On **Linux**:

```bash
./Convert-PluginToFerrite.sh -Path /home/rust/plugins/MyPlugin.cs -UpdateSdk
```

The plugin script follows `-ServerPlatform`, the system of the server and not the one the
script runs on: with `-ServerPlatform Windows` it uses the `oxide-ferrite-windows` and
`carbon-ferrite-windows` SDKs instead.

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

`-FerriteRoot` names a Ferrite server with **Oxide** installed. For **Carbon**, the plugin
script checks against the Carbon SDK downloaded into `porting/sdk` (`carbon-ferrite-linux`, or
`carbon-ferrite-windows` with `-ServerPlatform Windows`), even when `-FerriteRoot` points at an
Oxide server: the converted files are the same for both.

## Colors in the output

Both converters use the same colors, each with one meaning:

| Color | Meaning | Examples |
|---|---|---|
| ![](docs/colors/cyan.svg) Cyan | a file, a step or a group of ModFix reports starts | `=== MyPlugin.cs`, `Downloading ...`, `Relaunching with ...`, `fixed by the script: 3,` |
| ![](docs/colors/green.svg) Green | all good, nothing to do | `Compiles on Ferrite (Oxide, Carbon).`, `nothing to do`, `Written: ...`, `Loading on .NET 11 succeeded.` |
| ![](docs/colors/yellow.svg) Yellow | check by hand | `check these by hand`, `[APPROXIMATION]`, `Warning: ...`, a `Note:` about what the script could not fix, `Compiles on Ferrite with Oxide, not with Carbon.` |
| ![](docs/colors/red.svg) Red | an error: the file does not work, or the script stopped | `Remaining errors (N):`, `Errors on Carbon only (N):`, `Unresolved references on Ferrite`, `Not found: ...` |
| ![](docs/colors/gray.svg) Gray | a detail | a fix of the script, a `Note:` about what it did, the rule and lines of a ModFix report |
| ![](docs/colors/darkgray.svg) Dark gray | a secondary detail | the text before (`-`) and after (`+`) a fix, `ModFix said: ...`, `Requires ...` |
| ![](docs/colors/darkcyan.svg) Dark cyan | a link | Facepunch's migration guide |

A plugin or an extension with nothing yellow or red needs nothing from you. Colors only show in
the terminal: output saved to a file (`*> log.txt`, `Start-Transcript`, `| tee log.txt`) has
none, except, on Linux, the lines the `.sh` launcher prints before PowerShell starts. So search
it for the words in the Examples column, such as `check these by hand`, `[APPROXIMATION]` or
`Remaining errors`.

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

   Unity's multipart forms are the exception. Ferrite does not have them, so the script rebuilds
   inside the extension `IMultipartFormSection`, `MultipartFormDataSection`,
   `MultipartFormFileSection` and the `UnityWebRequest` methods that take them, with the same
   request body as Unity: an extension that uses them to send messages or files to a Discord
   webhook keeps doing it. The binary fields of `WWWForm` (`AddBinaryData`) are not rebuilt in
   extensions: a DLL that uses them is reported with unresolved references.
3. Fixes the other references that changed place or no longer exist:
   - the types of .NET's library that live in a different assembly on .NET 11 than on Mono;
   - the conversion operators, such as those of `float2` and `float3`, called on the type that
     declares them in Ferrite;
   - the Unity types named in attributes;
   - the JSON converters only Oxide for Unity has, such as `HashSetConverter`: they are removed,
     because the Newtonsoft of Ferrite handles those types by itself;
   - the versions of the references to Oxide and to the game, aligned with the server's.
4. Follows the changes of the game itself on Ferrite. `EncryptedValue<T>` no longer exists, and
   the values it wrapped are plain: `BasePlayer.userID` is a `ulong`. A read of `userID` as
   `EncryptedValue<ulong>` reads the `ulong`, and the `Get()` and conversion operators that
   turned one into the other go away. Properties that became fields, such as `BasePlayer.eyes`
   and `BaseNetworkable.prefabID`, are read and written as fields. This happens only when the
   server no longer has the old member: against an earlier build the DLL stays as it was.
5. Checks that every type and member reference left resolves against Ferrite, Oxide and .NET 11.
   On Carbon, Carbon itself translates the references to Oxide into its own when it loads the
   extension. Two things are only listed in yellow, to check by hand: the strings that name Unity,
   which the extension may use to look up a type by name, and the DLLs embedded in the extension,
   which are not converted.
6. Adds `IgnoresAccessChecksTo` where the extension uses non-public game members: it was
   compiled against a publicised Assembly-CSharp, and .NET 11 enforces access rules.
7. Makes public the extension's overrides of protected game members. Carbon makes those members
   public when the server starts, and refuses a type whose override stays protected
   (`Derived method ... cannot reduce access`). An override may be more public than its base
   member, so the same DLL loads on Oxide too.
8. Moves to an overload the default values of .NET enums, such as
   `StringComparison comparison = StringComparison.OrdinalIgnoreCase`. Carbon rewrites every
   extension when it loads it, without looking in .NET's own folder, and stops on such a default
   (`Failed to resolve System.StringComparison`). The parameter loses its default, and an
   overload without it calls the method with the same value: a plugin that leaves the argument
   out calls the overload, on Oxide and on Carbon. A call that skips the parameter by naming a
   later one, such as `AddGroups("x", search: ...)`, is completed by the plugin script with the
   same value (`comparison: StringComparison.OrdinalIgnoreCase`), which the extension script
   leaves on the parameter. For a method of an extension:

   ```csharp
   // Before: Carbon cannot rewrite the default value of comparison
   public void AddGroups(string filter = null, StringComparison comparison = StringComparison.OrdinalIgnoreCase,
                         AutoCompleteSearchMode search = AutoCompleteSearchMode.StartsWith)

   // After: the same method, with comparison required and its old value kept as a mark
   public void AddGroups(string filter = null, [DefaultParameterValue(5)] StringComparison comparison,
                         AutoCompleteSearchMode search = AutoCompleteSearchMode.StartsWith)

   // Added: one overload for each call that stops before comparison, with the same value
   public void AddGroups() { AddGroups(null, StringComparison.OrdinalIgnoreCase, AutoCompleteSearchMode.StartsWith); }
   public void AddGroups(string filter) { AddGroups(filter, StringComparison.OrdinalIgnoreCase, AutoCompleteSearchMode.StartsWith); }
   ```

   The plugins call it as before: `AddGroups()` and `AddGroups("x")` reach the overloads,
   `AddGroups("x", StringComparison.Ordinal)` the method itself, always with the same values. The
   body of the method and the rest of the extension do not change.

   Methods that are virtual, abstract or generic, take `params`, or have other defaults that
   cannot be written as code, are left as they are and listed in yellow: Carbon still refuses
   that extension.
9. Moves to `CSPlugin` the calls of `AddCovalenceCommand` and `AddUniversalCommand` made by a
   class that derives from `CSPlugin`. Some Carbon builds have these methods in `RustPlugin`, not
   in `Plugin` (`Method not found: ... Plugin.AddCovalenceCommand`), and map `CSPlugin` to
   `RustPlugin`; on Oxide the call finds them in `Plugin`, the base class of `CSPlugin`.
10. Removes the explicit override entries that name `HandleAddedToManager` or
    `HandleRemovedFromManager` of `Plugin`, `CSPlugin` or `CSharpPlugin`. Carbon has these methods
    only in `RustPlugin`, and .NET 11 refuses the whole extension
    (`Method not found: ... CSPlugin.HandleAddedToManager`). The method overrides by name anyway,
    so nothing changes on Oxide.
11. Adds handlers to Oxide's events, such as `Plugin.OnRemovedFromManager`, through a helper that
    does not name the event's type, which Carbon cannot load
    (``Could not load type 'Oxide.Core.Event`2'``). Other uses of the event types are left as they
    are and listed in yellow.
12. Registers the extension's libraries (`ExtensionManager.RegisterLibrary`) through a helper.
    Carbon drops those calls, and a plugin that asks for the library with `GetLibrary` gets an
    empty object (`Object reference not set to an instance of an object`). On Oxide the helper
    calls `RegisterLibrary`; on Carbon it puts the library where `GetLibrary` looks for it.
13. Has Ferrite's official fixer (`ModFix.FixAssembly`) check the result, the same call Oxide
    and Carbon make when they load an extension.
14. Loads it for real on .NET 11, to catch the errors only loading reveals.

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
- **Ferrite**: the verdict of Ferrite's fixer, the check Oxide and Carbon run when they load
  the extension: `accepted as is`, `fixed at load` (it would still change something), `refused`
  (the server will not load it), `not checked`.
- **Loading**: whether loading it on .NET 11 `succeeded` or `failed`; `not tried` when nothing
  was written to load.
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

1. Adds `using Ferrite;` next to `using UnityEngine;`, as Oxide and Carbon do on the server,
   but at the start of the line (`using Ferrite; using UnityEngine;`): so neither Oxide nor
   Carbon adds it a second time.
2. Runs Ferrite's official fixer (`ModFix.FixSource`), which rewrites qualified
   `UnityEngine.*` names into `Ferrite.*`. Before that, the script does the same in the
   documentation comments: `/// <see cref="UnityEngine.UI.Image"/>` becomes
   `/// <see cref="Ferrite.UI.Image"/>`. On names such as this one the fixer stops with an error
   (see [What it does](#what-it-does)), and leaves the whole file without fixes.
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
   DLLs do not exist on Ferrite: with those lines Oxide does not compile the plugin, while Carbon
   skips them and compiles it without those DLLs.
7. Fixes the errors it recognises, looking at the real type of each symbol:

   | In the plugin | In the converted plugin |
   |---|---|
   | `UnityEngine.X` left by Ferrite's fixer | `Ferrite.X` |
   | `UnityWebRequestTexture.GetTexture(url)` | `GetTexture(url, false)` |
   | `UnityWebRequest.Post(url, dictionary)` | `Post` with a `WWWForm` that has the same fields |
   | `UnityWebRequest.Post` with a multipart form, `WWWForm` with `AddBinaryData` | `FerriteMultipartForm`, rebuilt in the plugin, which sends the same fields and files |
   | `FindObjectsOfType(typeof(T))` | `FindObjectsOfType<T>()` |
   | `GetComponent("Name")` | a search by name among the object's components |
   | `ScriptableObject.CreateInstance("T")` | `CreateInstance(typeof(T))` |
   | `Random.ColorHSV(...)` with fewer than 8 arguments | all 8, with Unity's default values |
   | `Vector3.fwd` | `Vector3.forward` |
   | `Matrix4x4.LookAt(from, to, up)` | the same matrix, built with `Matrix4x4.TRS` |
   | `PhysicsScene` queries, such as `Raycast` | the same queries of `Physics` |
   | `body.automaticInertiaTensor = v` | `if (v) body.ResetInertiaTensor()` |
   | `body.maxLinearVelocity`, `joint.xDrive`, `yDrive`, `zDrive` | components rebuilt in the plugin (see *Limitations*) |
   | `FileStorage.server.Store(...)` | `StoreByCrc(...)`, where it exists |
   | `string.Join(...)`, ambiguous on .NET 11 | the same call, with the type of the list written out |
   | `out string x`, where the parameter has another type | `out var x` |
   | a `protected` override of a member the server makes public | a `public` override |
   | `player.userID.Get()`, `EncryptedValue<ulong>`, where they no longer compile | `(ulong)player.userID`, `ulong`: Ferrite no longer has `EncryptedValue` |
   | a call that skips a parameter whose default value the extension script moved to an overload | the same call, with that value written out |

8. Rebuilds inside the plugin the types Ferrite does not have at all (their sources are in
   `common/shims`):
   - multipart form sections and `DownloadHandlerScript`;
   - `NavMeshObstacle`;
   - the part of `System.Drawing` that plugins use and that lives in `System.Drawing.Common`:
     `Bitmap`, `Graphics`, `ImageFormat`, ... `Color`, `Point`, `Rectangle` and `Size` are part
     of .NET and stay the original ones. Next to `using System.Drawing;` the script writes that
     the rebuilt types are the ones to use
     (`using Bitmap = global::FerriteShimsMyPlugin.Bitmap;`), because Carbon gives plugins the
     original ones too (see [Carbon](#carbon)). Text (`DrawString`, `Font`) and lines (`Pen`) are
     not rebuilt: a plugin that draws them keeps its errors;
   - components that stand in for `Rigidbody.maxLinearVelocity` and for the linear drives of
     `ConfigurableJoint` (see *Limitations*).
9. Compiles again, as long as there is something left it knows how to fix.
10. Writes `// Reference: JetBrains.Annotations` in the plugins that use JetBrains' attributes
    (`[UsedImplicitly]`, `[CanBeNull]`, ...). On Unity they came with the game. On Ferrite, Oxide
    and the current build of Carbon give the DLL to every plugin; earlier builds of Carbon give
    it only to the plugins that ask for it with that line. The line goes on a blank line of the
    header, so no other line moves; when there is none, it goes after the last line of the
    original.
11. Compiles the result once more the way Carbon for Ferrite does (see [Carbon](#carbon)).
    Where Carbon lacks an Oxide API, or has it with another signature, the script rewrites the
    line into code both accept. It fixes only what does not compile on the Carbon in the SDK. The
    last three items below are needed only with an earlier build of Carbon: the current one already
    has `Get()`, `EncryptedValue<T>`, `IsSteamId()` and `[OnlinePlayers]`, and the script leaves
    them as they are.
    - an Oxide method passed as a delegate, such as `AddToGroup = permission.AddUserGroup;`,
      becomes a lambda,
      `(ferriteArg0, ferriteArg1) => permission.AddUserGroup(ferriteArg0, ferriteArg1)`;
    - `Interface.Oxide.PluginLoaded(p)` becomes `(p != null && p.IsLoaded)`;
    - `library.GetFunction("Name")` becomes `library.GetType().GetMethod("Name")`, an
      approximation;
    - `player.userID.Get()` becomes `(ulong)player.userID`, and `EncryptedValue<T>` becomes
      `T`: Oxide adds a `Get()` to `ulong` and brings back `EncryptedValue<T>` for the plugins
      written before, earlier builds of Carbon do not. The other `Get()` calls Oxide keeps that
      return their own receiver, such as `serverEntities.entityList.Get()`, are dropped too. A
      method with an `EncryptedValue<T>` parameter, next to the same method for `T`, is commented
      out line by line: otherwise the two would become identical methods;
    - `x.IsSteamId()` becomes `FerriteSteamId.IsSteamId(x)`: the same check, rebuilt at the end
      of the plugin. Earlier builds of Carbon still have an `IsSteamId` for
      `EncryptedValue<ulong>`, which the game no longer has, and because of it every call to
      `IsSteamId()` fails (`CS7069`);
    - a field marked `[OnlinePlayers]`, which Oxide fills with the online players and which
      earlier builds of Carbon do not know: the script rebuilds the attribute and adds, for
      Carbon only, the hooks that fill the field as Oxide does (see [Carbon](#carbon)).
12. Writes the file and lists the remaining errors, for Oxide and for Carbon, which need a look
    by hand.

The converted file keeps **the original's lines at their original numbers**:

- line numbers in server errors match the source;
- each fix stays on the line it fixes;
- what the script adds as whole lines goes after the last line of the original, formatted,
  below a comment that marks where the original ends: the rebuilt types (multipart forms,
  `DownloadHandlerScript`, `NavMeshObstacle`, `System.Drawing`, `FerriteMaxLinearVelocity`,
  `FerriteLinearDrive`, `OnlinePlayersAttribute`, `FerriteSteamId`), for Carbon the hooks that
  fill the `[OnlinePlayers]` fields, and the `// Reference: JetBrains.Annotations` line when the
  header has no blank line for it;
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

# Plugins for a server that runs on Windows (the Windows SDKs are downloaded on first use)
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -ServerPlatform Windows

# Only the fixes of this script, without Ferrite's official fixer
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs -NoModFix

# Only for Oxide: no check on Carbon, and no Carbon SDK to download
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -SkipCarbon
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

# Only for Oxide: no check on Carbon, and no Carbon SDK to download
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -SkipCarbon
```

### Reading the summary

At the end the script prints a table, one row per plugin, and then two times, as hh:mm:ss:

```
Plugin           Fixes ModFix                              Approximate Errors Carbon errors
------           ----- ------                              ----------- ------ -------------
MyPlugin.cs          0                                               0      0             0
MyOtherPlugin.cs     7 FER2002 x2, FER2003 x2, FER2004 x11           3      0             0
MyThirdPlugin.cs    12                                               0      2             2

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
- **Oxide or Carbon**, the plugin framework running on the server: **changes plugins at every
  load.**
  - It calls Ferrite's ModFix, which makes the same fixes on Oxide and on Carbon: it turns
    Unity's names into Ferrite's, but does not fix everything. Carbon also translates Oxide's
    names into its own.
  - It works in memory, on the code it compiles: the `.cs` file on disk stays as it is.
- **This script**, `Convert-PluginToFerrite`, run on your PC: **changes plugins once**,
  before they go to the server.
  - It calls the same ModFix of Ferrite, as Oxide and Carbon do.
  - It adds fixes of its own that neither Ferrite nor Oxide nor Carbon make.
  - It writes the converted file.

So the summary counts the script's work only, in two columns:

- *ModFix*: what Ferrite's fixer changed when the script called it;
- *Fixes*: the script's own changes.

What Oxide or Carbon does on the server comes on top, at load time, and in a converted plugin
finds little or nothing left to change.

The columns:

- **Plugin:** the converted file.
- **Fixes:** changes made by the script itself:
  - Harmony patches and reflection lookups;
  - `// Reference:` lines;
  - the compile errors it recognises;
  - the types rebuilt at the end of the file (the block and its `using static` count one each);
  - the qualified `UnityEngine.*` names Ferrite's fixer left;
  - the `using Ferrite.X;` added next to a `using UnityEngine.X;` that lacks it;
  - the rewrites for Carbon (step 11), the `[OnlinePlayers]` hooks included.

  These fixes exist only in the converted file. If the original, unconverted plugin is put on
  the server, neither Oxide nor Carbon makes any of them: that is why such a plugin often fails
  to compile there.
- **ModFix:** changes made by Ferrite's fixer when the script called it, grouped by
  rule. `FER2004 x11` means that rule was applied 11 times. Empty when there was nothing to
  change, with `-NoModFix`, or when the fixer gave up on the file (the detail says so). If its
  changes would move lines, they are discarded and the detail says
  `ModFix changes discarded: they would move line numbers`, while the column still lists its
  rules.
- **Approximate:** how many of the *Fixes* compile but do not behave exactly as on Unity (see
  *Limitations*). Check them in game.
- **Errors:** compile errors left after the conversion, on Oxide. Above 0, the plugin does not
  compile yet and needs a look by hand, and the script ends with exit code 1.
- **Carbon errors:** compile errors of the same file on Carbon, those Oxide has too included.
  Above 0, the script ends with exit code 1. `-` when the check on Carbon did not run
  (`-SkipCarbon`, or no Carbon SDK).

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
  errors, the same on Oxide and on Carbon: it does not compile yet. A frequent cause is a plugin
  declared with `// Requires:` that the script did not find: pass it with `-With`.

Above the table, a block starting with `=== MyPlugin.cs` gives the detail of each plugin:

- `Requires MyLibrary -> D:\Plugins\MyLibrary.cs (fixed for verification, errors of its own: N)`:
  the required plugins used for the check, also those they require in turn
  (`Requires MyBase (through MyLibrary) -> ...`); a required plugin that is not found shows, in
  yellow, `Requires MyLibrary not found (use -With): errors on its types are expected.`;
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
- `Remaining errors (N):`, the errors on Oxide, with line, column, code and message of each;
- `Errors on Carbon only (N):`, the errors Carbon has and Oxide has not, the same way;
- last, the outcome: `Compiles on Ferrite (Oxide, Carbon).` in green when both compile it
  (`Compiles on Ferrite (Oxide).` without the Carbon check), or
  `Compiles on Ferrite with Oxide, not with Carbon.` (or the reverse) in yellow when only one
  does; no outcome line when neither does.

ModFix looks at the original plugin, before the script's own fixes, so some of what it reports
is already settled in the converted file. The script checks each report there, on its line, and
sorts the reports into groups:

```
=== MyPlugin.cs
    ModFix Ferrite reports: 3, 1 to review
      to review: 1, check these by hand
        ModFix warns this code may not work, or may work differently, on Ferrite.
        FER2028, line 930
          ModFix said: An exception thrown in this async void method ends the server process on .NET;
          Mono only logged it. Catch exceptions inside it: wrap its body, or each iteration of its
          loop, in try/catch and log.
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
    differently, on Ferrite. Read the message and check the code by hand.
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

- The downloaded SDK holds Rust, Oxide and Carbon only, no third-party extensions.
- A plugin that uses an extension's types does not compile without it.
- So `-ExtensionDir` passes the extensions that really run on the server, normally the converted
  ones in `porting/ferrite-dll`.

With `-FerriteRoot` pointing at a real Oxide server:

- the extensions in Oxide's folder (the one of `Oxide.Core.dll`) and in
  `.aio-ferrite/extensions` are passed too, and those in `-ExtensionDir` replace the ones with
  the same name. Those in `oxide/extensions` are not read: name that folder with `-ExtensionDir`;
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

Then, on the server, the converted files are the same for Oxide and for Carbon; only the folders
differ:

| | Oxide | Carbon |
|---|---|---|
| extensions (`porting/ferrite-dll`) | the Oxide folder, next to `Oxide.Core.dll`, or `.aio-ferrite/extensions` on the AIO Pterodactyl egg | `carbon/extensions` |
| plugins (`porting/ferrite-plugins`) | `oxide/plugins` | `carbon/plugins` |

Both Oxide and Carbon load extensions only when the server starts: restart it after copying
them.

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

On the Linux machine of a Ferrite server, with Oxide or with Carbon, the scripts can work on the
server's own folders:

- with **Oxide**, `-FerriteRoot` checks everything against the server itself, without
  downloading the Oxide SDK, and the plugins compile against the extensions the server really has
  (the Unity SDK for the extensions and the Carbon SDK for the plugins are still downloaded,
  unless you give `-UnityManaged` and `-SkipCarbon`);
- with **Carbon**, the checks use the downloaded SDKs (Oxide and Unity for the extensions, Oxide
  and Carbon for the plugins), and `-ExtensionDir` names the server's extensions;
- `-OutputPath` writes the converted files where Oxide or Carbon loads them.

Keep the Unity originals in a folder of their own, outside the server: the converted files take
their place.

```bash
# 1. Extensions, written next to Oxide.Core.dll
./Convert-ExtensionToFerrite.sh -Path /home/rust/unity/extensions -FerriteRoot /home/rust/server -OutputPath /home/rust/server/oxide/.oxide

# 2. Plugins, checked against the server and the extensions just written, into Oxide's plugins folder
./Convert-PluginToFerrite.sh -Path /home/rust/unity/plugins -With /home/rust/unity/plugins/libraries -FerriteRoot /home/rust/server -OutputPath /home/rust/server/oxide/plugins
```

Oxide loads extensions only when the server starts: restart it after step 1.

On a server with **Carbon**:

```bash
# 1. Extensions, into Carbon's extensions folder
./Convert-ExtensionToFerrite.sh -Path /home/rust/unity/extensions -OutputPath /home/rust/server/carbon/extensions

# 2. Plugins, checked against the extensions just written, into Carbon's plugins folder
./Convert-PluginToFerrite.sh -Path /home/rust/unity/plugins -With /home/rust/unity/plugins/libraries -ExtensionDir /home/rust/server/carbon/extensions -OutputPath /home/rust/server/carbon/plugins
```

Carbon too loads extensions only when the server starts: restart it after step 1.

## Common errors on the server

The errors seen most often in the log of Oxide or Carbon, their cause and what to do. In most
cases the file on the server is still the original, unconverted one: the fix is to convert it
and upload the result.

| Error in the log | Where | Cause | What to do |
|---|---|---|---|
| `The type or namespace name 'UnityEngine' could not be found`, `'Vector3' is an ambiguous reference between 'Ferrite.Vector3' and 'UnityEngine.Vector3'` | Oxide, Carbon | plugin not converted, or Unity DLLs copied to the server | convert the plugin; remove the Unity DLLs from the server |
| `There is no argument given that corresponds to the required parameter 'nonReadable' of 'UnityWebRequestTexture.GetTexture(string, bool)'` | Oxide, Carbon | on Ferrite, `GetTexture` always takes two arguments | convert the plugin |
| `No overload for method 'FindObjectsOfType' takes 1 arguments` | Oxide, Carbon | Ferrite has no version that takes `typeof(T)` | convert the plugin |
| `There is no argument given that corresponds to the required parameter 'alphaMin' of 'Random.ColorHSV(...)'` | Oxide, Carbon | on Ferrite, `ColorHSV` takes all 8 arguments | convert the plugin |
| `'Vector3' does not contain a definition for 'fwd'`, `'Matrix4x4' does not contain a definition for 'LookAt'` | Oxide, Carbon | Unity names that Ferrite does not have | convert the plugin |
| `The call is ambiguous between the following methods or properties: 'string.Join(...)'` | Oxide, Carbon | on .NET 11, `string.Join` has more versions | convert the plugin |
| `The type name 'Graphics' could not be found in the namespace 'System.Drawing'. This type has been forwarded to assembly 'System.Drawing.Common'` | Oxide, earlier builds of Carbon | .NET 11 on Linux has no `System.Drawing.Common` | convert the plugin: the script rebuilds the part plugins use |
| `'Bitmap' is an ambiguous reference between 'FerriteShimsMyPlugin.Bitmap' and 'System.Drawing.Bitmap'` | Carbon | plugin converted with v1.2.4 or earlier: Carbon now gives plugins `System.Drawing.Common` too | convert the plugin again |
| `The type initializer for 'Windows.Win32.PInvokeGdiPlus' threw an exception` | Carbon | plugin not converted: on Linux the `System.Drawing.Common` Carbon gives plugins compiles, but does not work | convert the plugin |
| `The type or namespace name 'MultipartFormDataSection' could not be found`, `'WWWForm' does not contain a definition for 'AddBinaryData'` | Oxide, Carbon | Ferrite does not have Unity's multipart forms | convert the plugin |
| `The type or namespace name 'DownloadHandlerScript' could not be found` | Oxide, Carbon | Ferrite does not have `DownloadHandlerScript` | convert the plugin: the script rebuilds it, with its members `protected` as on Unity |
| `The type or namespace name 'NavMeshObstacle' could not be found` | Oxide, Carbon | Ferrite does not have `NavMeshObstacle` | convert the plugin (it is an approximation, see [Limitations](#limitations)) |
| `'Rigidbody' does not contain a definition for 'maxLinearVelocity'`, `Property or indexer 'Rigidbody.automaticInertiaTensor' cannot be assigned to -- it is read only` | Oxide, Carbon | Unity properties that are missing or read-only on Ferrite | convert the plugin |
| `'ConfigurableJoint' does not contain a definition for 'xDrive'` | Oxide, Carbon | Ferrite does not expose the joint's linear drives | convert the plugin |
| `'PhysicsScene' does not contain a definition for 'Raycast'` | Oxide, Carbon | on Ferrite, the queries of `PhysicsScene` are in `Physics` | convert the plugin |
| `Null method for ...` (Harmony) | Oxide, Carbon | the plugin looks up through reflection a member that is no longer public on Ferrite | convert the plugin: the script adds `BindingFlags.NonPublic` where needed |
| `Unrelated classes cannot describe the same non-null object: ... parameter __instance bound to __instance ...` | Oxide, Carbon | a Harmony patch has an `__instance` of a class unrelated to the patched one, such as `ScientistNPC __instance` in a patch of `TunnelDweller`; Harmony 2 on Unity accepted it, Harmony 3 on Ferrite refuses the patch | convert the plugin: the script puts the patched class (`TunnelDweller __instance`) |
| `Failed to automatically Harmony patch '...' (MissingMethodException: Method not found: '?')`, `Patching exception in method virtual System.Threading.Tasks.ValueTask ...` | Oxide, Carbon | the plugin patches with Harmony a game method that returns `ValueTask` on Ferrite, such as `CompanionServer.Handlers.MapMarkers.Execute`: Harmony stops while it prepares the patch, before the plugin's code | nothing to convert (see [Limitations](#limitations)): the plugin loads without that patch |
| `ModFix couldn't check this file, which is compiled as it is` | Oxide and Carbon | Ferrite's fixer gave up on the file, which is compiled without fixes | convert the plugin: the script fixes it anyway |
| `Argument 2: cannot convert from 'out string' to 'out System.Collections.Generic.HashSet<string>'` | Oxide | on Ferrite, Oxide's `PluginErrors` has `HashSet<string>` as its value type | convert the plugin: the script writes `out var` |
| `Argument 1: cannot convert from 'string' to 'System.Type'` | Oxide, Carbon | on Ferrite, `GetComponent` and `ScriptableObject.CreateInstance` do not take the type's name as a string | convert the plugin |
| `Argument 2: cannot convert from 'System.Collections.Generic.Dictionary<string, string>' to 'Ferrite.WWWForm'` | Oxide, Carbon | Ferrite has no `UnityWebRequest.Post` taking a dictionary of fields | convert the plugin: the script builds a `WWWForm` with the same fields |
| `No overload for method 'Store' takes 3 arguments` | Oxide, Carbon | on Ferrite, `FileStorage.server.Store` has other parameters | convert the plugin: the script uses `StoreByCrc`, where it exists |
| `'Workbench' does not contain a definition for 'ExperimentComplete'` | Oxide, Carbon | a feature the game removed | nothing to convert (see [Limitations](#limitations)) |
| `'MyPlugin.MySpawnGroup.Spawn(int)': cannot change access modifiers when overriding 'public' inherited member 'SpawnGroup.Spawn(int)'` | Oxide, Carbon | the server makes the game's protected members public, and the plugin's `protected` override no longer matches | convert the plugin: the script makes the override `public` |
| `There is no argument given that corresponds to the required parameter 'comparison' of '...AddGroups(...)'` | Oxide, Carbon | the plugin skips a parameter of an extension by naming a later argument, and the converted extension moved that parameter's default value to an overload | convert the plugin with the converted extension in `-ExtensionDir`: the script adds the argument with the same value |
| `cannot change access modifiers when overriding 'protected' inherited member 'DownloadHandlerScript.ReceiveData(...)'`, `'ConfigurableJoint' does not contain a definition for '_px'` | Carbon | plugin converted with an earlier version of the scripts, which wrote code valid on Oxide only | convert the plugin again |
| `The type or namespace name 'JetBrains' could not be found` | Carbon | the plugin uses `[UsedImplicitly]`, `[CanBeNull]`, ... and earlier builds of Carbon do not pass it JetBrains.Annotations | update Carbon, or convert the plugin: the script adds `// Reference: JetBrains.Annotations` |
| `The type or namespace name 'OnlinePlayersAttribute' could not be found` | Carbon | the plugin uses `[OnlinePlayers]`, which earlier builds of Carbon do not have | update Carbon, or convert the plugin (see [Carbon](#carbon)) |
| `'OxideMod' does not contain a definition for 'PluginLoaded'`, `'Library' does not contain a definition for 'GetFunction'`, `No overload for 'AddUserGroup' matches delegate` | Carbon | Oxide APIs that Carbon lacks, or has with another signature | convert the plugin |
| `There is no argument given that corresponds to the required parameter 'index' of 'BurstUtil.Get<T>(in NativeArray<T>, int)'`, `The type or namespace name 'EncryptedValue<>' could not be found` | Carbon | Ferrite no longer has `EncryptedValue`: `userID` is a plain `ulong`. Oxide still compiles these plugins, earlier builds of Carbon do not | update Carbon, or convert the plugin |
| `'CSharpPluginLoader' does not contain a definition for '...'`, `The type or namespace name 'FSWatcher' could not be found`, `'RustPlugin' does not contain a definition for 'Watcher'`, `The name 'LoadedPlugins' does not exist in the current context` | Carbon | the plugin does not use the plugin API, but extends Oxide's own loader: it is written for Oxide's internals | nothing to convert: on Carbon, an equivalent plugin written for Carbon is needed |
| ``... was not loaded because it uses what this server does not have: EncryptedValue`1 in Assembly-CSharp; BasePlayer.userID ...``, `BasePlayer.get_eyes()`, `BaseNetworkable.get_prefabID()` | Oxide, Carbon | an extension compiled before Ferrite dropped `EncryptedValue` and turned some properties into fields | convert the extension |
| `Reference to type 'EncryptedValue<>' claims it is defined in 'Assembly-CSharp', but it could not be found` | Carbon | an assembly built for an earlier build of Ferrite still cites `EncryptedValue`: an earlier build of Carbon, or an extension not converted | update Carbon; if it stays, convert the extension |
| `Enclosing type(s) not found` | Oxide, Carbon | an obfuscated extension has types nested in `<Module>`, which .NET 11 refuses | convert the extension |
| `attempting to implement an inaccessible interface`, `MethodAccessException` | Oxide, Carbon | an extension uses non-public game members, and .NET 11 checks access | convert the extension |
| `Derived method '...' in type '...' cannot reduce access` | Carbon | an extension overrides a protected game member, which Carbon makes public | convert the extension |
| `Failed to resolve System.StringComparison` | Carbon | an extension has a parameter whose default value is a .NET enum | convert the extension |
| `Method not found: 'Void Carbon.Plugins.Plugin.AddCovalenceCommand(...)'` | Carbon | an extension registers commands with a method Carbon has in `RustPlugin`, not in `Plugin` | convert the extension |
| `Could not load file or assembly 'Oxide.References'` | Carbon | Carbon's conversion leaves on `Oxide.References` the named enum arguments of an extension's JSON attributes | the scripts cannot fix it: [Oxide.Ext.FerritePort](https://github.com/scalbox/Oxide.Ext.FerritePort) fixes it on the server (see [Limitations](#limitations)) |
| ``Could not load type 'Oxide.Core.Event`2'`` | Carbon | Carbon's conversion leaves in Oxide's namespace the nested types of an extension | convert the extension, again if it was converted with v1.2.4 or earlier; if it stays, Oxide.Ext.FerritePort fixes it |
| `Method not found: 'Void Oxide.Core.Plugins.CSPlugin.HandleAddedToManager(PluginManager)'`, `it has no ICarbonExtension entry point` | Carbon | an extension names, in an explicit override, a method Carbon has only in `RustPlugin`: it does not load, and the plugins that use it do not compile | convert the extension, again if it was converted with v1.2.4 or earlier |
| `Field not found: 'Oxide.Plugins.RustPlugin.lang'` | Carbon | Carbon's conversion leaves on the class that inherits them the fields an extension uses | as above: Oxide.Ext.FerritePort fixes it |
| `Object reference not set to an instance of an object`, in a library of an extension the plugin calls | Carbon | Carbon drops the libraries the extension registers with `RegisterLibrary`, and gives the plugin an empty one | convert the extension, again if it was converted with v1.2.4 or earlier |
| `Failed to call hook 'OnServerSave' ... Object reference not set to an instance of an object` | Oxide, Carbon | usually not the save itself: the plugin did not load its configuration or data at startup | look higher in the log for the loading error of that plugin or of its extension |
| `The type or namespace name 'MyLibrary' could not be found`, `The name 'MyExtensionHooks' does not exist in the current context` | Oxide, Carbon | the plugin uses an extension or a plugin (`// Requires: MyLibrary`) that is not on the server, or was not converted | copy the converted extension or the required plugin to the server |
| `Couldn't find required plugin 'MyLibrary' for 'MyPlugin', retrying..` | Carbon | load order: the required plugin is not ready yet | nothing, if `MyPlugin` loads afterwards; otherwise fix `MyLibrary` first |
| `Assembly referenced by MyPlugin plugin does not exist: Unity.Mathematics.dll` | Oxide | a `// Reference: Unity.X` line for a DLL Ferrite does not have | convert the plugin: the script points the line to the Ferrite DLL |
| `Ignored '// Reference: UnityEngine.UnityWebRequestModule' in plugin 'MyPlugin', no such assembly` | Oxide | a `// Reference: UnityEngine.*` line: on Ferrite those types are in `Ferrite.Engine`, which Oxide already gives every plugin | nothing: it is only a warning, the plugin compiles |

The `warning FER20xx` warnings of Ferrite's fixer, such as `'WWWForm' isn't on Ferrite's
server`, do not block the plugin: the script checks them one by one against the converted file
and says which are already taken care of (see [Reading the summary](#reading-the-summary)).

**Line numbers on Carbon.** Carbon numbers the source after translating it, and the translator
adds `using ... = global::Carbon...;` lines at the top. That is why the line numbers in Carbon's
log may not match the file: look for the name of the method the error names. In Oxide's log they
do match, because the script keeps the original lines at their numbers.

**Extensions.** Both Oxide and Carbon load extensions only at startup: after copying a converted
one, restart the server before reading the log again.

## Parameters

The parameters are the same for the `.ps1` and the `.sh` launcher of each script.

- Their names ignore case, and their first letters are enough when no other parameter starts
  the same way: `-outputpath` is `-OutputPath`, `-h` is `-Help` (on Linux, write `-ToolsDir`
  in full).
- On Linux, the `.sh` launchers also take the GNU style: `--output-path /x` or
  `--output-path=/x` for `-OutputPath /x`, `--help` for `-Help`.

| Parameter | Script | Meaning |
|---|---|---|
| `-Path` | both | files or folders to convert; several entries separated by commas |
| `-OutputPath` | both | where to write; default `porting/ferrite-dll` or `porting/ferrite-plugins` |
| `-FerriteRoot` | both | a Ferrite server with Oxide, instead of the downloaded Oxide SDK; for Carbon the plugin script always uses the Carbon SDK |
| `-SdkDir` | both | where the server SDK is downloaded; default `porting/sdk` |
| `-UpdateSdk` | both | brings the downloaded SDK up to date before converting |
| `-SkipCarbon` | plugins | does not check the result on Carbon, and does not download the Carbon SDK |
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

Carbon runs Oxide plugins and Oxide extensions, and the scripts produce **one file for both**:
there is no Carbon version and Oxide version of a plugin or an extension. The scripts run on
your PC and do not know which server the files will go to, so what they write works on Oxide
and on Carbon alike.

**Plugins.** After compiling a converted plugin the way Oxide does, the plugin script compiles it
again the way Carbon for Ferrite does on the server, from the `carbon-ferrite-linux` SDK (or
`carbon-ferrite-windows` with `-ServerPlatform Windows`):

- Ferrite's fixer runs with Carbon's defines (`CARBON`, `OXIDE_PUBLICIZED`, ...), so the code
  under `#if CARBON`, which Oxide never compiles, is checked too;
- Carbon's own translator, loaded from the SDK, turns Oxide's names into Carbon's, as on the
  server;
- the references are Carbon's: its assemblies, its libraries, its packages and modules, the
  extensions, and the server's DLLs. Only those Carbon makes public are publicised
  (`Assembly-CSharp`, `Fleck` and some `Facepunch.*` and `Rust.*` assemblies), while Oxide
  makes public the `Ferrite.*` ones too.

That last difference decides what the script writes: its fixes and the types it rebuilds use
only what is accessible on both. A plugin that compiles on one and not on the other is reported
in yellow, with `Errors on Carbon only (N):` listing the errors Carbon has and Oxide has not.

**The current build and the earlier ones.** The current build of Carbon for Ferrite is the
`edge_ferrite_build` release. The earlier ones came from the `ferrite_new_engine_build` release,
which no longer exists: only a server that was never updated still has one. Carbon now provides by
itself some things the script had to add before:

| In the plugin | Earlier builds of Carbon | Current build of Carbon |
|---|---|---|
| `IsSteamId()` | does not compile: the script replaces it with a copy of its own | works: left as it is |
| `userID.Get()`, `EncryptedValue<T>` | missing: the script removes them | present: left as they are |
| `[OnlinePlayers]` | missing: the script adds the attribute and the hooks | present, and Carbon fills the field by itself: left as it is |
| `Bitmap`, `Graphics`, ... of `System.Drawing` | missing: the script rebuilds them | present, but on Linux they compile and then fail when the plugin runs: the script rebuilds them anyway, and writes in the plugin to use its own |

Oxide already has the first three, and does not have `System.Drawing.Common`: that is why the
types of `System.Drawing` are always rebuilt.

> **Keep Carbon up to date on the server.** A plugin checked against the current build keeps
> `IsSteamId()`, `Get()` and `[OnlinePlayers]` as in the original, so it does not compile on a
> server with an earlier build of Carbon. The other way round is fine: a plugin converted for an
> earlier build works on the current one too, except those that use `System.Drawing`, which need
> converting again.

**`[OnlinePlayers]`.** On Oxide, a plugin field marked this way is filled by Oxide itself: one
entry per online player when the plugin loads, one more when a player connects, one less on the
tick after a player disconnects. Carbon's current build fills the field by itself, and the script
leaves the plugin as it is. Earlier builds have neither the attribute nor that code: for those the
script rebuilds the attribute in the plugin's container and adds, after the last line of the
original, a second part of the plugin's class with three hooks that do the same, all under
`#if CARBON`:

```csharp
#if CARBON
namespace Oxide.Plugins
{
    public partial class MyPlugin
    {
        [global::HookMethod("Init")]
        private void FerriteOnlinePlayersInit() { /* every player already online */ }

        [global::HookMethod("OnPlayerConnected")]
        private void FerriteOnlinePlayersConnected(global::BasePlayer player) { /* adds the player */ }

        [global::HookMethod("OnPlayerDisconnected")]
        private void FerriteOnlinePlayersDisconnected(global::BasePlayer player, string reason) { /* removes it on the next tick */ }
    }
}
#endif
```

Carbon makes the plugin's class partial by itself and calls the hooks of one name in alphabetical
order, so these run before the plugin's own `Init` and `OnPlayerConnected`, as on Oxide: a plugin
that reads its field there finds the player already in it. On Oxide none of this is compiled,
and Oxide's own code fills the field.

**Extensions.** Carbon converts Oxide extensions itself when it loads them. The extension script
avoids what Carbon would then refuse: an override of a protected game member that Carbon makes
public is made public too, a default value of a .NET enum moves to an overload, the calls of
`AddCovalenceCommand` and `AddUniversalCommand` move to `CSPlugin`, where Carbon finds them, the
override entries and the event types Carbon cannot find are no longer named, and the libraries it
registers reach the plugins (see [Converting extensions](#converting-extensions)).

The project is 100% compatible with Oxide and with Carbon, supported alike: every plugin is
checked on both; extensions are checked on Oxide and on .NET 11, and converted so as to avoid what
Carbon refuses when it loads them. `-SkipCarbon` leaves out the check on Carbon, and the download
of its SDK, for those who only use Oxide.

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
  - `library.GetFunction("Name")` becomes `library.GetType().GetMethod("Name")`: Oxide looks
    the name up among the functions registered with `[LibraryFunction]`, which may be named
    differently from their method.
- **Linear drives of `ConfigurableJoint`.** Ferrite's `ConfigurableJoint` does not expose
  `xDrive`, `yDrive` and `zDrive`, but its PhysX joint has them. A small component added to the
  joint, `FerriteLinearDrive`, applies them with the same PhysX call Ferrite uses for the angular
  drives, so they behave as on Unity.
  - *Internal field:* the PhysX joint is an internal field of Ferrite (`Joint._px`), read by
    reflection, so the plugin compiles the same on Oxide and on Carbon. If a Ferrite update
    renames it, the first drive the plugin sets fails with `MissingFieldException`; it never
    fails silently. Converting the plugin again picks up the change once the script supports it.
  - *Rebuilt joints:* Ferrite now and then rebuilds the native joint without the linear drives,
    for example when the connected body changes. While a drive pushes, the component notices it
    at the next physics step and applies the drives again.
  - *No push, no work:* a drive with no spring and no damper pushes nothing, as on Unity, and
    adds no component. Setting the drive the joint already has changes nothing.
  - *Cost:* one comparison per physics step for each joint with a drive that pushes, and a call
    to the physics engine only when a drive changes or the joint is rebuilt.
- **Extensions with JSON attributes, and other cases, on Carbon.** When it loads an Oxide
  extension, Carbon converts it with a converter of its own, which leaves some references to Oxide
  that do not resolve on Ferrite:
  - the named arguments of an enum type in attributes, such as
    `[JsonProperty(NullValueHandling = ...)]`, which stay on `Oxide.References`: the extension does
    not load its configuration (`Could not load file or assembly 'Oxide.References'`);
  - the nested types that keep Oxide's namespace
    (``Could not load type 'Oxide.Core.Event`2'``), except for adding a handler to an event, which
    the extension script fixes;
  - the fields used through the class that inherits them
    (`Field not found: 'Oxide.Plugins.RustPlugin.lang'`).

  These scripts cannot fix them: they work before Carbon's conversion, and the file they write
  must work on Oxide too. [Oxide.Ext.FerritePort](https://github.com/scalbox/Oxide.Ext.FerritePort)
  fixes them on the server, after Carbon's conversion. With the script alone, these cases stay on
  Carbon.
- **Harmony patches on the game's async methods.** On Ferrite some game methods return
  `ValueTask`, such as `CompanionServer.Handlers.MapMarkers.Execute`, and Harmony cannot patch
  that method (`Method not found: '?'`), before it even reaches the plugin's code. The scripts
  cannot fix it: the plugin's code is right, it is the patch that cannot be applied. It takes an
  update of the plugin that gets the same result without that patch, or an update of Harmony in
  Oxide and Carbon.
- **Features gone from the game.** If the game no longer has a feature, there is nothing to
  convert: for example a plugin that changes workbench experimenting, which the game removed.
- **Supported systems.** The scripts run on Windows x64 and on x86_64 Linux with glibc. macOS,
  ARM processors and musl-based distributions such as Alpine are not supported. The server the
  converted files run on can be Linux or Windows, whichever system converts them.

## Releases

Every version gets its own git tag, `vMAJOR.MINOR.PATCH`. Each tag pushed to GitHub starts the
`Release` workflow, which:

- packs the launchers, the `common`, `win`, `linux` and `docs` folders, the READMEs and
  `LICENSE` into `rust-ferrite-port-<tag>.zip`, one zip for both systems;
- attaches it to a GitHub release for that tag, titled `Rust Ferrite Port <tag>`;
- writes the release description: first what is new in that version, from
  `.github/changelog/<tag>.md` (also the message of the annotated tag), then
  `.github/release-notes.md`, the part that is the same for every version.

A tag deleted and pushed again rebuilds its release from scratch.

## Support and contributing

### A plugin or an extension does not work or does not compile

1. Open an [issue](https://github.com/scalbox/rust-ferrite-port/issues) on this repository.
2. Attach the command you ran, the output of the script, the server's error and the version of
   the scripts: the details are in
   [Plugins or extensions that do not work](#plugins-or-extensions-that-do-not-work).
3. Instead of the plugin or extension, give its name, its version and the link to the page you
   downloaded it from.

**Never upload the plugin or extension in an issue, nor its converted files**, above all if it is a
paid one: an issue is public, and the file belongs to its author.

If the original is needed for the tests, we ask you for it privately:

- if you opened an issue, we contact you there to have it sent privately;
- if you wrote to us on Discord, with a private message on Discord.

> **The file is used for the tests only, and then deleted.**

### Questions and private contact

For questions, open an [issue](https://github.com/scalbox/rust-ferrite-port/issues) on this
repository, or message me privately on Discord, **Scalbox**: <https://scalbox.com/discord>.

### Contributing

> **Volunteers wanted for testing and development.**

How you can help:

- **Testing:** try converted plugins and extensions on your Ferrite server, with Oxide or Carbon,
  and report what does not work (see
  [A plugin or an extension does not work or does not compile](#a-plugin-or-an-extension-does-not-work-or-does-not-compile));
- **Development:** fixes and new features, in PowerShell and C#.

To offer your help, open an issue or message me on Discord, **Scalbox**:
<https://scalbox.com/discord>.

## Third-party code

Converted plugins and extensions are modified copies of someone else's product:

- use them on your own server only;
- do not redistribute them;
- convert them again whenever the original is updated.

## License

[MIT](LICENSE).

## Credits

Developed with the help of [Claude Code](https://claude.com/claude-code).
