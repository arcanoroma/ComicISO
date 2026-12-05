using ComicISO.AI;

namespace ComicISO.Tests;

public sealed class TranslationSettingsTests
{
    [Theory]
    [InlineData(TranslationProviderKind.FreeMyMemory)]
    [InlineData(TranslationProviderKind.OpenAiCompatible)]
    [InlineData(TranslationProviderKind.DeepL)]
    public void SettingsCanBeSavedAndLoadedRepeatedlyWithGeneratedSerialization(TranslationProviderKind provider)
    {
        var path = Path.Combine(Path.GetTempPath(), "comiciso-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            for (var index = 0; index < 2; index++)
            {
                ComicTranslator.SaveSettings(new TranslationSettings { Provider = provider, SourceLanguage = "ja", ModelName = "model-" + index }, path);
                var result = ComicTranslator.LoadSettings(path);
                Assert.Equal(provider, result.Provider); Assert.Equal("ja", result.SourceLanguage); Assert.Equal("model-" + index, result.ModelName);
            }
        }
        finally { File.Delete(path); }
    }
}
