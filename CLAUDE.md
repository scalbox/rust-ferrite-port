# CLAUDE.md

Guidance for Claude Code when working in this repository.

## Language

- Talk to the user in **Italian**, with proper accented characters (`è`, `più`, `perché`).
- Everything in the repository is in **English**: code comments, comment-based help, runtime
  messages, README, workflow files, commit messages. The one exception is `README.it.md`, the
  Italian translation of `README.md`, written with proper accented characters.

## What this project is

PowerShell scripts that port Oxide plugins (`.cs`) and extensions (`Oxide.Ext.*.dll`) written
for Unity-based Rust to Ferrite, the .NET 11 engine of the Rust dedicated server. They run on
Windows x64 and on x86_64 glibc Linux. `README.md` is the user documentation, `README.it.md`
its Italian translation; each script documents itself (`-Help`).

| File | Role |
|---|---|
| `Convert-PluginToFerrite.ps1`, `Convert-ExtensionToFerrite.ps1` | Windows launchers: run the script of the same name in `common` with `@args`. Must stay runnable on Windows PowerShell 5.1 |
| `Convert-PluginToFerrite.sh`, `Convert-ExtensionToFerrite.sh` | Linux launchers: source `linux/bootstrap.sh`, turn GNU-style options into PowerShell parameters, show the help without preparing anything, otherwise exec pwsh on the script of the same name in `common` |
| `common/Convert-PluginToFerrite.ps1` | plugin converter: parameters, help, steps. Its engine is `common/FerritePluginFixer.cs` (Roslyn); the shim types it appends are `common/shims/*.cs`, and `common/shims/shims.json` says which names insert each one. Oxide.Ext.FerritePort embeds both from its submodule: keep the JSON's shape (Key, File, Triggers, Approximate, RequiredUsing). `CarbonCheck`, in the same file, compiles the result again as Carbon for Ferrite does (Carbon's defines, its own `OxideSourceTranslator` loaded from the SDK, only the assemblies Carbon publicizes publicized). Oxide.Ext.FerritePort also compiles this engine into its Carbon build and runs it on a Carbon server: the engine must not cite `Oxide.*` types in its code (Carbon converts such an assembly as an Oxide extension), so Oxide's publicizer is called through reflection (`OxidePublicizer`), and `CarbonCheck` takes `Carbon.Oxide` when it is loaded already |
| `common/Convert-ExtensionToFerrite.ps1` | extension converter. Its engine is `common/UnityToFerritePatcher.cs` (Mono.Cecil) |
| `common/FerriteToolchain.ps1` | finds or downloads pwsh on .NET 11, the .NET 11 runtime, DepotDownloader; relaunches the converter under the right pwsh. Takes what is platform-specific from `Get-FerritePlatform` |
| `common/FerriteSdk.ps1` | downloads the server assemblies into `porting/sdk`, one folder per `<framework>-<engine>-<platform>`: `oxide-ferrite-*` (Rust `new-engine` DLLs from Steam with DepotDownloader and a file list, plus Oxide for Ferrite, `ferrite` branch, from `downloads.oxidemod.com`), `carbon-ferrite-*` (its own copy of the same DLLs, which Oxide's package must not overwrite, plus the `carbon` folder of Carbon's `edge_ferrite_build` GitHub release), `oxide-unity-*` (Rust `public` DLLs plus Oxide for Unity, `release` branch). The Unity SDK needs Oxide: without it the extension converter cannot resolve Oxide-for-Unity types such as `HashSetConverter`. Folders with the old names (`ferrite-*`, `unity-*`) are renamed |
| `common/FerriteModFixHost.ps1` | loads Ferrite's `Ferrite.Mods.Fix.dll` in an isolated load context (`common/FerriteModFixContext.cs`), away from pwsh's own Roslyn |
| `win/FerritePlatform.ps1`, `linux/FerritePlatform.ps1` | `Get-FerritePlatform` (rid, download asset names, .NET search folders) and `Set-FerriteExecutable`; the converters dot-source the one for the running system |
| `linux/bootstrap.sh` | installs the missing system libraries with apt-get, dnf, yum, zypper or pacman, and portable pwsh 7.7+ into `porting/tools/linux-x64/pwsh` (each system keeps its tools in `porting/tools/<rid>`) |
| `docs/colors/*.svg` | the color squares of the legend in the READMEs, one per console color, with Windows Terminal's values |
| `.github/workflows/release.yml` | on every pushed tag, zips the launchers, `common`, `win`, `linux`, `docs`, `README.md`, `README.it.md` and `LICENSE` into a GitHub release, deleting any earlier release of the same tag first |
| `.github/release-notes.md` | the part of the GitHub release description that is the same for every version |
| `.github/changelog/vX.Y.Z.md` | what is new in one version: the annotated tag message, and the top of that release's description |

