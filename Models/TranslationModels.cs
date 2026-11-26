using System;
using System.Collections.Generic;
using System.Linq;
using Windtranslator.Services;

namespace Windtranslator.Models;

public sealed class LanguageOption
{
    public LanguageOption(string display, string promptName, string? speechTag, string apiCode)
    {
        _display = display;
        PromptName = promptName;
        SpeechTag = speechTag;
        ApiCode = apiCode;
    }

    private readonly string _display;

    public string Display => Localization.Text(_display);

    public string PromptName { get; }

    public string? SpeechTag { get; }

    public string ApiCode { get; }
}

public sealed class ProviderProfile
{
    public ProviderProfile(
        string name,
        string defaultEndpoint,
        IReadOnlyList<string> defaultModels,
        bool requiresKey)
    {
        Name = name;
        DefaultEndpoint = defaultEndpoint;
        DefaultModels = defaultModels;
        RequiresKey = requiresKey;
    }

    public string Name { get; }

    public string DefaultEndpoint { get; }

    public IReadOnlyList<string> DefaultModels { get; }

    public bool RequiresKey { get; }
}

public sealed record TranslationRequest(
    string Endpoint,
    string? ApiKey,
    string Model,
    string SystemPrompt,
    string UserText);

public sealed record ImageTranslationRequest(
    string Endpoint,
    string? ApiKey,
    string Model,
    string SystemPrompt,
    string UserText,
    string ImageDataUrl);

public sealed record MachineTranslationRequest(
    string ServiceUrl,
    string AccessKeyId,
    string AccessKeySecret,
    string SourceLanguage,
    string TargetLanguage,
    string SourceText);

public sealed class FavoriteTranslation
{
    public string SourceText { get; set; } = string.Empty;

    public string TranslatedText { get; set; } = string.Empty;

    public string? SourceSpeechTag { get; set; }
}

public sealed record SpeechSettings(int Rate = 100, int Pitch = 100, int Volume = 100)
{
    public const int MinRate = 50;
    public const int MaxRate = 200;
    public const int MinPitch = 50;
    public const int MaxPitch = 150;
    public const int MinVolume = 0;
    public const int MaxVolume = 100;

    public static SpeechSettings Default { get; } = new();

    public SpeechSettings Normalize() => new(
        Math.Clamp(Rate, MinRate, MaxRate),
        Math.Clamp(Pitch, MinPitch, MaxPitch),
        Math.Clamp(Volume, MinVolume, MaxVolume));
}

public sealed class AppSettings
{
    public string UiLanguage { get; set; } = "system";

    public int ModeIndex { get; set; } = 0;

    public bool ApiTranslationEnabled { get; set; } = true;

    public bool AiTranslationEnabled { get; set; } = true;

    public string ProviderName { get; set; } = "DeepSeek";

    public int SourceLanguageIndex { get; set; } = 1;

    public int TargetLanguageIndex { get; set; } = 3;

    public string CustomPrompt { get; set; } = string.Empty;

    public int AiPromptStyleIndex { get; set; }

    public bool AiIncludeLanguageDetails { get; set; }

    public bool AiStreamingEnabled { get; set; } = true;

    public string ImageEndpoint { get; set; } = string.Empty;

    public string ImageProviderName { get; set; } = "DeepSeek";

    public Dictionary<string, string> ImageEndpoints { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string ImageModel { get; set; } = string.Empty;

    public List<string> ImageModels { get; set; } = new();

    public bool RememberImageKeys { get; set; }

    public bool RememberKeys { get; set; }

    public bool RememberAliyunKeys { get; set; }

    public int ThemeIndex { get; set; }

    public bool MicaBackdropEnabled { get; set; } = true;

    public bool AlwaysOnTop { get; set; }

    public bool AutoSidebar { get; set; } = true;

    public SpeechSettings Speech { get; set; } = SpeechSettings.Default;

    public bool EnterToTranslate { get; set; }

    public bool RealtimeTranslationEnabled { get; set; } = true;

    public int LocalTranslationSourceIndex { get; set; }

    public string LocalModelPath { get; set; } = string.Empty;

    // 0 disables history; -1 keeps every entry.
    public int TranslationHistoryLimit { get; set; } = 20;

    public List<string> TranslationHistory { get; set; } = new();

    public List<string> FavoriteSourceTexts { get; set; } = new();

    public List<FavoriteTranslation> Favorites { get; set; } = new();

    public void NormalizeFavorites()
    {
        Favorites = (Favorites ?? new())
            .Where(item => item is not null && !string.IsNullOrWhiteSpace(item.SourceText))
            .ToList();
        foreach (var item in Favorites)
        {
            item.TranslatedText ??= string.Empty;
        }

        // Migrate source-only favorites without guessing a translation or changing the text.
        foreach (var sourceText in FavoriteSourceTexts ?? new())
        {
            if (!string.IsNullOrWhiteSpace(sourceText)
                && !Favorites.Any(item => string.Equals(item.SourceText, sourceText, StringComparison.Ordinal)))
            {
                Favorites.Add(new FavoriteTranslation { SourceText = sourceText });
            }
        }
        FavoriteSourceTexts = new();
        Favorites = Favorites.DistinctBy(item => (item.SourceText, item.TranslatedText)).ToList();
    }

    public Dictionary<string, string> Endpoints { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> Models { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, List<string>> AvailableModels { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Null identifies settings created before the shared provider catalog.
    public List<string>? ProviderNames { get; set; }

    public Dictionary<string, string> ImageSelectedModels { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // One-time credential migration for image endpoints that differed from the AI endpoint.
    public Dictionary<string, string> LegacyProviderAliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool ProviderKeysMigrated { get; set; }
}

public sealed class OfflineTranslationModel
{
    public OfflineTranslationModel(
        string id,
        string sourceLanguageCode,
        string targetLanguageCode,
        long sizeBytes,
        IReadOnlyList<OfflineModelFile> files,
        string? localDirectory = null)
    {
        Id = id;
        SourceLanguageCode = sourceLanguageCode;
        TargetLanguageCode = targetLanguageCode;
        SizeBytes = sizeBytes;
        Files = files;
        LocalDirectory = localDirectory;
    }

    public string Id { get; }

    public string SourceLanguageCode { get; }

    public string TargetLanguageCode { get; }

    public long SizeBytes { get; }

    public IReadOnlyList<OfflineModelFile> Files { get; }

    public string? LocalDirectory { get; }

    public bool IsInstalled => !string.IsNullOrWhiteSpace(LocalDirectory);

    public string Title { get; set; } = string.Empty;

    public string Details { get; set; } = string.Empty;

    public string PrimaryActionText => IsInstalled ? Localization.Text("使用") : Localization.Text("下载");

    public bool CanDownload { get; set; }
}

public sealed record OfflineModelFile(string Path);
