using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Windtranslator.Models;

namespace Windtranslator.Services;

// StarDict 2.4.2/3.0.0: UTF-8 headwords, network-order index offsets and typed definition blocks.
// Read one index/definition entry at a time; the shared dictionary service owns indexing and persistence.
internal static class StarDictReader
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const int MaximumEntryBytes = 16 * 1024 * 1024;

    internal static void Import(string path, string temporaryDirectory, Action<DictionaryEntry> save, CancellationToken token)
    {
        var metadata = ReadMetadata(path);
        var stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
        var indexPath = Companion(stem + ".idx", stem + ".idx.gz");
        var dataPath = Companion(stem + ".dict", stem + ".dict.dz");
        string? expandedPath = null;
        try
        {
            if (dataPath.EndsWith(".dz", StringComparison.OrdinalIgnoreCase))
            {
                expandedPath = Path.Combine(temporaryDirectory, $"stardict-{Guid.NewGuid():N}.tmp");
                using var compressed = File.OpenRead(dataPath);
                using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
                using var expanded = File.Create(expandedPath);
                var copyBuffer = new byte[64 * 1024];
                int length;
                while ((length = gzip.Read(copyBuffer)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    expanded.Write(copyBuffer, 0, length);
                }
                dataPath = expandedPath;
            }

            using var indexFile = File.OpenRead(indexPath);
            using Stream index = indexPath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
                ? new GZipStream(indexFile, CompressionMode.Decompress)
                : new BufferedStream(indexFile, 64 * 1024);
            using var data = File.OpenRead(dataPath);
            using var wordBuffer = new MemoryStream(128);
            var entryBuffer = ArrayPool<byte>.Shared.Rent(4096);
            try
            {
                DictionaryEntry? pending = null;
                string? pendingKey = null;
                long records = 0;
                long indexBytes = 0;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    var first = index.ReadByte();
                    if (first < 0) break;
                    wordBuffer.SetLength(0);
                    for (var next = first; next != 0; next = index.ReadByte())
                    {
                        if (next < 0 || wordBuffer.Length >= 65536) throw InvalidIndex();
                        wordBuffer.WriteByte((byte)next);
                    }
                    if (wordBuffer.Length == 0) throw InvalidIndex();
                    var word = Utf8.GetString(wordBuffer.GetBuffer(), 0, (int)wordBuffer.Length);
                    var offset = ReadNumber(index, metadata.OffsetBytes);
                    var size = ReadNumber(index, 4);
                    indexBytes = checked(indexBytes + wordBuffer.Length + 1 + metadata.OffsetBytes + 4);
                    if (offset > (ulong)data.Length || size > (ulong)data.Length - offset || size > MaximumEntryBytes)
                        throw InvalidIndex();
                    if (size > (ulong)entryBuffer.Length)
                    {
                        var replacement = ArrayPool<byte>.Shared.Rent((int)size);
                        ArrayPool<byte>.Shared.Return(entryBuffer);
                        entryBuffer = replacement;
                    }
                    if ((ulong)data.Position != offset) data.Position = (long)offset;
                    data.ReadExactly(entryBuffer.AsSpan(0, (int)size));
                    var entry = Decode(word, entryBuffer.AsSpan(0, (int)size), metadata.Types);
                    var key = word.Trim().ToLowerInvariant();
                    // Repeated spellings in the sorted index may contain separate senses. Preserve them together.
                    if (pending is not null && pendingKey == key)
                        pending = pending with
                        {
                            Phonetic = Join(pending.Phonetic, entry.Phonetic),
                            Translation = Join(pending.Translation, entry.Translation),
                        };
                    else
                    {
                        if (pending is not null) save(pending);
                        pending = entry;
                        pendingKey = key;
                    }
                    if (++records > metadata.WordCount) throw InvalidIndex();
                }
                if (records != metadata.WordCount || indexBytes != metadata.IndexBytes) throw InvalidIndex();
                if (pending is not null) save(pending);
            }
            finally { ArrayPool<byte>.Shared.Return(entryBuffer); }
        }
        finally { if (expandedPath is not null && File.Exists(expandedPath)) File.Delete(expandedPath); }
    }

    private sealed record Metadata(long WordCount, long IndexBytes, int OffsetBytes, string Types);

    private static Metadata ReadMetadata(string path)
    {
        if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("Invalid StarDict metadata.");
        using var reader = new StreamReader(path, Utf8, detectEncodingFromByteOrderMarks: true);
        if (reader.ReadLine() != "StarDict's dict ifo file") throw new InvalidDataException("Invalid StarDict header.");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var pair = line.Split('=', 2);
            if (pair.Length != 2 || !values.TryAdd(pair[0].Trim(), pair[1].Trim()))
                throw new InvalidDataException("Invalid StarDict metadata.");
        }
        var version = values.GetValueOrDefault("version");
        if (version is not ("2.4.2" or "3.0.0")
            || !long.TryParse(values.GetValueOrDefault("wordcount"), NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count <= 0
            || !long.TryParse(values.GetValueOrDefault("idxfilesize"), NumberStyles.None, CultureInfo.InvariantCulture, out var size) || size <= 0)
            throw new InvalidDataException("Invalid StarDict version, word count or index size.");
        var offsetBits = values.GetValueOrDefault("idxoffsetbits", "32");
        if (offsetBits is not ("32" or "64") || (offsetBits == "64" && version != "3.0.0"))
            throw new InvalidDataException("Unsupported StarDict offset width.");
        var types = values.GetValueOrDefault("sametypesequence", string.Empty);
        foreach (var type in types) ValidateType(type);
        return new Metadata(count, size, offsetBits == "64" ? 8 : 4, types);
    }

    private static string Companion(string plain, string compressed) => File.Exists(plain) ? plain : File.Exists(compressed)
        ? compressed : throw new FileNotFoundException("Keep the matching StarDict index and data files beside the .ifo file.");

    private static ulong ReadNumber(Stream stream, int bytes)
    {
        Span<byte> buffer = stackalloc byte[8];
        try { stream.ReadExactly(buffer[..bytes]); }
        catch (EndOfStreamException) { throw InvalidIndex(); }
        return bytes == 8 ? BinaryPrimitives.ReadUInt64BigEndian(buffer) : BinaryPrimitives.ReadUInt32BigEndian(buffer);
    }

    private static DictionaryEntry Decode(string word, ReadOnlySpan<byte> data, string types)
    {
        // The common plain-text format has one field and needs no intermediate builders.
        if (types == "m")
            return MakeEntry(word, Utf8.GetString(data).TrimEnd('\0'), string.Empty);

        var meanings = new StringBuilder();
        var phonetic = new StringBuilder();
        var position = 0;
        var typeIndex = 0;
        while (types.Length > 0 ? typeIndex < types.Length : position < data.Length)
        {
            if (types.Length > 0 && typeIndex >= types.Length) throw InvalidIndex();
            var type = types.Length == 0 ? (char)data[position++] : types[typeIndex++];
            ValidateType(type);
            var last = types.Length > 0 && typeIndex == types.Length;
            var remaining = data[position..];
            int length;
            if (last) length = remaining.Length;
            else if (char.IsUpper(type))
            {
                if (remaining.Length < 4) throw InvalidIndex();
                var binarySize = BinaryPrimitives.ReadUInt32BigEndian(remaining);
                if (binarySize > (uint)(remaining.Length - 4)) throw InvalidIndex();
                position += 4;
                remaining = data[position..];
                length = (int)binarySize;
            }
            else
            {
                length = remaining.IndexOf((byte)0);
                if (length < 0) throw InvalidIndex();
            }
            if (char.IsLower(type))
            {
                var text = Utf8.GetString(remaining[..length]).TrimEnd('\0');
                if (type is 'h' or 'g') text = PlainMarkup(text);
                var target = type == 't' ? phonetic : meanings;
                if (target.Length > 0) target.AppendLine();
                target.Append(text);
            }
            position += length + (!last && char.IsLower(type) ? 1 : 0);
        }
        if (position != data.Length) throw InvalidIndex();
        return MakeEntry(word, meanings.ToString(), phonetic.ToString());
    }

    private static DictionaryEntry MakeEntry(string word, string meanings, string phonetic)
    {
        var body = meanings.Replace("\r\n", "\n").Trim();
        var pronunciation = phonetic.Trim();
        var lineEnd = body.IndexOf('\n');
        var firstLine = (lineEnd < 0 ? body.AsSpan() : body.AsSpan(0, lineEnd)).Trim();
        // ECDICT's plain-text export stores pronunciation as *[...], followed by the definitions.
        var phoneticEnd = firstLine.IndexOf(']');
        if (firstLine.StartsWith("*[", StringComparison.Ordinal) && phoneticEnd > 2)
        {
            if (pronunciation.Length == 0) pronunciation = firstLine[2..phoneticEnd].ToString();
            var annotations = firstLine[(phoneticEnd + 1)..].Trim();
            var definitions = lineEnd < 0 ? ReadOnlySpan<char>.Empty : body.AsSpan(lineEnd + 1).Trim();
            body = annotations.IsEmpty ? definitions.ToString() : definitions.IsEmpty ? annotations.ToString()
                : string.Concat(annotations, "\n", definitions);
        }
        return new DictionaryEntry(word, pronunciation, string.Empty, body, "", "", "", "", "", "", "");
    }

    private static void ValidateType(char type)
    {
        if (type is not ('m' or 't' or 'h' or 'g') && !char.IsAsciiLetterUpper(type))
            throw new InvalidDataException("Unsupported StarDict text type. Expected plain text, phonetics, HTML or Pango text.");
    }

    private static string PlainMarkup(string text)
    {
        text = Regex.Replace(text, @"<br\s*/?>|</(?:p|div|li)\s*>", "\n", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        return WebUtility.HtmlDecode(Regex.Replace(text, @"<[^>]*>", string.Empty, RegexOptions.None, TimeSpan.FromSeconds(1)));
    }

    private static string Join(string left, string right) => string.IsNullOrEmpty(left) ? right
        : string.IsNullOrEmpty(right) || left == right ? left : left + "\n\n" + right;
    private static InvalidDataException InvalidIndex() => new("Invalid or truncated StarDict index/definition data.");
}