`porting/` is the work folder (outputs, SDK, tools) and is git-ignored. The converters write one
file for Oxide and Carbon alike: what the script writes (fixes, shims) must use only what both
make accessible (Carbon publicizes Assembly-CSharp, Facepunch.*, Rust.* and Fleck, not
Ferrite.*). The README and the release notes say that the project is 100% compatible with Oxide and with
Carbon, supported alike; keep the two, and any announcement, saying the same thing.

## Rules

- **History: one commit per change, each with its own message** describing that change. The
  first commit, `Port Oxide and Carbon plugins and extensions to Ferrite`, is published and tagged
  `v1.0.0`: never amend or force-push published commits. Commit and push only when the user asks.
- **The two READMEs must stay aligned.** `README.md`, in English, is the main one.
  `README.it.md` is identical to it, only translated into Italian: same sections, same order,
  same content, same examples. Every change made to `README.md` is made in `README.it.md` too,
  in the same commit. Code blocks stay the same, except their comments, which are translated;
  script output quoted in the text (`Compiles on Ferrite.`, column names) stays in English.
- **No `Co-Authored-By` line** (or any other AI attribution) in commit messages. The help of
  Claude Code is stated once, in the README's *Credits* section.
- **Release: a new tag per release, `vMAJOR.MINOR.PATCH`** (v1.0.1 after v1.0.0). Each version
  gets `.github/changelog/vX.Y.Z.md`: first line `Rust Ferrite Port vX.Y.Z` (the subject of the
  tag message), then `## What's new in vX.Y.Z` with the changes since the previous tag.
  `.github/release-notes.md` is the text that is the same for every version (what is in the zip,
  getting started, requirements, status, support): do not put version-specific content there.
  The user creates the tag with
  `git tag -a vX.Y.Z --cleanup=whitespace -F .github/changelog/vX.Y.Z.md` and pushes it: without
  `--cleanup=whitespace` git takes the lines that start with `#` for comments, and the tag message
  loses its headings. The release workflow publishes the changelog of the tag followed by
  release-notes.md.
- The root `.ps1` launchers, the converters in `common`, `common/FerriteToolchain.ps1` and
  `win/FerritePlatform.ps1` must keep parsing on Windows PowerShell 5.1 up to the relaunch: no
  `??`, ternaries or `&&`. Defaults that use `$PSScriptRoot` are computed after the `param`
  block, because 5.1 leaves it empty in parameter defaults. `$IsLinux` is undefined on 5.1,
  which reads as Windows.
- Code in `common` runs on both systems: build paths with `Join-Path` or
  `[System.IO.Path]::Combine`, never with `\` literals, and pass `-Force` to a recursive
  `Get-ChildItem` that must see dot-folders (Linux hides them). Everything platform-specific
  goes in `win/` or `linux/`.
- `.sh` files keep LF line endings (`.gitattributes`) and the executable bit in git
  (`git update-index --chmod=+x`). `linux/bootstrap.sh` runs under `set -euo pipefail`: no
  `grep -q` at the end of a pipe (SIGPIPE), read the input into a variable first.
- Commands that only inform (`-Help`) change nothing on the system: no package installed, no
  download. The converters answer `-Help` before resolving the toolchain; keep it that way.
- In comment-based help, no line may start with a dot followed by a letter: Get-Help would
  drop the whole help. The `.\` that opens each example is safe.
- Keep files plain ASCII where possible (not `README.it.md`, which needs Italian accents).
- Examples and documentation use fictitious names only (`MyPlugin.cs`,
  `Oxide.Ext.MyExtension.dll`, `D:\Plugins`), never real plugins or extensions.
- A converted plugin must keep the original's lines at their original numbers. Fixes stay on
  the line they fix; whole lines may only be appended after the last line of the original,
  below the `AppendedMarker` comment: the shim container `FerriteShims<Plugin>`, a
  `// Reference: JetBrains.Annotations` line when the header has no blank line for it, and,
  for `[OnlinePlayers]`, a second `partial` part of the plugin's class under `#if CARBON` with
  the hooks that fill the field (Carbon makes the plugin's class partial itself).
- Every shim (rebuilt type) goes in that container, written in the style of the user's own
  plugins: Allman braces on their own lines, 4-space indent, a blank line between members,
  one enum value per line, braces on every `if`/`for`/`foreach` body. Its types are public.
  What only Carbon needs goes under `#if CARBON`, so that Oxide compiles the file as before.
- Downloading anything for a test (SDK, tools) needs the user's OK first.
- Edit files with the Edit/Write tools, never through python, node or sed. Keep shell
  commands statically analysable: no `cd` prefix, no `$(...)` capture, no loops or heredocs.
