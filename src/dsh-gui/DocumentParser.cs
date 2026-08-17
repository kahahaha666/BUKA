using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;

namespace DshGui;

/// <summary>
/// 文档文本提取：PDF（UglyToad.PdfPig）与 Word .docx（解压 word/document.xml 取文本）。
/// 供知识库上传与对话附件抽取文字使用。按扩展名分发，无法识别时返回 null。
/// </summary>
public static class DocumentParser
{
    public static bool IsSupported(string fileName)
    {
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        return ext == ".pdf" || ext == ".docx" || ext == ".txt" || ext == ".md" || ext == ".markdown";
    }

    /// <summary>根据文件名分发提取文本；返回 null 表示不支持的格式。</summary>
    public static string ExtractText(string fileName, byte[] bytes)
    {
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        switch (ext)
        {
            case ".pdf": return ParsePdf(bytes);
            case ".docx": return ParseDocx(bytes);
            case ".txt":
            case ".md":
            case ".markdown":
                try { return Encoding.UTF8.GetString(bytes ?? Array.Empty<byte>()); }
                catch { return null; }
            default: return null;
        }
    }

    static string ParsePdf(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0) throw new Exception("空 PDF 文件");
        var sb = new StringBuilder();
        try
        {
            using var stream = new MemoryStream(bytes);
            using var pdf = PdfDocument.Open(stream);
            foreach (var page in pdf.GetPages())
            {
                if (page != null && !string.IsNullOrEmpty(page.Text))
                    sb.AppendLine(page.Text);
            }
        }
        catch (Exception ex)
        {
            throw new Exception("PDF 解析失败：" + ex.Message);
        }
        var text = sb.ToString().Trim();
        if (text.Length == 0) throw new Exception("未能从 PDF 提取到文字（可能是扫描件 / 纯图片 PDF）");
        return text;
    }

    static string ParseDocx(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0) throw new Exception("空 Word 文件");
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            var entry = zip.GetEntry("word/document.xml");
            if (entry == null) throw new Exception("不是有效的 .docx 文件");
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            var xml = reader.ReadToEnd();
            // 段落结束换行，然后剥掉所有标签，再反转义。
            var text = Regex.Replace(xml, @"</w:p>", "\n");
            text = Regex.Replace(text, @"<w:br[^>]*/>", "\n");
            text = Regex.Replace(text, @"<[^>]+>", "");
            text = WebUtility.HtmlDecode(text);
            text = Regex.Replace(text, @"\r\n?|\n{3,}", "\n\n");
            text = text.Trim();
            if (text.Length == 0) throw new Exception("未能从 Word 提取到文字");
            return text;
        }
        catch (Exception ex)
        {
            throw new Exception("Word 解析失败：" + ex.Message);
        }
    }
}
