using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Windtranslator.Services;

public sealed partial class TranslationService
{
    private const string DeepSeekBaseUrl = "https://api.deepseek.com";
    private const string DeepSeekDocumentModel = "deepseek-flash";
    private const string DeepSeekFilesUrl = DeepSeekBaseUrl + "/files";
    private static readonly HttpClient DeepSeekFilesClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        // The Files API allows up to 120 seconds each for upload and parsing.
        Timeout = TimeSpan.FromMinutes(5),
    };
    private readonly HttpClient _documentFilesClient;

    public static IReadOnlyList<string> DeepSeekDocumentExtensions { get; } = Array.AsReadOnly(new[]
    {
        ".pdf", ".doc", ".docx", ".ppt", ".pptx", ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".tiff", ".tif",
    });

    public const int DeepSeekDocumentMaximumBytes = 100 * 1024 * 1024;

    public static bool IsDeepSeekDocumentSupported(string extension) =>
        DeepSeekDocumentExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    public static bool SupportsDeepSeekDocumentParsing(string endpoint, string model) =>
        string.Equals(model, DeepSeekDocumentModel, StringComparison.OrdinalIgnoreCase)
        && Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
        && uri.Query.Length == 0 && uri.Fragment.Length == 0
        && string.Equals(uri.IdnHost, "api.deepseek.com", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.TrimEnd('/') is "" or "/v1" or "/chat/completions" or "/v1/chat/completions";

    public async Task<string> TranslateDeepSeekDocumentAsync(
        Stream document, string fileName, string apiKey, string systemPrompt, string instruction,
        bool stream, Action? onParsed, Action<string>? onTextUpdated, CancellationToken cancellationToken)
    {
        var fileId = await UploadDeepSeekDocumentAsync(document, fileName, apiKey, cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            onParsed?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            var payload = JsonSerializer.Serialize(new
            {
                model = DeepSeekDocumentModel,
                messages = new object[]
                {
                    new { role = "system", content = systemPrompt },
                    new
                    {
                        role = "user",
                        content = new object[]
                        {
                            new { type = "file", file_id = fileId },
                            new { type = "text", text = instruction },
                        },
                    },
                },
                stream,
            });
            return await SendChatAsync(DeepSeekBaseUrl, apiKey, payload, stream, false, onTextUpdated, cancellationToken, document: true)
                .ConfigureAwait(false);
        }
        finally
        {
            // Release only the file created for this request, even when translation is canceled.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Delete, DeepSeekFilesUrl + "/" + Uri.EscapeDataString(fileId));
                AddAuthorization(request, apiKey);
                using var response = await _documentFilesClient.SendAsync(request, cleanup.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
            }
            catch (HttpRequestException ex) { Trace.TraceWarning("DeepSeek file cleanup failed: {0}", ex.StatusCode); }
            catch (OperationCanceledException) { Trace.TraceWarning("DeepSeek file cleanup timed out."); }
        }
    }

    private async Task<string> UploadDeepSeekDocumentAsync(
        Stream document, string fileName, string apiKey, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, DeepSeekFilesUrl);
        AddAuthorization(request, apiKey);
        var form = new MultipartFormDataContent();
        request.Content = form;
        // DeepSeek requires purpose to precede the file part.
        form.Add(new StringContent("text_recognition"), "purpose");
        form.Add(new StreamContent(document), "file", fileName);
        using var response = await _documentFilesClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(Localization.Text("DeepSeek 文件解析失败：{0}", ExtractErrorMessage(body) ?? $"HTTP {(int)response.StatusCode}"));
        }
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out var id)
                && id.ValueKind == JsonValueKind.String && id.GetString() is { } fileId
                && fileId.StartsWith("file-", StringComparison.Ordinal)
                && fileId.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_'))
            {
                return fileId;
            }
        }
        catch (JsonException) { }
        throw new InvalidOperationException(Localization.Text("DeepSeek 未返回可用的文件 ID。"));
    }
}
