#if CARBON
// Oxide's RustPlugin fills the plugin's fields marked [OnlinePlayers], Hash<BasePlayer, T>, with
// one T per online player: when the plugin loads, when a player connects, and it removes the
// player on the tick after the disconnection. Earlier builds of Carbon have neither the
// attribute nor that code: the attribute is rebuilt here, and FerriteOnlinePlayers does the same work, called by hooks
// the script adds to the plugin's class (Init, OnPlayerConnected, OnPlayerDisconnected). On
// Oxide all of this is left out, and Oxide's own code runs. Rebuilt by Convert-PluginToFerrite.ps1.

[global::System.AttributeUsage(global::System.AttributeTargets.Field)]
public sealed class OnlinePlayersAttribute : global::System.Attribute
{
}

public static class FerriteOnlinePlayers
{
    private const global::System.Reflection.BindingFlags FieldFlags =
        global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.NonPublic;

    // When the plugin loads: every player already online.
    public static void AddAll(object plugin)
    {
        foreach (var player in global::BasePlayer.activePlayerList)
        {
            Add(plugin, player);
        }
    }

    // As Oxide's AddOnlinePlayer: a new T, built with the player when T has such a constructor,
    // its public Player field set, added under the player.
    public static void Add(object plugin, global::BasePlayer player)
    {
        foreach (var field in Fields(plugin))
        {
            var valueType = field.FieldType.GetGenericArguments()[1];
            var constructor = valueType.GetConstructor(new[] { typeof(global::BasePlayer) });
            var value = constructor != null
                ? constructor.Invoke(new object[] { player })
                : global::System.Activator.CreateInstance(valueType);
            valueType.GetField("Player").SetValue(value, player);
            var add = field.FieldType.GetMethod("Add", new[] { typeof(global::BasePlayer), valueType });
            add.Invoke(field.GetValue(plugin), new[] { player, value });
        }
    }

    public static void Remove(object plugin, global::BasePlayer player)
    {
        foreach (var field in Fields(plugin))
        {
            var remove = field.FieldType.GetMethod("Remove", new[] { typeof(global::BasePlayer) });
            remove.Invoke(field.GetValue(plugin), new object[] { player });
        }
    }

    // The fields Oxide would track: marked [OnlinePlayers], a generic type keyed by BasePlayer
    // with Add and Remove, whose value type has a public Player field and a constructor that
    // takes the player or nothing.
    private static global::System.Collections.Generic.IEnumerable<global::System.Reflection.FieldInfo> Fields(object plugin)
    {
        foreach (var field in plugin.GetType().GetFields(FieldFlags))
        {
            if (field.GetCustomAttributes(typeof(OnlinePlayersAttribute), true).Length == 0)
            {
                continue;
            }

            var arguments = field.FieldType.IsGenericType ? field.FieldType.GetGenericArguments() : new global::System.Type[0];
            if (arguments.Length != 2 || arguments[0] != typeof(global::BasePlayer))
            {
                continue;
            }

            if (arguments[1].GetField("Player") == null)
            {
                continue;
            }

            if (arguments[1].GetConstructor(new[] { typeof(global::BasePlayer) }) == null
                && arguments[1].GetConstructor(global::System.Type.EmptyTypes) == null)
            {
                continue;
            }

            if (field.FieldType.GetMethod("Add", arguments) == null
                || field.FieldType.GetMethod("Remove", new[] { typeof(global::BasePlayer) }) == null)
            {
                continue;
            }

            yield return field;
        }
    }
}
#endif
