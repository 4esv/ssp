using System.Text;

namespace Ssp.Web.Projects;

/// <summary>Reads the text of a netlist file from another tool.</summary>
public static class NetlistFile
{
    static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// The text of the file. The encoding comes from the byte order mark. With no mark the file is UTF-16 if its second
    /// byte is zero, then UTF-8, then Windows Latin, which gives a text for all bytes.
    /// </summary>
    // NOTE: Older Windows tools write a micro sign as one byte. UTF-8 reads that byte as an unknown character, and the value is lost.
    public static string Text(byte[] file)
    {
        if (file is [not 0, 0, ..]) return Encoding.Unicode.GetString(file);
        try
        {
            using var reader = new StreamReader(new MemoryStream(file), Strict);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(file);
        }
    }
}
