using System.Text;

using RanaTextTool.Models;
using RanaTextTool.Services;

namespace RanaTextTool.Tests;

public class TextCodecTests
{
    private static readonly TextCodecService Codec = new();

    static TextCodecTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static IEnumerable<object[]> BomDocuments()
    {
        const string text = "  Ａ１\r\n中文 ";
        yield return ["utf-8", new byte[] { 0xEF, 0xBB, 0xBF }.Concat(new UTF8Encoding(false).GetBytes(text)).ToArray()];
        yield return ["utf-16-le", new byte[] { 0xFF, 0xFE }.Concat(new UnicodeEncoding(false, false).GetBytes(text)).ToArray()];
        yield return ["utf-16-be", new byte[] { 0xFE, 0xFF }.Concat(new UnicodeEncoding(true, false).GetBytes(text)).ToArray()];
        yield return ["utf-32-le", new byte[] { 0xFF, 0xFE, 0x00, 0x00 }.Concat(new UTF32Encoding(false, false).GetBytes(text)).ToArray()];
        yield return ["utf-32-be", new byte[] { 0x00, 0x00, 0xFE, 0xFF }.Concat(new UTF32Encoding(true, false).GetBytes(text)).ToArray()];
        yield return ["utf-8-sig", new byte[] { 0xEF, 0xBB, 0xBF }.Concat(new UTF8Encoding(false).GetBytes(text)).ToArray()];
    }

