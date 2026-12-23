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
    // Oxide's publicizer (Oxide.Publicize), the one Oxide runs on the server, called through
    // reflection: an assembly that cites Oxide.Publicize is converted by Carbon as an Oxide
    // extension when it loads it, and Oxide.Ext.FerritePort compiles this engine into its
    // Carbon build too. Oxide.Publicize is found where the engine's context finds assemblies:
    // the Oxide folder the scripts probe, Oxide's own on an Oxide server. Assembly, when set,
    // is used instead: on a Carbon server Oxide.Ext.FerritePort loads the publicizer into a
    // context of its own, where nothing else sees Oxide.References.
    public static class OxidePublicizer
    {
        private static MethodInfo _run;
        private static PropertyInfo _searchDirectories;
        private static Type _options;

        public static Assembly Assembly { get; set; }

        public static byte[] Run(byte[] image, string[] searchDirectories, out bool patched)
        {
            if (_run == null)
            {
                var publicizer = Assembly != null
                    ? Assembly.GetType("Oxide.Publicize.Publicizer", true)
                    : Type.GetType("Oxide.Publicize.Publicizer, Oxide.Publicize", true);
                _options = Assembly != null
                    ? Assembly.GetType("Oxide.Publicize.PublicizeOptions", true)
                    : Type.GetType("Oxide.Publicize.PublicizeOptions, Oxide.Publicize", true);
                _searchDirectories = _options.GetProperty("SearchDirectories");
                _run = publicizer.GetMethod("Run", BindingFlags.Public | BindingFlags.Static);
            }

            var options = Activator.CreateInstance(_options);
            _searchDirectories.SetValue(options, searchDirectories);
            var arguments = new object[] { image, options, false };
            try
            {
                var result = (byte[])_run.Invoke(null, arguments);
                patched = (bool)arguments[2];
                return result;
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                // The publicizer's own exception, with its stack, as a direct call would throw it.
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }
    }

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

    public sealed class ModFixFinding
    {
        // ModFix's own line: file(line,column): severity rule: message.
        public string Text { get; set; }
        public string Rule { get; set; }
        public string Severity { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        // The name the message is about, as ModFix quotes it ('WWWForm.AddField'), or null.
        public string Name { get; set; }
        public string Message { get; set; }
        public string HelpLink { get; set; }
        // Null while the finding is still to review; otherwise why it needs nothing more, for
        // example "fixed by the script".
        public string Resolved { get; set; }
    }

    public sealed class PluginFixResult
    {
        public string Text { get; set; }
        public List<string> ModFixApplied { get; } = new List<string>();
        // What ModFix reported without changing it, each checked against the converted file.
        public List<ModFixFinding> ModFixFindings { get; } = new List<ModFixFinding>();
        public List<PluginFix> Fixes { get; } = new List<PluginFix>();
        public List<PluginError> Errors { get; } = new List<PluginError>();
        // Notes that only say what the script did, with nothing left to check.
        public List<string> InfoNotes { get; } = new List<string>();
        // Notes about what the script could not fix: they need a look.
        public List<string> Notes { get; } = new List<string>();
        public bool LinesPreserved { get; set; }
        // Whether the converted file was also compiled as Carbon does, and the errors it gave
        // there, at the lines of the converted file.
        public bool CarbonChecked { get; set; }
        public List<PluginError> CarbonErrors { get; } = new List<PluginError>();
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

        // When set, every converted file is also compiled as Carbon for Ferrite compiles it.
        public CarbonCheck Carbon { get; set; }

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
                    var image = OxidePublicizer.Run(System.IO.File.ReadAllBytes(path), searchDirectories, out var patched);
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
        // Oxide looks for 'using Ferrite;' only at the start of a line, so the script puts it
        // there, before 'using UnityEngine;': Oxide then sees it and adds nothing. Both stay, as
        // UnityEngine still holds Facepunch's extension methods on Ferrite (ArgEx, Vector3Ex, ...).
        private static readonly Regex UnityUsing = new Regex(@"^([ \t]*)(using[ \t]+UnityEngine[ \t]*;)", RegexOptions.Multiline);
        private static readonly Regex FerriteUsing = new Regex(@"^[ \t]*using[ \t]+Ferrite[ \t]*;", RegexOptions.Multiline);
        // The line written by version 1.1.0 and earlier, which Oxide does not see as importing Ferrite.
        private static readonly Regex FerriteUsingAfterUnity = new Regex(@"^([ \t]*)(using[ \t]+UnityEngine[ \t]*;)[ \t]*using[ \t]+Ferrite[ \t]*;", RegexOptions.Multiline);

        public PluginFixResult Fix(string fileName, string text, string[] extraSources, bool useModFix)
        {
            var result = new PluginFixResult();
            // Trailing blank lines do not count: nothing there can be the subject of an error.
            var inputLines = CountLines(text.TrimEnd());
            // A plugin converted before already ends with the appended block: the original is
            // only what is above its marker.
            var inputMarker = text.LastIndexOf(AppendedMarker, StringComparison.Ordinal);
            var originalLines = inputMarker >= 0 ? CountLines(text.Substring(0, inputMarker).TrimEnd()) : inputLines;

            if (!FerriteUsing.IsMatch(text) && FerriteUsingAfterUnity.IsMatch(text))
            {
                text = FerriteUsingAfterUnity.Replace(text, "$1using Ferrite; $2", 1);
                result.InfoNotes.Add("moved 'using Ferrite;' before 'using UnityEngine;', at the start of the line, where Oxide looks for it");
            }

            if (UnityUsing.IsMatch(text) && !FerriteUsing.IsMatch(text))
            {
                text = UnityUsing.Replace(text, "$1using Ferrite; $2", 1);
                result.InfoNotes.Add("added 'using Ferrite;' before 'using UnityEngine;', on the same line, as Oxide does on the server");
            }

            // Without ModFix too: Oxide runs it on the converted file, on the server.
            var crefs = new List<Change>();
            FixDocumentationReferences(text, fileName, crefs);
            if (crefs.Count > 0) text = Apply(text, crefs, result);

            var modFixLeft = new List<Ferrite.Mods.SourceFinding>();
            if (useModFix)
            {
                var options = new Ferrite.Mods.SourceFixOptions { ReferencesOnly = false, Defines = _defines.ToList() };
                foreach (var reference in _modFixReferences) options.References.Add(reference);

                var modFix = Ferrite.Mods.ModFix.FixSource(fileName, text, options);
                foreach (var pair in modFix.Fixed) result.ModFixApplied.Add(pair.Key + " x" + pair.Value);
                modFixLeft.AddRange(modFix.Left);

                if (modFix.Changed)
                {
                    if (CountLines(modFix.Text.TrimEnd()) == inputLines)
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

            // After the loop: Oxide has no System.Drawing.Common, so nothing above names the clash.
            var aliases = new List<Change>();
            AddShimAliases(text, fileName, extraTrees, aliases);
            if (aliases.Count > 0) text = Apply(text, aliases, result);

            // After the loop: Oxide already passes JetBrains.Annotations to every plugin, so the
            // line changes nothing in the compilation above, and appended at the end it cannot
            // collide with the shims.
            var references = new List<Change>();
            AddJetBrainsReference(text, CSharpSyntaxTree.ParseText(text, _parseOptions, fileName), references);
            if (references.Count > 0) text = Apply(text, references, result);

            // Then the file is compiled as Carbon does, and the Oxide APIs Carbon lacks, or has
            // with another signature, are rewritten on the lines Carbon reports, into code both
            // accept. The final compilation below checks that Oxide still accepts it.
            List<PluginError> carbonErrors = null;
            if (Carbon != null)
            {
                for (var pass = 0; pass < MaxPasses; pass++)
                {
                    carbonErrors = Carbon.Check(fileName, text, extraSources);

                    var tree = CSharpSyntaxTree.ParseText(text, _parseOptions, fileName);
                    var changes = new List<Change>();
                    if (carbonErrors.Count > 0)
                    {
                        var model = Compile(tree, extraTrees).GetSemanticModel(tree);
                        FixForCarbon(carbonErrors, tree, model, changes);
                    }
                    // The hooks that fill [OnlinePlayers] fields go in once the shim is in: by then
                    // Carbon reports nothing about the attribute any more.
                    AddOnlinePlayersHooks(tree, changes);
                    if (changes.Count == 0) break;

                    text = Apply(text, changes, result);
                    carbonErrors = null;
                }
            }

            var finalTree = CSharpSyntaxTree.ParseText(text, _parseOptions, fileName);
            var finalModel = Compile(finalTree, extraTrees).GetSemanticModel(finalTree);
            foreach (var diagnostic in Errors(finalModel))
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

            foreach (var finding in modFixLeft)
            {
                result.ModFixFindings.Add(new ModFixFinding
                {
                    Text = finding.ToString(),
                    Rule = finding.Rule,
                    Severity = finding.Severity,
                    Line = finding.Line,
                    Column = finding.Column,
                    Name = QuotedName(finding.Message),
                    Message = finding.Message,
                    HelpLink = finding.HelpLink,
                    Resolved = result.LinesPreserved ? ResolvedFinding(finding, finalTree, finalModel, marker, result) : null
                });
            }

            if (Carbon != null)
            {
                // The last check is still valid when nothing changed after it.
                result.CarbonErrors.AddRange(carbonErrors ?? Carbon.Check(fileName, text, extraSources));
                result.CarbonChecked = true;
            }

            return result;
        }

        /// <summary>
        /// Oxide APIs that Carbon has with another signature, or lacks, rewritten on the lines of
        /// the Carbon errors (Carbon's lines, mapped back to the file's) into code that compiles
        /// on both. The model is Oxide's: it tells which Oxide member each name is.
        ///   - A method of Oxide passed as a delegate (permission.AddUserGroup assigned to an
        ///     Action&lt;string, string&gt;): on Carbon it may take one more optional parameter or
        ///     return a value, and a method group does not adapt; a lambda does, on both.
        ///   - Interface.Oxide.PluginLoaded(plugin): Carbon's OxideMod lacks it; the plugin's own
        ///     IsLoaded tells the same on both.
        ///   - library.GetFunction("Name"): Carbon's Library lacks it; reflection finds the
        ///     method on both. APPROXIMATION: Oxide looks the name up among the functions
        ///     registered with [LibraryFunction], which may be named apart from their method.
        ///   - player.userID.Get(): userID is a plain ulong on Ferrite, and only Oxide adds a Get()
        ///     to it; the cast (ulong)player.userID reads the same value on both. Likewise only
        ///     Oxide brings back EncryptedValue&lt;T&gt;, which becomes T.
        ///   - x.IsSteamId(): Carbon's own assemblies, built for the game before Ferrite, declare
        ///     an overload on EncryptedValue&lt;ulong&gt;, and every call fails (CS7069); it goes to
        ///     FerriteSteamId.IsSteamId(x), the same check, rebuilt in the plugin.
        /// </summary>
        private void FixForCarbon(List<PluginError> carbonErrors, SyntaxTree tree, SemanticModel model, List<Change> changes)
        {
            var source = tree.GetText();
            var root = tree.GetRoot();

            var unit = (CompilationUnitSyntax)root;
            string shimFullName;
            var shimContainer = ShimContainer(unit, out shimFullName);
            var wantedShims = new List<string>();

            // [OnlinePlayers]: earlier builds of Carbon lack the attribute and the code behind it (see
            // common/shims/online-players.cs and AddOnlinePlayersHooks).
            if (carbonErrors.Any(e => e.Id == "CS0246" && (e.Message.Contains("'OnlinePlayersAttribute'") || e.Message.Contains("'OnlinePlayers'")))
                && _shimTexts.ContainsKey(OnlinePlayersShim)
                && !source.ToString().Contains(OnlinePlayersShimType))
                wantedShims.Add(OnlinePlayersShim);

            var steamIdCalls = 0;
            foreach (var group in carbonErrors.Where(e => e.Line > 0 && e.Line <= source.Lines.Count).GroupBy(e => e.Line))
            {
                var span = source.Lines[group.Key - 1].Span;
                var nodes = root.DescendantNodes(span).Where(n => span.Contains(n.Span)).ToList();

                // CS7069 on EncryptedValue: Carbon's own IsSteamId(this EncryptedValue<ulong>)
                // breaks every IsSteamId() call (see common/shims/steam-id.cs).
                if (group.Any(e => e.Id == "CS7069" && e.Message.Contains("'EncryptedValue<>'")) && _shimTexts.ContainsKey(SteamIdShim))
                {
                    foreach (var invocation in nodes.OfType<InvocationExpressionSyntax>())
                    {
                        if (RewriteSteamIdCall(invocation, model, shimFullName, changes)) steamIdCalls++;
                    }
                }

                if (group.Any(e => e.Id == "CS0123" || e.Id == "CS0407" || e.Id == "CS1503"))
                {
                    foreach (var expression in nodes.OfType<ExpressionSyntax>()
                                 .Where(n => n is MemberAccessExpressionSyntax || n is IdentifierNameSyntax))
                        WrapOxideMethodGroup(expression, model, changes);
                }

                if (group.Any(e => e.Id == "CS0246" && e.Message.Contains("'EncryptedValue<>'")))
                {
                    foreach (var name in nodes.OfType<GenericNameSyntax>())
                        DecryptType(name, changes);
                }

                // CS7036 too: on Carbon userID.Get() binds to another extension method named Get
                // (Rust's BurstUtil.Get(NativeArray, int)) and misses its arguments.
                if (group.Any(e => e.Id == "CS1061" || e.Id == "CS0117" || e.Id == "CS7036"))
                {
                    foreach (var invocation in nodes.OfType<InvocationExpressionSyntax>())
                        RewriteMissingOxideCall(invocation, model, changes);
                }
            }

            if (steamIdCalls > 0 && !source.ToString().Contains(SteamIdShimType)) wantedShims.Add(SteamIdShim);
            if (wantedShims.Count > 0)
            {
                var usings = unit.DescendantNodes().OfType<UsingDirectiveSyntax>().Where(u => u.Alias == null && u.Name != null).ToList();
                AppendShims(wantedShims, unit, changes, new HashSet<string>(), usings, shimContainer, shimFullName);
            }
        }

        private const string SteamIdShim = "steam-id";

        // What tells that the shim is in the file.
        private const string SteamIdShimType = "class FerriteSteamId";

        /// <summary>
        /// x.IsSteamId(), where x is a string or a ulong (Oxide's and Carbon's overloads), becomes
        /// FerriteSteamId.IsSteamId(x), in the plugin's shim container: the same check, which
        /// does not go through Carbon's overload on EncryptedValue&lt;ulong&gt;. A call inside a
        /// conditional access (a?.b.IsSteamId()) is left alone: its receiver is not an
        /// expression of its own.
        /// </summary>
        private static bool RewriteSteamIdCall(InvocationExpressionSyntax invocation, SemanticModel model, string shimFullName,
            List<Change> changes)
        {
            var access = invocation.Expression as MemberAccessExpressionSyntax;
            if (access == null || access.Name.Identifier.ValueText != "IsSteamId" || invocation.ArgumentList.Arguments.Count != 0) return false;
            if (access.Expression.DescendantNodesAndSelf().OfType<MemberBindingExpressionSyntax>().Any()) return false;

            var method = model.GetSymbolInfo(invocation).Symbol as IMethodSymbol;
            if (method == null || !method.IsExtensionMethod || method.ReceiverType == null) return false;
            var receiver = method.ReceiverType.SpecialType;
            if (receiver != SpecialType.System_String && receiver != SpecialType.System_UInt64) return false;

            Add(changes, invocation.Span, "global::" + shimFullName + ".FerriteSteamId.IsSteamId(" + access.Expression + ")",
                "x.IsSteamId() -> FerriteSteamId.IsSteamId(x), the same check (Carbon's own IsSteamId overloads cite EncryptedValue<ulong>, which Ferrite no longer has)");
            return true;
        }

        private const string OnlinePlayersShim = "online-players";

        // What tells that the shim is in the file, and that the hooks are.
        private const string OnlinePlayersShimType = "class OnlinePlayersAttribute";
        private const string OnlinePlayersHooksComment = "// Carbon's RustPlugin does not fill the fields marked [OnlinePlayers]";

        /// <summary>
        /// Once the online-players shim is in the file, a second declaration of the plugin's class,
        /// for Carbon only, after the last line of the original: three hooks that call
        /// FerriteOnlinePlayers where Oxide's RustPlugin fills the fields (Init, before the
        /// plugin's own; OnPlayerConnected; OnPlayerDisconnected, on the next tick). Carbon makes
        /// the plugin's class partial and collects the hooks of every part of it, calling those
        /// of one hook in alphabetical order: 'Ferrite...' comes before the plugin's own names.
        /// </summary>
        private static void AddOnlinePlayersHooks(SyntaxTree tree, List<Change> changes)
        {
            var source = tree.GetText().ToString();
            if (!source.Contains(OnlinePlayersShimType) || source.Contains(OnlinePlayersHooksComment)) return;

            var root = (CompilationUnitSyntax)tree.GetRoot();
            var field = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .FirstOrDefault(f => f.AttributeLists.SelectMany(l => l.Attributes)
                    .Any(a => a.Name.ToString() == "OnlinePlayers" || a.Name.ToString() == "OnlinePlayersAttribute"));
            var plugin = field?.Parent as ClassDeclarationSyntax;
            if (plugin == null || !(plugin.Parent is BaseNamespaceDeclarationSyntax)) return;

            string shimFullName;
            ShimContainer(root, out shimFullName);
            var helper = "global::" + shimFullName + ".FerriteOnlinePlayers";
            var fileScoped = plugin.Parent is FileScopedNamespaceDeclarationSyntax;
            var newline = source.Contains("\r\n") ? "\r\n" : "\n";
            var indent = fileScoped ? "" : "    ";

            var lines = new List<string>();
            lines.Add("#if CARBON");
            if (!fileScoped)
            {
                lines.Add("namespace " + ((BaseNamespaceDeclarationSyntax)plugin.Parent).Name);
                lines.Add("{");
            }
            lines.Add(indent + OnlinePlayersHooksComment + ", as Oxide's does:");
            lines.Add(indent + "// these hooks do it, before the plugin's own ones. Added by Convert-PluginToFerrite.ps1.");
            lines.Add(indent + "public partial class " + plugin.Identifier.ValueText);
            lines.Add(indent + "{");
            lines.Add(indent + "    [global::HookMethod(\"Init\")]");
            lines.Add(indent + "    private void FerriteOnlinePlayersInit()");
            lines.Add(indent + "    {");
            lines.Add(indent + "        " + helper + ".AddAll(this);");
            lines.Add(indent + "    }");
            lines.Add("");
            lines.Add(indent + "    [global::HookMethod(\"OnPlayerConnected\")]");
            lines.Add(indent + "    private void FerriteOnlinePlayersConnected(global::BasePlayer player)");
            lines.Add(indent + "    {");
            lines.Add(indent + "        " + helper + ".Add(this, player);");
            lines.Add(indent + "    }");
            lines.Add("");
            lines.Add(indent + "    [global::HookMethod(\"OnPlayerDisconnected\")]");
            lines.Add(indent + "    private void FerriteOnlinePlayersDisconnected(global::BasePlayer player, string reason)");
            lines.Add(indent + "    {");
            lines.Add(indent + "        NextTick(() => " + helper + ".Remove(this, player));");
            lines.Add(indent + "    }");
            lines.Add(indent + "}");
            if (!fileScoped) lines.Add("}");
            lines.Add("#endif");

            var block = new StringBuilder();
            if (!source.EndsWith("\n", StringComparison.Ordinal)) block.Append(newline);
            block.Append(newline).Append(string.Join(newline, lines)).Append(newline);
            Add(changes, new TextSpan(source.Length, 0), block.ToString(),
                "hooks that fill the [OnlinePlayers] fields on Carbon, as Oxide does, in a partial " + plugin.Identifier.ValueText + " after the last line of the original");
        }

        private static bool IsOxideMember(ISymbol symbol, string typeName)
        {
            return symbol != null && symbol.ContainingType != null
                   && symbol.ContainingType.ToDisplayString() == typeName
                   && symbol.ContainingAssembly != null
                   && symbol.ContainingAssembly.Name.StartsWith("Oxide.", StringComparison.Ordinal);
        }

        private static void WrapOxideMethodGroup(ExpressionSyntax expression, SemanticModel model, List<Change> changes)
        {
            // A method group is a name not called: not the callee of an invocation.
            var parent = expression.Parent;
            if (parent is InvocationExpressionSyntax call && call.Expression == expression) return;
            if (parent is MemberAccessExpressionSyntax access && access.Expression == expression) return;
            if (expression is IdentifierNameSyntax && parent is MemberAccessExpressionSyntax outer && outer.Name == expression) return;

            var info = model.GetSymbolInfo(expression);
            var method = (info.Symbol ?? info.CandidateSymbols.FirstOrDefault()) as IMethodSymbol;
            if (method == null || method.ContainingAssembly == null
                || !method.ContainingAssembly.Name.StartsWith("Oxide.", StringComparison.Ordinal)) return;

            var target = model.GetTypeInfo(expression).ConvertedType as INamedTypeSymbol;
            var invoke = target?.DelegateInvokeMethod;
            if (invoke == null || invoke.Parameters.Any(p => p.RefKind != RefKind.None)) return;

            var names = string.Join(", ", invoke.Parameters.Select((p, i) => "ferriteArg" + i));
            var text = "(" + names + ") => " + expression + "(" + names + ")";
            Add(changes, expression.Span, text,
                expression + " as a delegate -> lambda (on Carbon " + method.Name + " has another signature)");
        }

        private static void RewriteMissingOxideCall(InvocationExpressionSyntax invocation, SemanticModel model, List<Change> changes)
        {
            var access = invocation.Expression as MemberAccessExpressionSyntax;
            if (access == null) return;
            var method = model.GetSymbolInfo(invocation).Symbol as IMethodSymbol;

            // userID.Get(), serverEntities.entityList.Get(): what the game no longer wraps Oxide
            // keeps compiling with extension methods that return their receiver
            // (RustExtensionMethods.Get); Carbon has none.
            if (invocation.ArgumentList.Arguments.Count == 0 && method != null && method.Name == "Get" && method.IsExtensionMethod
                && method.ContainingAssembly != null && method.ContainingAssembly.Name.StartsWith("Oxide.", StringComparison.Ordinal))
            {
                var identity = method.ReceiverType != null && SymbolEqualityComparer.Default.Equals(method.ReturnType, method.ReceiverType);
                FixDecryptedValue(invocation, access, model, changes, identity);
                return;
            }

            if (invocation.ArgumentList.Arguments.Count != 1) return;
            var argument = invocation.ArgumentList.Arguments[0].Expression;

            if (IsOxideMember(method, "Oxide.Core.OxideMod") && method.Name == "PluginLoaded")
            {
                // The argument is written twice: only a plain name, which has no side effect.
                if (!(argument is IdentifierNameSyntax || argument is MemberAccessExpressionSyntax || argument is ThisExpressionSyntax)) return;
                Add(changes, invocation.Span, "(" + argument + " != null && " + argument + ".IsLoaded)",
                    "Interface.Oxide.PluginLoaded(p) -> p.IsLoaded (Carbon's OxideMod lacks PluginLoaded)");
                return;
            }

            if (IsOxideMember(method, "Oxide.Core.Libraries.Library") && method.Name == "GetFunction")
            {
                Add(changes, invocation.Span, access.Expression + ".GetType().GetMethod(" + argument + ")",
                    "library.GetFunction(name) -> GetType().GetMethod(name) (Carbon's Library lacks GetFunction)", approximate: true);
            }
        }

        // Earlier builds of Carbon pass JetBrains.Annotations to a plugin only when the plugin
        // asks for it with '// Reference: JetBrains.Annotations': on Unity the attributes came
        // from UnityEngine.CoreModule, which Ferrite lacks, while Oxide and Carbon's current
        // build pass the DLL to every plugin. Oxide reads the line too, and finds the DLL in its folder.
        // '\r?' before the end: with RegexOptions.Multiline '$' stops at '\n', after the '\r' of a
        // Windows line ending.
        private static readonly Regex JetBrainsReferenceLine = new Regex(@"^[ \t]*//[ \t]*Reference[ \t]*:[ \t]*JetBrains\.Annotations[ \t]*\r?$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase);

        private const string JetBrainsReference = "// Reference: JetBrains.Annotations";

        /// <summary>
        /// Writes '// Reference: JetBrains.Annotations' in a plugin that uses the namespace and
        /// lacks the line. It goes on a blank line of the header, at the start of the line, where
        /// Carbon and Oxide both look for it, so that no line moves: the one closest above the
        /// first 'using', or else one between the 'using' lines. Without a blank line there, it
        /// is appended after the last line of the original, where Carbon still reads it (Oxide
        /// does not need it).
        /// </summary>
        private static void AddJetBrainsReference(string text, SyntaxTree tree, List<Change> changes)
        {
            if (JetBrainsReferenceLine.IsMatch(text)) return;

            var root = (CompilationUnitSyntax)tree.GetRoot();
            var uses = root.DescendantNodes().OfType<QualifiedNameSyntax>()
                .Any(n => string.Concat(n.ToString().Where(c => !char.IsWhiteSpace(c))).Replace("global::", "") == "JetBrains.Annotations");
            if (!uses) return;

            var source = tree.GetText();
            var header = root.Members.Count > 0
                ? source.Lines.GetLineFromPosition(root.Members[0].SpanStart).LineNumber
                : source.Lines.Count;
            var firstUsing = root.Usings.Count > 0
                ? source.Lines.GetLineFromPosition(root.Usings[0].SpanStart).LineNumber
                : header;

            var candidates = Enumerable.Range(0, firstUsing).Reverse().Concat(Enumerable.Range(firstUsing, Math.Max(0, header - firstUsing)));
            foreach (var number in candidates)
            {
                var line = source.Lines[number];
                if (source.ToString(line.Span).Trim().Length > 0) continue;

                // A blank line inside a block comment, a disabled #if branch or a verbatim
                // string is not trivia of its own: the comment would end up inside it.
                var trivia = root.FindTrivia(line.Start);
                if (!trivia.IsKind(SyntaxKind.EndOfLineTrivia) && !trivia.IsKind(SyntaxKind.WhitespaceTrivia)) continue;

                Add(changes, line.Span, JetBrainsReference,
                    "// Reference: JetBrains.Annotations on a blank line: earlier builds of Carbon pass it only to the plugins that ask");
                return;
            }

            var all = source.ToString();
            var newline = all.Contains("\r\n") ? "\r\n" : "\n";
            var block = new StringBuilder();
            if (all.Length > 0 && !all.EndsWith("\n", StringComparison.Ordinal)) block.Append(newline);
            if (all.IndexOf(AppendedMarker, StringComparison.Ordinal) < 0) block.Append(newline).Append(AppendedMarker).Append(newline);
            block.Append(JetBrainsReference).Append(newline);
            Add(changes, new TextSpan(all.Length, 0), block.ToString(),
                "// Reference: JetBrains.Annotations after the last line of the original (no blank line in the header): earlier builds of Carbon pass it only to the plugins that ask");
        }

        // ModFix runs on the original, before the script's own fixes: some of what it reports is
        // gone from the converted file. A finding is resolved when, on its line, which still has
        // the original's number, the converted file compiles and the name it reports either
        // is no longer there because the script rewrote the line, or is a type or member the
        // script rebuilt, or, for a name ModFix says is missing, is on Ferrite's server after
        // all. Anything else, behaviour warnings included, stays to review.
        private const string MissingOnServer = "isn't on Ferrite's server";

        private static string ResolvedFinding(Ferrite.Mods.SourceFinding finding, SyntaxTree tree,
            SemanticModel model, int marker, PluginFixResult result)
        {
            var line = finding.Line;
            if (line < 1 || line > tree.GetText().Lines.Count) return null;
            if (result.Errors.Any(e => e.Line == line)) return null;

            var name = ReportedName(finding.Message);
            if (name == null) return null;

            var lineSpan = tree.GetText().Lines[line - 1].Span;
            var symbols = tree.GetRoot().DescendantNodes(lineSpan)
                .OfType<SimpleNameSyntax>()
                .Where(n => lineSpan.Contains(n.Span) && n.Identifier.ValueText == name)
                .Select(n =>
                {
                    var info = model.GetSymbolInfo(n);
                    return info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
                })
                .Where(s => s != null)
                .ToList();

            if (symbols.Count == 0)
                return result.Fixes.Any(f => f.Line == line) ? "fixed by the script" : null;

            if (marker >= 0 && symbols.All(s => s.Locations.Any(l => l.IsInSource && l.SourceTree == tree && l.SourceSpan.Start > marker)))
                return "fixed by the script";

            if (finding.Message != null && finding.Message.Contains(MissingOnServer)
                && symbols.All(s => s.Locations.All(l => l.IsInMetadata) && s.ContainingAssembly != null))
            {
                var assemblies = symbols.Select(s => s.ContainingAssembly.Name).Distinct().OrderBy(a => a, StringComparer.Ordinal);
                return "already on Ferrite's server (" + string.Join(", ", assemblies) + ")";
            }

            return null;
        }

        // The name a ModFix message is about: the last part of the first quoted name, without
        // type arguments or a parameter list ('WWWForm.AddField' -> AddField).
        private static string ReportedName(string message)
        {
            var name = QuotedName(message);
            if (name == null) return null;
            var cut = name.IndexOfAny(new[] { '<', '(' });
            if (cut >= 0) name = name.Substring(0, cut);
            name = name.Substring(name.LastIndexOf('.') + 1).Trim();
            return SyntaxFacts.IsValidIdentifier(name) ? name : null;
        }

        // The first quoted name of a ModFix message ('WWWForm.AddField' -> WWWForm.AddField).
        private static string QuotedName(string message)
        {
            if (string.IsNullOrEmpty(message)) return null;
            var start = message.IndexOf('\'');
            if (start < 0) return null;
            var end = message.IndexOf('\'', start + 1);
            if (end <= start + 1) return null;
            return message.Substring(start + 1, end - start - 1);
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

            if (diagnostic.Id == "CS7036" && invocation != null && CompleteMovedDefault(diagnostic, invocation, model, changes)) return;

            if (diagnostic.Id == "CS0246" && node is GenericNameSyntax encrypted && DecryptType(encrypted, changes)) return;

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
            // Carbon publicizes fewer assemblies (CarbonCheck.PublicizedAssemblies): for a base
            // member outside them no access is right for both, and the Carbon check reports it.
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

        /// <summary>
        /// A call that skips a parameter by naming a later one (AddGroups("x", search: ...)) when
        /// the extension converter moved that parameter's default, a .NET enum Carbon cannot
        /// rewrite, to overloads: the parameter is required now, and the old default is on it as
        /// [DefaultParameterValue], which compilers do not use. The call gets the old default as
        /// a named argument, at the end of its list: the same value it had before.
        /// </summary>
        private static bool CompleteMovedDefault(Diagnostic diagnostic, InvocationExpressionSyntax invocation,
            SemanticModel model, List<Change> changes)
        {
            var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
            const string marker = "required parameter '";
            var at = message.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return false;
            var name = message.Substring(at + marker.Length);
            name = name.Substring(0, Math.Max(0, name.IndexOf('\'')));
            if (name.Length == 0 || invocation.ArgumentList.Arguments.Any(a => a.NameColon != null && a.NameColon.Name.Identifier.ValueText == name)) return false;

            var info = model.GetSymbolInfo(invocation);
            var candidates = info.CandidateSymbols.OfType<IMethodSymbol>().ToList();
            if (info.Symbol is IMethodSymbol bound) candidates.Insert(0, bound);
            foreach (var method in candidates)
            {
                var parameter = method.Parameters.FirstOrDefault(p => p.Name == name);
                var attribute = parameter?.GetAttributes().FirstOrDefault(a =>
                    a.AttributeClass != null && a.AttributeClass.ToDisplayString() == "System.Runtime.InteropServices.DefaultParameterValueAttribute");
                if (attribute == null || attribute.ConstructorArguments.Length != 1) continue;

                var value = attribute.ConstructorArguments[0];
                var enumType = parameter.Type as INamedTypeSymbol;
                if (enumType == null || enumType.TypeKind != TypeKind.Enum || value.Value == null) continue;

                var typeName = "global::" + enumType.ToDisplayString();
                var field = enumType.GetMembers().OfType<IFieldSymbol>()
                    .FirstOrDefault(f => f.HasConstantValue && Convert.ToInt64(f.ConstantValue) == Convert.ToInt64(value.Value));
                var text = field != null ? typeName + "." + field.Name : "(" + typeName + ")" + value.Value;

                var list = invocation.ArgumentList;
                var insert = (list.Arguments.Count > 0 ? ", " : "") + name + ": " + text;
                Add(changes, new TextSpan(list.CloseParenToken.SpanStart, 0), insert,
                    name + " left out by naming a later argument -> " + name + ": " + enumType.Name + "." + (field != null ? field.Name : value.Value.ToString())
                    + " (its default moved to an overload, for Carbon)");
                return true;
            }

            return false;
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

                case "Get" when diagnostic.Id == "CS1061" && arguments.Count == 0 && memberAccess != null:
                    return FixDecryptedValue(invocation, memberAccess, model, changes);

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

        /// <summary>
        /// Rust for Ferrite dropped EncryptedValue: BasePlayer.userID, an EncryptedValue&lt;ulong&gt;
        /// read with Get(), is a plain ulong now. Get() on a value that is already a number
        /// becomes a cast to that number's type, which compiles on both: on a server that still
        /// has EncryptedValue, its conversion operator does what Get() did. With identity true,
        /// Get() is known to return its receiver (Oxide's own Get() for what the game no longer
        /// wraps, such as serverEntities.entityList): on another type it is dropped.
        /// </summary>
        private static bool FixDecryptedValue(InvocationExpressionSyntax invocation, MemberAccessExpressionSyntax memberAccess,
            SemanticModel model, List<Change> changes, bool identity = false)
        {
            var type = model.GetTypeInfo(memberAccess.Expression).Type;
            if (type == null) return false;
            var receiver = memberAccess.Expression;
            var dropGet = TextSpan.FromBounds(memberAccess.OperatorToken.SpanStart, invocation.Span.End);

            if (!IsNumber(type))
            {
                if (!identity) return false;
                Add(changes, dropGet, "", "x.Get() -> x, the game no longer wraps x (Oxide keeps a Get() that returns it, Carbon does not)");
                return true;
            }

            var typeName = type.ToDisplayString();

            // Inside a conditional access (x?.userID.Get()) the receiver has no text of its own to
            // cast: dropping Get() leaves the value, which is what Get() returned.
            if (receiver.DescendantNodesAndSelf().OfType<MemberBindingExpressionSyntax>().Any())
            {
                Add(changes, dropGet, "", "x?.y.Get() -> x?.y, y is no longer an EncryptedValue");
                return true;
            }

            var value = receiver is IdentifierNameSyntax || receiver is MemberAccessExpressionSyntax
                        || receiver is InvocationExpressionSyntax || receiver is ElementAccessExpressionSyntax
                        || receiver is ParenthesizedExpressionSyntax
                ? receiver.ToString()
                : "(" + receiver + ")";
            var cast = "(" + typeName + ")" + value;

            // A cast binds looser than a member access: (ulong)x.userID.ToString() would cast the string.
            var parent = invocation.Parent;
            if (parent is MemberAccessExpressionSyntax || parent is ConditionalAccessExpressionSyntax
                || parent is ElementAccessExpressionSyntax || parent is PostfixUnaryExpressionSyntax)
            {
                cast = "(" + cast + ")";
            }

            Add(changes, invocation.Span, cast, "x.Get() -> (" + typeName + ")x, x is no longer an EncryptedValue");
            return true;
        }

        /// <summary>
        /// Rust for Ferrite dropped EncryptedValue&lt;T&gt;: what it wrapped is a plain T now.
        /// Oxide brings the type back for old plugins, Carbon does not.
        /// </summary>
        private static bool DecryptType(GenericNameSyntax name, List<Change> changes)
        {
            if (name.Identifier.ValueText != "EncryptedValue" || name.TypeArgumentList.Arguments.Count != 1) return false;
            var wrapped = name.TypeArgumentList.Arguments[0].ToString();

            // An overload for EncryptedValue<T> next to one for T (API_X(ulong id) and
            // API_X(EncryptedValue<ulong> id)) would become its duplicate: it goes, commented
            // out line by line so that no line moves, and its callers reach the one for T.
            var method = name.Ancestors().OfType<ParameterSyntax>().FirstOrDefault()?.Parent?.Parent as MethodDeclarationSyntax;
            if (method != null && HasPlainTwin(method))
            {
                var text = method.ToString();
                var newline = text.Contains("\r\n") ? "\r\n" : "\n";
                Add(changes, method.Span, "// " + text.Replace(newline, newline + "// "),
                    "overload for EncryptedValue<" + wrapped + "> next to the one for " + wrapped + " -> commented out, EncryptedValue is gone");
                return true;
            }

            Add(changes, name.Span, wrapped, "EncryptedValue<" + wrapped + "> -> " + wrapped + ", EncryptedValue is gone");
            return true;
        }

        private static readonly Regex EncryptedValueType = new Regex(@"\bEncryptedValue\s*<\s*([^<>]+?)\s*>");

        /// <summary>
        /// True if the type that declares the method has another method of the same name whose
        /// parameters are the same once each EncryptedValue&lt;T&gt; is read as T.
        /// </summary>
        private static bool HasPlainTwin(MethodDeclarationSyntax method)
        {
            var owner = method.Parent as TypeDeclarationSyntax;
            if (owner == null) return false;

            Func<MethodDeclarationSyntax, string> plain = m => string.Join(",", m.ParameterList.Parameters
                .Select(p => p.Type == null ? "" : Regex.Replace(EncryptedValueType.Replace(p.Type.ToString(), "$1"), @"\s+", "")));
            var signature = plain(method);
            return owner.Members.OfType<MethodDeclarationSyntax>().Any(other => other != method
                && other.Identifier.ValueText == method.Identifier.ValueText
                && other.TypeParameterList?.Parameters.Count == method.TypeParameterList?.Parameters.Count
                && !EncryptedValueType.IsMatch(other.ParameterList.ToString())
                && plain(other) == signature);
        }

        private static bool IsNumber(ITypeSymbol type)
        {
            switch (type.SpecialType)
            {
                case SpecialType.System_SByte:
                case SpecialType.System_Byte:
                case SpecialType.System_Int16:
                case SpecialType.System_UInt16:
                case SpecialType.System_Int32:
                case SpecialType.System_UInt32:
                case SpecialType.System_Int64:
                case SpecialType.System_UInt64:
                case SpecialType.System_Single:
                case SpecialType.System_Double:
                case SpecialType.System_Decimal:
                case SpecialType.System_Boolean:
                    return true;
                default:
                    return false;
            }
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

            AppendShims(wantedInFile, root, changes, injected, usings, shimContainer, shimFullName);
        }

        /// <summary>
        /// Appends the given shims to the plugin's container, creating it after the last line of
        /// the original when it is not there yet, and imports it with a 'using static'.
        /// </summary>
        private void AppendShims(List<string> wantedInFile, CompilationUnitSyntax root, List<Change> changes,
            HashSet<string> injected, List<UsingDirectiveSyntax> usings, string shimContainer, string shimFullName)
        {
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
                    // The marker may be there already, with only a '// Reference:' line below it.
                    if (markerAt < 0) block.Append(newline).Append(AppendedMarker).Append(newline);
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

        /// <summary>
        /// Adds 'using Bitmap = global::FerriteShims....Bitmap;' next to the container's
        /// 'using static', for each rebuilt type with a RequiredUsing (System.Drawing) that the
        /// plugin names on its own. Carbon passes System.Drawing.Common to every plugin, Oxide
        /// does not: there Bitmap would be both the rebuilt type and the one 'using System.Drawing;'
        /// imports (CS0104), and an alias comes before both. The rebuilt types are kept on Carbon
        /// too, because on Linux System.Drawing.Common compiles and then throws. A plugin converted
        /// before, which has the container but not the aliases, gets them here.
        /// </summary>
        private void AddShimAliases(string text, string fileName, List<SyntaxTree> extraTrees, List<Change> changes)
        {
            var markerAt = text.LastIndexOf(AppendedMarker, StringComparison.Ordinal);
            if (markerAt < 0 || _shimRequiredUsing.Count == 0) return;

            var tree = CSharpSyntaxTree.ParseText(text, _parseOptions, fileName);
            var root = (CompilationUnitSyntax)tree.GetRoot();
            string shimFullName;
            var shimContainer = ShimContainer(root, out shimFullName);
            var container = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(c => c.SpanStart > markerAt && c.Identifier.Text == shimContainer);
            if (container == null) return;

            var rebuilt = new HashSet<string>(container.Members.OfType<BaseTypeDeclarationSyntax>()
                .Select(t => t.Identifier.Text)
                .Where(n => _shimTriggers.TryGetValue(n, out var key) && _shimRequiredUsing.ContainsKey(key)), StringComparer.Ordinal);
            if (rebuilt.Count == 0) return;

            var import = root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .FirstOrDefault(u => u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) && u.Name != null
                                     && u.Name.ToString() == "global::" + shimFullName);
            if (import == null) return;

            // An alias the plugin already has decides for that name.
            rebuilt.ExceptWith(root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Where(u => u.Alias != null).Select(u => u.Alias.Name.Identifier.Text));

            // Only the names that mean the rebuilt type here: Image may be another type's name.
            var model = Compile(tree, extraTrees).GetSemanticModel(tree);
            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var name in root.DescendantNodes(n => n != container).OfType<IdentifierNameSyntax>())
            {
                if (!rebuilt.Contains(name.Identifier.Text) || names.Contains(name.Identifier.Text)) continue;
                if (name.Parent is QualifiedNameSyntax qualified && qualified.Right == name) continue;
                if (name.Parent is MemberAccessExpressionSyntax access && access.Name == name) continue;

                var symbol = model.GetSymbolInfo(name).Symbol as INamedTypeSymbol;
                if (symbol?.ContainingType != null && symbol.ContainingType.Name == shimContainer) names.Add(name.Identifier.Text);
            }
            if (names.Count == 0) return;

            Add(changes, new TextSpan(import.Span.End, 0),
                string.Concat(names.Select(n => " using " + n + " = global::" + shimFullName + "." + n + ";")),
                "using aliases for " + string.Join(", ", names) + ": Carbon also passes System.Drawing.Common, which has types of the same name");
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

        // <see cref="UnityEngine.X"/> in a documentation comment -> Ferrite.X. ModFix wants to
        // change that name too, but looks it up outside the comments, finds the member the comment
        // documents in its place, and stops with an InvalidCastException: the whole file is then
        // left without its fixes. The engine's own parse options skip the documentation comments,
        // so the text is parsed here with them.
        private void FixDocumentationReferences(string text, string fileName, List<Change> changes)
        {
            if (text.IndexOf("cref", StringComparison.Ordinal) < 0) return;

            var tree = CSharpSyntaxTree.ParseText(text, _parseOptions.WithDocumentationMode(DocumentationMode.Parse), fileName);
            foreach (var cref in tree.GetRoot().DescendantNodes(descendIntoTrivia: true).OfType<XmlCrefAttributeSyntax>())
            {
                foreach (var name in cref.Cref.DescendantNodes().OfType<IdentifierNameSyntax>())
                {
                    if (name.Identifier.Text != "UnityEngine") continue;
                    // Only as the first part of a name: Other.UnityEngine is something else.
                    if (name.Parent is QualifiedNameSyntax qualified && qualified.Right == name) continue;
                    if (name.Parent is NameMemberCrefSyntax member && member.Parent is QualifiedCrefSyntax) continue;

                    Add(changes, name.Span, "Ferrite",
                        "UnityEngine -> Ferrite in the cref of a documentation comment: Ferrite's fixer stops on it");
                }
            }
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
                if (!IsMissingUnityAssembly(name, _serverAssemblies.Contains)) continue;

                var replacement = FerriteReferenceFor(name, _serverAssemblies.Contains, NamespaceAssemblies);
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
        /// True if name (without .dll) is a Unity assembly, Unity.X, that the server lacks:
        /// the '// Reference:' lines Oxide refuses. UnityEngine.* is not one: Oxide ignores those
        /// lines by itself.
        /// </summary>
        public static bool IsMissingUnityAssembly(string name, Func<string, bool> assemblyExists)
        {
            return name.StartsWith("Unity.", StringComparison.Ordinal) && !assemblyExists(name);
        }

        /// <summary>
        /// The Ferrite assembly that replaces Unity.X, a Unity assembly the server lacks, in a
        /// '// Reference:' line: Ferrite.X when it exists (Unity.Mathematics -> Ferrite.Mathematics),
        /// or else the only server assembly whose public types include some in the namespace
        /// Ferrite.X (Unity.Burst -> Ferrite.Jobs, which holds Ferrite.Burst). Null when there is
        /// none, or more than one. name has no .dll; assemblyExists says whether the server has an
        /// assembly of that name; namespaceHolders lists the server assemblies with public types
        /// in a namespace. Public, and with no compilation of its own, for
        /// Oxide.Ext.FerritePort: Oxide reads these lines before the source fixers run, so the
        /// extension applies the rule there, with the server's assemblies.
        /// </summary>
        public static string FerriteReferenceFor(string name, Func<string, bool> assemblyExists,
            Func<string, IList<string>> namespaceHolders)
        {
            if (!IsMissingUnityAssembly(name, assemblyExists)) return null;

            var ferriteName = "Ferrite." + name.Substring("Unity.".Length);
            if (assemblyExists(ferriteName)) return ferriteName;

            var holders = namespaceHolders(ferriteName);
            return holders.Count == 1 ? holders[0] : null;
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

        // The text of a fix as the report shows it: on one line, without the global:: the script
        // writes in the file so that no type of the plugin can take a name's place, and cut at
        // 160 characters. The file keeps the text as it is.
        private static string Shorten(string text)
        {
            var single = string.Join(" ", text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));
            single = single.Replace("global::", "");
            return single.Length <= 160 ? single : single.Substring(0, 157) + "...";
        }

        private static int CountLines(string text)
        {
            var count = 1;
            foreach (var c in text) if (c == '\n') count++;
            return count;
        }
    }

    /// <summary>
    /// Compiles a converted plugin the way Carbon for Ferrite compiles it on the server, to tell
    /// whether it also works there. It follows Carbon's own code (FerriteCompilation and
    /// ScriptCompilationThread in Carbon.Common, OxideSourceTranslator in Carbon.Oxide):
    ///   - the source goes through ModFix.FixSource with Carbon's defines, then 'using Ferrite;'
    ///     joins 'using UnityEngine;', then Carbon's own translator turns Oxide's names into
    ///     Carbon's (Oxide.Game.Rust.Cui.CuiHelper -> Carbon.Components.CuiHelper);
    ///   - the references are .NET, the server's bin, of which only the assemblies Carbon
    ///     publicizes are publicized, Carbon's own assemblies and libraries, its packages and
    ///     modules, and the extensions with their Oxide types pointed at Carbon's, as Carbon
    ///     converts them when it loads them;
    ///   - BasePlayer gets the IPlayer field Carbon.Oxide injects into Assembly-CSharp.
    /// Carbon's code is the one in the SDK: Carbon.Oxide.dll is loaded to translate, so the
    /// check follows Carbon when the SDK is updated.
    /// </summary>
    public sealed class CarbonCheck
    {
        // The assemblies Carbon publicizes on Ferrite: local/preload/patched on a server, the
        // ones Carbon.Publicizer's config forces plus Facepunch.Raknet and
        // Facepunch.SteamNetworking from its default config. Oxide publicizes everything but
        // System*, Microsoft*, Oxide* and a few more: Ferrite.* are public there, not here.
        public static readonly string[] PublicizedAssemblies =
        {
            "Assembly-CSharp", "Facepunch.Console", "Facepunch.Network", "Facepunch.Nexus", "Facepunch.Ping",
            "Facepunch.Raknet", "Facepunch.Rcon", "Facepunch.SteamNetworking", "Facepunch.Unity", "Fleck",
            "Rust.Clans.Local", "Rust.Data", "Rust.FileSystem", "Rust.Global", "Rust.Harmony", "Rust.Localization"
        };

        // AssemblyManager.RefWhitelist in Carbon.Common, without the Unity assemblies Ferrite lacks.
        private static readonly string[] Whitelist =
        {
            "mscorlib", "netstandard", "System.Core", "System.Data", "System.Drawing", "System.Drawing.Common",
            "System.Private.Windows.Core", "System.Private.Windows.GdiPlus", "System.Globalization",
            "JetBrains.Annotations", "System.Management", "System.Net.Http", "System.Memory", "System.Runtime.CompilerServices.Unsafe",
            "System.Runtime", "System.Threading.Tasks.Extensions", "System.Xml.Linq", "System.Xml.Serialization",
            "System.Xml", "System", "Carbon", "Carbon.Common", "Carbon.SDK", "Carbon.Test", "Carbon.Startup",
            "Carbon.Profiler", "MySql.Data", "MySqlConnector", "protobuf-net.Core", "protobuf-net", "websocket-sharp",
            "Assembly-CSharp-firstpass", "Assembly-CSharp", "ZString", "Fleck", "Newtonsoft.Json", "Ionic.Zip.Reduced",
            "Cronos", "BoomlagoonJSON", "Facepunch.BurstCloth", "Facepunch.Console", "Facepunch.Network",
            "Facepunch.Rcon", "Facepunch.Raknet", "Facepunch.Sqlite", "Facepunch.System", "Facepunch.SteamNetworking",
            "Facepunch.Unity", "Facepunch.UnityEngine", "Facepunch.Nexus", "Facepunch.Ping", "UniTask",
            "UniTask.Addressables", "UniTask.DOTween", "UniTask.Linq", "UniTask.TextMeshPro", "Rust.Data",
            "Rust.FileSystem", "Rust.Global", "Rust.Harmony", "Rust.Localization", "Rust.Platform.Common",
            "Rust.Platform", "Rust.UI", "Rust.Workshop", "Rust.World", "Rust.Clans", "Rust.Clans.Local",
            // RefProxy, with Compiler.EnableProxy on (the default)
            "Carbon.Proxy"
        };

        // FerriteCompilation.Fix: 'using Ferrite;' after 'using UnityEngine;', on the same line.
        private static readonly Regex UnityImport = new Regex(@"^([ \t]*using[ \t]+UnityEngine[ \t]*;)", RegexOptions.Multiline);

        // ScriptLoader reads the lines that start exactly so, anywhere in the file.
        private static readonly Regex ReferenceLine = new Regex(@"^//[ \t]?Reference:(.*)$", RegexOptions.Multiline);

        private readonly Dictionary<string, MetadataReference> _references = new Dictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly string[] _libraryDirectories;
        private readonly string _serverBin;
        private readonly string _carbonLib;
        private readonly Dictionary<string, string> _extensions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _defines;
        private readonly CSharpParseOptions _parseOptions;
        private readonly CSharpCompilationOptions _compilationOptions;
        private readonly MethodInfo _translate;
        private readonly MethodInfo _mapType;
        private readonly Mono.Cecil.DefaultAssemblyResolver _resolver = new Mono.Cecil.DefaultAssemblyResolver();
        private Dictionary<string, string> _typeIndex;

        // What was set up, and what could not be: shown once, before the plugins.
        public List<string> Notes { get; } = new List<string>();
        public string CarbonVersion { get; private set; }

        public CarbonCheck(string[] runtimeFiles, string serverBin, string carbonManaged, string[] extensions, bool windowsServer)
        {
            _serverBin = serverBin;
            _carbonLib = System.IO.Path.Combine(carbonManaged, "lib");
            var modules = System.IO.Path.Combine(carbonManaged, "modules");
            var packages = System.IO.Path.Combine(carbonManaged, "packages");
            // ScriptCompilationThread._libraryDirectories, without local/preload/patched: the
            // publicized copies are made here, from bin.
            _libraryDirectories = new[] { _carbonLib, carbonManaged, serverBin, modules, packages };

            foreach (var folder in new[] { serverBin, carbonManaged, _carbonLib, packages })
                _resolver.AddSearchDirectory(folder);
            var runtimeFolders = runtimeFiles.Select(System.IO.Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in runtimeFolders) _resolver.AddSearchDirectory(folder);

            var carbon = System.IO.Path.Combine(carbonManaged, "Carbon.dll");
            CarbonVersion = AssemblyName.GetAssemblyName(carbon).Version.ToString();

            // The translator and the type map are Carbon's own, from its Oxide package, loaded
            // into the same context as this engine (it resolves Roslyn from Ferrite's bin). On a
            // Carbon server, where Oxide.Ext.FerritePort runs this check, Carbon has loaded the
            // package already, from its bytes: that copy is used, since loading the file again
            // into the same context fails.
            var oxidePackagePath = System.IO.Path.Combine(packages, "Carbon.Oxide.dll");
            var context = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(typeof(CarbonCheck).Assembly)
                          ?? System.Runtime.Loader.AssemblyLoadContext.Default;
            var oxidePackage = context.Assemblies.FirstOrDefault(a =>
                                   string.Equals(a.GetName().Name, "Carbon.Oxide", StringComparison.OrdinalIgnoreCase))
                               ?? context.LoadFromAssemblyPath(oxidePackagePath);
            _translate = oxidePackage.GetType("Oxide.Compatibility.OxideSourceTranslator", true)
                .GetMethod("Transform", BindingFlags.Public | BindingFlags.Static);
            _mapType = oxidePackage.GetType("Oxide.Compatibility.OxideTypeMap", true)
                .GetMethod("Map", BindingFlags.Public | BindingFlags.Static);

            // FerriteCompilation.Collect: .NET first, then bin; the first file of a name wins.
            var excluded = windowsServer ? "Facepunch.Steamworks.Posix" : "Facepunch.Steamworks.Win64";
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in runtimeFiles) AddFile(files, file, excluded);
            foreach (var file in System.IO.Directory.GetFiles(serverBin, "*.dll")) AddFile(files, file, excluded);

            var publicized = new HashSet<string>(PublicizedAssemblies, StringComparer.OrdinalIgnoreCase);
            foreach (var pair in files)
            {
                _paths[pair.Key] = pair.Value;
                if (!publicized.Contains(pair.Key))
                {
                    _references[pair.Key] = MetadataReference.CreateFromFile(pair.Value);
                    continue;
                }

                bool patched;
                var image = OxidePublicizer.Run(System.IO.File.ReadAllBytes(pair.Value), new[] { serverBin }, out patched);
                if (string.Equals(pair.Key, "Assembly-CSharp", StringComparison.OrdinalIgnoreCase))
                    image = AddCovalencePlayer(image, oxidePackagePath);
                _references[pair.Key] = MetadataReference.CreateFromImage(image, filePath: pair.Value);
            }

            // _addReferences: the whitelist, the proxy, the packages and the modules.
            foreach (var name in Whitelist) Inject(name);
            foreach (var file in System.IO.Directory.GetFiles(packages, "*.dll")) Inject(System.IO.Path.GetFileNameWithoutExtension(file));
            if (System.IO.Directory.Exists(modules))
                foreach (var file in System.IO.Directory.GetFiles(modules, "*.dll")) Inject(System.IO.Path.GetFileNameWithoutExtension(file));

            // The extensions, as Carbon converts them when it loads them.
            _typeIndex = BuildTypeIndex();
            foreach (var path in extensions)
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(path);
                _extensions[name] = path;
                try
                {
                    _references[name] = MetadataReference.CreateFromImage(PointOxideTypesAtCarbon(path), filePath: path);
                }
                catch (Exception ex)
                {
                    Notes.Add(name + ": its Oxide types could not be pointed at Carbon's (" + ex.Message + "); referenced as it is");
                    _references[name] = MetadataReference.CreateFromFile(path);
                }
            }

            // carbon/config.json (CARBON, RUST), the system, Carbon.Oxide (OXIDE_PUBLICIZED),
            // then Ferrite's own (FERRITE, NET11_0, ...).
            _defines = new List<string> { "CARBON", "RUST", windowsServer ? "WIN" : "UNIX", "OXIDE_PUBLICIZED" };
            _defines.AddRange(Ferrite.Mods.ModFix.Defines.Where(d => !_defines.Contains(d)));
            _parseOptions = new CSharpParseOptions(LanguageVersion.Preview).WithPreprocessorSymbols(_defines);
            _compilationOptions = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: true, nullableContextOptions: NullableContextOptions.Disable);
        }

        private static void AddFile(Dictionary<string, string> files, string file, string excluded)
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(file);
            // FerriteCompilation.IsExcluded
            if (name.Equals(excluded, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("ferrite-", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Ferrite.Mods.Analyzers", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Ferrite.Mods.CodeFixes", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
                || files.ContainsKey(name) || !IsAssembly(file))
                return;
            files[name] = file;
        }

        private static bool IsAssembly(string file)
        {
            try
            {
                using (var stream = System.IO.File.OpenRead(file))
                using (var reader = new System.Reflection.PortableExecutable.PEReader(stream))
                {
                    return reader.HasMetadata && System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(reader).IsAssembly;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void Inject(string name)
        {
            if (_references.ContainsKey(name)) return;
            foreach (var folder in _libraryDirectories)
            {
                var file = System.IO.Path.Combine(folder, name + ".dll");
                if (!System.IO.File.Exists(file) || !IsAssembly(file)) continue;
                _references[name] = MetadataReference.CreateFromFile(file);
                _paths[name] = file;
                return;
            }
        }

        private Mono.Cecil.AssemblyDefinition Read(byte[] image)
        {
            return Mono.Cecil.AssemblyDefinition.ReadAssembly(new System.IO.MemoryStream(image),
                new Mono.Cecil.ReaderParameters { AssemblyResolver = _resolver });
        }

        private static byte[] Write(Mono.Cecil.AssemblyDefinition assembly)
        {
            using (var output = new System.IO.MemoryStream())
            {
                assembly.Write(output);
                return output.ToArray();
            }
        }

        // Carbon.Oxide's PackageManifest: [assembly: InjectField("BasePlayer", "IPlayer",
        // typeof(Oxide.Core.Libraries.Covalence.IPlayer))], which Oxide plugins use.
        private byte[] AddCovalencePlayer(byte[] image, string oxidePackagePath)
        {
            using (var assembly = Read(image))
            {
                var module = assembly.MainModule;
                var basePlayer = module.GetType("BasePlayer");
                if (basePlayer == null || basePlayer.Fields.Any(f => f.Name == "IPlayer")) return image;

                var package = AssemblyName.GetAssemblyName(oxidePackagePath);
                var scope = new Mono.Cecil.AssemblyNameReference(package.Name, package.Version);
                module.AssemblyReferences.Add(scope);
                var type = new Mono.Cecil.TypeReference("Oxide.Core.Libraries.Covalence", "IPlayer", module, scope);
                basePlayer.Fields.Add(new Mono.Cecil.FieldDefinition("IPlayer", Mono.Cecil.FieldAttributes.Public, type));
                return Write(assembly);
            }
        }

        // Full name of every top-level type -> the assembly that defines it: Carbon's packages and
        // own assemblies first, then its libraries, the server and .NET.
        private Dictionary<string, string> BuildTypeIndex()
        {
            var index = new Dictionary<string, string>(StringComparer.Ordinal);
            var ordered = _paths.OrderBy(p => p.Value.IndexOf(_carbonLib, StringComparison.OrdinalIgnoreCase) >= 0 ? 1
                : p.Value.IndexOf(_serverBin, StringComparison.OrdinalIgnoreCase) >= 0 ? 2
                : p.Key.StartsWith("Carbon", StringComparison.OrdinalIgnoreCase) ? 0 : 3);
            foreach (var pair in ordered)
            {
                try
                {
                    using (var stream = System.IO.File.OpenRead(pair.Value))
                    using (var pe = new System.Reflection.PortableExecutable.PEReader(stream))
                    {
                        var reader = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
                        foreach (var handle in reader.TypeDefinitions)
                        {
                            var definition = reader.GetTypeDefinition(handle);
                            if (!definition.GetDeclaringType().IsNil) continue;
                            var space = reader.GetString(definition.Namespace);
                            var full = (space.Length > 0 ? space + "." : "") + reader.GetString(definition.Name);
                            if (!index.ContainsKey(full)) index[full] = pair.Key;
                        }
                    }
                }
                catch (Exception)
                {
                    // Not a readable assembly: nothing of it can be the target of a type.
                }
            }

            return index;
        }

        // What Carbon's Oxide assembly conversion does to an extension, as far as compiling
        // against it goes: every type it takes from an Oxide assembly is taken from the assembly
        // that defines it on Carbon, under Carbon's name where Carbon renamed it (OxideTypeMap).
        private byte[] PointOxideTypesAtCarbon(string path)
        {
            using (var assembly = Read(System.IO.File.ReadAllBytes(path)))
            {
                var module = assembly.MainModule;
                var scopes = new Dictionary<string, Mono.Cecil.AssemblyNameReference>(StringComparer.OrdinalIgnoreCase);
                foreach (var type in module.GetTypeReferences().ToList())
                {
                    var scope = type.Scope as Mono.Cecil.AssemblyNameReference;
                    if (type.DeclaringType != null || scope == null) continue;
                    if (!scope.Name.StartsWith("Oxide.", StringComparison.Ordinal) || scope.Name.StartsWith("Oxide.Ext.", StringComparison.Ordinal)) continue;

                    var full = string.IsNullOrEmpty(type.Namespace) ? type.Name : type.Namespace + "." + type.Name;
                    var target = (string)_mapType.Invoke(null, new object[] { full }) ?? full;
                    // Carbon declares some of them in the global namespace (Hash<TKey, TValue>).
                    var simple = target.Substring(target.LastIndexOf('.') + 1);
                    if (!_typeIndex.ContainsKey(target) && _typeIndex.ContainsKey(simple)) target = simple;

                    string owner;
                    if (!_typeIndex.TryGetValue(target, out owner)) continue;

                    Mono.Cecil.AssemblyNameReference reference;
                    if (!scopes.TryGetValue(owner, out reference))
                    {
                        reference = module.AssemblyReferences.FirstOrDefault(a => string.Equals(a.Name, owner, StringComparison.OrdinalIgnoreCase));
                        if (reference == null)
                        {
                            var identity = AssemblyName.GetAssemblyName(_paths[owner]);
                            reference = new Mono.Cecil.AssemblyNameReference(identity.Name, identity.Version) { PublicKeyToken = identity.GetPublicKeyToken() };
                            module.AssemblyReferences.Add(reference);
                        }
                        scopes[owner] = reference;
                    }

                    var dot = target.LastIndexOf('.');
                    type.Namespace = dot < 0 ? "" : target.Substring(0, dot);
                    type.Name = dot < 0 ? target : target.Substring(dot + 1);
                    type.Scope = reference;
                }

                return Write(assembly);
            }
        }

        // The source as Carbon compiles it, and for each of its lines the line of the given text
        // it comes from (0 for a line Carbon added).
        private string Prepare(string fileName, string text, out int[] lineMap)
        {
            var prepared = text;
            try
            {
                var fix = Ferrite.Mods.ModFix.FixSource(fileName, text, new Ferrite.Mods.SourceFixOptions { Defines = _defines.ToList() });
                prepared = UnityImport.Replace(fix.Text, "$1 using Ferrite;");
            }
            catch (Exception)
            {
                // Carbon compiles the file as it is when Ferrite's fixer fails.
            }

            var translated = (string)_translate.Invoke(null, new object[] { null, prepared, _parseOptions });
            if (translated != null) prepared = translated;

            prepared = MakePluginClassPartial(prepared);

            lineMap = MapLines(text, prepared);
            return prepared;
        }

        // ScriptCompilationThread makes the plugin's class (the one with [Info], in a namespace)
        // partial before compiling it, so that its generated part can join: a second part the
        // script adds compiles only then. 'partial' goes before 'class', on the same line.
        private string MakePluginClassPartial(string text)
        {
            var root = CSharpSyntaxTree.ParseText(text, _parseOptions).GetCompilationUnitRoot();
            var plugin = root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c =>
                c.Parent is BaseNamespaceDeclarationSyntax
                && c.AttributeLists.SelectMany(l => l.Attributes).Any(a =>
                {
                    var name = a.Name.ToString();
                    return name == "Info" || name == "InfoAttribute" || name.EndsWith(".Info", StringComparison.Ordinal);
                }));
            if (plugin == null || plugin.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))) return text;
            return text.Insert(plugin.Keyword.SpanStart, "partial ");
        }

        /// <summary>
        /// Pairs the lines of Carbon's source with those of the converted file. Carbon's
        /// translator rewrites names within their line, adds 'using X = global::Carbon...;' lines
        /// and drops the 'using' lines of Oxide namespaces it no longer has: the two are walked
        /// together, skipping on either side the lines that only one has.
        /// </summary>
        // A 'using' alias the translator writes: one per type of an Oxide namespace the file
        // imports (37 for Oxide.Game.Rust.Cui), each on a line of its own.
        private static readonly Regex TranslatorAlias = new Regex(@"^\s*using\s+@?\w+\s*=\s*global::");

        // How far to look for the line that comes next on the other side.
        private const int MapLookahead = 64;

        private static int[] MapLines(string before, string after)
        {
            var original = before.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
            var changed = after.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
            var map = new int[changed.Length];
            var i = 0;
            for (var j = 0; j < changed.Length; j++)
            {
                if (i >= original.Length) break;
                if (changed[j] == original[i])
                {
                    map[j] = ++i;
                    continue;
                }

                if (TranslatorAlias.IsMatch(changed[j])) continue;

                // Lines only the original has, a dropped 'using': the same line comes further down.
                var dropped = 0;
                for (var ahead = 1; ahead <= MapLookahead && i + ahead < original.Length; ahead++)
                {
                    if (changed[j] == original[i + ahead]) { dropped = ahead; break; }
                }
                if (dropped > 0)
                {
                    i += dropped;
                    map[j] = ++i;
                    continue;
                }

                // A line only Carbon has: the original one comes further down on Carbon's side.
                var added = false;
                for (var ahead = 1; ahead <= MapLookahead && j + ahead < changed.Length; ahead++)
                {
                    if (changed[j + ahead] == original[i]) { added = true; break; }
                }
                if (added) continue;

                // Otherwise the same line, rewritten in place.
                map[j] = ++i;
            }

            return map;
        }

        public List<PluginError> Check(string fileName, string text, string[] extraSources)
        {
            int[] lineMap;
            var prepared = Prepare(fileName, text, out lineMap);
            var tree = CSharpSyntaxTree.ParseText(prepared, _parseOptions, fileName);
            var trees = new List<SyntaxTree> { tree };
            for (var index = 0; index < extraSources.Length; index++)
            {
                int[] ignored;
                var name = "requires" + index + ".cs";
                trees.Add(CSharpSyntaxTree.ParseText(Prepare(name, extraSources[index], out ignored), _parseOptions, name));
            }

            // '// Reference: X': ScriptCompilationThread looks in the extensions, then in
            // carbon/managed/lib, then in the server's bin.
            var references = _references.Values.ToList();
            foreach (var source in new[] { prepared }.Concat(extraSources))
            {
                foreach (Match match in ReferenceLine.Matches(source))
                {
                    var name = match.Groups[1].Value.Trim();
                    if (name.Length == 0 || _references.ContainsKey(name)) continue;
                    string extension;
                    if (_extensions.TryGetValue(name, out extension)) continue;
                    var file = new[] { _carbonLib, _serverBin }.Select(f => System.IO.Path.Combine(f, name + ".dll")).FirstOrDefault(System.IO.File.Exists);
                    if (file != null) references.Add(MetadataReference.CreateFromFile(file));
                }
            }

            var compilation = CSharpCompilation.Create("CarbonPluginCheck", trees, references, _compilationOptions);
            var errors = new List<PluginError>();
            foreach (var diagnostic in compilation.GetDiagnostics()
                         .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree == tree)
                         .OrderBy(d => d.Location.SourceSpan.Start))
            {
                var position = diagnostic.Location.GetLineSpan().StartLinePosition;
                var line = position.Line < lineMap.Length ? lineMap[position.Line] : 0;
                errors.Add(new PluginError
                {
                    Id = diagnostic.Id,
                    Line = line,
                    Column = position.Character + 1,
                    Message = diagnostic.GetMessage(CultureInfo.InvariantCulture)
                });
            }

            return errors;
        }
    }
}
