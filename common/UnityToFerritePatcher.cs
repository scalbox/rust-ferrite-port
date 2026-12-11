using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace RustFerritePort
{
    /// <summary>
    /// Resolver that looks for assemblies only in the given folders, in the given order.
    /// Cecil's default one would also look in the GAC and in pwsh's runtime, and the check
    /// would answer for an environment that is not Ferrite's.
    /// </summary>
    public sealed class DirectoryResolver : IAssemblyResolver
    {
        private readonly string[] _dirs;
        private readonly Dictionary<string, AssemblyDefinition> _cache =
            new Dictionary<string, AssemblyDefinition>(StringComparer.OrdinalIgnoreCase);

        public DirectoryResolver(IEnumerable<string> dirs)
        {
            _dirs = dirs.Where(Directory.Exists).ToArray();
        }

        /// <summary>Path of the file that contains the assembly, or null if no folder has it.</summary>
        public string Locate(string name)
        {
            foreach (var dir in _dirs)
            {
                var file = Path.Combine(dir, name + ".dll");
                if (File.Exists(file)) return file;
            }
            return null;
        }

        public AssemblyDefinition Resolve(AssemblyNameReference name)
        {
            return Resolve(name, new ReaderParameters());
        }

        public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
        {
            AssemblyDefinition cached;
            if (_cache.TryGetValue(name.Name, out cached)) return cached;

            // The version is ignored on purpose: only what is actually on the server counts.
            AssemblyDefinition assembly = null;
            var file = Locate(name.Name);
            if (file != null)
            {
                assembly = AssemblyDefinition.ReadAssembly(file, new ReaderParameters
                {
                    AssemblyResolver = this,
                    ReadingMode = ReadingMode.Deferred,
                    InMemory = true
                });
            }

            // "Not found" is cached too: MetadataResolver treats null as unresolved.
            _cache[name.Name] = assembly;
            return assembly;
        }

        public void Dispose()
        {
            foreach (var assembly in _cache.Values)
            {
                if (assembly != null) assembly.Dispose();
            }
            _cache.Clear();
        }
    }

    /// <summary>Outcome of the conversion, printed by the PowerShell script.</summary>
    public sealed class PatchReport
    {
        public readonly List<string> Mapped = new List<string>();
        public readonly List<string> Neutralized = new List<string>();
        public readonly List<string> Stubbed = new List<string>();
        public readonly List<string> Relocated = new List<string>();
        public readonly List<string> Retargeted = new List<string>();
        public readonly List<string> AccessGranted = new List<string>();
        public readonly List<string> Dropped = new List<string>();
        public readonly List<string> AttributeFixes = new List<string>();
        public readonly List<string> VersionUpdates = new List<string>();
        public readonly List<string> RemovedReferences = new List<string>();
        public readonly List<string> Unresolved = new List<string>();
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> StringHits = new List<string>();
        public readonly List<string> Resources = new List<string>();
        public int TypeReferencesChecked;
        public int MemberReferencesChecked;
        public int UnityReferencesFound;
        public int Unnested;
        public int Opened;
        public bool Written;
    }

    public static class UnityToFerritePatcher
    {
        private static bool IsUnityName(string scopeName)
        {
            return scopeName.StartsWith("UnityEngine", StringComparison.Ordinal)
                || scopeName.StartsWith("Unity.", StringComparison.Ordinal);
        }

        /// <summary>Scope of the assembly the type belongs to: for a nested type, that of the outermost type.</summary>
        private static IMetadataScope RootScope(TypeReference type)
        {
            while (type.DeclaringType != null) type = type.DeclaringType;
            return type.Scope;
        }

        private static bool IsUnity(TypeReference type)
        {
            var scope = RootScope(type);
            return scope != null && IsUnityName(scope.Name);
        }

        /// <summary>Key used to match Unity and Ferrite types: the name, with the path of the enclosing types.</summary>
        private static string Key(TypeReference type)
        {
            return type.DeclaringType != null ? Key(type.DeclaringType) + "/" + type.Name : type.Name;
        }

        private static string RootNamespace(TypeReference type)
        {
            while (type.DeclaringType != null) type = type.DeclaringType;
            return type.Namespace;
        }

        /// <summary>Ferrite namespace expected for a Unity namespace: UnityEngine.Networking becomes Ferrite.Networking.</summary>
        private static string MapNamespace(string unityNamespace)
        {
            if (unityNamespace == "UnityEngine") return "Ferrite";
            if (unityNamespace.StartsWith("UnityEngine.", StringComparison.Ordinal))
                return "Ferrite." + unityNamespace.Substring("UnityEngine.".Length);
            if (unityNamespace.StartsWith("Unity.", StringComparison.Ordinal))
                return "Ferrite." + unityNamespace.Substring("Unity.".Length);
            return unityNamespace;
        }

        private static string Describe(TypeReference type)
        {
            var scope = RootScope(type);
            return (scope != null ? scope.Name : "?") + "::" + type.FullName;
        }

        public static PatchReport Run(string inputPath, string outputPath, string[] searchDirs,
            string ferriteBin, string unityManaged, string runtimeDir, bool write, bool allowUnresolved)
        {
            var report = new PatchReport();
            using (var ferriteResolver = new DirectoryResolver(searchDirs))
            using (var unityResolver = new DirectoryResolver(new[] { unityManaged }))
            {
                var unityMetadata = new MetadataResolver(unityResolver);

                // Read from memory: the original file stays unlocked and is never rewritten.
                var module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(inputPath)),
                    new ReaderParameters { AssemblyResolver = ferriteResolver, ReadingMode = ReadingMode.Immediate });
                try
                {
                    Patch(module, report, ferriteResolver, unityMetadata, ferriteBin, runtimeDir);

                    if (write)
                    {
                        if (report.Errors.Count > 0)
                        {
                            // Nothing to write: the errors are already in the report.
                        }
                        else if (report.Unresolved.Count > 0 && !allowUnresolved)
                        {
                            // Same here: the script explains that -AllowUnresolved is needed.
                        }
                        else
                        {
                            // The strong-name signature is no longer valid after the change. CoreCLR
                            // does not check it, but a flag that lies is worse than no flag.
                            module.Attributes &= ~ModuleAttributes.StrongNameSigned;
                            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
                            module.Write(outputPath);
                            report.Written = true;
                        }
                    }
                }
                finally
                {
                    module.Dispose();
                }
            }
            return report;
        }

        private static void Patch(ModuleDefinition module, PatchReport report, DirectoryResolver ferriteResolver,
            MetadataResolver unityMetadata, string ferriteBin, string runtimeDir)
        {
            // --- 0. Types nested in <Module> --------------------------------------------------
            // Some obfuscators nest their types inside <Module>, the global type. Mono accepts
            // it; CoreCLR does not put <Module> in the type table and rejects the assembly at
            // load time with "Enclosing type(s) not found". This applies to the unconverted
            // original too, and Ferrite's fixer does not repair it.
            UnnestFromModule(module, report);

            // --- Index of the Ferrite types, by name ------------------------------------------
            var index = new Dictionary<string, List<TypeDefinition>>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(ferriteBin, "Ferrite.*.dll"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var assembly = ferriteResolver.Resolve(new AssemblyNameReference(name, new Version(0, 0, 0, 0)));
                if (assembly == null) continue;
                foreach (var type in assembly.MainModule.GetTypes())
                {
                    List<TypeDefinition> list;
                    if (!index.TryGetValue(Key(type), out list)) index[Key(type)] = list = new List<TypeDefinition>();
                    list.Add(type);
                }
            }

            // Types Ferrite's Assembly-CSharp actually uses: among types with the same name, it
            // is the right counterpart, because it is the one the game's signatures expect.
            var gameUses = new HashSet<string>(StringComparer.Ordinal);
            var game = ferriteResolver.Resolve(new AssemblyNameReference("Assembly-CSharp", new Version(0, 0, 0, 0)));
            if (game != null)
            {
                foreach (var reference in game.MainModule.GetTypeReferences())
                {
                    var scope = RootScope(reference);
                    if (scope != null) gameUses.Add(scope.Name + "::" + reference.FullName);
                }
            }

            // --- 1. Decision: Ferrite counterpart or neutralization ---------------------------
            var unityTypes = module.GetTypeReferences().Where(IsUnity).ToList();
            report.UnityReferencesFound = unityTypes.Count;

            var mapped = new Dictionary<TypeReference, TypeDefinition>();
            var unmapped = new HashSet<TypeReference>();
            var mappedByName = new Dictionary<string, TypeDefinition>(StringComparer.Ordinal);
            var unmappedByName = new HashSet<string>(StringComparer.Ordinal);

            foreach (var reference in unityTypes)
            {
                var original = ResolveOriginal(reference, unityMetadata);
                if (original == null)
                {
                    report.Errors.Add("Unity type missing from the Unity folder too, cannot tell what it was: " + Describe(reference));
                    continue;
                }

                List<TypeDefinition> candidates;
                index.TryGetValue(Key(reference), out candidates);
                var sameKind = (candidates ?? new List<TypeDefinition>())
                    .Where(c => c.IsValueType == original.IsValueType && c.IsInterface == original.IsInterface && c.IsEnum == original.IsEnum)
                    .ToList();

                if (candidates != null && candidates.Count > 0 && sameKind.Count == 0)
                {
                    report.Errors.Add("Ferrite counterpart of a different kind (struct/class/interface/enum): " + Describe(reference)
                        + " -> " + string.Join(", ", candidates.Select(c => c.Module.Assembly.Name.Name + "::" + c.FullName)));
                    continue;
                }

                var choice = Pick(sameKind, MapNamespace(RootNamespace(reference)), gameUses);
                if (choice == null && sameKind.Count > 1)
                {
                    report.Errors.Add("Several possible Ferrite counterparts for " + Describe(reference) + ": "
                        + string.Join(", ", sameKind.Select(c => c.Module.Assembly.Name.Name + "::" + c.FullName)));
                    continue;
                }

                if (choice != null)
                {
                    mapped[reference] = choice;
                    mappedByName[reference.FullName] = choice;
                    report.Mapped.Add(Describe(reference) + "  ->  " + choice.Module.Assembly.Name.Name + "::" + choice.FullName);
                    continue;
                }

                // No counterpart: the type is neutralized, but only where that can be done without breaking types.
                if (original.IsValueType)
                {
                    report.Errors.Add("Unity struct with no Ferrite counterpart, cannot be neutralized: " + Describe(reference));
                    continue;
                }
                var dependent = module.GetTypes().FirstOrDefault(t => t.BaseType == reference || t.Interfaces.Any(i => i.InterfaceType == reference));
                if (dependent != null)
                {
                    report.Errors.Add("Unity type with no Ferrite counterpart used as base type or interface by " + dependent.FullName + ": " + Describe(reference));
                    continue;
                }
                unmapped.Add(reference);
                unmappedByName.Add(reference.FullName);
                report.Neutralized.Add(Describe(reference) + "  ->  System.Object");
            }

            // --- 2. Retargeting the type references -------------------------------------------
            // The objects of the TypeRef table are modified: the signatures, fields, local
            // variables and generic arguments that cite them follow on their own.
            foreach (var pair in mapped)
            {
                var reference = pair.Key;
                var target = pair.Value;
                if (reference.DeclaringType == null)
                {
                    // For a nested type, Scope is that of the enclosing type, which has its own dictionary entry.
                    reference.Namespace = target.Namespace;
                    reference.Scope = AssemblyReference(module, target.Module.Assembly.Name);
                }
                reference.IsValueType = target.IsValueType;
            }
            foreach (var reference in unmapped)
            {
                reference.DeclaringType = null;
                reference.Namespace = "System";
                reference.Name = "Object";
                reference.Scope = module.TypeSystem.CoreLibrary;
                reference.IsValueType = false;
            }

            // --- 3. Attribute arguments -------------------------------------------------------
            // typeof(...) and enums inside an attribute are stored as strings in the blob, not
            // as type references: step 2 does not see them.
            FixAttributes(module, report, mappedByName, unmappedByName);

            // --- 3b. .NET library types that live elsewhere on .NET 11 ------------------------
            // An extension compiled against Mono looks, for example, for
            // ValueWebSocketReceiveResult in System: on Mono it is there, but the System.dll of
            // .NET 11 does not forward it (only netstandard.dll does). Without this step loading
            // succeeds and the type goes missing only when the code that uses it runs: a
            // TypeLoadException at runtime, which Ferrite's fixer does not report because it
            // looks only at Unity types.
            RetargetRuntimeTypes(module, report, runtimeDir);

            // --- 4. Method bodies: check and no-op --------------------------------------------
            var resolved = new Dictionary<string, bool>(StringComparer.Ordinal);
            var stubbedNames = new HashSet<string>(StringComparer.Ordinal);
            var reportedNames = new HashSet<string>(StringComparer.Ordinal);
            var handledNames = new HashSet<string>(StringComparer.Ordinal);
            var droppedTypes = new HashSet<string>(StringComparer.Ordinal);

            foreach (var type in module.GetTypes())
            {
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    var body = method.Body;
                    var simplified = false;

                    foreach (var instruction in body.Instructions.ToList())
                    {
                        var text = instruction.Operand as string;
                        if (instruction.OpCode.Code == Code.Ldstr && text != null
                            && (text.Contains("UnityEngine") || text.Contains("Unity.Mathematics")))
                        {
                            report.StringHits.Add(method.FullName + ": \"" + text + "\"");
                            continue;
                        }

                        var member = instruction.Operand as MemberReference;
                        if (member == null || member is TypeReference || member is MethodDefinition || member is FieldDefinition) continue;
                        if (Resolves(member, resolved)) continue;

                        var called = member as MethodReference;
                        if (called != null && !Involves(member, unmapped))
                        {
                            var relocated = RelocateOperator(called);
                            if (relocated != null)
                            {
                                instruction.Operand = module.ImportReference(relocated);
                                handledNames.Add(member.FullName);
                                report.Relocated.Add(member.FullName + "  ->  " + relocated.FullName);
                                continue;
                            }
                            if (DropMissingConverter(instruction, called, unityMetadata))
                            {
                                handledNames.Add(member.FullName);
                                droppedTypes.Add(called.DeclaringType.FullName);
                                report.Dropped.Add(method.FullName + "  :  " + called.DeclaringType.FullName + " (addition to the converters removed)");
                                continue;
                            }
                        }

                        if (!Involves(member, unmapped))
                        {
                            if (reportedNames.Add(member.FullName))
                                report.Unresolved.Add(member.FullName + "    (in " + method.FullName + ")");
                            continue;
                        }

                        if (!simplified)
                        {
                            // The inserted instructions could push a branch beyond its short form.
                            body.SimplifyMacros();
                            simplified = true;
                        }
                        string error = Stub(body, instruction, member, unmapped);
                        if (error != null)
                        {
                            report.Errors.Add(error + ": " + member.FullName + "    (in " + method.FullName + ")");
                            continue;
                        }
                        stubbedNames.Add(member.FullName);
                        report.Stubbed.Add(method.FullName + "  :  " + member.FullName);
                    }

                    if (simplified) body.OptimizeMacros();
                }
            }

            // --- 5. Checking everything else --------------------------------------------------
            // Signatures of the module's own members, base types, interfaces, overrides,
            // attribute constructors.
            foreach (var reference in module.GetTypeReferences())
            {
                report.TypeReferencesChecked++;
                if (IsUnity(reference))
                {
                    report.Errors.Add("Unity reference left after retargeting: " + Describe(reference));
                    continue;
                }
                // A removed converter stays in the TypeRef table that was read, but nothing cites it any more.
                if (droppedTypes.Contains(reference.FullName) && !StillUsed(module, reference.FullName)) continue;
                TypeDefinition definition = null;
                try { definition = reference.Resolve(); }
                catch (Exception) { }
                if (definition == null && reportedNames.Add(Describe(reference)))
                    report.Unresolved.Add("type " + Describe(reference));
            }
            foreach (var member in module.GetMemberReferences())
            {
                report.MemberReferencesChecked++;
                if (stubbedNames.Contains(member.FullName) || handledNames.Contains(member.FullName) || Resolves(member, resolved)) continue;
                if (reportedNames.Add(member.FullName)) report.Unresolved.Add(member.FullName);
            }

            // --- 5b. Access to non-public types and members -----------------------------------
            // Extensions for Oxide on Unity are compiled against a publicized Assembly-CSharp,
            // and Mono does not check access. On Ferrite, Assembly-CSharp is the real one, and
            // CoreCLR rejects a type that implements an internal interface ("attempting to
            // implement an inaccessible interface") or a method that touches a private member
            // (MethodAccessException). IgnoresAccessChecksTo is the way CoreCLR offers to
            // declare that access.
            GrantAccessToNonPublic(module, report);

            // --- 6. Assembly references -------------------------------------------------------
            foreach (var reference in module.AssemblyReferences.ToList())
            {
                if (IsUnityName(reference.Name))
                {
                    var stillUsed = module.GetTypeReferences().Any(t => RootScope(t) == reference);
                    if (!stillUsed)
                    {
                        module.AssemblyReferences.Remove(reference);
                        report.RemovedReferences.Add(reference.Name);
                    }
                    continue;
                }

                var file = ferriteResolver.Locate(reference.Name);
                if (file == null)
                {
                    report.Unresolved.Add("assembly " + reference.Name + " " + reference.Version + " (missing from Ferrite and from the runtime)");
                    continue;
                }

                // The runtime facades (mscorlib, netstandard, System.*) have versions of their own
                // and must be left alone; only the Ferrite and Oxide assemblies are aligned.
                if (file.StartsWith(runtimeDir, StringComparison.OrdinalIgnoreCase)) continue;

                var actual = ferriteResolver.Resolve(reference);
                if (actual != null && actual.Name.Version != reference.Version)
                {
                    report.VersionUpdates.Add(reference.Name + "  " + reference.Version + " -> " + actual.Name.Version);
                    reference.Version = actual.Name.Version;
                }
            }

            // --- 7. Embedded resources --------------------------------------------------------
            // An embedded assembly (e.g. Costura) is loaded at runtime and does not go through here.
            foreach (var resource in module.Resources)
            {
                var name = resource.Name.ToLowerInvariant();
                if (name.EndsWith(".dll") || name.EndsWith(".dll.compressed") || name.Contains("costura"))
                    report.Resources.Add(resource.Name);
            }
        }

        /// <summary>
        /// Resolves a type in the original Unity environment. For a nested type
        /// <c>MetadataResolver.Resolve</c> cannot be used: Cecil resolves the enclosing type with
        /// the module's resolver, that is the Ferrite one, and the Unity enclosing type is not there.
        /// </summary>
        private static TypeDefinition ResolveOriginal(TypeReference type, MetadataResolver unityMetadata)
        {
            if (type.DeclaringType == null) return unityMetadata.Resolve(type);
            var container = ResolveOriginal(type.DeclaringType, unityMetadata);
            return container == null ? null : container.NestedTypes.FirstOrDefault(n => n.Name == type.Name);
        }

        /// <summary>
        /// A conversion operator can live in either of the two types it converts between:
        /// Unity declares it on float2, Ferrite on Vector2. Looks for the same operator, with the
        /// same signature, on the other types of the signature and returns the one found.
        /// </summary>
        private static MethodDefinition RelocateOperator(MethodReference method)
        {
            if (method.HasThis || !(method.Name == "op_Implicit" || method.Name == "op_Explicit")) return null;

            var signature = method.ReturnType.FullName + "(" + string.Join(",", method.Parameters.Select(p => p.ParameterType.FullName)) + ")";
            var owners = new[] { method.ReturnType }.Concat(method.Parameters.Select(p => p.ParameterType))
                .Where(t => t.FullName != method.DeclaringType.FullName)
                .GroupBy(t => t.FullName).Select(g => g.First());

            foreach (var owner in owners)
            {
                TypeDefinition definition = null;
                try { definition = owner.Resolve(); }
                catch (Exception) { }
                if (definition == null) continue;

                var match = definition.Methods.FirstOrDefault(m => m.Name == method.Name && m.IsStatic
                    && m.ReturnType.FullName + "(" + string.Join(",", m.Parameters.Select(p => p.ParameterType.FullName)) + ")" == signature);
                if (match != null) return match;
            }
            return null;
        }

        /// <summary>
        /// Oxide for Unity adds converters of its own to Newtonsoft (e.g. HashSetConverter) that
        /// Ferrite's Newtonsoft 13 does not have, because it handles those types itself. If the
        /// missing converter is only created and added to a converter collection, the addition
        /// is removed: <c>newobj</c> becomes <c>nop</c> and <c>Add</c> becomes <c>pop</c>, which
        /// discards the collection already on the stack. Adding a no-op instead would leave a
        /// null in the list, and Newtonsoft would fail on every serialization.
        /// </summary>
        private static bool DropMissingConverter(Instruction instruction, MethodReference method, MetadataResolver unityMetadata)
        {
            if (instruction.OpCode.Code != Code.Newobj || method.Parameters.Count != 0) return false;

            var original = ResolveOriginal(method.DeclaringType, unityMetadata);
            var isConverter = false;
            for (var type = original; type != null && !isConverter; )
            {
                isConverter = type.BaseType != null && type.BaseType.FullName == "Newtonsoft.Json.JsonConverter";
                type = type.BaseType == null ? null : ResolveOriginal(type.BaseType, unityMetadata);
            }
            if (!isConverter) return false;

            var next = instruction.Next;
            var add = next == null ? null : next.Operand as MethodReference;
            if (add == null || (next.OpCode.Code != Code.Callvirt && next.OpCode.Code != Code.Call) || add.Name != "Add"
                || add.Parameters.Count != 1 || add.ReturnType.MetadataType != MetadataType.Void
                || add.DeclaringType.FullName.IndexOf("<Newtonsoft.Json.JsonConverter>", StringComparison.Ordinal) < 0)
                return false;

            instruction.OpCode = OpCodes.Nop;
            instruction.Operand = null;
            next.OpCode = OpCodes.Pop;
            next.Operand = null;
            return true;
        }

        /// <summary>True if something in the module still cites the type with this full name.</summary>
        private static bool StillUsed(ModuleDefinition module, string fullName)
        {
            foreach (var type in module.GetTypes())
            {
                if (type.BaseType != null && type.BaseType.FullName == fullName) return true;
                if (type.Fields.Any(f => f.FieldType.FullName.Contains(fullName))) return true;
                foreach (var method in type.Methods)
                {
                    if (method.ReturnType.FullName.Contains(fullName)) return true;
                    if (method.Parameters.Any(p => p.ParameterType.FullName.Contains(fullName))) return true;
                    if (!method.HasBody) continue;
                    if (method.Body.Variables.Any(v => v.VariableType.FullName.Contains(fullName))) return true;
                    foreach (var instruction in method.Body.Instructions)
                    {
                        var typeOperand = instruction.Operand as TypeReference;
                        var memberOperand = instruction.Operand as MemberReference;
                        if (typeOperand != null && typeOperand.FullName.Contains(fullName)) return true;
                        if (typeOperand == null && memberOperand != null && memberOperand.FullName.Contains(fullName)) return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Picks the Ferrite counterpart among candidates of the same kind: first the matching
        /// namespace, then the one the game uses, then the one outside the Stubs assemblies.
        /// Returns null if there is no candidate or if more than one is left.
        /// </summary>
        private static TypeDefinition Pick(List<TypeDefinition> candidates, string expectedNamespace, HashSet<string> gameUses)
        {
            if (candidates.Count == 0) return null;
            if (candidates.Count == 1) return candidates[0];

            IEnumerable<TypeDefinition> pool = candidates;
            var byNamespace = candidates.Where(c => RootNamespace(c) == expectedNamespace).ToList();
            if (byNamespace.Count == 1) return byNamespace[0];
            if (byNamespace.Count > 1) pool = byNamespace;

            var byGame = pool.Where(c => gameUses.Contains(c.Module.Assembly.Name.Name + "::" + c.FullName)).ToList();
            if (byGame.Count == 1) return byGame[0];
            if (byGame.Count > 1) pool = byGame;

            var real = pool.Where(c => c.Module.Assembly.Name.Name.IndexOf("Stubs", StringComparison.Ordinal) < 0).ToList();
            return real.Count == 1 ? real[0] : null;
        }

        /// <summary>
        /// Moves to the top level the types nested directly in <c>&lt;Module&gt;</c>. The nested
        /// visibility becomes the equivalent top-level one: public stays public, all others
        /// become internal to the assembly. A type inside <c>&lt;Module&gt;</c> could use its
        /// private members; to keep that access, the non-public members of
        /// <c>&lt;Module&gt;</c> become internal.
        /// </summary>
        private static void UnnestFromModule(ModuleDefinition module, PatchReport report)
        {
            var global = module.Types.FirstOrDefault(t => t.Name == "<Module>" && t.Namespace.Length == 0);
            if (global == null || !global.HasNestedTypes) return;

            var topLevel = new HashSet<string>(module.Types.Select(t => t.Namespace + "." + t.Name), StringComparer.Ordinal);
            foreach (var nested in global.NestedTypes.ToList())
            {
                var key = nested.Namespace + "." + nested.Name;
                if (!topLevel.Add(key))
                {
                    report.Errors.Add("Type nested in <Module> with the same name as a top-level type: " + nested.FullName);
                    continue;
                }

                var visibility = nested.Attributes & TypeAttributes.VisibilityMask;
                nested.Attributes &= ~TypeAttributes.VisibilityMask;
                nested.Attributes |= visibility == TypeAttributes.NestedPublic ? TypeAttributes.Public : TypeAttributes.NotPublic;

                // Removing the type from the collection also clears DeclaringType.
                global.NestedTypes.Remove(nested);
                module.Types.Add(nested);
                report.Unnested++;
            }

            foreach (var field in global.Fields)
            {
                var access = field.Attributes & FieldAttributes.FieldAccessMask;
                if (access != FieldAttributes.Public && access != FieldAttributes.Assembly)
                {
                    field.Attributes = (field.Attributes & ~FieldAttributes.FieldAccessMask) | FieldAttributes.Assembly;
                    report.Opened++;
                }
            }
            foreach (var method in global.Methods)
            {
                var access = method.Attributes & MethodAttributes.MemberAccessMask;
                if (access != MethodAttributes.Public && access != MethodAttributes.Assembly)
                {
                    method.Attributes = (method.Attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Assembly;
                    report.Opened++;
                }
            }
        }

        private const string IgnoresAccessChecksTo = "System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute";

        /// <summary>True if the type is visible from another assembly: public, and so is every enclosing type.</summary>
        private static bool IsVisible(TypeDefinition type)
        {
            for (; type != null; type = type.DeclaringType)
            {
                if (type.DeclaringType == null ? !type.IsPublic : !type.IsNestedPublic) return false;
            }
            return true;
        }

        /// <summary>
        /// True if <paramref name="caller"/>, from another assembly, can use the member: public
        /// in a visible type, or protected and called from a type that derives from the
        /// declaring type (or is nested in a type that derives from it).
        /// </summary>
        private static bool IsAccessible(IMemberDefinition member, TypeDefinition caller)
        {
            var method = member as MethodDefinition;
            var field = member as FieldDefinition;
            bool isPublic, isFamily;
            if (method != null)
            {
                isPublic = method.IsPublic;
                isFamily = method.IsFamily || method.IsFamilyOrAssembly;
            }
            else if (field != null)
            {
                isPublic = field.IsPublic;
                isFamily = field.IsFamily || field.IsFamilyOrAssembly;
            }
            else return true;

            if (!isPublic && !isFamily) return false;
            if (isPublic && IsVisible(member.DeclaringType)) return true;
            if (!isFamily) return false;
            if (!IsVisible(member.DeclaringType)) return false;

            for (var outer = caller; outer != null; outer = outer.DeclaringType)
            {
                if (DerivesFrom(outer, member.DeclaringType)) return true;
            }
            return false;
        }

        private static bool DerivesFrom(TypeDefinition type, TypeDefinition target)
        {
            for (var current = type; current != null; )
            {
                if (current.FullName == target.FullName && current.Module.Assembly.Name.Name == target.Module.Assembly.Name.Name)
                    return true;
                if (current.BaseType == null) return false;
                try { current = current.BaseType.Resolve(); }
                catch (Exception) { return false; }
            }
            return false;
        }

        private static void NoteNonPublic(IMetadataScope scope, string what, Dictionary<string, List<string>> found)
        {
            var assembly = scope as AssemblyNameReference;
            if (assembly == null) return; // Same module: the access is already legal.
            List<string> list;
            if (!found.TryGetValue(assembly.Name, out list)) found[assembly.Name] = list = new List<string>();
            if (list.Count < 5 && !list.Contains(what)) list.Add(what);
        }

        private static void GrantAccessToNonPublic(ModuleDefinition module, PatchReport report)
        {
            var found = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            foreach (var reference in module.GetTypeReferences())
            {
                TypeDefinition definition = null;
                try { definition = reference.Resolve(); }
                catch (Exception) { }
                if (definition != null && !IsVisible(definition))
                    NoteNonPublic(RootScope(reference), "type " + definition.FullName, found);
            }

            // The method bodies are inspected, not the MemberRef table: for a protected member
            // what matters is who uses it, because it is legal only from a type that derives
            // from the declaring type.
            foreach (var type in module.GetTypes())
            {
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (var instruction in method.Body.Instructions)
                    {
                        var member = instruction.Operand as MemberReference;
                        if (member == null || member is TypeReference || member is IMemberDefinition) continue;

                        IMemberDefinition definition = null;
                        try
                        {
                            var calledMethod = member as MethodReference;
                            var field = member as FieldReference;
                            if (calledMethod != null) definition = calledMethod.Resolve();
                            else if (field != null) definition = field.Resolve();
                        }
                        catch (Exception) { }
                        if (definition == null || definition.DeclaringType.Module == module) continue;

                        if (!IsAccessible(definition, type))
                            NoteNonPublic(RootScope(member.DeclaringType), member.FullName, found);
                    }
                }
            }

            if (found.Count == 0) return;

            var attributeType = module.Types.FirstOrDefault(t => t.FullName == IgnoresAccessChecksTo);
            MethodDefinition constructor;
            if (attributeType == null)
            {
                // CoreCLR looks the attribute up by name, and wants it defined in the assembly itself.
                var baseType = new TypeReference("System", "Attribute", module, module.TypeSystem.CoreLibrary);
                attributeType = new TypeDefinition("System.Runtime.CompilerServices", "IgnoresAccessChecksToAttribute",
                    TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit | TypeAttributes.Class,
                    module.ImportReference(baseType));

                constructor = new MethodDefinition(".ctor",
                    MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
                    module.TypeSystem.Void);
                constructor.Parameters.Add(new ParameterDefinition("assemblyName", ParameterAttributes.None, module.TypeSystem.String));
                var il = constructor.Body.GetILProcessor();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, new MethodReference(".ctor", module.TypeSystem.Void, attributeType.BaseType) { HasThis = true });
                il.Emit(OpCodes.Ret);
                attributeType.Methods.Add(constructor);
                module.Types.Add(attributeType);
            }
            else
            {
                constructor = attributeType.Methods.First(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 1);
            }

            var existing = new HashSet<string>(module.Assembly.CustomAttributes
                .Where(a => a.AttributeType.FullName == IgnoresAccessChecksTo && a.ConstructorArguments.Count == 1)
                .Select(a => a.ConstructorArguments[0].Value as string), StringComparer.Ordinal);

            foreach (var pair in found.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (existing.Add(pair.Key))
                {
                    var attribute = new CustomAttribute(constructor);
                    attribute.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, pair.Key));
                    module.Assembly.CustomAttributes.Add(attribute);
                }
                report.AccessGranted.Add(pair.Key + ": " + string.Join("; ", pair.Value) + (pair.Value.Count == 5 ? "; ..." : ""));
            }
        }

        // Index of the public types of the .NET runtime, per folder: building it reads about a
        // hundred assemblies, and with several DLLs in the same run doing it once is enough.
        private static readonly Dictionary<string, Dictionary<string, AssemblyNameDefinition>> RuntimeIndexes =
            new Dictionary<string, Dictionary<string, AssemblyNameDefinition>>(StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, AssemblyNameDefinition> RuntimeIndex(string runtimeDir)
        {
            Dictionary<string, AssemblyNameDefinition> index;
            if (RuntimeIndexes.TryGetValue(runtimeDir, out index)) return index;

            index = new Dictionary<string, AssemblyNameDefinition>(StringComparer.Ordinal);
            var ambiguous = new HashSet<string>(StringComparer.Ordinal);
            AssemblyNameDefinition systemRuntime = null;

            foreach (var file in Directory.GetFiles(runtimeDir, "*.dll"))
            {
                ModuleDefinition runtimeModule;
                try { runtimeModule = ModuleDefinition.ReadModule(file); }
                catch (Exception) { continue; } // Native DLL

                using (runtimeModule)
                {
                    if (runtimeModule.Assembly == null) continue;
                    var name = runtimeModule.Assembly.Name;
                    if (name.Name == "System.Runtime") systemRuntime = name;

                    foreach (var type in runtimeModule.Types)
                    {
                        if (!type.IsPublic) continue;
                        if (index.ContainsKey(type.FullName)) ambiguous.Add(type.FullName);
                        else index[type.FullName] = name;
                    }
                }
            }

            foreach (var name in ambiguous) index.Remove(name);

            // A System.Private.CoreLib type is cited through System.Runtime, which forwards it:
            // that is what every compiler does, and CoreLib is not an assembly to reference directly.
            if (systemRuntime != null)
            {
                foreach (var key in index.Where(p => p.Value.Name == "System.Private.CoreLib").Select(p => p.Key).ToList())
                    index[key] = systemRuntime;
            }

            RuntimeIndexes[runtimeDir] = index;
            return index;
        }

        private static void RetargetRuntimeTypes(ModuleDefinition module, PatchReport report, string runtimeDir)
        {
            Dictionary<string, AssemblyNameDefinition> index = null;

            foreach (var reference in module.GetTypeReferences().ToList())
            {
                // For a nested type the enclosing type is moved, and the nested type follows it.
                if (reference.DeclaringType != null || IsUnity(reference)) continue;

                TypeDefinition definition = null;
                try { definition = reference.Resolve(); }
                catch (Exception) { }
                if (definition != null) continue;

                if (index == null) index = RuntimeIndex(runtimeDir);
                AssemblyNameDefinition target;
                if (!index.TryGetValue(reference.FullName, out target)) continue;

                var before = Describe(reference);
                reference.Scope = AssemblyReference(module, target);
                report.Retargeted.Add(before + "  ->  " + target.Name);
            }
        }

        private static AssemblyNameReference AssemblyReference(ModuleDefinition module, AssemblyNameDefinition name)
        {
            var existing = module.AssemblyReferences.FirstOrDefault(r => r.Name == name.Name);
            if (existing != null) return existing;
            var reference = new AssemblyNameReference(name.Name, name.Version)
            {
                PublicKeyToken = name.PublicKeyToken,
                Culture = name.Culture
            };
            module.AssemblyReferences.Add(reference);
            return reference;
        }

        private static bool Resolves(MemberReference member, Dictionary<string, bool> cache)
        {
            bool result;
            var key = member.FullName;
            if (cache.TryGetValue(key, out result)) return result;

            try
            {
                var method = member as MethodReference;
                var field = member as FieldReference;
                if (method != null) result = method.Resolve() != null;
                else if (field != null) result = field.Resolve() != null;
                else result = true;
            }
            catch (Exception)
            {
                result = false;
            }
            cache[key] = result;
            return result;
        }

        /// <summary>True if the member, its signature or its generic arguments cite a neutralized type.</summary>
        private static bool Involves(MemberReference member, HashSet<TypeReference> unmapped)
        {
            if (unmapped.Count == 0) return false;
            if (Involves(member.DeclaringType, unmapped)) return true;

            var method = member as MethodReference;
            if (method != null)
            {
                if (Involves(method.ReturnType, unmapped)) return true;
                if (method.Parameters.Any(p => Involves(p.ParameterType, unmapped))) return true;
                var generic = method as GenericInstanceMethod;
                if (generic != null && generic.GenericArguments.Any(a => Involves(a, unmapped))) return true;
            }
            var field = member as FieldReference;
            return field != null && Involves(field.FieldType, unmapped);
        }

        private static bool Involves(TypeReference type, HashSet<TypeReference> unmapped)
        {
            if (type == null) return false;
            if (unmapped.Contains(type)) return true;
            var generic = type as GenericInstanceType;
            if (generic != null)
                return Involves(generic.ElementType, unmapped) || generic.GenericArguments.Any(a => Involves(a, unmapped));
            var specification = type as TypeSpecification;
            return specification != null && Involves(specification.ElementType, unmapped);
        }

        /// <summary>
        /// Replaces the instruction with a stack-equivalent no-op: it pops the arguments and
        /// leaves the default value of the result. The original instruction is rewritten in
        /// place, so branches and exception handlers that point to it stay valid.
        /// Returns a message if the case cannot be handled, null if it succeeded.
        /// </summary>
        private static string Stub(MethodBody body, Instruction instruction, MemberReference member, HashSet<TypeReference> unmapped)
        {
            int pops;
            TypeReference push = null;
            var method = member as MethodReference;
            var field = member as FieldReference;

            switch (instruction.OpCode.Code)
            {
                case Code.Call:
                case Code.Callvirt:
                    pops = method.Parameters.Count + (method.HasThis ? 1 : 0);
                    if (method.ReturnType.MetadataType != MetadataType.Void) push = method.ReturnType;
                    break;
                case Code.Newobj:
                    pops = method.Parameters.Count;
                    push = method.DeclaringType;
                    break;
                case Code.Ldfld:
                    pops = 1;
                    push = field.FieldType;
                    break;
                case Code.Ldsfld:
                    pops = 0;
                    push = field.FieldType;
                    break;
                case Code.Stfld:
                    pops = 2;
                    break;
                case Code.Stsfld:
                    pops = 1;
                    break;
                default:
                    return "Instruction " + instruction.OpCode.Name + " cannot be replaced with a no-op";
            }

            var sequence = new List<Instruction>();
            for (var i = 0; i < pops; i++) sequence.Add(Instruction.Create(OpCodes.Pop));
            if (push != null)
            {
                var error = EmitDefault(body, push, unmapped, sequence);
                if (error != null) return error;
            }
            if (sequence.Count == 0) sequence.Add(Instruction.Create(OpCodes.Nop));

            // A prefix (constrained., tail., volatile.) cannot precede the new instructions.
            var previous = instruction.Previous;
            if (previous != null && previous.OpCode.OpCodeType == OpCodeType.Prefix)
            {
                previous.OpCode = OpCodes.Nop;
                previous.Operand = null;
            }

            instruction.OpCode = sequence[0].OpCode;
            instruction.Operand = sequence[0].Operand;
            var processor = body.GetILProcessor();
            var last = instruction;
            for (var i = 1; i < sequence.Count; i++)
            {
                processor.InsertAfter(last, sequence[i]);
                last = sequence[i];
            }
            return null;
        }

        private static string EmitDefault(MethodBody body, TypeReference type, HashSet<TypeReference> unmapped, List<Instruction> sequence)
        {
            if (unmapped.Contains(type))
            {
                sequence.Add(Instruction.Create(OpCodes.Ldnull));
                return null;
            }
            if (type.IsByReference || type.IsPointer || type.IsGenericParameter)
                return "Cannot build a default value for " + type.FullName;

            switch (type.MetadataType)
            {
                case MetadataType.Boolean:
                case MetadataType.Char:
                case MetadataType.SByte:
                case MetadataType.Byte:
                case MetadataType.Int16:
                case MetadataType.UInt16:
                case MetadataType.Int32:
                case MetadataType.UInt32:
                    sequence.Add(Instruction.Create(OpCodes.Ldc_I4_0));
                    return null;
                case MetadataType.Int64:
                case MetadataType.UInt64:
                    sequence.Add(Instruction.Create(OpCodes.Ldc_I8, 0L));
                    return null;
                case MetadataType.Single:
                    sequence.Add(Instruction.Create(OpCodes.Ldc_R4, 0f));
                    return null;
                case MetadataType.Double:
                    sequence.Add(Instruction.Create(OpCodes.Ldc_R8, 0d));
                    return null;
                case MetadataType.IntPtr:
                case MetadataType.UIntPtr:
                    sequence.Add(Instruction.Create(OpCodes.Ldc_I4_0));
                    sequence.Add(Instruction.Create(OpCodes.Conv_I));
                    return null;
            }

            if (!type.IsValueType)
            {
                sequence.Add(Instruction.Create(OpCodes.Ldnull));
                return null;
            }

            // Any struct: a local variable zeroed with initobj.
            var local = new VariableDefinition(type);
            body.Variables.Add(local);
            body.InitLocals = true;
            sequence.Add(Instruction.Create(OpCodes.Ldloca, local));
            sequence.Add(Instruction.Create(OpCodes.Initobj, type));
            sequence.Add(Instruction.Create(OpCodes.Ldloc, local));
            return null;
        }

        private static IEnumerable<ICustomAttributeProvider> Providers(ModuleDefinition module)
        {
            yield return module.Assembly;
            yield return module;
            foreach (var type in module.GetTypes())
            {
                yield return type;
                foreach (var parameter in type.GenericParameters) yield return parameter;
                foreach (var field in type.Fields) yield return field;
                foreach (var property in type.Properties) yield return property;
                foreach (var @event in type.Events) yield return @event;
                foreach (var method in type.Methods)
                {
                    yield return method;
                    yield return method.MethodReturnType;
                    foreach (var parameter in method.Parameters) yield return parameter;
                    foreach (var parameter in method.GenericParameters) yield return parameter;
                }
            }
        }

        private static void FixAttributes(ModuleDefinition module, PatchReport report,
            Dictionary<string, TypeDefinition> mappedByName, HashSet<string> unmappedByName)
        {
            var marker = Encoding.ASCII.GetBytes("Unity");
            foreach (var provider in Providers(module))
            {
                if (!provider.HasCustomAttributes) continue;
                foreach (var attribute in provider.CustomAttributes)
                {
                    byte[] blob;
                    try { blob = attribute.GetBlob(); }
                    catch (Exception) { continue; }
                    if (blob == null || IndexOf(blob, marker) < 0) continue;

                    try
                    {
                        var changed = false;
                        for (var i = 0; i < attribute.ConstructorArguments.Count; i++)
                            attribute.ConstructorArguments[i] = FixArgument(module, attribute.ConstructorArguments[i], mappedByName, unmappedByName, ref changed);
                        for (var i = 0; i < attribute.Fields.Count; i++)
                            attribute.Fields[i] = new CustomAttributeNamedArgument(attribute.Fields[i].Name,
                                FixArgument(module, attribute.Fields[i].Argument, mappedByName, unmappedByName, ref changed));
                        for (var i = 0; i < attribute.Properties.Count; i++)
                            attribute.Properties[i] = new CustomAttributeNamedArgument(attribute.Properties[i].Name,
                                FixArgument(module, attribute.Properties[i].Argument, mappedByName, unmappedByName, ref changed));
                        if (changed) report.AttributeFixes.Add(attribute.AttributeType.FullName + " on " + provider);
                    }
                    catch (Exception ex)
                    {
                        report.Errors.Add("Attribute " + attribute.AttributeType.FullName + " on " + provider + " is unreadable: " + ex.Message);
                    }
                }
            }
        }

        private static CustomAttributeArgument FixArgument(ModuleDefinition module, CustomAttributeArgument argument,
            Dictionary<string, TypeDefinition> mappedByName, HashSet<string> unmappedByName, ref bool changed)
        {
            var type = FixLooseType(module, argument.Type, mappedByName, unmappedByName, ref changed);
            var value = argument.Value;

            var typeValue = value as TypeReference;
            var array = value as CustomAttributeArgument[];
            if (typeValue != null)
            {
                value = FixLooseType(module, typeValue, mappedByName, unmappedByName, ref changed);
            }
            else if (array != null)
            {
                var copy = new CustomAttributeArgument[array.Length];
                for (var i = 0; i < array.Length; i++) copy[i] = FixArgument(module, array[i], mappedByName, unmappedByName, ref changed);
                value = copy;
            }
            else if (value is CustomAttributeArgument)
            {
                value = FixArgument(module, (CustomAttributeArgument)value, mappedByName, unmappedByName, ref changed);
            }
            return new CustomAttributeArgument(type, value);
        }

        /// <summary>Retargets a type read from an attribute blob, which is not in the TypeRef table.</summary>
        private static TypeReference FixLooseType(ModuleDefinition module, TypeReference type,
            Dictionary<string, TypeDefinition> mappedByName, HashSet<string> unmappedByName, ref bool changed)
        {
            if (type == null) return null;
            var array = type as ArrayType;
            if (array != null)
            {
                var element = FixLooseType(module, array.ElementType, mappedByName, unmappedByName, ref changed);
                return element == array.ElementType ? type : new ArrayType(element, array.Rank);
            }
            if (!IsUnity(type)) return type;

            TypeDefinition target;
            if (mappedByName.TryGetValue(type.FullName, out target))
            {
                changed = true;
                return module.ImportReference(target);
            }
            if (unmappedByName.Contains(type.FullName))
            {
                changed = true;
                return module.TypeSystem.Object;
            }
            throw new InvalidOperationException("Unity type in attribute has no known mapping: " + type.FullName);
        }

        private static int IndexOf(byte[] haystack, byte[] needle)
        {
            for (var i = 0; i <= haystack.Length - needle.Length; i++)
            {
                var match = true;
                for (var j = 0; j < needle.Length && match; j++) match = haystack[i + j] == needle[j];
                if (match) return i;
            }
            return -1;
        }
    }
}
