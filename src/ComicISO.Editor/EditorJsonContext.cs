using System.Text.Json.Serialization;

namespace ComicISO.Editor;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(EditorSessionState))]
internal partial class EditorJsonContext : JsonSerializerContext;
