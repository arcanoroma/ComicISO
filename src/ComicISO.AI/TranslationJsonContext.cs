using System.Text.Json.Serialization;

namespace ComicISO.AI;

internal sealed record ChatMessage(string role, string content);
internal sealed record ChatRequest(string model, double temperature, ChatMessage[] messages);
internal sealed record DeepLRequest(string[] text, string source_lang, string target_lang, string tag_handling);

[JsonSerializable(typeof(TranslationSettings))]
[JsonSerializable(typeof(ChatRequest))]
[JsonSerializable(typeof(DeepLRequest))]
internal partial class TranslationJsonContext : JsonSerializerContext;
