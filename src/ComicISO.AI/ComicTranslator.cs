using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ComicISO.Format;
using ComicISO.Format.Models;

namespace ComicISO.AI;

public enum TranslationProviderKind
{
    FreeMyMemory,
    OpenAiCompatible,
    DeepL
}

public sealed class TranslationSettings
{
    public TranslationProviderKind Provider { get; set; } = TranslationProviderKind.FreeMyMemory;
    public string SourceLanguage { get; set; } = "it";

    /// <summary>
    /// Base URL for OpenAI-compatible / Ollama / Gemini-OpenAI endpoints
    /// (e.g. "http://localhost:11434/v1/chat/completions" for local Ollama,
    /// or "https://api.openai.com/v1/chat/completions").
    /// </summary>
    public string EndpointUrl { get; set; } = "http://localhost:11434/v1/chat/completions";

    public string ModelName { get; set; } = "llama3.2";
    public string ApiKey { get; set; } = string.Empty;
    public bool UseDeepLFreeApi { get; set; } = true;
}

public sealed record TranslationProgress(int Completed, int Total, string Message);

public interface ITranslationProvider
{
    Task<string> TranslateAsync(
        string text,
        string sourceLang,
        string targetLang,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Built-in free online translation provider using the public MyMemory API (zero API key required).
/// Great for quick comic localization out of the box.
/// </summary>
public sealed class MyMemoryTranslationProvider : ITranslationProvider
{
    private readonly HttpClient _http;

    public MyMemoryTranslationProvider(HttpClient? httpClient = null)
    {
        _http = httpClient ?? ComicTranslator.SharedHttpClient;
    }

    public async Task<string> TranslateAsync(
        string text,
        string sourceLang,
        string targetLang,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text) || string.Equals(sourceLang, targetLang, StringComparison.OrdinalIgnoreCase))
            return text;

        var src = NormalizeLang(sourceLang);
        var dst = NormalizeLang(targetLang);
        var url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={Uri.EscapeDataString(src)}|{Uri.EscapeDataString(dst)}";

        using var response = await _http.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (doc.RootElement.TryGetProperty("responseData", out var data) &&
            data.TryGetProperty("translatedText", out var translated))
        {
            var result = translated.GetString();
            if (!string.IsNullOrWhiteSpace(result))
                return System.Net.WebUtility.HtmlDecode(result).Trim();
        }

        return text;
    }

    private static string NormalizeLang(string code) =>
        code.Trim().Split('-', '_')[0].ToLowerInvariant();
}

/// <summary>
/// LLM-powered comic dialogue translator compatible with local Ollama, OpenAI, and Gemini OpenAI-compat APIs.
/// Uses a comic-lettering system prompt so translations stay natural, idiomatic, concise, and preserve &lt;b&gt;/&lt;i&gt; tags.
/// </summary>
public sealed class OpenAiCompatibleTranslationProvider : ITranslationProvider
{
    private readonly HttpClient _http;
    private readonly string _endpointUrl;
    private readonly string _modelName;
    private readonly string _apiKey;

    public OpenAiCompatibleTranslationProvider(
        string endpointUrl,
        string modelName,
        string? apiKey = null,
        HttpClient? httpClient = null)
    {
        _endpointUrl = string.IsNullOrWhiteSpace(endpointUrl)
            ? "http://localhost:11434/v1/chat/completions"
            : endpointUrl.Trim();
        _modelName = string.IsNullOrWhiteSpace(modelName) ? "llama3.2" : modelName.Trim();
        _apiKey = apiKey?.Trim() ?? string.Empty;
        _http = httpClient ?? ComicTranslator.SharedHttpClient;
    }

