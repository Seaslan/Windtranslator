using System;

namespace Windtranslator.Models;

public sealed record DictionaryInfo(string FileName, long EntryCount, DateTimeOffset ImportedAt);

public sealed record DictionaryEntry(
    string Word, string Phonetic, string Definition, string Translation,
    string PartOfSpeech, string Collins, string Oxford, string Tags,
    string Bnc, string Frequency, string Exchange);
