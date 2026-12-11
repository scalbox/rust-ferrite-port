using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace RustFerritePort
{
    // Context that resolves from Ferrite's folders (bin, then the Oxide folder) before anything else.
    public sealed class FerriteModFixContext : AssemblyLoadContext
    {
        private readonly string[] _folders;

        public FerriteModFixContext(string[] folders) : base("ferrite-modfix", false)
        {
            _folders = folders;
        }

        protected override Assembly Load(AssemblyName name)
        {
            // Neither folder holds copies of the base library (checked: the only System.*.dll
            // files in bin are System.Composition.*, System.ClientModel, System.IO.Hashing and
            // System.Memory.Data, which .NET does not have): whatever is missing goes to the default.
            foreach (var folder in _folders)
            {
                string path = Path.Combine(folder, name.Name + ".dll");
                if (File.Exists(path)) return LoadFromAssemblyPath(path);
            }

            return null;
        }
    }
}
