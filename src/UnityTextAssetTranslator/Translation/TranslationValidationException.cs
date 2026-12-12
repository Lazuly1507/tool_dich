namespace UnityTextAssetTranslator.Translation;

public sealed class TranslationValidationException(int inputIndex)
    : Exception($"Provider response failed protected-content validation for item {inputIndex + 1}.")
{
    public int InputIndex { get; } = inputIndex;
}
