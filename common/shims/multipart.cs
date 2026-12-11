// Ferrite lacks Unity's multipart support (IMultipartFormSection, WWWForm.AddBinaryData):
// rebuilt by Convert-PluginToFerrite.ps1.

public interface IMultipartFormSection
{
    string sectionName { get; }
    byte[] sectionData { get; }
    string fileName { get; }
    string contentType { get; }
}

public sealed class MultipartFormDataSection : IMultipartFormSection
{
    public string sectionName { get; }
    public byte[] sectionData { get; }
    public string fileName => null;
    public string contentType { get; }

    public MultipartFormDataSection(string name, byte[] data, string contentType)
    {
        sectionName = name;
        sectionData = data ?? new byte[0];
        this.contentType = contentType;
    }

    public MultipartFormDataSection(string name, byte[] data) : this(name, data, null)
    {
    }

    public MultipartFormDataSection(string name, string data) : this(name, global::System.Text.Encoding.UTF8.GetBytes(data ?? string.Empty), null)
    {
    }

    public MultipartFormDataSection(byte[] data) : this(null, data, null)
    {
    }

    public MultipartFormDataSection(string data) : this(null, data)
    {
    }
}

public sealed class MultipartFormFileSection : IMultipartFormSection
{
    public string sectionName { get; }
    public byte[] sectionData { get; }
    public string fileName { get; }
    public string contentType { get; }

    public MultipartFormFileSection(string name, byte[] data, string fileName, string contentType)
    {
        sectionName = string.IsNullOrEmpty(name) ? "file" : name;
        sectionData = data ?? new byte[0];
        this.fileName = string.IsNullOrEmpty(fileName) ? "file.dat" : fileName;
        this.contentType = string.IsNullOrEmpty(contentType) ? "application/octet-stream" : contentType;
    }

    public MultipartFormFileSection(string name, string data, global::System.Text.Encoding dataEncoding, string fileName)
        : this(name, (dataEncoding ?? global::System.Text.Encoding.UTF8).GetBytes(data ?? string.Empty), fileName, "text/plain; charset=" + (dataEncoding ?? global::System.Text.Encoding.UTF8).WebName)
    {
    }

    public MultipartFormFileSection(string data, global::System.Text.Encoding dataEncoding, string fileName) : this(null, data, dataEncoding, fileName)
    {
    }

    public MultipartFormFileSection(string data, string fileName) : this(null, data, null, fileName)
    {
    }

    public MultipartFormFileSection(string fileName, byte[] data) : this(null, data, fileName, null)
    {
    }
}

public sealed class FerriteMultipartForm
{
    private readonly global::System.Collections.Generic.List<IMultipartFormSection> _sections = new global::System.Collections.Generic.List<IMultipartFormSection>();

    public void AddField(string fieldName, string value)
    {
        _sections.Add(new MultipartFormDataSection(fieldName, value));
    }

    public void AddField(string fieldName, int value)
    {
        AddField(fieldName, value.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }

    public void AddBinaryData(string fieldName, byte[] contents, string fileName = null, string mimeType = null)
    {
        _sections.Add(new MultipartFormFileSection(fieldName, contents, fileName, mimeType));
    }

    public static global::Ferrite.Networking.UnityWebRequest Post(string uri, FerriteMultipartForm form)
    {
        return Post(uri, form._sections);
    }

    public static global::Ferrite.Networking.UnityWebRequest Post(string uri, global::System.Collections.Generic.List<IMultipartFormSection> sections)
    {
        var boundary = "FerriteBoundary" + global::System.Guid.NewGuid().ToString("N");
        var utf8 = global::System.Text.Encoding.UTF8;
        var body = new global::System.IO.MemoryStream();

        foreach (var section in sections)
        {
            var header = new global::System.Text.StringBuilder();
            header.Append("--").Append(boundary).Append("\r\n");
            header.Append("Content-Disposition: form-data; name=\"").Append(string.IsNullOrEmpty(section.sectionName) ? "field" : section.sectionName).Append('"');
            if (section.fileName != null)
            {
                header.Append("; filename=\"").Append(section.fileName).Append('"');
            }

            header.Append("\r\n");
            if (!string.IsNullOrEmpty(section.contentType))
            {
                header.Append("Content-Type: ").Append(section.contentType).Append("\r\n");
            }

            header.Append("\r\n");

            var headerBytes = utf8.GetBytes(header.ToString());
            body.Write(headerBytes, 0, headerBytes.Length);

            var data = section.sectionData ?? new byte[0];
            body.Write(data, 0, data.Length);
            body.Write(new byte[] { 13, 10 }, 0, 2);
        }

        var closing = utf8.GetBytes("--" + boundary + "--\r\n");
        body.Write(closing, 0, closing.Length);

        var upload = new global::Ferrite.Networking.UploadHandlerRaw(body.ToArray());
        upload.contentType = "multipart/form-data; boundary=" + boundary;

        var request = new global::Ferrite.Networking.UnityWebRequest(uri, "POST", new global::Ferrite.Networking.DownloadHandlerBuffer(), upload);
        request.SetRequestHeader("Content-Type", upload.contentType);
        return request;
    }
}
