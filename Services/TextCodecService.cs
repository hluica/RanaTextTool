using System.Text;

using RanaTextTool.Models;
using RanaTextTool.Services.Interfaces;

namespace RanaTextTool.Services;

/// <summary>.NET 编码实现、BOM 保留、自动识别和二进制检测。</summary>
public sealed class TextCodecService : ITextCodecService
{
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private static readonly byte[] Utf16LeBom = [0xFF, 0xFE];
    private static readonly byte[] Utf16BeBom = [0xFE, 0xFF];
    private static readonly byte[] Utf32LeBom = [0xFF, 0xFE, 0x00, 0x00];
    private static readonly byte[] Utf32BeBom = [0x00, 0x00, 0xFE, 0xFF];

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UnicodeEncoding StrictUtf16Le = new(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
    private static readonly UnicodeEncoding StrictUtf16Be = new(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);
    private static readonly UTF32Encoding StrictUtf32Le = new(bigEndian: false, byteOrderMark: false, throwOnInvalidCharacters: true);
    private static readonly UTF32Encoding StrictUtf32Be = new(bigEndian: true, byteOrderMark: false, throwOnInvalidCharacters: true);

    static TextCodecService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public bool LooksBinary(byte[] data)
    {
        ReadOnlySpan<byte> head = data.AsSpan(0, Math.Min(data.Length, 8192));

        if (HasAnyBom(head))
        {
            return false;
        }

        return head.IndexOf((byte)0) >= 0;
    }

    public void ValidateEncodingName(string name)
    {
        ResolveExplicitCodec(name, ReadOnlySpan<byte>.Empty);
    }

    public DecodedDocument Decode(byte[] data, string? explicitEncoding)
    {
        if (explicitEncoding is not null)
        {
            ExplicitCodec spec = ResolveExplicitCodec(explicitEncoding, data);
            int bomLength = spec.BomLength;

            try
            {
                string text = spec.Encoding.GetString(data, bomLength, data.Length - bomLength);
                return new DecodedDocument(text, spec.Encoding, spec.Bom, spec.DisplayName);
            }
            catch (Exception ex) when (ex is DecoderFallbackException or ArgumentException)
            {
                throw new TextProcessingException(
                    $"无法按编码 {explicitEncoding} 解码：{ex.Message}；请检查 --decode 或文件是否为文本文件", ex);
            }
        }

        if (TryDecodeWithBom(data, out DecodedDocument? bomDocument, out string? bomError))
        {
            return bomDocument!;
        }

        if (bomError is not null)
        {
            throw new TextProcessingException(bomError);
        }

        try
        {
            string text = StrictUtf8.GetString(data);
            return new DecodedDocument(text, StrictUtf8, [], "utf-8");
        }
        catch (DecoderFallbackException)
        {
            // 尝试 GB18030 回退。
        }

        try
        {
            Encoding gb18030 = GetStrictCodePage("gb18030");
            string text = gb18030.GetString(data);
            return new DecodedDocument(text, gb18030, [], "gb18030");
        }
        catch (Exception ex) when (ex is DecoderFallbackException or ArgumentException)
        {
            throw new TextProcessingException(
                "无法自动识别文件编码（已尝试 UTF-8 与 GB18030）；请用 --decode 指定，例如 --decode gbk", ex);
        }
    }

    public byte[] Encode(DecodedDocument document, string text, string? encodeEncoding = null)
    {
        ExplicitCodec output = encodeEncoding is null
            ? new ExplicitCodec(document.Encoding, document.Bom, document.Bom.Length, document.EncodingName)
            : ResolveOutputCodec(encodeEncoding, document);

        try
        {
            byte[] body = output.Encoding.GetBytes(text);
            if (output.Bom.Length == 0)
            {
                return body;
            }

            byte[] result = new byte[output.Bom.Length + body.Length];
            Buffer.BlockCopy(output.Bom, 0, result, 0, output.Bom.Length);
            Buffer.BlockCopy(body, 0, result, output.Bom.Length, body.Length);
            return result;
        }
        catch (EncoderFallbackException ex)
        {
            throw new TextProcessingException(
                $"无法按编码 {output.DisplayName} 写出结果（字符不在该编码中）；"
                + "全角 〜／＊／＃ 或省略号 …… 可能不被某些编码支持，"
                + "请用 --encode 手动指定输出编码，例如 --encode gb18030 或 --encode UTF-8", ex);
        }
    }

    private static bool TryDecodeWithBom(byte[] data, out DecodedDocument? document, out string? error)
    {
        document = null;
        error = null;

        if (data.AsSpan().StartsWith(Utf32LeBom))
        {
            return DecodeBomCandidate(data, Utf32LeBom, StrictUtf32Le, "utf-32-le", out document, out error);
        }

        if (data.AsSpan().StartsWith(Utf32BeBom))
        {
            return DecodeBomCandidate(data, Utf32BeBom, StrictUtf32Be, "utf-32-be", out document, out error);
        }

        if (data.AsSpan().StartsWith(Utf8Bom))
        {
            return DecodeBomCandidate(data, Utf8Bom, StrictUtf8, "utf-8", out document, out error);
        }

        if (data.AsSpan().StartsWith(Utf16LeBom))
        {
            return DecodeBomCandidate(data, Utf16LeBom, StrictUtf16Le, "utf-16-le", out document, out error);
        }

        if (data.AsSpan().StartsWith(Utf16BeBom))
        {
            return DecodeBomCandidate(data, Utf16BeBom, StrictUtf16Be, "utf-16-be", out document, out error);
        }

        return false;
    }

    private static bool DecodeBomCandidate(
        byte[] data,
        byte[] bom,
        Encoding encoding,
        string name,
        out DecodedDocument? document,
        out string? error)
    {
        document = null;
        error = null;

        try
        {
            string text = encoding.GetString(data, bom.Length, data.Length - bom.Length);
            document = new DecodedDocument(text, encoding, bom, name);
            return true;
        }
        catch (Exception ex) when (ex is DecoderFallbackException or ArgumentException)
        {
            error = $"文件带有 BOM，但按 {name} 解码失败：{ex.Message}";
            return false;
        }
    }

    private static ExplicitCodec ResolveExplicitCodec(string rawName, ReadOnlySpan<byte> data)
    {
        string name = NormalizeEncodingName(rawName);

        try
        {
            if (name is "utf-8" or "utf8")
            {
                byte[]? bom = data.StartsWith(Utf8Bom) ? Utf8Bom : null;
                return new ExplicitCodec(StrictUtf8, bom ?? [], bom?.Length ?? 0, "utf-8");
            }

            if (name == "utf-8-sig")
            {
                // utf-8-sig 的输出始终带 BOM；但输入没有 BOM 时不能误跳过正文前 3 个字节。
                int readBomLength = data.StartsWith(Utf8Bom) ? Utf8Bom.Length : 0;
                return new ExplicitCodec(StrictUtf8, Utf8Bom, readBomLength, "utf-8-sig");
            }

            if (name is "utf-16" or "utf16")
            {
                bool bigEndian = data.StartsWith(Utf16BeBom);
                byte[]? bom = bigEndian ? Utf16BeBom : data.StartsWith(Utf16LeBom) ? Utf16LeBom : null;
                return new ExplicitCodec(
                    bigEndian ? StrictUtf16Be : StrictUtf16Le,
                    bom ?? [],
                    bom?.Length ?? 0,
                    bigEndian ? "utf-16-be" : "utf-16-le");
            }

            if (name is "utf-16-le" or "utf-16le")
            {
                byte[]? bom = data.StartsWith(Utf16LeBom) ? Utf16LeBom : null;
                return new ExplicitCodec(StrictUtf16Le, bom ?? [], bom?.Length ?? 0, "utf-16-le");
            }

            if (name is "utf-16-be" or "utf-16be")
            {
                byte[]? bom = data.StartsWith(Utf16BeBom) ? Utf16BeBom : null;
                return new ExplicitCodec(StrictUtf16Be, bom ?? [], bom?.Length ?? 0, "utf-16-be");
            }

            if (name is "utf-32" or "utf32")
            {
                bool bigEndian = data.StartsWith(Utf32BeBom);
                byte[]? bom = bigEndian ? Utf32BeBom : data.StartsWith(Utf32LeBom) ? Utf32LeBom : null;
                return new ExplicitCodec(
                    bigEndian ? StrictUtf32Be : StrictUtf32Le,
                    bom ?? [],
                    bom?.Length ?? 0,
                    bigEndian ? "utf-32-be" : "utf-32-le");
            }

            if (name is "utf-32-le" or "utf-32le")
            {
                byte[]? bom = data.StartsWith(Utf32LeBom) ? Utf32LeBom : null;
                return new ExplicitCodec(StrictUtf32Le, bom ?? [], bom?.Length ?? 0, "utf-32-le");
            }

            if (name is "utf-32-be" or "utf-32be")
            {
                byte[]? bom = data.StartsWith(Utf32BeBom) ? Utf32BeBom : null;
                return new ExplicitCodec(StrictUtf32Be, bom ?? [], bom?.Length ?? 0, "utf-32-be");
            }

            Encoding encoding = GetStrictCodePage(name);
            return new ExplicitCodec(encoding, [], 0, name);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new UsageException($"未知或不支持的编码 '{rawName}'：{ex.Message}");
        }
    }

    private static ExplicitCodec ResolveOutputCodec(string rawName, DecodedDocument document)
    {
        // 输出编码的 BOM 规则沿用原编码：可在同编码之间保留原 BOM；换编码时不搬运旧 BOM。
        // utf-8-sig 是唯一的显式强制 BOM 名称。
        ExplicitCodec resolved = ResolveExplicitCodec(rawName, document.Bom);
        bool keepsBom = NormalizeEncodingName(rawName) == "utf-8-sig"
            || resolved.Encoding.CodePage == document.Encoding.CodePage;
        return keepsBom ? resolved : resolved with { Bom = [] };
    }

    private static string NormalizeEncodingName(string rawName)
    {
        string name = rawName.Trim().ToLowerInvariant().Replace('_', '-');
        if (name.Length == 0)
        {
            throw new UsageException("编码名称不能为空。");
        }

        return name;
    }

    private static Encoding GetStrictCodePage(string name)
    {
        return Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    private static bool HasAnyBom(ReadOnlySpan<byte> data)
    {
        return data.StartsWith(Utf32LeBom)
            || data.StartsWith(Utf32BeBom)
            || data.StartsWith(Utf8Bom)
            || data.StartsWith(Utf16LeBom)
            || data.StartsWith(Utf16BeBom);
    }

    private sealed record ExplicitCodec(Encoding Encoding, byte[] Bom, int BomLength, string DisplayName);
}
