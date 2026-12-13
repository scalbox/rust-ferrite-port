// Ferrite lacks DownloadHandlerScript: it is rebuilt on Ferrite's DownloadHandler, which has the
// same protected virtual members (ReceiveData, GetData, ...). Oxide publicizes Ferrite's
// assemblies and Carbon does not, so on the server those members are public on Oxide and
// protected on Carbon, and an override must have the same access as its base member.
// FerriteDownloadHandlerBase overrides them with the access each server compiles them with,
// and DownloadHandlerScript declares them again, protected virtual as on Unity: the plugin's
// 'protected override' stays right on both. Rebuilt by Convert-PluginToFerrite.ps1.

public abstract class FerriteDownloadHandlerBase : global::Ferrite.Networking.DownloadHandler
{
#if CARBON
    protected override byte[] GetData()
    {
        return ScriptGetData();
    }

    protected override string GetText()
    {
        return ScriptGetText();
    }

    protected override bool ReceiveData(byte[] data, int dataLength)
    {
        return ScriptReceiveData(data, dataLength);
    }

    protected override void ReceiveContentLengthHeader(ulong contentLength)
    {
        ScriptReceiveContentLengthHeader(contentLength);
    }

    protected override void CompleteContent()
    {
        ScriptCompleteContent();
    }

    protected override float GetProgress()
    {
        return ScriptGetProgress();
    }
#else
    public override byte[] GetData()
    {
        return ScriptGetData();
    }

    public override string GetText()
    {
        return ScriptGetText();
    }

    public override bool ReceiveData(byte[] data, int dataLength)
    {
        return ScriptReceiveData(data, dataLength);
    }

    public override void ReceiveContentLengthHeader(ulong contentLength)
    {
        ScriptReceiveContentLengthHeader(contentLength);
    }

    public override void CompleteContent()
    {
        ScriptCompleteContent();
    }

    public override float GetProgress()
    {
        return ScriptGetProgress();
    }
#endif

    protected abstract byte[] ScriptGetData();

    protected abstract string ScriptGetText();

    protected abstract bool ScriptReceiveData(byte[] data, int dataLength);

    protected abstract void ScriptReceiveContentLengthHeader(ulong contentLength);

    protected abstract void ScriptCompleteContent();

    protected abstract float ScriptGetProgress();

    // Ferrite's own behaviour, for the members the plugin does not override.
    protected byte[] FerriteGetData()
    {
        return base.GetData();
    }

    protected string FerriteGetText()
    {
        return base.GetText();
    }

    protected bool FerriteReceiveData(byte[] data, int dataLength)
    {
        return base.ReceiveData(data, dataLength);
    }

    protected void FerriteReceiveContentLengthHeader(ulong contentLength)
    {
        base.ReceiveContentLengthHeader(contentLength);
    }

    protected void FerriteCompleteContent()
    {
        base.CompleteContent();
    }

    protected float FerriteGetProgress()
    {
        return base.GetProgress();
    }
}

public class DownloadHandlerScript : FerriteDownloadHandlerBase
{
    public DownloadHandlerScript()
    {
    }

    public DownloadHandlerScript(byte[] preallocatedBuffer)
    {
    }

    protected new virtual byte[] GetData()
    {
        return FerriteGetData();
    }

    protected new virtual string GetText()
    {
        return FerriteGetText();
    }

    protected new virtual bool ReceiveData(byte[] data, int dataLength)
    {
        return FerriteReceiveData(data, dataLength);
    }

    protected new virtual void ReceiveContentLengthHeader(ulong contentLength)
    {
        FerriteReceiveContentLengthHeader(contentLength);
    }

    protected new virtual void CompleteContent()
    {
        FerriteCompleteContent();
    }

    protected new virtual float GetProgress()
    {
        return FerriteGetProgress();
    }

    protected sealed override byte[] ScriptGetData()
    {
        return GetData();
    }

    protected sealed override string ScriptGetText()
    {
        return GetText();
    }

    protected sealed override bool ScriptReceiveData(byte[] data, int dataLength)
    {
        return ReceiveData(data, dataLength);
    }

    protected sealed override void ScriptReceiveContentLengthHeader(ulong contentLength)
    {
        ReceiveContentLengthHeader(contentLength);
    }

    protected sealed override void ScriptCompleteContent()
    {
        CompleteContent();
    }

    protected sealed override float ScriptGetProgress()
    {
        return GetProgress();
    }
}
