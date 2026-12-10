# CLAUDE.md

Guidance for Claude Code when working in this repository.

## Language

- Talk to the user in **Italian**, with proper accented characters (`è`, `più`, `perché`).
- Everything in the repository is in **English**: code comments, comment-based help, runtime
  messages, README, workflow files, commit messages. The one exception is `README.it.md`, the
  Italian translation of `README.md`, written with proper accented characters.

## What this project is

PowerShell scripts that port Oxide plugins (`.cs`) and extensions (`Oxide.Ext.*.dll`) written
for Unity-based Rust to Ferrite, the .NET 11 engine of the Rust dedicated server. `README.md`
is the user documentation, `README.it.md` its Italian translation; each script documents itself
(`-Help`).

| File | Role |
|---|---|
| `Convert-PluginToFerrite.ps1` | plugin converter (Roslyn engine in a C# here-string) |
| `Convert-ExtensionToFerrite.ps1` | extension converter (Mono.Cecil engine in a C# here-string) |
| `lib/FerriteToolchain.ps1` | finds or downloads pwsh on .NET 11, the .NET 11 runtime, DepotDownloader; relaunches the converter under the right pwsh. Must stay runnable on Windows PowerShell 5.1 |
| `lib/FerriteSdk.ps1` | downloads the server assemblies into `porting/sdk`: Rust `new-engine` and `public` DLLs from Steam (DepotDownloader, file list), Oxide for Ferrite (`ferrite` branch) and Oxide for Unity (`release` branch) from `downloads.oxidemod.com`. The Unity SDK needs Oxide: without it the extension converter cannot resolve Oxide-for-Unity types such as `HashSetConverter` |
| `lib/FerriteModFixHost.ps1` | loads Ferrite's `Ferrite.Mods.Fix.dll` in an isolated load context, away from pwsh's own Roslyn |
| `.github/workflows/release.yml` | on every pushed tag, zips the scripts, `lib`, `README.md` and `README.it.md` into a GitHub release, deleting any earlier release of the same tag first |
| `.github/release-notes.md` | the part of the GitHub release description that is the same for every version |
| `.github/changelog/vX.Y.Z.md` | what is new in one version: the annotated tag message, and the top of that release's description |

`porting/` is the work folder (outputs, SDK, tools) and is git-ignored. Carbon is not
downloaded yet. The README and the release notes say Oxide is working and that Carbon testing and
development are being finished; keep the two, and any announcement, saying the same thing.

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
  The user creates the tag with `git tag -a vX.Y.Z -F .github/changelog/vX.Y.Z.md` and pushes
  it; the release workflow publishes the changelog of the tag followed by release-notes.md.
- The converters must keep parsing on Windows PowerShell 5.1 up to the relaunch: no `??`,
  ternaries or `&&`. Defaults that use `$PSScriptRoot` are computed after the `param` block,
  because 5.1 leaves it empty in parameter defaults.
- In comment-based help, no line may start with a dot followed by a letter: Get-Help would
  drop the whole help. The `.\` that opens each example is safe.
- Keep files plain ASCII where possible (not `README.it.md`, which needs Italian accents).
- Examples and documentation use fictitious names only (`MyPlugin.cs`,
  `Oxide.Ext.MyExtension.dll`, `D:\Plugins`), never real plugins or extensions.
- A converted plugin must keep the original's lines at their original numbers. Fixes stay on
  the line they fix; whole lines may only be appended after the last line of the original,
  below the `AppendedMarker` comment (today only the shim container `FerriteShims<Plugin>`).
- Every shim (rebuilt type) goes in that container, written in the style of the user's own
  plugins: Allman braces on their own lines, 4-space indent, a blank line between members,
  one enum value per line, braces on every `if`/`for`/`foreach` body. Its types are public.
- Downloading anything for a test (SDK, tools) needs the user's OK first.
- Edit files with the Edit/Write tools, never through python, node or sed. Keep shell
  commands statically analysable: no `cd` prefix, no `$(...)` capture, no loops or heredocs.
