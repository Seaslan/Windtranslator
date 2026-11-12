using Microsoft.VisualBasic.FileIO;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windtranslator.Models;

namespace Windtranslator.Services;

// The Windows SQLite runtime is included in supported Windows versions, on x64 and ARM64.
// Each operation owns its connection; no dictionary entries are kept in a process-wide cache.
public sealed class DictionaryService
{
    private static readonly string[] Fields =
        ["word", "phonetic", "definition", "translation", "pos", "collins", "oxford", "tag", "bnc", "frq", "exchange"];
    private readonly string _directory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string DatabasePath => Path.Combine(_directory, "dictionary.db");

    public DictionaryService(string? directory = null) => _directory = directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Windtranslator", "Dictionary");

    public Task<DictionaryInfo?> GetInfoAsync(CancellationToken token = default) => RunAsync(() =>
    {
        if (!File.Exists(DatabasePath)) return null;
        using var db = new Database(DatabasePath, readOnly: true);
        using var query = db.Prepare("SELECT filename, entries, imported FROM dictionary_info LIMIT 1");
        if (!query.Read()) throw new InvalidDataException("Dictionary metadata is missing.");
        return new DictionaryInfo(query.Text(0), long.Parse(query.Text(1), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(query.Text(2), CultureInfo.InvariantCulture));
    }, token);

    public Task<DictionaryInfo> ImportAsync(string path, IProgress<long>? progress, CancellationToken token) => RunAsync(() =>
    {
        Directory.CreateDirectory(_directory);
        var temporaryPath = Path.Combine(_directory, $"import-{Guid.NewGuid():N}.db");
        try
        {
            DictionaryInfo info;
            using (var db = new Database(temporaryPath))
            {
                db.Execute("PRAGMA journal_mode=OFF; PRAGMA synchronous=OFF; PRAGMA cache_size=-2048;");
                db.Execute("CREATE TABLE entries (lookup TEXT PRIMARY KEY, word TEXT NOT NULL, phonetic TEXT, definition TEXT, translation TEXT, pos TEXT, collins TEXT, oxford TEXT, tag TEXT, bnc TEXT, frq TEXT, exchange TEXT) WITHOUT ROWID;");
                db.Execute("CREATE TABLE dictionary_info (filename TEXT, entries INTEGER, imported TEXT);");
                db.Execute("BEGIN TRANSACTION;");
                using (var insert = db.Prepare("INSERT OR REPLACE INTO entries VALUES (?,?,?,?,?,?,?,?,?,?,?,?)"))
                {
                    long processed = 0;
                    void Save(string rawWord, string phonetic, string definition, string translation, string pos,
                        string collins, string oxford, string tag, string bnc, string frq, string exchange)
                    {
                        token.ThrowIfCancellationRequested();
                        var word = rawWord.Trim();
                        if (word.Length == 0) return;
                        insert.Bind(1, word.ToLowerInvariant());
                        insert.Bind(2, word);
                        insert.Bind(3, phonetic); insert.Bind(4, definition); insert.Bind(5, translation);
                        insert.Bind(6, pos); insert.Bind(7, collins); insert.Bind(8, oxford); insert.Bind(9, tag);
                        insert.Bind(10, bnc); insert.Bind(11, frq); insert.Bind(12, exchange);
                        insert.Execute();
                        insert.Reset();
                        if (++processed % 2000 == 0) progress?.Report(processed);
                    }
                    void SaveFields(string[] values) => Save(values[0], values[1], values[2], values[3], values[4],
                        values[5], values[6], values[7], values[8], values[9], values[10]);

                    switch (Path.GetExtension(path).ToLowerInvariant())
                    {
                        case ".csv": ImportCsv(path, SaveFields, token); break;
                        case ".ifo":
                            StarDictReader.Import(path, _directory, entry => Save(
                                entry.Word, entry.Phonetic, entry.Definition, entry.Translation, entry.PartOfSpeech,
                                entry.Collins, entry.Oxford, entry.Tags, entry.Bnc, entry.Frequency, entry.Exchange), token);
                            break;
                        case ".db" or ".sqlite" or ".sqlite3": ImportDatabase(path, SaveFields, token); break;
                        default: throw new InvalidDataException("Unsupported dictionary file extension.");
                    }
                }
                token.ThrowIfCancellationRequested();
                using var count = db.Prepare("SELECT COUNT(*) FROM entries");
                count.Read();
                var total = long.Parse(count.Text(0), CultureInfo.InvariantCulture);
                if (total == 0) throw new InvalidDataException("Dictionary contains no usable entries.");
                info = new DictionaryInfo(Path.GetFileName(path), total, DateTimeOffset.UtcNow);
                using var metadata = db.Prepare("INSERT INTO dictionary_info VALUES (?,?,?)");
                metadata.Bind(1, info.FileName);
                metadata.Bind(2, total.ToString(CultureInfo.InvariantCulture));
                metadata.Bind(3, info.ImportedAt.ToString("O", CultureInfo.InvariantCulture));
                metadata.Execute();
                db.Execute("COMMIT;");
            }
            token.ThrowIfCancellationRequested();
            // Commit only after validation and after closing every handle. Failed imports leave the old file intact.
            File.Move(temporaryPath, DatabasePath, overwrite: true);
            return info;
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }, token);

    private static void ImportCsv(string path, Action<string[]> save, CancellationToken token)
    {
        using var reader = new StreamReader(path, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        using var parser = new TextFieldParser(reader)
        {
            TextFieldType = FieldType.Delimited, HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false,
        };
        parser.SetDelimiters(",");
        var header = parser.ReadFields() ?? throw new InvalidDataException("CSV header is missing.");
        var indices = Fields.Select(field => Array.FindIndex(header, name =>
            string.Equals(name.Trim().TrimStart('\uFEFF'), field, StringComparison.OrdinalIgnoreCase))).ToArray();
        ValidateColumns(indices);
        while (!parser.EndOfData)
        {
            token.ThrowIfCancellationRequested();
            var row = parser.ReadFields();
            if (row is null) continue;
            if (row.Length != header.Length) throw new InvalidDataException("CSV row does not match the header.");
            save(indices.Select(index => index >= 0 ? row[index] : string.Empty).ToArray());
        }
    }

    private static void ImportDatabase(string path, Action<string[]> save, CancellationToken token)
    {
        // ECDICT's SQLite releases use the stardict table. StarDict .ifo/.idx/.dict files are a different format.
        using var source = new Database(path, readOnly: true);
        source.Execute("PRAGMA query_only=ON; PRAGMA trusted_schema=OFF;");
        using var schema = source.Prepare("PRAGMA table_info(stardict)");
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (schema.Read()) columns.Add(schema.Text(1));
        ValidateColumns(Fields.Select(field => columns.Contains(field) ? 0 : -1).ToArray());
        var selection = string.Join(",", Fields.Select(field => columns.Contains(field) ? $"\"{field}\"" : "''"));
        using var query = source.Prepare($"SELECT {selection} FROM stardict");
        while (query.Read())
        {
            token.ThrowIfCancellationRequested();
            save(Enumerable.Range(0, Fields.Length).Select(query.Text).ToArray());
        }
    }

    private static void ValidateColumns(int[] indices)
    {
        if (indices[0] < 0 || (indices[2] < 0 && indices[3] < 0))
            throw new InvalidDataException("Expected ECDICT word and definition or translation columns.");
    }

    public Task<IReadOnlyList<DictionaryEntry>> SearchAsync(string text, CancellationToken token) => RunAsync<IReadOnlyList<DictionaryEntry>>(() =>
    {
        var prefix = text.Trim().ToLowerInvariant();
        if (prefix.Length == 0 || !File.Exists(DatabasePath)) return Array.Empty<DictionaryEntry>();
        using var db = new Database(DatabasePath, readOnly: true);
        // Bound range uses the primary-key index, treats %, _ and apostrophes literally, and places exact matches first.
        using var query = db.Prepare("SELECT word,phonetic,definition,translation,pos,collins,oxford,tag,bnc,frq,exchange FROM entries WHERE lookup >= ? AND lookup < ? ORDER BY lookup LIMIT 50");
        query.Bind(1, prefix);
        query.Bind(2, prefix + char.MaxValue);
        var results = new List<DictionaryEntry>();
        while (query.Read())
        {
            token.ThrowIfCancellationRequested();
            results.Add(new DictionaryEntry(query.Text(0), query.Text(1), UnescapeLines(query.Text(2)),
                UnescapeLines(query.Text(3)), query.Text(4), query.Text(5), query.Text(6), query.Text(7),
                query.Text(8), query.Text(9), query.Text(10)));
        }
        return results.ToArray();
    }, token);

    public Task RemoveAsync(CancellationToken token = default) => RunAsync(() =>
    {
        if (File.Exists(DatabasePath)) File.Delete(DatabasePath);
        return true;
    }, token);

    private static string UnescapeLines(string value) => value.Replace("\\r\\n", "\n").Replace("\\n", "\n");

    private async Task<T> RunAsync<T>(Func<T> work, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(() => { token.ThrowIfCancellationRequested(); return work(); }, token).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    // Small UTF-8 wrapper around the OS runtime; all statements and connections have deterministic lifetimes.
    private sealed class Database : IDisposable
    {
        private nint _handle;
        public Database(string path, bool readOnly = false)
        {
            var result = Native.sqlite3_open_v2(path, out _handle, readOnly ? 1 : 6, 0);
            if (result != 0) { Dispose(); throw new InvalidDataException("Cannot open dictionary database."); }
            try { Execute("PRAGMA cache_size=-2048;"); }
            catch { Dispose(); throw; }
        }
        public Statement Prepare(string sql) => new(_handle, sql);
        public void Execute(string sql)
        {
            if (Native.sqlite3_exec(_handle, sql, 0, 0, out var error) == 0) return;
            Native.sqlite3_free(error);
            throw new InvalidDataException("Dictionary database operation failed.");
        }
        public void Dispose() { if (_handle != 0) { Native.sqlite3_close_v2(_handle); _handle = 0; } }
    }

    private sealed class Statement : IDisposable
    {
        private nint _handle;
        public Statement(nint database, string sql)
        {
            if (Native.sqlite3_prepare_v2(database, sql, -1, out _handle, 0) != 0)
            {
                Dispose();
                throw new InvalidDataException("Invalid dictionary database structure.");
            }
        }
        public void Bind(int index, string value)
        {
            if (Native.sqlite3_bind_text(_handle, index, value, -1, new nint(-1)) != 0)
                throw new InvalidDataException("Cannot bind dictionary data.");
        }
        public bool Read()
        {
            var result = Native.sqlite3_step(_handle);
            if (result is not (100 or 101)) throw new InvalidDataException("Cannot read dictionary data.");
            return result == 100;
        }
        public void Execute() { if (Read()) throw new InvalidDataException("Unexpected dictionary result."); }
        public string Text(int column) => Marshal.PtrToStringUTF8(Native.sqlite3_column_text(_handle, column)) ?? string.Empty;
        public void Reset()
        {
            if (Native.sqlite3_reset(_handle) != 0) throw new InvalidDataException("Cannot reset dictionary statement.");
            Native.sqlite3_clear_bindings(_handle);
        }
        public void Dispose() { if (_handle != 0) { Native.sqlite3_finalize(_handle); _handle = 0; } }
    }

    private static class Native
    {
        private const string Library = "winsqlite3.dll";
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] internal static extern int sqlite3_close_v2(nint db);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_exec(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, nint callback, nint arg, out nint error);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] internal static extern void sqlite3_free(nint pointer);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_prepare_v2(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out nint statement, nint tail);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_bind_text(nint statement, int index, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, int length, nint destructor);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] internal static extern int sqlite3_step(nint statement);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] internal static extern nint sqlite3_column_text(nint statement, int column);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] internal static extern int sqlite3_reset(nint statement);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] internal static extern int sqlite3_clear_bindings(nint statement);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] internal static extern int sqlite3_finalize(nint statement);
    }
}