    public async Task<string> TranslateAsync(
        string text,
        string sourceLang,
        string targetLang,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text) || string.Equals(sourceLang, targetLang, StringComparison.OrdinalIgnoreCase))
            return text;

        var payload = new
        {
            model = _modelName,
            temperature = 0.2,
            messages = new object[]
            {
                new
                {
                    role = "system",
                    content = $"You are an expert comic book translator. Translate comic speech bubble dialogue from '{sourceLang}' to '{targetLang}'. Keep dialogue natural, idiomatic, and concise so it fits inside speech bubbles. Preserve any inline HTML tags such as <b>, <i>, or <br/>. Output ONLY the translated text with no quotes or explanations."
                },
                new { role = "user", content = text }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, _endpointUrl)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(_apiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

        using var response = await _http.SendAsync(req, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (doc.RootElement.TryGetProperty("choices", out var choices) &&
            choices.GetArrayLength() > 0 &&
            choices[0].TryGetProperty("message", out var msg) &&
            msg.TryGetProperty("content", out var content))
        {
            return (content.GetString() ?? text).Trim();
        }

        return text;
    }
}

/// <summary>
/// DeepL API translator (supports both DeepL API Free and DeepL Pro keys, with XML tag handling).
/// </summary>
public sealed class DeepLTranslationProvider : ITranslationProvider
{
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly bool _useFreeApi;

    public DeepLTranslationProvider(string apiKey, bool useFreeApi = true, HttpClient? httpClient = null)
    {
        _apiKey = apiKey.Trim();
        _useFreeApi = useFreeApi;
        _http = httpClient ?? ComicTranslator.SharedHttpClient;
    }

    public async Task<string> TranslateAsync(
        string text,
        string sourceLang,
        string targetLang,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text) || string.Equals(sourceLang, targetLang, StringComparison.OrdinalIgnoreCase))
            return text;

        if (string.IsNullOrWhiteSpace(_apiKey))
            throw new InvalidOperationException("DeepL API key is not configured in Language → Translation Settings.");

        var endpoint = _useFreeApi
            ? "https://api-free.deepl.com/v2/translate"
            : "https://api.deepl.com/v2/translate";

        var payload = new
        {
            text = new[] { text },
            source_lang = sourceLang.Trim().Split('-', '_')[0].ToUpperInvariant(),
            target_lang = targetLang.Trim().Split('-', '_')[0].ToUpperInvariant(),
            tag_handling = "xml"
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.TryAddWithoutValidation("Authorization", $"DeepL-Auth-Key {_apiKey}");

        using var response = await _http.SendAsync(req, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (doc.RootElement.TryGetProperty("translations", out var arr) &&
            arr.GetArrayLength() > 0 &&
            arr[0].TryGetProperty("text", out var translated))
        {
            return (translated.GetString() ?? text).Trim();
        }

        return text;
    }
}

/// <summary>
/// High-level comic localization helper that translates a single region, an entire page,
/// or an entire <see cref="ComicPackage"/> from one language locale into another.
/// All translated entries are stored cleanly in the target <see cref="ComicLocale"/>
/// so the user can always edit and refine every line afterward.
/// </summary>
public static class ComicTranslator
{
    internal static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(45)
    };

    private static readonly JsonSerializerOptions SettingsJsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static ITranslationProvider CreateProvider(TranslationSettings settings) => settings.Provider switch
    {
        TranslationProviderKind.OpenAiCompatible => new OpenAiCompatibleTranslationProvider(
            settings.EndpointUrl, settings.ModelName, settings.ApiKey),
        TranslationProviderKind.DeepL => new DeepLTranslationProvider(
            settings.ApiKey, settings.UseDeepLFreeApi),
        _ => new MyMemoryTranslationProvider()
    };

    public static async Task<int> TranslateRegionsAsync(
        ComicPackage package,
        IEnumerable<string> regionIds,
        string sourceLang,
        string targetLang,
        ITranslationProvider provider,
        bool overwriteExisting = true,
        IProgress<TranslationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(provider);

        if (!package.Locales.TryGetValue(sourceLang, out var sourceLocale))
            return 0;

        if (!package.Locales.TryGetValue(targetLang, out var targetLocale))
        {
            targetLocale = new ComicLocale { Language = targetLang };
            package.Locales[targetLang] = targetLocale;
        }

        var ids = regionIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var toTranslate = new List<(string RegionId, string SourceText)>();

        foreach (var id in ids)
        {
            var srcEntry = sourceLocale.Entries.FirstOrDefault(e => string.Equals(e.RegionId, id, StringComparison.OrdinalIgnoreCase));
            if (srcEntry is null || string.IsNullOrWhiteSpace(srcEntry.Content))
                continue;

            var dstEntry = targetLocale.Entries.FirstOrDefault(e => string.Equals(e.RegionId, id, StringComparison.OrdinalIgnoreCase));
            if (!overwriteExisting && dstEntry is not null && !string.IsNullOrWhiteSpace(dstEntry.Content))
                continue;

            toTranslate.Add((id, srcEntry.Content));
        }

        var translatedCount = 0;
        var total = toTranslate.Count;

        for (var i = 0; i < total; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (regionId, srcText) = toTranslate[i];
            progress?.Report(new TranslationProgress(i, total, $"Translating {regionId} ({i + 1} / {total})..."));

            var translated = await provider.TranslateAsync(srcText, sourceLang, targetLang, cancellationToken);
            if (!string.IsNullOrWhiteSpace(translated))
            {
                var dstEntry = targetLocale.Entries.FirstOrDefault(e => string.Equals(e.RegionId, regionId, StringComparison.OrdinalIgnoreCase));
                if (dstEntry is null)
                {
                    targetLocale.Entries.Add(new LocaleEntry { RegionId = regionId, Content = translated });
                }
                else
                {
                    dstEntry.Content = translated;
                }
                translatedCount++;
            }

            progress?.Report(new TranslationProgress(i + 1, total, $"Translated {i + 1} / {total} ({sourceLang} → {targetLang})"));
        }

        return translatedCount;
    }

    public static TranslationSettings LoadSettings(string? path = null)
    {
        var file = path ?? DefaultSettingsPath;
        if (!File.Exists(file))
            return new TranslationSettings();

        try
        {
            return JsonSerializer.Deserialize<TranslationSettings>(File.ReadAllText(file), SettingsJsonOptions)
                   ?? new TranslationSettings();
        }
        catch
        {
            return new TranslationSettings();
        }
    }

    public static void SaveSettings(TranslationSettings settings, string? path = null)
    {
        var file = path ?? DefaultSettingsPath;
        var dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(file, JsonSerializer.Serialize(settings, SettingsJsonOptions));
    }

    private static string DefaultSettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ComicISO",
        "translator.json");
}
