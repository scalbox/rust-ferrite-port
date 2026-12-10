Ports Oxide and Carbon plugins (`.cs`) and extensions (`Oxide.Ext.*.dll`) built for Unity-based
Rust to Ferrite, the .NET 11 engine of the Rust dedicated server.

## What is in the zip

- `Convert-PluginToFerrite.ps1`: fixes plugin sources for Ferrite, compiles them against Ferrite
  and Oxide the way the server does, and keeps the original line numbers.
- `Convert-ExtensionToFerrite.ps1`: retargets compiled extensions to Ferrite's types, checks
  every reference and test-loads them on .NET 11.
- `lib/`: helpers the two scripts load. Keep the folder next to them.
- `README.md`: full documentation, with examples.
- `README.it.md`: the same documentation in Italian.

## Getting started

Extract the zip and unblock the files once:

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

The converted files are written to `porting\ferrite-dll` and `porting\ferrite-plugins`.

The first run downloads what is missing into the `porting` folder: portable PowerShell 7 on
.NET 11, the .NET 11 runtime, DepotDownloader and the server DLLs (Rust from Steam, Oxide for
Ferrite). Nothing is installed system-wide.

**Requirements:** Windows 10 or 11 x64, an internet connection on first use, about 500 MB of
free disk space.

**Status:** working on Oxide for Ferrite. On Carbon for Ferrite, testing and development are
being finished.

## Support and contributing

- **Problems or questions:** open an [issue](https://github.com/scalbox/rust-ferrite-port/issues).
- **Private contact:** message **Scalbox** on Discord: <https://scalbox.com/discord>.
- **Contributing:** volunteers for testing and development are welcome, get in touch.
