// Carbon.Common, built before Rust for Ferrite dropped EncryptedValue<T>, still declares
// IsSteamId(this EncryptedValue<ulong>) next to the string and ulong overloads: the compiler
// meets the missing type while it picks one, and every x.IsSteamId() fails on Carbon (CS7069),
// whatever x is. The calls Carbon reports come here instead: the same check as Oxide's and
// Carbon's IsSteamId, on both. Rebuilt by Convert-PluginToFerrite.ps1.
public static class FerriteSteamId
{
    public static bool IsSteamId(string id)
    {
        ulong value;
        return ulong.TryParse(id, out value) && IsSteamId(value);
    }

    public static bool IsSteamId(ulong id)
    {
        return id > 76561197960265728UL;
    }
}
