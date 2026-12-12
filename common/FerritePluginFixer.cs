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

            return result;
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
}
