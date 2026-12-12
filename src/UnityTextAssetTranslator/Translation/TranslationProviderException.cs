using System.Net;

namespace UnityTextAssetTranslator.Translation;

public enum TranslationFailureKind
{
    Transient,
    Authentication,
    InvalidRequest,
    ProviderError
}

public sealed class TranslationProviderException : Exception
{
    public TranslationProviderException(string message, TranslationFailureKind failureKind)
        : base(message)
    {
        FailureKind = failureKind;
    }

    public TranslationFailureKind FailureKind { get; }

    internal static TranslationProviderException FromStatus(string provider, HttpStatusCode statusCode)
    {
        var numericStatus = (int)statusCode;
        var kind = statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? TranslationFailureKind.Authentication
            : numericStatus is 400 or 413 or 422
                ? TranslationFailureKind.InvalidRequest
                : numericStatus is 408 or 429 || numericStatus >= 500
                    ? TranslationFailureKind.Transient
                    : TranslationFailureKind.ProviderError;

        return new TranslationProviderException(
            $"{provider} returned HTTP {numericStatus}.",
            kind);
    }
}
