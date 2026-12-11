// Ferrite lacks DownloadHandlerScript: its base, DownloadHandler, is extended the same way
// (protected ReceiveData). Rebuilt by Convert-PluginToFerrite.ps1.

public class DownloadHandlerScript : global::Ferrite.Networking.DownloadHandler
{
    public DownloadHandlerScript()
    {
    }

    public DownloadHandlerScript(byte[] preallocatedBuffer)
    {
    }
}
