using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using DshGui;
using Xunit;

namespace DshGui.Tests;

public class DocumentParserTests
{
    [Theory]
    [InlineData("a.pdf", true)]
    [InlineData("a.PDF", true)]
    [InlineData("a.docx", true)]
    [InlineData("a.txt", true)]
    [InlineData("a.md", true)]
    [InlineData("a.markdown", true)]
    [InlineData("a.jpg", false)]
    [InlineData("a", false)]
    [InlineData("", false)]
    [InlineData((string)null, false)]
    public void IsSupported_MatchesExtension(string name, bool expected)
        => Assert.Equal(expected, DocumentParser.IsSupported(name));

    [Fact]
    public void ExtractText_Txt_ReturnsUtf8()
    {
        var bytes = Encoding.UTF8.GetBytes("你好 world");
        Assert.Equal("你好 world", DocumentParser.ExtractText("a.txt", bytes));
    }

    [Fact]
    public void ExtractText_Markdown_ReturnsUtf8()
    {
        var bytes = Encoding.UTF8.GetBytes("# 标题");
        Assert.Equal("# 标题", DocumentParser.ExtractText("a.markdown", bytes));
    }

    [Fact]
    public void ExtractText_Docx_ExtractsParagraphText()
    {
        var doc = "<w:p><w:r><w:t>第一段</w:t></w:r></w:p>" +
                  "<w:p><w:r><w:t>第二段</w:t></w:r></w:p>";
        var text = DocumentParser.ExtractText("a.docx", BuildDocx(doc));
        Assert.Contains("第一段", text);
        Assert.Contains("第二段", text);
        Assert.Contains("\n", text);
    }

    [Fact]
    public void ExtractText_InvalidDocx_Throws()
        => Assert.Throws<Exception>(() => DocumentParser.ExtractText("a.docx", new byte[] { 1, 2, 3 }));

    [Fact]
    public void ExtractText_EmptyPdf_Throws()
        => Assert.Throws<Exception>(() => DocumentParser.ExtractText("a.pdf", Array.Empty<byte>()));

    [Fact]
    public void ExtractText_InvalidPdf_Throws()
        => Assert.Throws<Exception>(() => DocumentParser.ExtractText("a.pdf", Encoding.UTF8.GetBytes("not a pdf")));

    [Fact]
    public void ExtractText_Unsupported_ReturnsNull()
        => Assert.Null(DocumentParser.ExtractText("a.jpg", new byte[] { 1 }));

    static byte[] BuildDocx(string documentXml)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("word/document.xml");
            using var s = entry.Open();
            var bytes = Encoding.UTF8.GetBytes(documentXml);
            s.Write(bytes, 0, bytes.Length);
        }
        return ms.ToArray();
    }
}