    [Theory]
    [MemberData(nameof(BomDocuments))]
    public void AutoDetect_PreservesBomAndEndianness(string expectedName, byte[] bytes)
    {
        DecodedDocument document = Codec.Decode(bytes, null);

        bool utf32 = bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE, 0x00, 0x00 })
            || bytes.AsSpan().StartsWith(new byte[] { 0x00, 0x00, 0xFE, 0xFF });
        Assert.Equal(expectedName == "utf-8-sig" ? "utf-8" : expectedName, document.EncodingName);
        if (utf32 || expectedName is "utf-8" or "utf-16-le" or "utf-16-be")
        {
            Assert.False(document.Text.StartsWith('\uFEFF'));
        }

        Assert.Equal(bytes, Codec.Encode(document, document.Text));
    }

    [Fact]
    public void AutoDetect_PlainUtf8_HasNoBom()
    {
        byte[] bytes = new UTF8Encoding(false).GetBytes("hello 中文");
        DecodedDocument document = Codec.Decode(bytes, null);

        Assert.Empty(document.Bom);
        Assert.Equal("utf-8", document.EncodingName);
        Assert.Equal(bytes, Codec.Encode(document, document.Text));
    }

    [Fact]
    public void AutoDetect_FallsBackToGb18030()
    {
        string text = "中文１２……";
        byte[] bytes = Encoding.GetEncoding("gb18030").GetBytes(text);

        DecodedDocument document = Codec.Decode(bytes, null);

        Assert.Equal("gb18030", document.EncodingName);
        Assert.Equal(text, document.Text);
        Assert.Empty(document.Bom);
        Assert.Equal(bytes, Codec.Encode(document, document.Text));
    }

    [Fact]
    public void BinaryDetection_RespectsNulAndBom()
    {
        Assert.True(Codec.LooksBinary([0x41, 0x00, 0x42]));
        Assert.False(Codec.LooksBinary([0xEF, 0xBB, 0xBF, 0x41, 0x00]));
        Assert.False(Codec.LooksBinary("plain text"u8.ToArray()));

        // 前 8 KiB 之外出现 NUL 不影响自动路径的二进制判断。
        byte[] laterNul = new byte[9000];
        Array.Fill(laterNul, (byte)'a');
        laterNul[^1] = 0;
        Assert.False(Codec.LooksBinary(laterNul));
    }

    [Fact]
    public void ExplicitEncoding_BypassesBinaryCheckAndPreservesUtf16Le()
    {
        byte[] bytes = new UnicodeEncoding(false, false).GetBytes("A 中文");
        Assert.True(Codec.LooksBinary(bytes));

        DecodedDocument plain = Codec.Decode(bytes, "utf-16-le");
        Assert.Equal("A 中文", plain.Text);
        Assert.Equal(bytes, Codec.Encode(plain, plain.Text));

        byte[] withBom = new byte[] { 0xFF, 0xFE }.Concat(bytes).ToArray();
        DecodedDocument bom = Codec.Decode(withBom, "utf-16");
        Assert.Equal("A 中文", bom.Text);
        Assert.Equal(withBom, Codec.Encode(bom, bom.Text));
    }

    [Fact]
    public void ExplicitUtf8Sig_AddsBomEvenWhenInputDidNotHaveOne()
    {
        byte[] input = new UTF8Encoding(false).GetBytes("abc");
        DecodedDocument document = Codec.Decode(input, "utf-8-sig");

        Assert.Equal("abc", document.Text);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, document.Bom);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a', (byte)'b', (byte)'c' },
            Codec.Encode(document, document.Text));
    }

    [Fact]
    public void ExplicitDecode_InvalidBytes_ThrowsProcessingException()
    {
        Assert.Throws<TextProcessingException>(() => Codec.Decode([0xFF, 0xFF, 0x80], "utf-8"));
        Assert.Throws<TextProcessingException>(() => Codec.Decode([0x41, 0x00, 0x42], "utf-16-le"));
        Assert.Throws<TextProcessingException>(() => Codec.Decode([0x00, 0x00, 0xFE, 0xFF, 0x00], "utf-32-be"));
    }

    [Fact]
    public void AutoDetect_InvalidBytes_SuggestsExplicitDecode()
    {
        TextProcessingException exception = Assert.Throws<TextProcessingException>(
            () => Codec.Decode([0xFF, 0xFF, 0x80], null));

        Assert.Contains("--decode", exception.Message);
        Assert.DoesNotContain("--encoding", exception.Message);
    }

    [Fact]
    public void UnknownEncoding_IsAUsageError()
    {
        Assert.Throws<UsageException>(() => Codec.ValidateEncodingName("definitely-not-an-encoding"));
        Assert.Throws<UsageException>(() => Codec.ValidateEncodingName("  "));
    }

    [Fact]
    public void SelfRecognizedEncodingNames_AreAccepted()
    {
        string[] names =
        [
            "utf-8", "utf8", "utf-8-sig",
            "utf-16", "utf16", "utf-16-le", "utf-16le", "utf-16-be", "utf-16be",
            "utf-32", "utf32", "utf-32-le", "utf-32le", "utf-32-be", "utf-32be",
        ];

        foreach (string name in names)
        {
            Codec.ValidateEncodingName(name);
        }

        Codec.ValidateEncodingName(" UTF_16_LE ");
    }

    [Fact]
    public void ExplicitOutputEncoding_TranscodesAndCanForceUtf8Bom()
    {
        byte[] input = new UTF8Encoding(false).GetBytes("汉字\n");
        DecodedDocument document = Codec.Decode(input, null);
        byte[] expectedUtf8 = new UTF8Encoding(false).GetBytes("漢字\n");
        byte[] expectedUtf8Sig = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(expectedUtf8).ToArray();

        Assert.Equal(expectedUtf8, Codec.Encode(document, "漢字\n", "utf-8"));
        Assert.Equal(expectedUtf8Sig, Codec.Encode(document, "漢字\n", "utf-8-sig"));
        Assert.Equal(Encoding.GetEncoding("gbk").GetBytes("汉字\n"), Codec.Encode(document, "汉字\n", "gbk"));
    }

    [Fact]
    public void ExplicitOutputEncoding_KeepsBomOnlyForSameEncodingOrUtf8Sig()
    {
        var utf16Be = new UnicodeEncoding(bigEndian: true, byteOrderMark: false);
        byte[] input = new byte[] { 0xFE, 0xFF }.Concat(utf16Be.GetBytes("汉字\n")).ToArray();
        DecodedDocument document = Codec.Decode(input, null);

        // 泛名 utf-16 沿用输入字节序和 BOM。
        Assert.Equal(input, Codec.Encode(document, document.Text, "utf-16"));

        // 换到不同编码时不搬运 UTF-16 的 BOM；utf-8-sig 仍显式添加 UTF-8 BOM。
        Assert.Equal(Encoding.UTF8.GetBytes("汉字\n"), Codec.Encode(document, document.Text, "utf-8"));
        Assert.Equal(
            new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("汉字\n")).ToArray(),
            Codec.Encode(document, document.Text, "utf-8-sig"));
    }

    [Fact]
    public void UnencodableCharacter_BecomesProcessingException()
    {
        Encoding ascii = Encoding.GetEncoding("us-ascii", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        var document = new DecodedDocument("abc", ascii, [], "us-ascii");

        TextProcessingException exception = Assert.Throws<TextProcessingException>(() => Codec.Encode(document, "abc😀"));
        Assert.Contains("无法按编码", exception.Message);
        Assert.Contains("--encode", exception.Message);
    }
}
