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
        public readonly List<string> Rebuilt = new List<string>();
        public readonly List<string> Relocated = new List<string>();
        public readonly List<string> Simplified = new List<string>();
        public readonly List<string> Retargeted = new List<string>();
        public readonly List<string> AccessGranted = new List<string>();
        public readonly List<string> OverridesWidened = new List<string>();
        public readonly List<string> DefaultsSplit = new List<string>();
        public readonly List<string> DefaultsKept = new List<string>();
        public readonly List<string> PluginCallsRetargeted = new List<string>();
        public readonly List<string> OverrideEntriesDropped = new List<string>();
        public readonly List<string> EventsRetargeted = new List<string>();
        public readonly List<string> EventsLeft = new List<string>();
        public readonly List<string> LibrariesRetargeted = new List<string>();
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
            var rebuiltTypes = new Dictionary<TypeReference, TypeDefinition>();
            MultipartForms forms = null;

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

                // Unity's multipart forms: no counterpart, but what they do can be written with
                // what Ferrite has, so the extension gets them as types of its own.
                if (MultipartForms.Rebuilds(reference))
                {
                    if (forms == null)
                    {
                        forms = MultipartForms.Build(module, fullName =>
                        {
                            List<TypeDefinition> found;
                            return index.TryGetValue(fullName.Substring(fullName.LastIndexOf('.') + 1), out found)
                                ? found.FirstOrDefault(t => t.FullName == fullName) : null;
                        });
                    }
                    if (forms != null)
                    {
                        var type = forms.Type(reference.Name);
                        rebuiltTypes[reference] = type;
                        mappedByName[reference.FullName] = type;
                        report.Mapped.Add(Describe(reference) + "  ->  " + type.FullName + " (rebuilt in the extension)");
                        continue;
                    }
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
            foreach (var pair in rebuiltTypes)
            {
                // The type is in the extension itself now: the reference looks for it there.
                pair.Key.Namespace = pair.Value.Namespace;
                pair.Key.Scope = module;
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

            // --- 3c. Values Rust for Ferrite no longer encrypts --------------------------------
            // Rust for Ferrite dropped EncryptedValue<T>: BasePlayer.userID, an
            // EncryptedValue<ulong> on Unity, is a plain ulong now. What the extension declares
            // or reads as EncryptedValue<T> becomes T, and the operators and Get() that turned
            // one into the other go away. Only when the server lacks EncryptedValue.
            var handledNames = new HashSet<string>(StringComparer.Ordinal);
            var droppedTypes = new HashSet<string>(StringComparer.Ordinal);
            DecryptValues(module, report, handledNames, droppedTypes);

            // --- 4. Method bodies: check and no-op --------------------------------------------
            var resolved = new Dictionary<string, bool>(StringComparer.Ordinal);
            var stubbedNames = new HashSet<string>(StringComparer.Ordinal);
            var reportedNames = new HashSet<string>(StringComparer.Ordinal);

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
                        var rebuilt = called != null && forms != null ? forms.Replacement(called) : null;
                        if (rebuilt != null)
                        {
                            // Same arguments and same result: only the target changes.
                            instruction.Operand = rebuilt;
                            handledNames.Add(member.FullName);
                            report.Rebuilt.Add(method.FullName + "  :  " + member.FullName);
                            continue;
                        }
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
                            // A property Rust for Ferrite turned into a field (BasePlayer.eyes,
                            // BaseNetworkable.prefabID): the accessor call reads or writes the field.
                            var field = AccessorField(instruction, called);
                            if (field != null)
                            {
                                var reading = called.Name.StartsWith("get_", StringComparison.Ordinal);
                                instruction.OpCode = field.IsStatic
                                    ? (reading ? OpCodes.Ldsfld : OpCodes.Stsfld)
                                    : (reading ? OpCodes.Ldfld : OpCodes.Stfld);
                                instruction.Operand = module.ImportReference(field);
                                if (handledNames.Add(member.FullName))
                                {
                                    report.Simplified.Add(member.FullName + "  ->  field " + field.DeclaringType.FullName + "::" + field.Name);
                                }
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

            // --- 5c. Overrides of members Carbon publicizes -----------------------------------
            // Carbon makes the members of some assemblies public when the server starts
            // (Assembly-CSharp among them), so a protected override of one of their protected
            // members reduces access there, and CoreCLR refuses the whole type ("Derived method
            // ... cannot reduce access"). An override may widen access: public works on Carbon
            // and on Oxide alike.
            WidenCarbonOverrides(module, report);

            // --- 5d. Default values of .NET enums -------------------------------------------
            // Carbon rewrites every extension with Mono.Cecil when it loads it, with a resolver
            // that does not look in .NET's own folder. Writing a parameter whose default value
            // is a .NET enum (StringComparison comparison = ...) needs the enum's definition, and
            // Carbon stops: "Failed to resolve System.StringComparison". Such a default moves to
            // an overload without the parameter, which calls the method with the same value: a
            // plugin that leaves the parameter out calls the overload, on Oxide and on Carbon.
            SplitRuntimeEnumDefaults(module, report, runtimeDir);

            // --- 5e. Plugin methods that some Carbon builds keep in RustPlugin -----------------
            // Those builds map Oxide's Plugin to Carbon's own Plugin, which has no
            // AddCovalenceCommand nor AddUniversalCommand: they are in RustPlugin, where CSPlugin
            // is mapped too. A call made on Plugin fails there ("Method not found"); made on
            // CSPlugin it finds the method on every Carbon build, and on Oxide, where CSPlugin
            // inherits it from Plugin.
            RetargetCarbonPluginCalls(module, report);

            // --- 5f. Overrides of plugin methods that Carbon has only in RustPlugin ------------
            // HandleAddedToManager and HandleRemovedFromManager are in Oxide's Plugin; on Carbon
            // they are in RustPlugin alone. A class derived from CSPlugin that names the method
            // it overrides (an explicit .override entry, which some obfuscators write for every
            // override) then names one that does not exist, and CoreCLR refuses the type, and
            // with it the extension ("Method not found: ... CSPlugin.HandleAddedToManager").
            // The entry says nothing new: the method overrides by name and signature already.
            DropCarbonOverrideEntries(module, report);

            // --- 5g. Oxide's events ------------------------------------------------------------
            // Carbon moves Oxide.Core.Event inside a class of its own, but leaves the old
            // namespace on the name, and the type is not found when the method that uses it runs
            // ("Could not load type 'Oxide.Core.Event`2'"). Adding a handler goes through a
            // helper that finds the event's Add method at runtime, without naming its type.
            RetargetOxideEvents(module, report);

            // --- 5h. Libraries the extension registers -----------------------------------------
            // Carbon drops the calls of ExtensionManager.RegisterLibrary. A plugin that asks for
            // the library with GetLibrary<T>() then gets an empty object, made without running
            // its constructor, and fails with a NullReferenceException. The calls go through a
            // helper: on Oxide it calls RegisterLibrary, on Carbon it puts the library in the
            // cache GetLibrary reads first.
            RetargetRegisterLibrary(module, report);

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

        // The assemblies Carbon for Ferrite publicizes when the server starts (local/preload/patched
        // on a server). The same list is CarbonCheck.PublicizedAssemblies in FerritePluginFixer.cs.
        private static readonly HashSet<string> CarbonPublicized = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Assembly-CSharp", "Facepunch.Console", "Facepunch.Network", "Facepunch.Nexus", "Facepunch.Ping",
            "Facepunch.Raknet", "Facepunch.Rcon", "Facepunch.SteamNetworking", "Facepunch.Unity", "Fleck",
            "Rust.Clans.Local", "Rust.Data", "Rust.FileSystem", "Rust.Global", "Rust.Harmony", "Rust.Localization"
        };

        /// <summary>
        /// Makes public every non-public override whose original member, the first declaration
        /// up the chain of base types, is a non-public member of an assembly Carbon publicizes.
        /// </summary>
        private static void WidenCarbonOverrides(ModuleDefinition module, PatchReport report)
        {
            foreach (var type in module.GetTypes())
            {
                foreach (var method in type.Methods)
                {
                    if (!method.IsVirtual || method.IsNewSlot || method.IsPublic) continue;

                    MethodDefinition original = method;
                    try
                    {
                        // GetBaseMethod returns the method itself when there is no base to find.
                        for (var next = original.GetBaseMethod(); next != null && next != original; next = original.GetBaseMethod())
                        {
                            original = next;
                            if (original.Module != module) break;
                        }
                    }
                    catch (Exception)
                    {
                        // A base type that does not resolve: section 5 reports it already.
                        continue;
                    }

                    if (original == method || original.Module == module || original.IsPublic) continue;
                    if (!CarbonPublicized.Contains(original.Module.Assembly.Name.Name)) continue;

                    method.Attributes = (method.Attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Public;
                    report.OverridesWidened.Add(type.FullName + "::" + method.Name + " (overrides " + original.DeclaringType.FullName
                                                + "::" + original.Name + ", " + original.Module.Assembly.Name.Name + ")");
                }
            }
        }

        // The Plugin methods that Carbon has only in RustPlugin, with the same signature (a
        // params array is an array in the signature): name and parameter types.
        private static readonly string[][] CarbonRustPluginMethods =
        {
            new[] { "AddCovalenceCommand", "System.String[]", "System.String", "System.String" },
            new[] { "AddCovalenceCommand", "System.String[]", "System.String", "System.String[]" },
            new[] { "AddUniversalCommand", "System.String[]", "System.String", "System.String[]" }
        };

        private static bool IsOxideType(TypeReference type, string fullName)
        {
            if (type == null || type.FullName != fullName) return false;
            var scope = RootScope(type) as AssemblyNameReference;
            return scope != null && scope.Name == "Oxide.Core";
        }

        // True when the type derives from CSPlugin (or from CSharpPlugin or RustPlugin, which
        // derive from it on Oxide and which Carbon maps to RustPlugin): Carbon's RustPlugin has
        // those methods protected, which only such a type may call.
        private static bool DerivesFromCSPlugin(TypeDefinition type)
        {
            var seen = new HashSet<TypeDefinition>();
            for (var current = type; current != null && seen.Add(current);)
            {
                var baseType = current.BaseType;
                if (baseType == null) return false;
                var name = baseType.FullName;
                if (name == "Oxide.Core.Plugins.CSPlugin" || name == "Oxide.Plugins.CSharpPlugin" || name == "Oxide.Plugins.RustPlugin") return true;
                try { current = baseType.Resolve(); }
                catch (Exception) { return false; }
            }
            return false;
        }

        /// <summary>
        /// Moves the calls of Plugin.AddCovalenceCommand and Plugin.AddUniversalCommand made by
        /// types that derive from CSPlugin to CSPlugin, where Carbon finds them.
        /// </summary>
        private static void RetargetCarbonPluginCalls(ModuleDefinition module, PatchReport report)
        {
            TypeReference csPlugin = null;
            var retargeted = new Dictionary<MethodReference, MethodReference>();
            var counts = new Dictionary<string, int>();

            foreach (var type in module.GetTypes())
            {
                if (!DerivesFromCSPlugin(type)) continue;
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (var instruction in method.Body.Instructions)
                    {
                        var target = instruction.Operand as MethodReference;
                        if (target == null || target is MethodDefinition || target is GenericInstanceMethod) continue;
                        if (!IsOxideType(target.DeclaringType, "Oxide.Core.Plugins.Plugin")) continue;
                        if (target.ReturnType.FullName != "System.Void") continue;
                        var signature = new[] { target.Name }.Concat(target.Parameters.Select(p => p.ParameterType.FullName)).ToArray();
                        if (!CarbonRustPluginMethods.Any(m => m.SequenceEqual(signature))) continue;

                        MethodReference replacement;
                        if (!retargeted.TryGetValue(target, out replacement))
                        {
                            if (csPlugin == null)
                            {
                                csPlugin = module.GetTypeReferences().FirstOrDefault(t => IsOxideType(t, "Oxide.Core.Plugins.CSPlugin"))
                                           ?? new TypeReference("Oxide.Core.Plugins", "CSPlugin", module, target.DeclaringType.Scope);
                            }
                            replacement = new MethodReference(target.Name, target.ReturnType, csPlugin)
                            {
                                HasThis = target.HasThis,
                                ExplicitThis = target.ExplicitThis,
                                CallingConvention = target.CallingConvention
                            };
                            foreach (var parameter in target.Parameters)
                                replacement.Parameters.Add(new ParameterDefinition(parameter.Name, parameter.Attributes, parameter.ParameterType));
                            retargeted[target] = replacement;
                        }
                        instruction.Operand = replacement;

                        var key = type.FullName + "::" + method.Name + " -> " + target.Name + "(" + string.Join(", ", target.Parameters.Select(p => p.ParameterType.Name)) + ")";
                        int count;
                        counts.TryGetValue(key, out count);
                        counts[key] = count + 1;
                    }
                }
            }

            foreach (var entry in counts)
                report.PluginCallsRetargeted.Add(entry.Key + (entry.Value > 1 ? " (" + entry.Value + " calls)" : ""));
        }

        /// <summary>
        /// Removes the explicit .override entries for HandleAddedToManager and
        /// HandleRemovedFromManager of Plugin, CSPlugin and CSharpPlugin, from methods that
        /// override them by name and signature anyway.
        /// </summary>
        private static void DropCarbonOverrideEntries(ModuleDefinition module, PatchReport report)
        {
            foreach (var type in module.GetTypes())
            {
                foreach (var method in type.Methods)
                {
                    // With NewSlot the entry is the only link to the base method: it stays.
                    if (!method.IsVirtual || method.IsNewSlot || !method.HasOverrides) continue;
                    foreach (var target in method.Overrides.ToList())
                    {
                        if (target.Name != "HandleAddedToManager" && target.Name != "HandleRemovedFromManager") continue;
                        if (target.Name != method.Name || target.ReturnType.FullName != method.ReturnType.FullName) continue;
                        if (!target.Parameters.Select(p => p.ParameterType.FullName)
                                .SequenceEqual(method.Parameters.Select(p => p.ParameterType.FullName))) continue;

                        var owner = target.DeclaringType;
                        var scope = RootScope(owner) as AssemblyNameReference;
                        var isCSharpPlugin = owner.FullName == "Oxide.Plugins.CSharpPlugin" && scope != null && scope.Name == "Oxide.CSharp";
                        if (!isCSharpPlugin && !IsOxideType(owner, "Oxide.Core.Plugins.CSPlugin")
                            && !IsOxideType(owner, "Oxide.Core.Plugins.Plugin")) continue;

                        method.Overrides.Remove(target);
                        report.OverrideEntriesDropped.Add(type.FullName + "::" + method.Name + " (overrides " + owner.FullName + "::" + target.Name + ")");
                    }
                }
            }
        }

        private static bool IsOxideEvent(TypeReference type)
        {
            var name = type.GetElementType().FullName;
            if (name != "Oxide.Core.Event" && !name.StartsWith("Oxide.Core.Event`", StringComparison.Ordinal)) return false;
            return type.DeclaringType == null && IsOxideType(type.GetElementType(), name);
        }

        /// <summary>
        /// Replaces the calls that add a handler to an Oxide event, when the result is thrown
        /// away, with a helper that needs no reference to the event's type. Any other use of
        /// those types is reported: it works on Oxide, not on Carbon.
        /// </summary>
        private static void RetargetOxideEvents(ModuleDefinition module, PatchReport report)
        {
            var events = module.GetTypeReferences().Where(t => t.DeclaringType == null && IsOxideEvent(t)).Select(t => t.FullName).Distinct().ToList();
            if (events.Count == 0) return;

            MethodDefinition helper = null;
            var types = module.GetTypes().ToList();
            foreach (var type in types)
            {
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (var instruction in method.Body.Instructions)
                    {
                        if (instruction.OpCode.Code != Code.Callvirt && instruction.OpCode.Code != Code.Call) continue;
                        var target = instruction.Operand as MethodReference;
                        if (target == null || target.Name != "Add" || !target.HasThis || target.Parameters.Count != 1 || !IsOxideEvent(target.DeclaringType)) continue;
                        // Add also takes a Callback, a type Carbon cannot find either.
                        if (!target.Parameters[0].ParameterType.FullName.StartsWith("System.Action", StringComparison.Ordinal)) continue;
                        var next = instruction.Next;
                        while (next != null && next.OpCode.Code == Code.Nop) next = next.Next;
                        if (next == null || next.OpCode.Code != Code.Pop) continue;

                        if (helper == null) helper = OxideEventHelper(module);
                        if (helper == null) break;
                        instruction.OpCode = OpCodes.Call;
                        instruction.Operand = helper;
                        report.EventsRetargeted.Add(type.FullName + "::" + method.Name + " : " + target.DeclaringType.FullName);
                    }
                }
            }

            foreach (var name in events)
            {
                if (StillUsed(module, name)) report.EventsLeft.Add(name);
            }
        }

        /// <summary>
        /// Writes into the extension: object Add(object handlers, object handler), which calls
        /// handlers.GetType().GetMethod("Add", new[] { handler.GetType() }).
        /// Returns null when the reflection types are not found.
        /// </summary>
        private static MethodDefinition OxideEventHelper(ModuleDefinition module)
        {
            var reflected = MultipartForms.Library(module, "System", "Type", false);
            var methodInfo = MultipartForms.Library(module, "System.Reflection", "MethodInfo", false);
            var methodBase = MultipartForms.Library(module, "System.Reflection", "MethodBase", false);
            if (reflected == null || methodInfo == null || methodBase == null) return null;

            var anything = module.TypeSystem.Object;
            var getType = MultipartForms.Method(anything, "GetType", reflected, true);
            var getMethod = MultipartForms.Method(reflected, "GetMethod", methodInfo, true, module.TypeSystem.String, new ArrayType(reflected));
            var invoke = MultipartForms.Method(methodBase, "Invoke", anything, true, anything, new ArrayType(anything));

            var holder = new TypeDefinition(MultipartForms.NamespaceOf(module), "OxideEvents",
                TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, anything);
            module.Types.Add(holder);
            var add = new MethodDefinition("Add", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, anything);
            add.Parameters.Add(new ParameterDefinition("handlers", ParameterAttributes.None, anything));
            add.Parameters.Add(new ParameterDefinition("handler", ParameterAttributes.None, anything));
            holder.Methods.Add(add);

            var il = add.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Callvirt, getType);
            il.Emit(OpCodes.Ldstr, "Add");
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Newarr, reflected);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Callvirt, getType);
            il.Emit(OpCodes.Stelem_Ref);
            il.Emit(OpCodes.Callvirt, getMethod);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Newarr, anything);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stelem_Ref);
            il.Emit(OpCodes.Callvirt, invoke);
            il.Emit(OpCodes.Ret);
            return add;
        }

        /// <summary>
        /// Replaces the calls of ExtensionManager.RegisterLibrary(name, library) with a helper
        /// that registers the library on Carbon too.
        /// </summary>
        private static void RetargetRegisterLibrary(ModuleDefinition module, PatchReport report)
        {
            MethodDefinition helper = null;
            foreach (var type in module.GetTypes().ToList())
            {
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    var count = 0;
                    foreach (var instruction in method.Body.Instructions)
                    {
                        if (instruction.OpCode.Code != Code.Callvirt && instruction.OpCode.Code != Code.Call) continue;
                        var target = instruction.Operand as MethodReference;
                        if (target == null || target.Name != "RegisterLibrary" || !target.HasThis || target.Parameters.Count != 2) continue;
                        if (!IsOxideType(target.DeclaringType, "Oxide.Core.Extensions.ExtensionManager")) continue;

                        if (helper == null) helper = RegisterLibraryHelper(module, target.DeclaringType);
                        if (helper == null) return;
                        instruction.OpCode = OpCodes.Call;
                        instruction.Operand = helper;
                        count++;
                    }
                    if (count > 0) report.LibrariesRetargeted.Add(type.FullName + "::" + method.Name + (count > 1 ? " (" + count + " libraries)" : ""));
                }
            }
        }

        /// <summary>
        /// Writes into the extension: void Register(object manager, string name, object library).
        /// When ExtensionManager has a RegisterLibrary method (Oxide) it calls it; otherwise
        /// (Carbon) it stores the library in OxideMod._libraryCache, if there is one.
        /// Returns null when the reflection types are not found.
        /// </summary>
        private static MethodDefinition RegisterLibraryHelper(ModuleDefinition module, TypeReference extensionManager)
        {
            var reflected = MultipartForms.Library(module, "System", "Type", false);
            var typeHandle = MultipartForms.Library(module, "System", "RuntimeTypeHandle", true);
            var assembly = MultipartForms.Library(module, "System.Reflection", "Assembly", false);
            var methodInfo = MultipartForms.Library(module, "System.Reflection", "MethodInfo", false);
            var methodBase = MultipartForms.Library(module, "System.Reflection", "MethodBase", false);
            var fieldInfo = MultipartForms.Library(module, "System.Reflection", "FieldInfo", false);
            var bindingFlags = MultipartForms.Library(module, "System.Reflection", "BindingFlags", true);
            var dictionary = MultipartForms.Library(module, "System.Collections", "IDictionary", false);
            if (reflected == null || typeHandle == null || assembly == null || methodInfo == null
                || methodBase == null || fieldInfo == null || bindingFlags == null || dictionary == null) return null;

            var anything = module.TypeSystem.Object;
            var text = module.TypeSystem.String;
            var typeOf = MultipartForms.Method(reflected, "GetTypeFromHandle", reflected, false, typeHandle);
            var getMethod = MultipartForms.Method(reflected, "GetMethod", methodInfo, true, text);
            var getAssembly = MultipartForms.Method(reflected, "get_Assembly", assembly, true);
            var getType = MultipartForms.Method(assembly, "GetType", reflected, true, text);
            var getField = MultipartForms.Method(reflected, "GetField", fieldInfo, true, text, bindingFlags);
            var getValue = MultipartForms.Method(fieldInfo, "GetValue", anything, true, anything);
            var invoke = MultipartForms.Method(methodBase, "Invoke", anything, true, anything, new ArrayType(anything));
            var setItem = MultipartForms.Method(dictionary, "set_Item", module.TypeSystem.Void, true, anything, anything);

            var holder = new TypeDefinition(MultipartForms.NamespaceOf(module), "OxideLibraries",
                TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, anything);
            module.Types.Add(holder);
            var register = new MethodDefinition("Register", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Void);
            register.Parameters.Add(new ParameterDefinition("manager", ParameterAttributes.None, anything));
            register.Parameters.Add(new ParameterDefinition("name", ParameterAttributes.None, text));
            register.Parameters.Add(new ParameterDefinition("library", ParameterAttributes.None, anything));
            holder.Methods.Add(register);

            var body = register.Body;
            body.InitLocals = true;
            var method = new VariableDefinition(methodInfo);
            var oxideMod = new VariableDefinition(reflected);
            var field = new VariableDefinition(fieldInfo);
            var cache = new VariableDefinition(dictionary);
            body.Variables.Add(method);
            body.Variables.Add(oxideMod);
            body.Variables.Add(field);
            body.Variables.Add(cache);

            var il = body.GetILProcessor();
            var end = il.Create(OpCodes.Ret);
            var carbon = il.Create(OpCodes.Ldtoken, extensionManager);

            // var method = typeof(ExtensionManager).GetMethod("RegisterLibrary");
            il.Emit(OpCodes.Ldtoken, extensionManager);
            il.Emit(OpCodes.Call, typeOf);
            il.Emit(OpCodes.Ldstr, "RegisterLibrary");
            il.Emit(OpCodes.Callvirt, getMethod);
            il.Emit(OpCodes.Stloc, method);
            il.Emit(OpCodes.Ldloc, method);
            il.Emit(OpCodes.Brfalse, carbon);

            // method.Invoke(manager, new object[] { name, library }); return;
            il.Emit(OpCodes.Ldloc, method);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4_2);
            il.Emit(OpCodes.Newarr, anything);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stelem_Ref);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Stelem_Ref);
            il.Emit(OpCodes.Callvirt, invoke);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);

            // var oxideMod = typeof(ExtensionManager).Assembly.GetType("Oxide.Core.OxideMod");
            il.Append(carbon);
            il.Emit(OpCodes.Call, typeOf);
            il.Emit(OpCodes.Callvirt, getAssembly);
            il.Emit(OpCodes.Ldstr, "Oxide.Core.OxideMod");
            il.Emit(OpCodes.Callvirt, getType);
            il.Emit(OpCodes.Stloc, oxideMod);
            il.Emit(OpCodes.Ldloc, oxideMod);
            il.Emit(OpCodes.Brfalse, end);

            // var field = oxideMod.GetField("_libraryCache", Static | Public | NonPublic);
            il.Emit(OpCodes.Ldloc, oxideMod);
            il.Emit(OpCodes.Ldstr, "_libraryCache");
            il.Emit(OpCodes.Ldc_I4, 8 | 16 | 32);
            il.Emit(OpCodes.Callvirt, getField);
            il.Emit(OpCodes.Stloc, field);
            il.Emit(OpCodes.Ldloc, field);
            il.Emit(OpCodes.Brfalse, end);

            // var cache = field.GetValue(null) as IDictionary; if (cache != null) cache[name] = library;
            il.Emit(OpCodes.Ldloc, field);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Callvirt, getValue);
            il.Emit(OpCodes.Isinst, dictionary);
            il.Emit(OpCodes.Stloc, cache);
            il.Emit(OpCodes.Ldloc, cache);
            il.Emit(OpCodes.Brfalse, end);
            il.Emit(OpCodes.Ldloc, cache);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Callvirt, setItem);
            il.Append(end);
            body.OptimizeMacros();
            return register;
        }

        // True when the parameter's default value is of an enum of the .NET runtime, which
        // Carbon's resolver cannot find. A null default (default(T)) needs no definition.
        private static bool IsRuntimeEnumDefault(ParameterDefinition parameter, ModuleDefinition module, string runtimeDir)
        {
            if (!parameter.HasConstant || parameter.Constant == null) return false;
            TypeDefinition definition;
            try { definition = parameter.ParameterType.Resolve(); }
            catch (Exception) { return false; }
            return definition != null && definition.IsEnum && definition.Module != module
                   && !string.IsNullOrEmpty(definition.Module.FileName)
                   && definition.Module.FileName.StartsWith(runtimeDir, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// For each method with a default value of a .NET enum: the defaults of those parameters
        /// are removed, and for each number of arguments a call could stop at before them, an
        /// overload with those arguments only calls the method with the default values of the
        /// rest. Virtual, generic and 'params' methods are left alone and reported: an overload
        /// would not follow an override, nor infer type arguments.
        /// </summary>
        private static void SplitRuntimeEnumDefaults(ModuleDefinition module, PatchReport report, string runtimeDir)
        {
            foreach (var type in module.GetTypes().ToList())
            {
                foreach (var method in type.Methods.ToList())
                {
                    var parameters = method.Parameters;
                    var problems = parameters.Where(p => IsRuntimeEnumDefault(p, module, runtimeDir)).ToList();
                    if (problems.Count == 0) continue;

                    var name = type.FullName + "::" + method.Name;
                    if (type.IsInterface || method.IsVirtual || method.IsAbstract || method.HasGenericParameters
                        || type.HasGenericParameters || parameters.Any(p => p.CustomAttributes.Any(a => a.AttributeType.Name == "ParamArrayAttribute")))
                    {
                        report.DefaultsKept.Add(name + " (virtual, generic or params: Carbon will not load the extension)");
                        continue;
                    }

                    // C# lets a call leave out a suffix of optional parameters: every suffix that
                    // starts at or before the last parameter losing its default needs an overload.
                    var firstOptional = parameters.Count;
                    while (firstOptional > 0 && parameters[firstOptional - 1].IsOptional) firstOptional--;
                    var lastProblem = problems.Max(p => p.Index);
                    var tail = parameters.Skip(firstOptional).ToList();
                    if (tail.Any(p => !CanEmitDefault(p)))
                    {
                        report.DefaultsKept.Add(name + " (a default value the script cannot write as code: Carbon will not load the extension)");
                        continue;
                    }

                    foreach (var parameter in problems)
                    {
                        RemovedDefaults.Add(parameter, parameter.Constant);
                        // The old default stays on the parameter as [DefaultParameterValue], with
                        // the enum's number: compilers do not use it on a required parameter, but
                        // the plugin converter reads it to complete a call that skips the
                        // parameter by naming a later one. A number needs no type to be decoded,
                        // by Roslyn or by Carbon, which copies the attribute as it is.
                        var attribute = new CustomAttribute(DefaultParameterValueConstructor(module));
                        attribute.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.Object,
                            new CustomAttributeArgument(PrimitiveType(module, parameter.Constant), parameter.Constant)));
                        parameter.CustomAttributes.Add(attribute);
                        parameter.HasConstant = false;
                        parameter.HasDefault = false;
                        parameter.IsOptional = false;
                    }

                    var added = new List<int>();
                    for (var count = firstOptional; count <= lastProblem; count++)
                    {
                        var prefix = parameters.Take(count).ToList();
                        var exists = type.Methods.Any(m => m != method && m.Name == method.Name && m.IsStatic == method.IsStatic
                                                           && m.Parameters.Count == count && !m.HasGenericParameters
                                                           && m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(prefix.Select(p => p.ParameterType.FullName)));
                        if (exists) continue;

                        type.Methods.Add(DefaultsOverload(module, method, count));
                        added.Add(count);
                    }

                    report.DefaultsSplit.Add(name + "(" + string.Join(", ", problems.Select(p => p.ParameterType.Name + " " + p.Name)) + "): overloads with "
                                             + string.Join(", ", added) + " argument(s)");
                }
            }
        }

        // DefaultParameterValueAttribute(object), from System.dll: it is defined there in the
        // libraries of Unity's Mono, and .NET 11's System.dll forwards it (mscorlib and
        // System.Runtime do not have it). Not imported from the runtime pwsh runs on, which would
        // cite System.Private.CoreLib.
        private static MethodReference DefaultParameterValueConstructor(ModuleDefinition module)
        {
            var system = module.AssemblyReferences.FirstOrDefault(a => a.Name == "System");
            if (system == null)
            {
                system = new AssemblyNameReference("System", new Version(4, 0, 0, 0))
                {
                    PublicKeyToken = new byte[] { 0xb7, 0x7a, 0x5c, 0x56, 0x19, 0x34, 0xe0, 0x89 }
                };
                module.AssemblyReferences.Add(system);
            }

            var type = new TypeReference("System.Runtime.InteropServices", "DefaultParameterValueAttribute", module, system);
            var constructor = new MethodReference(".ctor", module.TypeSystem.Void, type) { HasThis = true };
            constructor.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
            return constructor;
        }

        // The primitive type of an enum's value, as Cecil keeps it in a parameter's Constant.
        private static TypeReference PrimitiveType(ModuleDefinition module, object value)
        {
            if (value is long) return module.TypeSystem.Int64;
            if (value is ulong) return module.TypeSystem.UInt64;
            if (value is uint) return module.TypeSystem.UInt32;
            if (value is short) return module.TypeSystem.Int16;
            if (value is ushort) return module.TypeSystem.UInt16;
            if (value is byte) return module.TypeSystem.Byte;
            if (value is sbyte) return module.TypeSystem.SByte;
            return module.TypeSystem.Int32;
        }

        // A default value the overload can push on the stack: a number, a bool, a char, a
        // string, an enum (its underlying number), or null for a reference type.
        private static bool CanEmitDefault(ParameterDefinition parameter)
        {
            if (!parameter.HasConstant) return false;
            var value = parameter.Constant;
            if (value == null) return !parameter.ParameterType.IsValueType || IsPlainValueType(parameter.ParameterType);
            if (parameter.ParameterType.IsGenericInstance) return false;
            return value is bool || value is char || value is sbyte || value is byte || value is short || value is ushort
                   || value is int || value is uint || value is long || value is ulong || value is float || value is double || value is string;
        }

        // A value type the overload can create with initobj (default(T)): not a generic instance.
        private static bool IsPlainValueType(TypeReference type)
        {
            return type.IsValueType && !type.IsGenericInstance;
        }

        private static MethodDefinition DefaultsOverload(ModuleDefinition module, MethodDefinition method, int count)
        {
            var keep = MethodAttributes.MemberAccessMask | MethodAttributes.Static | MethodAttributes.HideBySig | MethodAttributes.SpecialName;
            var overload = new MethodDefinition(method.Name, method.Attributes & keep, method.ReturnType);
            for (var i = 0; i < count; i++)
            {
                var original = method.Parameters[i];
                overload.Parameters.Add(new ParameterDefinition(original.Name, original.Attributes & ~(ParameterAttributes.HasDefault | ParameterAttributes.Optional), original.ParameterType));
            }

            // An extension method stays one.
            foreach (var attribute in method.CustomAttributes.Where(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.ExtensionAttribute"))
                overload.CustomAttributes.Add(new CustomAttribute(attribute.Constructor));

            var il = overload.Body.GetILProcessor();
            if (!method.IsStatic) il.Emit(OpCodes.Ldarg_0);
            foreach (var parameter in overload.Parameters) il.Emit(OpCodes.Ldarg, parameter);
            for (var i = count; i < method.Parameters.Count; i++) EmitDefault(overload.Body, il, method.Parameters[i]);
            il.Emit(OpCodes.Call, method);
            il.Emit(OpCodes.Ret);
            return overload;
        }

        // Pushes the parameter's default value: its constant, or for a parameter that lost it
        // the value SplitRuntimeEnumDefaults saved before removing it.
        private static void EmitDefault(MethodBody body, ILProcessor il, ParameterDefinition parameter)
        {
            var value = parameter.HasConstant ? parameter.Constant : DefaultOf(parameter);
            if (value == null)
            {
                if (parameter.ParameterType.IsValueType)
                {
                    var local = new VariableDefinition(parameter.ParameterType);
                    body.Variables.Add(local);
                    body.InitLocals = true;
                    il.Emit(OpCodes.Ldloca, local);
                    il.Emit(OpCodes.Initobj, parameter.ParameterType);
                    il.Emit(OpCodes.Ldloc, local);
                }
                else
                {
                    il.Emit(OpCodes.Ldnull);
                }
                return;
            }

            if (value is string text) { il.Emit(OpCodes.Ldstr, text); return; }
            if (value is long l) { il.Emit(OpCodes.Ldc_I8, l); return; }
            if (value is ulong ul) { il.Emit(OpCodes.Ldc_I8, unchecked((long)ul)); return; }
            if (value is float f) { il.Emit(OpCodes.Ldc_R4, f); return; }
            if (value is double d) { il.Emit(OpCodes.Ldc_R8, d); return; }
            if (value is bool b) { il.Emit(OpCodes.Ldc_I4, b ? 1 : 0); return; }
            if (value is uint ui) { il.Emit(OpCodes.Ldc_I4, unchecked((int)ui)); return; }
            il.Emit(OpCodes.Ldc_I4, Convert.ToInt32(value));
        }

        // The default values removed from the parameters, kept for the overloads.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ParameterDefinition, object> RemovedDefaults =
            new System.Runtime.CompilerServices.ConditionalWeakTable<ParameterDefinition, object>();

        private static object DefaultOf(ParameterDefinition parameter)
        {
            object value;
            return RemovedDefaults.TryGetValue(parameter, out value) ? value : null;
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
        /// The field that took the place of a missing property accessor: for get_X with no
        /// parameters or set_X(value), a field X of the same type and the same kind (static or
        /// instance) on the declaring type or one of its base types. Null if there is none, or
        /// if the call carries a constrained. prefix, which only a method call accepts.
        /// </summary>
        private static FieldDefinition AccessorField(Instruction instruction, MethodReference method)
        {
            if (instruction.OpCode.Code != Code.Call && instruction.OpCode.Code != Code.Callvirt) return null;
            if (instruction.Previous != null && instruction.Previous.OpCode.Code == Code.Constrained) return null;
            if (method.HasGenericParameters || method.DeclaringType is GenericInstanceType) return null;

            TypeReference valueType;
            if (method.Name.StartsWith("get_", StringComparison.Ordinal) && method.Parameters.Count == 0
                && method.ReturnType.MetadataType != MetadataType.Void)
            {
                valueType = method.ReturnType;
            }
            else if (method.Name.StartsWith("set_", StringComparison.Ordinal) && method.Parameters.Count == 1
                     && method.ReturnType.MetadataType == MetadataType.Void)
            {
                valueType = method.Parameters[0].ParameterType;
            }
            else
            {
                return null;
            }

            var name = method.Name.Substring(4);
            TypeDefinition type = null;
            try { type = method.DeclaringType.Resolve(); }
            catch (Exception) { }

            while (type != null)
            {
                var field = type.Fields.FirstOrDefault(f => f.Name == name);
                if (field != null)
                {
                    if (field.IsStatic == method.HasThis || field.FieldType.FullName != valueType.FullName) return null;
                    return field;
                }
                // A property of the same name still there means the accessor is missing for another reason.
                if (type.Properties.Any(p => p.Name == name)) return null;
                try { type = type.BaseType == null ? null : type.BaseType.Resolve(); }
                catch (Exception) { type = null; }
            }
            return null;
        }

        /// <summary>True for Rust's EncryptedValue&lt;T&gt; (Assembly-CSharp, global namespace).</summary>
        private static bool IsEncryptedValue(TypeReference type)
        {
            if (type == null || type.DeclaringType != null || type.Namespace.Length != 0 || type.Name != "EncryptedValue`1") return false;
            var scope = type.Scope;
            return scope != null && scope.Name == "Assembly-CSharp";
        }

        /// <summary>T for EncryptedValue&lt;T&gt;, also inside a reference or an array; the type itself otherwise.</summary>
        private static TypeReference Decrypted(TypeReference type)
        {
            var generic = type as GenericInstanceType;
            if (generic != null && IsEncryptedValue(generic.ElementType) && generic.GenericArguments.Count == 1)
            {
                return generic.GenericArguments[0];
            }
            var byReference = type as ByReferenceType;
            if (byReference != null)
            {
                var element = Decrypted(byReference.ElementType);
                return element == byReference.ElementType ? type : new ByReferenceType(element);
            }
            var array = type as ArrayType;
            if (array != null && array.IsVector)
            {
                var element = Decrypted(array.ElementType);
                return element == array.ElementType ? type : new ArrayType(element);
            }
            return type;
        }

        /// <summary>
        /// Rust for Ferrite has no EncryptedValue&lt;T&gt;: the values it wrapped are plain T.
        /// When the server lacks it, every EncryptedValue&lt;T&gt; the module declares (fields,
        /// parameters, results, locals, type operands) becomes T; a field of the game read as
        /// EncryptedValue&lt;T&gt; becomes the T field the server has; the conversion operators
        /// between the two become nop, and Get(), called on the address of the value, becomes
        /// ldobj T, which reads the value at that address.
        /// </summary>
        private static void DecryptValues(ModuleDefinition module, PatchReport report,
            HashSet<string> handledNames, HashSet<string> droppedTypes)
        {
            var encrypted = module.GetTypeReferences().FirstOrDefault(IsEncryptedValue);
            if (encrypted == null) return;
            TypeDefinition definition = null;
            try { definition = encrypted.Resolve(); }
            catch (Exception) { }
            if (definition != null) return;

            droppedTypes.Add(encrypted.FullName);
            var declared = 0;
            foreach (var type in module.GetTypes())
            {
                foreach (var field in type.Fields)
                {
                    var plain = Decrypted(field.FieldType);
                    if (plain != field.FieldType) { field.FieldType = plain; declared++; }
                }
                foreach (var method in type.Methods)
                {
                    var plain = Decrypted(method.ReturnType);
                    if (plain != method.ReturnType) { method.ReturnType = plain; declared++; }
                    foreach (var parameter in method.Parameters)
                    {
                        plain = Decrypted(parameter.ParameterType);
                        if (plain != parameter.ParameterType) { parameter.ParameterType = plain; declared++; }
                    }
                    if (!method.HasBody) continue;

                    foreach (var variable in method.Body.Variables)
                    {
                        plain = Decrypted(variable.VariableType);
                        if (plain != variable.VariableType) { variable.VariableType = plain; declared++; }
                    }

                    foreach (var instruction in method.Body.Instructions)
                    {
                        var typeOperand = instruction.Operand as TypeReference;
                        if (typeOperand != null)
                        {
                            plain = Decrypted(typeOperand);
                            if (plain != typeOperand) { instruction.Operand = plain; declared++; }
                            continue;
                        }

                        var fieldOperand = instruction.Operand as FieldReference;
                        if (fieldOperand != null && !(fieldOperand is FieldDefinition))
                        {
                            plain = Decrypted(fieldOperand.FieldType);
                            if (plain == fieldOperand.FieldType) continue;
                            FieldDefinition target = null;
                            try { target = fieldOperand.Resolve(); }
                            catch (Exception) { }
                            if (target != null) continue;

                            var before = fieldOperand.FullName;
                            var original = fieldOperand.FieldType;
                            fieldOperand.FieldType = plain;
                            try { target = fieldOperand.Resolve(); }
                            catch (Exception) { target = null; }
                            if (target == null)
                            {
                                fieldOperand.FieldType = original;
                                continue;
                            }
                            if (handledNames.Add(before))
                            {
                                report.Simplified.Add(before + "  ->  " + fieldOperand.FullName);
                            }
                            continue;
                        }

                        var called = instruction.Operand as MethodReference;
                        if (called == null || called is MethodDefinition) continue;
                        var owner = called.DeclaringType as GenericInstanceType;
                        if (owner == null || !IsEncryptedValue(owner.ElementType) || owner.GenericArguments.Count != 1) continue;

                        if (!called.HasThis && (called.Name == "op_Implicit" || called.Name == "op_Explicit") && called.Parameters.Count == 1)
                        {
                            // The value on the stack is already the plain T the operator would give.
                            instruction.OpCode = OpCodes.Nop;
                            instruction.Operand = null;
                        }
                        else if (called.HasThis && called.Name == "Get" && called.Parameters.Count == 0)
                        {
                            // Get() was called on the address of the value: ldobj reads it.
                            instruction.OpCode = OpCodes.Ldobj;
                            instruction.Operand = owner.GenericArguments[0];
                        }
                        else
                        {
                            continue;
                        }
                        if (handledNames.Add(called.FullName))
                        {
                            report.Simplified.Add(called.FullName + "  ->  " + (instruction.OpCode.Code == Code.Nop ? "nothing, the value is plain" : "ldobj"));
                        }
                    }
                }
            }
            if (declared > 0)
            {
                report.Simplified.Add("EncryptedValue<T> declared by the extension  ->  T (" + declared + " places)");
            }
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

    /// <summary>
    /// Unity's multipart forms, which Ferrite lacks, written into the converted extension:
    /// IMultipartFormSection, MultipartFormDataSection, MultipartFormFileSection, and the
    /// UnityWebRequest methods that take them. Constructors, content types and the layout of the
    /// body are those of Unity; the request itself is Ferrite's.
    /// The types go in a namespace of the extension's own, so that two converted extensions never
    /// offer a plugin the same name twice. They are public because the extension's own public
    /// signatures may cite them.
    /// </summary>
    internal sealed class MultipartForms
    {
        private const string UnityNamespace = "UnityEngine.Networking";
        private const string FerriteNamespace = "Ferrite.Networking";

        private readonly ModuleDefinition _module;
        private readonly Func<string, TypeDefinition> _ferrite;
        private readonly string _namespace;
        private readonly Dictionary<string, TypeDefinition> _types = new Dictionary<string, TypeDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<string, MethodDefinition> _requestMethods = new Dictionary<string, MethodDefinition>(StringComparer.Ordinal);

        private TypeReference _string, _void, _int, _bool, _bytes, _encoding, _stream;
        private MethodReference _utf8, _getBytes, _getString, _webName, _isNullOrEmpty, _concat2, _concat3;
        private TypeDefinition _helper;
        private MethodDefinition _bytesOf, _charset, _dataContentType, _orDefault;

        private MultipartForms(ModuleDefinition module, Func<string, TypeDefinition> ferrite)
        {
            _module = module;
            _ferrite = ferrite;
            _namespace = NamespaceOf(module);
        }

        /// <summary>The namespace of the types the conversion adds to this extension.</summary>
        internal static string NamespaceOf(ModuleDefinition module)
        {
            return "FerriteShims" + new string(module.Assembly.Name.Name.Where(char.IsLetterOrDigit).ToArray());
        }

        public static bool Rebuilds(TypeReference type)
        {
            return type.DeclaringType == null && type.Namespace == UnityNamespace
                && (type.Name == "IMultipartFormSection" || type.Name == "MultipartFormDataSection" || type.Name == "MultipartFormFileSection");
        }

        /// <summary>
        /// Adds the types to the module. Returns null, having added nothing, when a type they are
        /// built on is missing: the caller then neutralizes the sections as any other Unity type.
        /// </summary>
        /// <param name="module">The extension.</param>
        /// <param name="ferrite">Finds a type of Ferrite by its full name, or returns null.</param>
        public static MultipartForms Build(ModuleDefinition module, Func<string, TypeDefinition> ferrite)
        {
            var forms = new MultipartForms(module, ferrite);
            return forms.Build() ? forms : null;
        }

        public TypeDefinition Type(string name)
        {
            return _types[name];
        }

        /// <summary>The rebuilt counterpart of a UnityWebRequest method Ferrite lacks, or null.</summary>
        public MethodDefinition Replacement(MethodReference called)
        {
            if (called.HasThis || called.DeclaringType.FullName != FerriteNamespace + ".UnityWebRequest") return null;
            MethodDefinition method;
            return _requestMethods.TryGetValue(Signature(called), out method) ? method : null;
        }

        private static string Signature(MethodReference method)
        {
            return method.Name + "(" + string.Join(",", method.Parameters.Select(p => p.ParameterType.FullName)) + ")";
        }

        private bool Build()
        {
            var list = Library(_module, "System.Collections.Generic", "List`1", false);
            var guid = Library(_module, "System", "Guid", true);
            _encoding = Library(_module, "System.Text", "Encoding", false);
            _stream = Library(_module, "System.IO", "MemoryStream", false);
            var request = _ferrite(FerriteNamespace + ".UnityWebRequest");
            var upload = _ferrite(FerriteNamespace + ".UploadHandler");
            var uploadRaw = _ferrite(FerriteNamespace + ".UploadHandlerRaw");
            var downloadBuffer = _ferrite(FerriteNamespace + ".DownloadHandlerBuffer");
            if (list == null || guid == null || _encoding == null || _stream == null
                || request == null || upload == null || uploadRaw == null || downloadBuffer == null) return false;

            var newRequests = request.Methods.Where(m => m.IsConstructor && m.IsPublic && m.Parameters.Count == 4).ToList();
            var newUpload = uploadRaw.Methods.FirstOrDefault(m => m.IsConstructor && m.IsPublic && m.Parameters.Count == 1);
            var newDownload = downloadBuffer.Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic && m.IsPublic && m.Parameters.Count == 0);
            var setContentType = upload.Methods.FirstOrDefault(m => m.Name == "set_contentType" && m.IsPublic);
            if (newRequests.Count == 0 || newUpload == null || newDownload == null || setContentType == null) return false;

            _string = _module.TypeSystem.String;
            _void = _module.TypeSystem.Void;
            _int = _module.TypeSystem.Int32;
            _bool = _module.TypeSystem.Boolean;
            _bytes = new ArrayType(_module.TypeSystem.Byte);
            _utf8 = Method(_encoding, "get_UTF8", _encoding, false);
            _getBytes = Method(_encoding, "GetBytes", _bytes, true, _string);
            _getString = Method(_encoding, "GetString", _string, true, _bytes);
            _webName = Method(_encoding, "get_WebName", _string, true);
            _isNullOrEmpty = Method(_string, "IsNullOrEmpty", _bool, false, _string);
            _concat2 = Method(_string, "Concat", _string, false, _string, _string);
            _concat3 = Method(_string, "Concat", _string, false, _string, _string, _string);

            BuildTextHelpers();
            var section = BuildSectionInterface();
            BuildDataSection(section);
            BuildFileSection(section);

            list.GenericParameters.Add(new GenericParameter(list));
            var sections = new GenericInstanceType(list);
            sections.GenericArguments.Add(section);

            var serialize = BuildSerialize(list, sections, section);
            var boundary = BuildGenerateBoundary(guid);
            var uploadOf = BuildUpload(sections, serialize, _module.ImportReference(upload),
                _module.ImportReference(newUpload), _module.ImportReference(setContentType));
            foreach (var constructor in newRequests)
            {
                BuildPost(sections, boundary, uploadOf, _module.ImportReference(request),
                    _module.ImportReference(constructor), _module.ImportReference(newDownload));
            }
            return true;
        }

        // --- References ---------------------------------------------------------------------

        /// <summary>
        /// A .NET library type, cited through an assembly that offers it on .NET 11: the one the
        /// extension already uses for it, else its core library, else another it references.
        /// </summary>
        internal static TypeReference Library(ModuleDefinition module, string typeNamespace, string name, bool isValueType)
        {
            var fullName = typeNamespace + "." + name;
            var scopes = module.GetTypeReferences().Where(t => t.DeclaringType == null && t.FullName == fullName).Select(t => t.Scope).ToList();
            scopes.Add(module.TypeSystem.CoreLibrary);
            scopes.AddRange(module.AssemblyReferences.Where(r => r.Name == "mscorlib" || r.Name == "netstandard" || r.Name.StartsWith("System", StringComparison.Ordinal)));
            foreach (var scope in scopes)
            {
                var type = new TypeReference(typeNamespace, name, module, scope, isValueType);
                try
                {
                    if (type.Resolve() != null) return type;
                }
                catch (Exception) { }
            }
            return null;
        }

        internal static MethodReference Method(TypeReference declaring, string name, TypeReference result, bool hasThis, params TypeReference[] parameters)
        {
            var method = new MethodReference(name, result, declaring) { HasThis = hasThis };
            foreach (var parameter in parameters) method.Parameters.Add(new ParameterDefinition(parameter));
            return method;
        }

        // --- Definitions --------------------------------------------------------------------

        private TypeDefinition AddType(string name, TypeAttributes attributes, bool isInterface)
        {
            var type = new TypeDefinition(_namespace, name, attributes, isInterface ? null : _module.TypeSystem.Object);
            _module.Types.Add(type);
            return type;
        }

        private MethodDefinition AddHelper(string name, TypeReference result, params TypeReference[] parameters)
        {
            var method = new MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, result);
            for (var i = 0; i < parameters.Length; i++)
                method.Parameters.Add(new ParameterDefinition("arg" + i, ParameterAttributes.None, parameters[i]));
            method.Body.InitLocals = true;
            _helper.Methods.Add(method);
            return method;
        }

        /// <summary>Ends the method, and shortens its instructions.</summary>
        private static void Close(MethodDefinition method, ILProcessor il)
        {
            il.Emit(OpCodes.Ret);
            method.Body.OptimizeMacros();
        }

        /// <summary>Pushes the encoding in the argument, or UTF-8 when it is null.</summary>
        private void EmitEncoding(ILProcessor il, ParameterDefinition encoding)
        {
            var given = Instruction.Create(OpCodes.Nop);
            il.Emit(OpCodes.Ldarg, encoding);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Brtrue, given);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Call, _utf8);
            il.Append(given);
        }

        private void BuildTextHelpers()
        {
            _helper = AddType("MultipartForm", TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, false);

            // value, or fallback when it is null or empty
            _orDefault = AddHelper("OrDefault", _string, _string, _string);
            var il = _orDefault.Body.GetILProcessor();
            var useFallback = Instruction.Create(OpCodes.Ldarg, _orDefault.Parameters[1]);
            il.Emit(OpCodes.Ldarg, _orDefault.Parameters[0]);
            il.Emit(OpCodes.Call, _isNullOrEmpty);
            il.Emit(OpCodes.Brtrue, useFallback);
            il.Emit(OpCodes.Ldarg, _orDefault.Parameters[0]);
            il.Emit(OpCodes.Ret);
            il.Append(useFallback);
            Close(_orDefault, il);

            // (encoding ?? UTF8).GetBytes(text ?? "")
            _bytesOf = AddHelper("BytesOf", _bytes, _string, _encoding);
            il = _bytesOf.Body.GetILProcessor();
            EmitEncoding(il, _bytesOf.Parameters[1]);
            il.Emit(OpCodes.Ldarg, _bytesOf.Parameters[0]);
            il.Emit(OpCodes.Ldstr, "");
            il.Emit(OpCodes.Call, _orDefault);
            il.Emit(OpCodes.Callvirt, _getBytes);
            Close(_bytesOf, il);

            // "text/plain; charset=" + encoding name: a file section made from text
            _charset = AddHelper("Charset", _string, _encoding);
            il = _charset.Body.GetILProcessor();
            il.Emit(OpCodes.Ldstr, "text/plain; charset=");
            EmitEncoding(il, _charset.Parameters[0]);
            il.Emit(OpCodes.Callvirt, _webName);
            il.Emit(OpCodes.Call, _concat2);
            Close(_charset, il);

            // A data section made from text: its type, with "; encoding=" added unless it has one
            _dataContentType = AddHelper("DataContentType", _string, _string, _encoding);
            il = _dataContentType.Body.GetILProcessor();
            var unchanged = Instruction.Create(OpCodes.Ldarg, _dataContentType.Parameters[0]);
            il.Emit(OpCodes.Ldarg, _dataContentType.Parameters[0]);
            il.Emit(OpCodes.Brfalse, unchanged);
            il.Emit(OpCodes.Ldarg, _dataContentType.Parameters[0]);
            il.Emit(OpCodes.Ldstr, "encoding=");
            il.Emit(OpCodes.Callvirt, Method(_string, "Contains", _bool, true, _string));
            il.Emit(OpCodes.Brtrue, unchanged);
            il.Emit(OpCodes.Ldarg, _dataContentType.Parameters[0]);
            il.Emit(OpCodes.Callvirt, Method(_string, "Trim", _string, true));
            il.Emit(OpCodes.Ldstr, "; encoding=");
            EmitEncoding(il, _dataContentType.Parameters[1]);
            il.Emit(OpCodes.Callvirt, _webName);
            il.Emit(OpCodes.Call, _concat3);
            il.Emit(OpCodes.Ret);
            il.Append(unchanged);
            Close(_dataContentType, il);
        }

        private static readonly string[] SectionProperties = { "sectionName", "sectionData", "fileName", "contentType" };

        private TypeDefinition BuildSectionInterface()
        {
            var type = AddType("IMultipartFormSection", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract, true);
            foreach (var name in SectionProperties)
            {
                var getter = new MethodDefinition("get_" + name, MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual
                    | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.SpecialName, name == "sectionData" ? _bytes : _string);
                type.Methods.Add(getter);
                type.Properties.Add(new PropertyDefinition(name, PropertyAttributes.None, getter.ReturnType) { GetMethod = getter });
            }
            _types[type.Name] = type;
            return type;
        }

        /// <summary>
        /// A section class: one field per property, and the constructor every other one calls. It
        /// takes the properties in the order of <paramref name="order"/>.
        /// </summary>
        private TypeDefinition BuildSection(string name, TypeDefinition section, string[] order, out MethodDefinition main)
        {
            var type = AddType(name, TypeAttributes.Public | TypeAttributes.BeforeFieldInit, false);
            type.Interfaces.Add(new InterfaceImplementation(section));
            var fields = new Dictionary<string, FieldDefinition>(StringComparer.Ordinal);
            foreach (var property in SectionProperties)
            {
                var field = new FieldDefinition("_" + property, FieldAttributes.Private | FieldAttributes.InitOnly, property == "sectionData" ? _bytes : _string);
                type.Fields.Add(field);
                fields[property] = field;

                var getter = new MethodDefinition("get_" + property, MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final
                    | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.SpecialName, field.FieldType);
                var get = getter.Body.GetILProcessor();
                get.Emit(OpCodes.Ldarg_0);
                get.Emit(OpCodes.Ldfld, field);
                get.Emit(OpCodes.Ret);
                type.Methods.Add(getter);
                type.Properties.Add(new PropertyDefinition(property, PropertyAttributes.None, field.FieldType) { GetMethod = getter });
            }

            main = NewConstructor(type, order.Select(p => fields[p].FieldType).ToArray());
            var il = main.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, Method(_module.TypeSystem.Object, ".ctor", _void, true));
            for (var i = 0; i < order.Length; i++)
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg, main.Parameters[i]);
                // Unity gives a file section without a name or a type these two.
                if (name == "MultipartFormFileSection" && (order[i] == "fileName" || order[i] == "contentType"))
                {
                    il.Emit(OpCodes.Ldstr, order[i] == "fileName" ? "file.dat" : "application/octet-stream");
                    il.Emit(OpCodes.Call, _orDefault);
                }
                il.Emit(OpCodes.Stfld, fields[order[i]]);
            }
            Close(main, il);
            _types[name] = type;
            return type;
        }

        private MethodDefinition NewConstructor(TypeDefinition type, params TypeReference[] parameters)
        {
            var constructor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.HideBySig
                | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, _void);
            for (var i = 0; i < parameters.Length; i++)
                constructor.Parameters.Add(new ParameterDefinition("arg" + i, ParameterAttributes.None, parameters[i]));
            type.Methods.Add(constructor);
            return constructor;
        }

        /// <summary>A constructor that calls the main one with the arguments <paramref name="push"/> puts on the stack.</summary>
        private void AddConstructor(TypeDefinition type, MethodDefinition main, Action<ILProcessor, IList<ParameterDefinition>> push, params TypeReference[] parameters)
        {
            var constructor = NewConstructor(type, parameters);
            var il = constructor.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            push(il, constructor.Parameters);
            il.Emit(OpCodes.Call, main);
            Close(constructor, il);
        }

        private static void PushOrNull(ILProcessor il, ParameterDefinition parameter)
        {
            if (parameter == null) il.Emit(OpCodes.Ldnull);
            else il.Emit(OpCodes.Ldarg, parameter);
        }

        private void PushBytes(ILProcessor il, ParameterDefinition text, ParameterDefinition encoding)
        {
            il.Emit(OpCodes.Ldarg, text);
            PushOrNull(il, encoding);
            il.Emit(OpCodes.Call, _bytesOf);
        }

        private void BuildDataSection(TypeDefinition section)
        {
            MethodDefinition main;
            // (name, data, contentType)
            var type = BuildSection("MultipartFormDataSection", section, new[] { "sectionName", "sectionData", "contentType" }, out main);

            AddConstructor(type, main, (il, p) => { PushOrNull(il, p[0]); PushOrNull(il, p[1]); PushOrNull(il, null); }, _string, _bytes);
            AddConstructor(type, main, (il, p) => { PushOrNull(il, null); PushOrNull(il, p[0]); PushOrNull(il, null); }, _bytes);

            // From text: (name, data, encoding, contentType), (name, data, contentType), (name, data), (data)
            Action<ILProcessor, ParameterDefinition, ParameterDefinition, ParameterDefinition, ParameterDefinition> text = (il, name, data, encoding, contentType) =>
            {
                PushOrNull(il, name);
                PushBytes(il, data, encoding);
                if (contentType == null) il.Emit(OpCodes.Ldstr, "text/plain");
                else il.Emit(OpCodes.Ldarg, contentType);
                PushOrNull(il, encoding);
                il.Emit(OpCodes.Call, _dataContentType);
            };
            AddConstructor(type, main, (il, p) => text(il, p[0], p[1], p[2], p[3]), _string, _string, _encoding, _string);
            AddConstructor(type, main, (il, p) => text(il, p[0], p[1], null, p[2]), _string, _string, _string);
            AddConstructor(type, main, (il, p) => text(il, p[0], p[1], null, null), _string, _string);
            AddConstructor(type, main, (il, p) => text(il, null, p[0], null, null), _string);
        }

        private void BuildFileSection(TypeDefinition section)
        {
            MethodDefinition main;
            // (name, data, fileName, contentType)
            var type = BuildSection("MultipartFormFileSection", section, new[] { "sectionName", "sectionData", "fileName", "contentType" }, out main);

            AddConstructor(type, main, (il, p) => { PushOrNull(il, null); PushOrNull(il, p[0]); PushOrNull(il, null); PushOrNull(il, null); }, _bytes);
            AddConstructor(type, main, (il, p) => { PushOrNull(il, null); PushOrNull(il, p[1]); PushOrNull(il, p[0]); PushOrNull(il, null); }, _string, _bytes);

            // From text: (name, data, encoding, fileName), (data, encoding, fileName), (data, fileName)
            Action<ILProcessor, ParameterDefinition, ParameterDefinition, ParameterDefinition, ParameterDefinition> text = (il, name, data, encoding, fileName) =>
            {
                PushOrNull(il, name);
                PushBytes(il, data, encoding);
                il.Emit(OpCodes.Ldarg, fileName);
                il.Emit(OpCodes.Ldstr, "file.txt");
                il.Emit(OpCodes.Call, _orDefault);
                PushOrNull(il, encoding);
                il.Emit(OpCodes.Call, _charset);
            };
            AddConstructor(type, main, (il, p) => text(il, p[0], p[1], p[2], p[3]), _string, _string, _encoding, _string);
            AddConstructor(type, main, (il, p) => text(il, null, p[0], p[1], p[2]), _string, _encoding, _string);
            AddConstructor(type, main, (il, p) => text(il, null, p[0], null, p[1]), _string, _string);
        }

        // --- UnityWebRequest ----------------------------------------------------------------

        private void AddRequestMethod(MethodDefinition method)
        {
            _requestMethods[Signature(method)] = method;
        }

        private MethodDefinition BuildSerialize(TypeReference list, GenericInstanceType sections, TypeDefinition section)
        {
            // Writes bytes, unless they are null.
            var writeBytes = AddHelper("WriteBytes", _void, _stream, _bytes);
            var il = writeBytes.Body.GetILProcessor();
            var end = Instruction.Create(OpCodes.Nop);
            il.Emit(OpCodes.Ldarg, writeBytes.Parameters[1]);
            il.Emit(OpCodes.Brfalse, end);
            il.Emit(OpCodes.Ldarg, writeBytes.Parameters[0]);
            il.Emit(OpCodes.Ldarg, writeBytes.Parameters[1]);
            il.Emit(OpCodes.Ldc_I4, 0);
            il.Emit(OpCodes.Ldarg, writeBytes.Parameters[1]);
            il.Emit(OpCodes.Ldlen);
            il.Emit(OpCodes.Conv_I4);
            il.Emit(OpCodes.Callvirt, Method(_stream, "Write", _void, true, _bytes, _int, _int));
            il.Append(end);
            Close(writeBytes, il);

            var writeText = AddHelper("WriteText", _void, _stream, _string);
            il = writeText.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg, writeText.Parameters[0]);
            il.Emit(OpCodes.Ldarg, writeText.Parameters[1]);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Call, _bytesOf);
            il.Emit(OpCodes.Call, writeBytes);
            Close(writeText, il);

            // Writes before + value + after, unless the value is null or empty.
            var writeValue = AddHelper("WriteValue", _void, _stream, _string, _string, _string);
            il = writeValue.Body.GetILProcessor();
            end = Instruction.Create(OpCodes.Nop);
            il.Emit(OpCodes.Ldarg, writeValue.Parameters[2]);
            il.Emit(OpCodes.Call, _isNullOrEmpty);
            il.Emit(OpCodes.Brtrue, end);
            il.Emit(OpCodes.Ldarg, writeValue.Parameters[0]);
            il.Emit(OpCodes.Ldarg, writeValue.Parameters[1]);
            il.Emit(OpCodes.Ldarg, writeValue.Parameters[2]);
            il.Emit(OpCodes.Ldarg, writeValue.Parameters[3]);
            il.Emit(OpCodes.Call, _concat3);
            il.Emit(OpCodes.Call, writeText);
            il.Append(end);
            Close(writeValue, il);

            var method = AddHelper("SerializeFormSections", _bytes, sections, _bytes);
            var stream = new VariableDefinition(_stream);
            var index = new VariableDefinition(_int);
            var current = new VariableDefinition(section);
            method.Body.Variables.Add(stream);
            method.Body.Variables.Add(index);
            method.Body.Variables.Add(current);
            var getCount = Method(sections, "get_Count", _int, true);
            var getItem = Method(sections, "get_Item", list.GenericParameters[0], true, _int);

            il = method.Body.GetILProcessor();
            Action<string> writeLiteral = text =>
            {
                il.Emit(OpCodes.Ldloc, stream);
                il.Emit(OpCodes.Ldstr, text);
                il.Emit(OpCodes.Call, writeText);
            };
            Action writeBoundary = () =>
            {
                il.Emit(OpCodes.Ldloc, stream);
                il.Emit(OpCodes.Ldarg, method.Parameters[1]);
                il.Emit(OpCodes.Call, writeBytes);
            };
            Action<string, string, string> writeProperty = (before, property, after) =>
            {
                il.Emit(OpCodes.Ldloc, stream);
                il.Emit(OpCodes.Ldstr, before);
                il.Emit(OpCodes.Ldloc, current);
                il.Emit(OpCodes.Callvirt, section.Methods.First(m => m.Name == "get_" + property));
                il.Emit(OpCodes.Ldstr, after);
                il.Emit(OpCodes.Call, writeValue);
            };

            // No sections, no body: null, as in Unity.
            var empty = Instruction.Create(OpCodes.Ldnull);
            var start = Instruction.Create(OpCodes.Newobj, Method(_stream, ".ctor", _void, true));
            il.Emit(OpCodes.Ldarg, method.Parameters[0]);
            il.Emit(OpCodes.Brfalse, empty);
            il.Emit(OpCodes.Ldarg, method.Parameters[0]);
            il.Emit(OpCodes.Callvirt, getCount);
            il.Emit(OpCodes.Brtrue, start);
            il.Append(empty);
            il.Emit(OpCodes.Ret);

            il.Append(start);
            il.Emit(OpCodes.Stloc, stream);
            var check = Instruction.Create(OpCodes.Ldloc, index);
            var next = Instruction.Create(OpCodes.Ldarg, method.Parameters[0]);
            il.Emit(OpCodes.Br, check);

            il.Append(next);
            il.Emit(OpCodes.Ldloc, index);
            il.Emit(OpCodes.Callvirt, getItem);
            il.Emit(OpCodes.Stloc, current);
            writeLiteral("\r\n--");
            writeBoundary();
            writeLiteral("\r\nContent-Disposition: form-data");
            writeProperty("; name=\"", "sectionName", "\"");
            writeProperty("; filename=\"", "fileName", "\"");
            writeLiteral("\r\n");
            writeProperty("Content-Type: ", "contentType", "\r\n");
            writeLiteral("\r\n");
            il.Emit(OpCodes.Ldloc, stream);
            il.Emit(OpCodes.Ldloc, current);
            il.Emit(OpCodes.Callvirt, section.Methods.First(m => m.Name == "get_sectionData"));
            il.Emit(OpCodes.Call, writeBytes);
            il.Emit(OpCodes.Ldloc, index);
            il.Emit(OpCodes.Ldc_I4, 1);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Stloc, index);

            il.Append(check);
            il.Emit(OpCodes.Ldarg, method.Parameters[0]);
            il.Emit(OpCodes.Callvirt, getCount);
            il.Emit(OpCodes.Blt, next);

            writeLiteral("\r\n--");
            writeBoundary();
            writeLiteral("--\r\n");
            il.Emit(OpCodes.Ldloc, stream);
            il.Emit(OpCodes.Callvirt, Method(_stream, "ToArray", _bytes, true));
            Close(method, il);
            AddRequestMethod(method);
            return method;
        }

        private MethodDefinition BuildGenerateBoundary(TypeReference guid)
        {
            var method = AddHelper("GenerateBoundary", _bytes);
            var value = new VariableDefinition(guid);
            method.Body.Variables.Add(value);
            var il = method.Body.GetILProcessor();
            il.Emit(OpCodes.Call, Method(guid, "NewGuid", guid, false));
            il.Emit(OpCodes.Stloc, value);
            il.Emit(OpCodes.Ldstr, "FerriteBoundary");
            il.Emit(OpCodes.Ldloca, value);
            il.Emit(OpCodes.Ldstr, "N");
            il.Emit(OpCodes.Call, Method(guid, "ToString", _string, true, _string));
            il.Emit(OpCodes.Call, _concat2);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Call, _bytesOf);
            Close(method, il);
            AddRequestMethod(method);
            return method;
        }

        /// <summary>The upload handler with the body and its content type, or null when there are no sections.</summary>
        private MethodDefinition BuildUpload(TypeReference sections, MethodDefinition serialize, TypeReference handler, MethodReference newUpload, MethodReference setContentType)
        {
            var method = AddHelper("Upload", handler, sections, _bytes);
            var body = new VariableDefinition(_bytes);
            method.Body.Variables.Add(body);
            var il = method.Body.GetILProcessor();
            var some = Instruction.Create(OpCodes.Ldloc, body);
            il.Emit(OpCodes.Ldarg, method.Parameters[0]);
            il.Emit(OpCodes.Ldarg, method.Parameters[1]);
            il.Emit(OpCodes.Call, serialize);
            il.Emit(OpCodes.Stloc, body);
            il.Emit(OpCodes.Ldloc, body);
            il.Emit(OpCodes.Brtrue, some);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ret);
            il.Append(some);
            il.Emit(OpCodes.Newobj, newUpload);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldstr, "multipart/form-data; boundary=");
            il.Emit(OpCodes.Call, _utf8);
            il.Emit(OpCodes.Ldarg, method.Parameters[1]);
            il.Emit(OpCodes.Callvirt, _getString);
            il.Emit(OpCodes.Call, _concat2);
            il.Emit(OpCodes.Callvirt, setContentType);
            Close(method, il);
            return method;
        }

        /// <summary>Post(uri, sections, boundary) and Post(uri, sections), for the kind of address the constructor takes.</summary>
        private void BuildPost(TypeReference sections, MethodDefinition generateBoundary, MethodDefinition upload, TypeReference request, MethodReference newRequest, MethodReference newDownload)
        {
            var address = newRequest.Parameters[0].ParameterType;
            var withBoundary = AddHelper("Post", request, address, sections, _bytes);
            var il = withBoundary.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg, withBoundary.Parameters[0]);
            il.Emit(OpCodes.Ldstr, "POST");
            il.Emit(OpCodes.Newobj, newDownload);
            il.Emit(OpCodes.Ldarg, withBoundary.Parameters[1]);
            il.Emit(OpCodes.Ldarg, withBoundary.Parameters[2]);
            il.Emit(OpCodes.Call, upload);
            il.Emit(OpCodes.Newobj, newRequest);
            Close(withBoundary, il);
            AddRequestMethod(withBoundary);

            var post = AddHelper("Post", request, address, sections);
            il = post.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg, post.Parameters[0]);
            il.Emit(OpCodes.Ldarg, post.Parameters[1]);
            il.Emit(OpCodes.Call, generateBoundary);
            il.Emit(OpCodes.Call, withBoundary);
            Close(post, il);
            AddRequestMethod(post);
        }
    }
}
