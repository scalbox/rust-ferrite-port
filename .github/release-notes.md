Ports Oxide and Carbon plugins (`.cs`) and extensions (`Oxide.Ext.*.dll`) built for Unity-based
Rust to Ferrite, the .NET 11 engine of the Rust dedicated server.

Related projects, 100% compatible with Oxide and with Carbon for Ferrite:

- [Rust All-in-One Pterodactyl Egg](https://github.com/scalbox/rust-all-in-one-ferrite-pterodactyl-egg):
  a Pterodactyl egg for classic Rust and Ferrite, with Vanilla, Oxide and Carbon, that installs
  and updates the server, the framework and the extensions by itself.
- [Oxide.Ext.FerritePort](https://github.com/scalbox/Oxide.Ext.FerritePort): applies the fixes of
  these scripts right on the server, to the original files, while it loads them.

## What is in the zip

One zip for Windows and Linux:

- `Convert-PluginToFerrite.ps1` and `.sh`: fix plugin sources for Ferrite, compile them against
  Ferrite, Oxide and Carbon the way the server does, and keep the original line numbers.
- `Convert-ExtensionToFerrite.ps1` and `.sh`: retarget compiled extensions to Ferrite's types,
  check every reference and test-load them on .NET 11.
- `common/`, `win/`, `linux/`: what the launchers run. Keep the folders next to them.
- `README.md`: full documentation, with examples.
- `README.it.md`: the same documentation in Italian.
- `LICENSE`: the MIT license.
- `docs/`: the images the READMEs show: a square of each color the output uses, next to its
  meaning in the color legend.

## Getting started

Extract the zip. On Windows, unblock the files once:

```powershell
Get-ChildItem -Recurse | Unblock-File
```

`-Path` takes a single file, a folder, or several of either separated by commas.

Convert a single extension or a single plugin:

```powershell
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions\Oxide.Ext.MyExtension.dll
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins\MyPlugin.cs
```

Convert whole folders, extensions first, then the plugins checked against them:

```powershell
pwsh -NoProfile -File .\Convert-ExtensionToFerrite.ps1 -Path D:\Extensions
pwsh -NoProfile -File .\Convert-PluginToFerrite.ps1 -Path D:\Plugins -ExtensionDir porting\ferrite-dll
```

On Linux, the same with the `.sh` launchers:

```bash
./Convert-ExtensionToFerrite.sh -Path /home/rust/extensions
./Convert-PluginToFerrite.sh -Path /home/rust/plugins -ExtensionDir porting/ferrite-dll
```

The converted files are written to `porting/ferrite-dll` and `porting/ferrite-plugins`.

The first run downloads what is missing into the `porting` folder: portable PowerShell 7 on
.NET 11, the .NET 11 runtime, DepotDownloader and the server DLLs (Rust from Steam, Oxide and
Carbon for Ferrite). Nothing is installed system-wide, except on Linux the system libraries
PowerShell and .NET need, when some are missing: the `.sh` launchers install them with the
distribution's package manager.

**Requirements:** Windows 10 or 11 x64, or x86_64 Linux with glibc (Debian, Ubuntu, Fedora,
RHEL, Rocky, Alma, openSUSE, Arch); an internet connection on first use; about 600 MB of free
disk space. On Linux, root or `sudo` the first time, if system libraries are missing.

**Status:** 100% compatible with Oxide and with Carbon for Ferrite.

## Support and contributing

- **Problems or questions:** open an [issue](https://github.com/scalbox/rust-ferrite-port/issues).
- **Private contact:** message **Scalbox** on Discord: <https://scalbox.com/discord>.
- **Contributing:** volunteers for testing and development are welcome, get in touch.
