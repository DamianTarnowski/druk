using Druk.Fonts;

namespace Druk.Samples;

/// <summary>An official file with the schema it was made by, as pages. Neither the form nor the company exists.</summary>
public static class OfficialForm
{
    public static Document Make()
    {
        var schemas = XsdSchemas.Read(File("official-form.xsd"), File("official-types.xsd")) is XsdSchemasResult.Done read ? read.Schemas : throw new InvalidDataException("The sample has no schema.");
        return schemas.Open(File("official-form.xml")) is XsdResult.Done done
            ? done.ToDocument(Liberation.Sans, new() { Accent = Colour.Hex("#9a3412"), AttachFiles = true })
            : throw new InvalidDataException("The sample is no file of the schema.");
    }

    public static byte[] File(string name)
    {
        using var file = typeof(OfficialForm).Assembly.GetManifestResourceStream(name)!;
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }
}
