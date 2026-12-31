using System.Text;

namespace RanaTextTool.Models;

/// <summary>
/// 解码后的文本、默认用于输出的严格编码器、需要补回的原始 BOM，以及编码名称。
/// </summary>
public sealed record DecodedDocument(string Text, Encoding Encoding, byte[] Bom, string EncodingName);
