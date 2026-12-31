using RanaTextTool.Models;

namespace RanaTextTool.Services.Interfaces;

public interface ITextCodecService
{
    bool LooksBinary(byte[] data);

    void ValidateEncodingName(string name);

    DecodedDocument Decode(byte[] data, string? explicitEncoding);

    byte[] Encode(DecodedDocument document, string text, string? encodeEncoding = null);
}
