using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace Windtranslator.Services;

// Extract text only. Documents never execute scripts, macros, DTDs or external resources.
public static class FileTextImportService
{
    public const int MaximumFileBytes = 5 * 1024 * 1024;
    private const int MaximumXmlCharacters = 20 * 1024 * 1024;
    private const int MaximumTextCharacters = 5 * 1024 * 1024;
    public static IReadOnlyList<string> SupportedExtensions { get; } = Array.AsReadOnly(new[]
    {
        ".txt", ".md", ".markdown", ".csv", ".tsv", ".json", ".xml", ".html", ".htm",
        ".log", ".ini", ".yaml", ".yml", ".srt", ".vtt", ".docx", ".odt",
    });

    public static bool IsSupported(string extension) => SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    public static async Task<string> ReadAsync(Stream input, string extension, CancellationToken token = default)
    {
        if (!IsSupported(extension)) throw new InvalidDataException(Localization.Text("不支持此文件格式，请选择支持的文本或文档文件。"));
        using var content = new MemoryStream();
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            if (content.Length + read > MaximumFileBytes)
                throw new InvalidDataException(Localization.Text("文件超过 5 MB 上限，无法进行文件翻译。"));
            content.Write(buffer, 0, read);
        }
        // XML, encoding conversion and markup processing must not block the UI thread.
        return await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            content.Position = 0;
            var type = extension.ToLowerInvariant();
            string text;
            if (type is ".docx" or ".odt") text = ReadDocument(content, type == ".docx", token);
            else
            {
                text = Decode(content.GetBuffer().AsSpan(0, (int)content.Length));
                if (text.Contains('\0')) throw new InvalidDataException(Localization.Text("无法识别文件编码。请将文件保存为 UTF-8、UTF-16 或 GBK 后重试。"));
                if (type is ".html" or ".htm") text = PlainHtml(text);
                else if (type is ".srt" or ".vtt") text = ReadSubtitles(text, type == ".vtt", token);
            }
            token.ThrowIfCancellationRequested();
            if (text.Length > MaximumTextCharacters) throw TextTooLarge();
            return text;
        }, token).ConfigureAwait(false);
    }

    private static string Decode(ReadOnlySpan<byte> bytes)
    {
        try
        {
            if (bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) return new UTF8Encoding(false, true).GetString(bytes[3..]);
            if (bytes.StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 })) return new UTF32Encoding(false, false, true).GetString(bytes[4..]);
            if (bytes.StartsWith(new byte[] { 0, 0, 0xFE, 0xFF })) return new UTF32Encoding(true, false, true).GetString(bytes[4..]);
            if (bytes.StartsWith(new byte[] { 0xFF, 0xFE })) return new UnicodeEncoding(false, false, true).GetString(bytes[2..]);
            if (bytes.StartsWith(new byte[] { 0xFE, 0xFF })) return new UnicodeEncoding(true, false, true).GetString(bytes[2..]);
            try { return new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException)
            {
                return CodePagesEncodingProvider.Instance.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!.GetString(bytes);
            }
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException(Localization.Text("无法识别文件编码。请将文件保存为 UTF-8、UTF-16 或 GBK 后重试。"), ex);
        }
    }

    private static string ReadDocument(Stream input, bool word, CancellationToken token)
    {
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        var entry = archive.GetEntry(word ? "word/document.xml" : "content.xml")
            ?? throw new InvalidDataException(Localization.Text("文档格式无效或已损坏，无法提取文本。"));
        if (entry.Length > MaximumXmlCharacters) throw TextTooLarge();
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = MaximumXmlCharacters, IgnoreComments = true,
        });
        var text = new StringBuilder();
        const string odfText = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        const string odfOffice = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var bodyDepth = -1;
        var paragraphDepth = -1;
        var wordTextDepth = -1;
        var hasBody = false;
        try
        {
            while (reader.Read())
            {
                token.ThrowIfCancellationRequested();
                var isWord = reader.NamespaceURI is "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                    or "http://purl.oclc.org/ooxml/wordprocessingml/main";
                if (reader.NodeType == XmlNodeType.Element)
                {
                    if ((word && isWord && reader.LocalName == "body")
                        || (!word && reader.NamespaceURI == odfOffice && reader.LocalName == "text"))
                    {
                        bodyDepth = reader.IsEmptyElement ? -1 : reader.Depth;
                        hasBody = true;
                    }
                    if (bodyDepth < 0) continue;
                    if (word && isWord)
                    {
                        if (reader.LocalName == "t" && !reader.IsEmptyElement) wordTextDepth = reader.Depth;
                        else if (reader.LocalName == "tab") Append("\t");
                        else if (reader.LocalName is "br" or "cr") Append("\n");
                        else if (reader.LocalName == "p" && reader.IsEmptyElement) Append("\n");
                    }
                    else if (!word && reader.NamespaceURI == odfText)
                    {
                        if (reader.LocalName is "p" or "h")
                        {
                            if (reader.IsEmptyElement) Append("\n");
                            else if (paragraphDepth < 0) paragraphDepth = reader.Depth;
                        }
                        else if (paragraphDepth >= 0 && reader.LocalName == "s")
                        {
                            var countText = reader.GetAttribute("c", odfText);
                            var count = countText is null ? 1 : int.TryParse(countText, out var number) ? number : -1;
                            if (count < 1 || count > MaximumTextCharacters - text.Length) throw TextTooLarge();
                            text.Append(' ', count);
                        }
                        else if (paragraphDepth >= 0 && reader.LocalName == "tab") Append("\t");
                        else if (paragraphDepth >= 0 && reader.LocalName == "line-break") Append("\n");
                    }
                }
                else if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (bodyDepth < 0) continue;
                    if (reader.Depth == bodyDepth) bodyDepth = -1;
                    if (word && isWord)
                    {
                        if (reader.LocalName == "t") wordTextDepth = -1;
                        else if (reader.LocalName == "p") Append("\n");
                        else if (reader.LocalName == "tc") Append("\t");
                    }
                    if (!word && reader.Depth == paragraphDepth)
                    {
                        Append("\n");
                        paragraphDepth = -1;
                    }
                }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)
                {
                    if ((word && wordTextDepth >= 0) || (!word && paragraphDepth >= 0)) Append(reader.Value);
                }
            }
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException(Localization.Text("文档格式无效或已损坏，无法提取文本。"), ex);
        }
        if (!hasBody) throw new InvalidDataException(Localization.Text("文档格式无效或已损坏，无法提取文本。"));
        return text.ToString().TrimEnd('\r', '\n', '\t');

        void Append(string value)
        {
            if (value.Length > MaximumTextCharacters - text.Length) throw TextTooLarge();
            text.Append(value);
        }
    }

    private static string PlainHtml(string html)
    {
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.NonBacktracking;
        var timeout = TimeSpan.FromSeconds(2);
        html = Regex.Replace(html, @"<!--.*?(?:-->|\z)|<script\b[^>]*>.*?(?:</script\s*>|\z)|<style\b[^>]*>.*?(?:</style\s*>|\z)", "", options, timeout);
        html = Regex.Replace(html, @"<br\b[^>]*>|</(?:p|div|h[1-6]|li|tr|section|article)\s*>", "\n", options, timeout);
        html = Regex.Replace(html, @"</(?:td|th)\s*>", "\t", options, timeout);
        return WebUtility.HtmlDecode(Regex.Replace(html, @"</?[a-z][^>]*>|<![^>]*>", "", options, timeout)).Trim();
    }

    private static string ReadSubtitles(string source, bool webVtt, CancellationToken token)
    {
        var output = new StringBuilder();
        var lines = source.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var block = new List<string>();
        foreach (var line in lines.Append(string.Empty))
        {
            token.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(line)) { block.Add(line); continue; }
            var timing = block.FindIndex(item => item.Contains("-->", StringComparison.Ordinal));
            if (timing >= 0 && !(webVtt && block[0].StartsWith("NOTE", StringComparison.Ordinal)))
            {
                foreach (var text in block.Skip(timing + 1)) output.AppendLine(PlainHtml(text));
                output.AppendLine();
            }
            block.Clear();
        }
        return output.ToString().TrimEnd();
    }

    private static InvalidDataException TextTooLarge() => new(Localization.Text("文档展开后的文本过大，无法导入。请拆分文件后重试。"));
}
