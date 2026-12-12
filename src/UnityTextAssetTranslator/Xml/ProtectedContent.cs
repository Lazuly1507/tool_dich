using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace UnityTextAssetTranslator.Xml;

public static class ProtectedContent
{
    private static readonly Regex PrintfPlaceholder = new(
        @"%(?:\d+\$)?[-+#0 ]*(?:\d+|\*)?(?:\.\d+)?[hlLzjt]*[A-Za-z%]",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));
    private static readonly Regex EscapedMarkupBody = new(
        @"^/?[A-Za-z_][A-Za-z0-9_.:-]*(?:=[^<>]*)?(?:\s+[^<>]*)?\s*/?$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    public static ProtectedTranslation Prepare(XElement entry)
        => Prepare(entry, Array.Empty<string>());

    public static ProtectedTranslation Prepare(XElement entry, IReadOnlyCollection<string> retainedTerms)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(retainedTerms);
        var content = string.Concat(entry.Nodes().Select(node => node.ToString(SaveOptions.DisableFormatting)));
        var tokenPrefix = CreateTokenPrefix(content);
        var termForms = CreateRetainedTermForms(retainedTerms);
        var tokens = new List<ProtectedToken>();
        var result = new StringBuilder(content.Length);
        var hasTranslatableText = false;

        for (var index = 0; index < content.Length;)
        {
            if (content.AsSpan(index).StartsWith("<![CDATA[".AsSpan(), StringComparison.Ordinal))
            {
                AppendToken("<![CDATA[", ProtectedTokenKind.CDataStart);
                index += "<![CDATA[".Length;
                continue;
            }

            if (content.AsSpan(index).StartsWith("]]>".AsSpan(), StringComparison.Ordinal))
            {
                AppendToken("]]>", ProtectedTokenKind.CDataEnd);
                index += 3;
                continue;
            }

            if (content[index] == '<')
            {
                var markupEnd = FindMarkupEnd(content, index);
                if (markupEnd < 0)
                {
                    throw new ProtectedContentException("Entry contains malformed XML markup.");
                }

                AppendToken(content[index..markupEnd], ProtectedTokenKind.Markup);
                index = markupEnd;
                continue;
            }

            if (content[index] == '&')
            {
                if (TryReadEscapedMarkup(content, index, out var markupLength))
                {
                    AppendToken(content.Substring(index, markupLength), ProtectedTokenKind.Markup);
                    index += markupLength;
                    continue;
                }

                var entityEnd = content.IndexOf(';', index + 1);
                if (entityEnd > index + 1)
                {
                    AppendToken(content[index..(entityEnd + 1)], ProtectedTokenKind.Entity);
                    index = entityEnd + 1;
                    continue;
                }
            }

            if (content[index] == '{' && TryReadBracePlaceholder(content, index, out var braceLength))
            {
                AppendToken(content.Substring(index, braceLength), ProtectedTokenKind.Placeholder);
                index += braceLength;
                continue;
            }

            if (content[index] == '%')
            {
                var match = PrintfPlaceholder.Match(content, index);
                if (match.Success && match.Index == index)
                {
                    AppendToken(match.Value, ProtectedTokenKind.Placeholder);
                    index += match.Length;
                    continue;
                }
            }

            if (char.IsWhiteSpace(content[index]) || char.IsControl(content[index]))
            {
                var start = index++;
                while (index < content.Length &&
                       (char.IsWhiteSpace(content[index]) || char.IsControl(content[index])))
                {
                    index++;
                }

                AppendToken(content[start..index], ProtectedTokenKind.Control);
                continue;
            }

            if (TryReadRetainedTerm(content, index, termForms, out var termLength))
            {
                AppendToken(content.Substring(index, termLength), ProtectedTokenKind.RetainedTerm);
                index += termLength;
                continue;
            }

            hasTranslatableText |= char.IsLetter(content[index]);
            result.Append(content[index]);
            index++;
        }

        return new ProtectedTranslation(
            result.ToString(),
            tokens,
            hasTranslatableText,
            tokenPrefix,
            GetInScopeNamespaceBindings(entry));

        void AppendToken(string original, ProtectedTokenKind kind)
        {
            var marker = $"{tokenPrefix}{tokens.Count:D5}__";
            tokens.Add(new ProtectedToken(marker, original, kind));
            result.Append(marker);
        }
    }

    public static string Restore(string translated, ProtectedTranslation original)
    {
        ArgumentNullException.ThrowIfNull(translated);
        ArgumentNullException.ThrowIfNull(original);

        var result = new StringBuilder(translated.Length + original.Tokens.Sum(token => token.Original.Length));
        var position = 0;
        var inCData = false;

        foreach (var token in original.Tokens)
        {
            var markerIndex = translated.IndexOf(token.Marker, position, StringComparison.Ordinal);
            if (markerIndex < 0 || CountOccurrences(translated, token.Marker) != 1)
            {
                throw new ProtectedContentException("Translation changed or removed protected XML content.");
            }

            var text = translated[position..markerIndex];
            AppendTranslatedText(text);
            if (token.Kind == ProtectedTokenKind.CDataStart)
            {
                if (inCData)
                {
                    throw new ProtectedContentException("Protected CDATA boundaries are invalid.");
                }

                inCData = true;
            }
            else if (token.Kind == ProtectedTokenKind.CDataEnd)
            {
                if (!inCData)
                {
                    throw new ProtectedContentException("Protected CDATA boundaries are invalid.");
                }

                inCData = false;
            }

            result.Append(token.Original);
            position = markerIndex + token.Marker.Length;
        }

        if (inCData)
        {
            throw new ProtectedContentException("Protected CDATA boundaries are incomplete.");
        }

        AppendTranslatedText(translated[position..]);
        if (translated.Contains(original.TokenPrefix, StringComparison.Ordinal))
        {
            var known = original.Tokens.Select(token => token.Marker).ToHashSet(StringComparer.Ordinal);
            var markersInOutput = Regex.Matches(translated, Regex.Escape(original.TokenPrefix) + @"\d{5}__")
                .Select(match => match.Value);
            if (markersInOutput.Any(marker => !known.Contains(marker)))
            {
                throw new ProtectedContentException("Translation introduced an unknown protected token.");
            }
        }

        var restored = result.ToString();
        try
        {
            _ = ParseInnerXml(restored, original.NamespaceBindings);
        }
        catch (XmlException exception)
        {
            throw new ProtectedContentException("Translated entry content is not valid XML.", exception);
        }

        return restored;

        void AppendTranslatedText(string text)
        {
            try
            {
                XmlConvert.VerifyXmlChars(text);
            }
            catch (XmlException exception)
            {
                throw new ProtectedContentException("Translation contains invalid XML characters.", exception);
            }

            if (inCData)
            {
                if (text.Contains("]]>", StringComparison.Ordinal))
                {
                    throw new ProtectedContentException("Translation broke a protected CDATA section.");
                }

                result.Append(text);
            }
            else
            {
                result.Append(text.Replace("&", "&amp;", StringComparison.Ordinal)
                    .Replace("<", "&lt;", StringComparison.Ordinal)
                    .Replace(">", "&gt;", StringComparison.Ordinal));
            }
        }
    }

    internal static XElement ParseInnerXml(XElement context, string innerXml) =>
        ParseInnerXml(innerXml, GetInScopeNamespaceBindings(context));

    private static XElement ParseInnerXml(
        string innerXml,
        IReadOnlyList<(string Prefix, string NamespaceUri)> namespaceBindings)
    {
        var wrapper = new XElement("__entry_wrapper");
        foreach (var binding in namespaceBindings)
        {
            var name = binding.Prefix.Length == 0 ? XName.Get("xmlns") : XNamespace.Xmlns + binding.Prefix;
            wrapper.Add(new XAttribute(name, binding.NamespaceUri));
        }

        var wrapperXml = wrapper.ToString(SaveOptions.DisableFormatting);
        var emptyElementEnd = wrapperXml.LastIndexOf(" />", StringComparison.Ordinal);
        var openingTag = wrapperXml[..emptyElementEnd] + ">";
        return XElement.Parse(
            $"{openingTag}{innerXml}</__entry_wrapper>",
            LoadOptions.PreserveWhitespace);
    }

    private static IReadOnlyList<(string Prefix, string NamespaceUri)> GetInScopeNamespaceBindings(XElement element)
    {
        var bindings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var ancestor in element.AncestorsAndSelf().Reverse())
        {
            foreach (var attribute in ancestor.Attributes().Where(attribute => attribute.IsNamespaceDeclaration))
            {
                var prefix = attribute.Name.Namespace == XNamespace.Xmlns
                    ? attribute.Name.LocalName
                    : string.Empty;
                bindings[prefix] = attribute.Value;
            }
        }

        return bindings.Select(binding => (binding.Key, binding.Value)).ToArray();
    }

    private static bool TryReadBracePlaceholder(string value, int start, out int length)
    {
        length = 0;
        var doubleBraced = value.AsSpan(start).StartsWith("{{".AsSpan(), StringComparison.Ordinal);
        var closing = doubleBraced ? "}}" : "}";
        var contentStart = start + (doubleBraced ? 2 : 1);
        var closeIndex = value.IndexOf(closing, contentStart, StringComparison.Ordinal);
        if (closeIndex <= contentStart)
        {
            return false;
        }

        var content = value.AsSpan(contentStart, closeIndex - contentStart);
        if (content.Contains('{') || content.Contains('}') || content.Contains('\r') || content.Contains('\n'))
        {
            return false;
        }

        length = closeIndex + closing.Length - start;
        return true;
    }

    private static bool TryReadEscapedMarkup(string value, int start, out int length)
    {
        length = 0;
        const string opening = "&lt;";
        const string closing = "&gt;";
        if (!value.AsSpan(start).StartsWith(opening.AsSpan(), StringComparison.Ordinal))
        {
            return false;
        }

        var closeIndex = value.IndexOf(closing, start + opening.Length, StringComparison.Ordinal);
        if (closeIndex < 0)
        {
            return false;
        }

        var body = value.Substring(start + opening.Length, closeIndex - start - opening.Length);
        if (!EscapedMarkupBody.IsMatch(body))
        {
            return false;
        }

        length = closeIndex + closing.Length - start;
        return true;
    }

    private static int FindMarkupEnd(string value, int start)
    {
        if (value.AsSpan(start).StartsWith("<!--".AsSpan(), StringComparison.Ordinal))
        {
            var end = value.IndexOf("-->", start + 4, StringComparison.Ordinal);
            return end < 0 ? -1 : end + 3;
        }

        if (value.AsSpan(start).StartsWith("<?".AsSpan(), StringComparison.Ordinal))
        {
            var end = value.IndexOf("?>", start + 2, StringComparison.Ordinal);
            return end < 0 ? -1 : end + 2;
        }

        var quote = '\0';
        for (var index = start + 1; index < value.Length; index++)
        {
            var character = value[index];
            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }
            }
            else if (character is '"' or '\'')
            {
                quote = character;
            }
            else if (character == '>')
            {
                return index + 1;
            }
        }

        return -1;
    }

    private static int CountOccurrences(string value, string token)
    {
        var count = 0;
        var index = 0;
        while ((index = value.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += token.Length;
        }

        return count;
    }

    private static IReadOnlyList<string> CreateRetainedTermForms(IReadOnlyCollection<string> retainedTerms)
    {
        var terms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var retainedTerm in retainedTerms)
        {
            if (string.IsNullOrWhiteSpace(retainedTerm))
            {
                continue;
            }

            var term = retainedTerm.Trim();
            terms.Add(term);
            var lastWordStart = term.Length - 1;
            while (lastWordStart >= 0 && char.IsLetter(term[lastWordStart]))
            {
                lastWordStart--;
            }

            lastWordStart++;
            if (lastWordStart == term.Length)
            {
                continue;
            }

            var word = term[lastWordStart..];
            var wordPrefix = term[..lastWordStart];
            foreach (var plural in GetRegularPluralForms(word))
            {
                terms.Add(wordPrefix + plural);
            }
        }

        return terms.OrderByDescending(term => term.Length)
            .ThenBy(term => term, StringComparer.OrdinalIgnoreCase)
            .ThenBy(term => term, StringComparer.Ordinal)
            .ToArray();
    }

    private static IEnumerable<string> GetRegularPluralForms(string word)
    {
        if (word.Length == 0)
        {
            yield break;
        }

        var lower = word.ToLowerInvariant();
        if (lower.Length > 1 && lower[^1] == 'y' && IsConsonant(lower[^2]))
        {
            yield return string.Concat(word.AsSpan(0, word.Length - 1), "ies");
            yield break;
        }

        if (lower.EndsWith("s", StringComparison.Ordinal) ||
            lower.EndsWith("x", StringComparison.Ordinal) ||
            lower.EndsWith("z", StringComparison.Ordinal) ||
            lower.EndsWith("ch", StringComparison.Ordinal) ||
            lower.EndsWith("sh", StringComparison.Ordinal))
        {
            yield return word + "es";
            yield break;
        }

        yield return word + "s";
        if (lower.EndsWith("o", StringComparison.Ordinal))
        {
            yield return word + "es";
        }
    }

    private static bool TryReadRetainedTerm(
        string content,
        int index,
        IReadOnlyList<string> terms,
        out int length)
    {
        length = 0;
        if (index > 0 && IsTermWordCharacter(content[index - 1]))
        {
            return false;
        }

        foreach (var term in terms)
        {
            if (term.Length > content.Length - index ||
                !content.AsSpan(index, term.Length).Equals(term.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var end = index + term.Length;
            if (end < content.Length && IsTermWordCharacter(content[end]))
            {
                continue;
            }

            length = term.Length;
            return true;
        }

        return false;
    }

    private static bool IsTermWordCharacter(char character) =>
        char.IsLetterOrDigit(character) || character == '_';

    private static bool IsConsonant(char character) =>
        character is >= 'a' and <= 'z' && character is not ('a' or 'e' or 'i' or 'o' or 'u');

    private static string CreateTokenPrefix(string content)
    {
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
        for (var salt = 0; ; salt++)
        {
            var prefix = $"__UAT_{digest}_{salt:D2}_";
            if (!content.Contains(prefix, StringComparison.Ordinal))
            {
                return prefix;
            }
        }

    }
}
