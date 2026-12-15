//---------------------------------------------------------------------
// <copyright file="UriParserHelper.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

namespace Microsoft.OData.UriParser
{
    #region Namespaces

    using System;
    using System.Diagnostics;
    using System.Globalization;
    using System.Linq;
    using Microsoft.OData.Edm;
    using Microsoft.OData.Core;

    #endregion

    internal static class UriParserHelper
    {
        #region Internal Methods

        /// <summary>Determines whether the specified character is a valid hexadecimal digit.</summary>
        /// <param name="c">Character to check.</param>
        /// <returns>true if <paramref name="c"/> is a valid hex digit; false otherwise.</returns>
        internal static bool IsCharHexDigit(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        }

        /// <summary>
        /// Tries to remove a literal <paramref name="prefix"/> from the specified <paramref name="text"/>.
        /// </summary>
        /// <param name="prefix">Prefix to remove; one-letter prefixes are case-sensitive, others insensitive.</param>
        /// <param name="text">Text to attempt to remove prefix from.</param>
        /// <returns>true if the prefix was found and removed; false otherwise.</returns>
        /// <remarks>Copy of WebConvert.TryRemoveLiteralPrefix.</remarks>
        internal static bool TryRemovePrefix(string prefix, ref string text)
        {
            return TryRemoveLiteralPrefix(prefix, ref text);
        }

        /// <summary>
        /// Removes quotes from the single-quotes text.
        /// </summary>
        /// <param name="text">Text to remove quotes from.</param>
        /// <returns>Whether quotes were successfully removed.</returns>
        /// <remarks>Copy of WebConvert.TryRemoveQuotes.</remarks>
        internal static bool TryRemoveQuotes(ref string text)
        {
            Debug.Assert(text != null, "text != null");

            if (text.Length < 2)
            {
                return false;
            }

            char quote = text[0];
            if (quote != '\'' || text[text.Length - 1] != quote)
            {
                return false;
            }

            // Validate every pair before replacing the caller's string on success.
            int pairs = 0;
            for (int i = 1; i < text.Length - 1; i++)
            {
                if (text[i] != quote)
                {
                    continue;
                }

                if (++i >= text.Length - 1 || text[i] != quote)
                {
                    return false;
                }

                pairs++;
            }

            text = CreateUnquotedString(text, pairs);
            return true;
        }

        /// <summary>
        /// Removes quotes from the single-quotes text.
        /// </summary>
        /// <param name="text">Text to remove quotes from.</param>
        /// <returns>The specified <paramref name="text"/> with single quotes removed.</returns>
        /// <remarks>Copy of WebConvert.RemoveQuotes.</remarks>
        /// TODO: Consider combine this method with the method 'TryRemoveQuotes'
        internal static string RemoveQuotes(string text)
        {
            Debug.Assert(!String.IsNullOrEmpty(text), "!String.IsNullOrEmpty(text)");

            char quote = text[0];
            Debug.Assert(quote == '\'', "quote == '\''");
            Debug.Assert(text[text.Length - 1] == '\'', "text should end with '\''.");

            if (text.Length < 2)
            {
                return text.Substring(1, text.Length - 2);
            }

            int pairs = 0;
            for (int i = 1; i < text.Length - 1; i++)
            {
                if (text[i] != quote)
                {
                    continue;
                }

                Debug.Assert(i + 1 < text.Length - 1 && text[i + 1] == '\'', @"Each single quote should be properly escaped with double single quotes.");
                if (++i == text.Length - 1)
                {
                    // Retain the unchecked loop's out-of-range start index for a trailing interior quote.
                    text.IndexOf(quote, text.Length + 1);
                }

                pairs++;
            }

            return CreateUnquotedString(text, pairs);
        }

        private static string CreateUnquotedString(string text, int pairs)
        {
            if (pairs == 0)
            {
                return text.Substring(1, text.Length - 2);
            }

            return string.Create(text.Length - 2 - pairs, text, static (destination, source) =>
            {
                int target = 0;
                for (int i = 1; i < source.Length - 1; i++)
                {
                    if (source[i] == source[0])
                    {
                        i++;
                    }

                    destination[target++] = source[i];
                }
            });
        }

        /// <summary>
        /// Check and strip the input <paramref name="text"/> for literal <paramref name="suffix"/>
        /// </summary>
        /// <param name="suffix">The suffix value</param>
        /// <param name="text">The string to check</param>
        /// <returns>A string that has been striped of the suffix</returns>
        /// <remarks>Copy of WebConvert.TryRemoveLiteralSuffix.</remarks>
        internal static bool TryRemoveLiteralSuffix(string suffix, ref string text)
        {
            Debug.Assert(text != null, "text != null");
            Debug.Assert(suffix != null, "suffix != null");

            text = text.Trim();
            if (text.Length <= suffix.Length || IsValidNumericConstant(text) || !text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            else
            {
                text = text.Substring(0, text.Length - suffix.Length);
                return true;
            }
        }

        /// <summary>
        /// Tries to remove a literal <paramref name="prefix"/> from the specified <paramref name="text"/>.
        /// </summary>
        /// <param name="prefix">Prefix to remove; one-letter prefixes are case-sensitive, others insensitive.</param>
        /// <param name="text">Text to attempt to remove prefix from.</param>
        /// <returns>true if the prefix was found and removed; false otherwise.</returns>
        /// <remarks>Copy of WebConvert.TryRemoveLiteralPrefix.</remarks>
        internal static bool TryRemoveLiteralPrefix(string prefix, ref string text)
        {
            Debug.Assert(prefix != null, "prefix != null");

            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                text = text.Remove(0, prefix.Length);
                return true;
            }
            else
            {
                return false;
            }
        }

        /// <summary>
        /// Make sure the given literal contains letters or '.' only.
        /// </summary>
        /// <param name="typePrefixLiteralName">typePrefixLiteralName</param>
        /// <exception cref="ArgumentException">Literal is not valid</exception>
        internal static void ValidatePrefixLiteral(string typePrefixLiteralName)
        {
            bool isLettersOnly = true;
            for (int i = 0; i < typePrefixLiteralName.Length; i++)
            {
                char c = typePrefixLiteralName[i];
                if (!char.IsLetter(c) && c != '.')
                {
                    isLettersOnly = false;
                    break;
                }
            }

            if (!isLettersOnly)
            {
                throw new ArgumentException(
                    Error.Format(SRResources.UriParserHelper_InvalidPrefixLiteral, typePrefixLiteralName));
            }
        }

        /// <summary>
        /// Checks whether the specified text is a correctly formatted quoted value.
        /// </summary>
        /// <param name='text'>Text to check.</param>
        /// <returns>true if the text is correctly formatted, false otherwise.</returns>
        /// <remarks>Copy of WebConvert.IsKeyValueQuoted.</remarks>
        internal static bool IsUriValueQuoted(string text)
        {
            Debug.Assert(text != null, "text != null");

            if (text.Length < 2 || text[0] != '\'' || text[text.Length - 1] != '\'')
            {
                return false;
            }
            else
            {
                int startIndex = 1;
                while (startIndex < text.Length - 1)
                {
                    // Check whether the Uri contains a valid escaped single quote.
                    // Example: 'aaa''bbb'.
                    int match = text.IndexOf('\'', startIndex, text.Length - startIndex - 1);
                    if (match == -1)
                    {
                        break;
                    }
                    else if (match == text.Length - 2 || text[match + 1] != '\'')
                    {
                        return false;
                    }
                    else
                    {
                        startIndex = match + 2;
                    }
                }

                return true;
            }
        }

        internal static IEdmTypeReference GetLiteralEdmTypeReference(ExpressionTokenKind tokenKind)
        {
            switch (tokenKind)
            {
                case ExpressionTokenKind.BooleanLiteral:
                    return EdmCoreModel.Instance.GetBoolean(false);
                case ExpressionTokenKind.DecimalLiteral:
                    return EdmCoreModel.Instance.GetDecimal(false);
                case ExpressionTokenKind.StringLiteral:
                    return EdmCoreModel.Instance.GetString(true);
                case ExpressionTokenKind.Int64Literal:
                    return EdmCoreModel.Instance.GetInt64(false);
                case ExpressionTokenKind.IntegerLiteral:
                    return EdmCoreModel.Instance.GetInt32(false);
                case ExpressionTokenKind.DoubleLiteral:
                    return EdmCoreModel.Instance.GetDouble(false);
                case ExpressionTokenKind.SingleLiteral:
                    return EdmCoreModel.Instance.GetSingle(false);
                case ExpressionTokenKind.GuidLiteral:
                    return EdmCoreModel.Instance.GetGuid(false);
                case ExpressionTokenKind.BinaryLiteral:
                    return EdmCoreModel.Instance.GetBinary(true);
                case ExpressionTokenKind.DateLiteral:
                    return EdmCoreModel.Instance.GetDate(false);
                case ExpressionTokenKind.DateTimeOffsetLiteral:
                    return EdmCoreModel.Instance.GetDateTimeOffset(false);
                case ExpressionTokenKind.DurationLiteral:
                    return EdmCoreModel.Instance.GetTemporal(EdmPrimitiveTypeKind.Duration, false);
                case ExpressionTokenKind.GeographyLiteral:
                    return EdmCoreModel.Instance.GetSpatial(EdmPrimitiveTypeKind.Geography, false);
                case ExpressionTokenKind.GeometryLiteral:
                    return EdmCoreModel.Instance.GetSpatial(EdmPrimitiveTypeKind.Geometry, false);
                case ExpressionTokenKind.QuotedLiteral:
                    return EdmCoreModel.Instance.GetString(true);
                case ExpressionTokenKind.TimeOfDayLiteral:
                    return EdmCoreModel.Instance.GetTimeOfDay(false);
            }

            return null;
        }

        /// <summary>
        /// Determines whether or not an identifier is an annotation term name
        /// </summary>
        /// <param name="identifier">The identifier that may be an annotation term name</param>
        /// <returns>True if the identifier is an annotation term, otherwise false</returns>
        internal static bool IsAnnotation(string identifier)
        {
            return !string.IsNullOrEmpty(identifier) && identifier[0] == UriQueryConstants.AnnotationPrefix && identifier.Contains(".", StringComparison.Ordinal);
        }

        /// <summary>
        /// Read a query option from the lexer.
        /// </summary>
        /// <returns>The query option as a string.</returns>
        internal static string ReadQueryOption(ExpressionLexer lexer)
        {
            if (lexer.CurrentToken.Kind != ExpressionTokenKind.Equal)
            {
                throw new ODataException(Error.Format(SRResources.UriSelectParser_TermIsNotValid, lexer.ExpressionText));
            }

            // get the full text from the current location onward
            // there could be literals like 'A string literal; tricky!' in there, so we need to be careful.
            // Also there could be more nested (...) expressions that we ignore until we recurse enough times to get there.
            string expressionText = lexer.AdvanceThroughExpandOption();

            if (lexer.CurrentToken.Kind == ExpressionTokenKind.SemiColon)
            {
                // Move over the ';' separator
                lexer.NextToken();
                return expressionText;
            }

            // If there wasn't a semicolon, it MUST be the last option. We must be at ')' in this case
            lexer.ValidateToken(ExpressionTokenKind.CloseParen);
            return expressionText;
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Checks if text is '-INF' or 'INF' or 'NaN'.
        /// </summary>
        /// <param name="text">numeric string</param>
        /// <returns>true or false</returns>
        private static bool IsValidNumericConstant(string text)
        {
            return string.Equals(text, ExpressionConstants.InfinityLiteral, StringComparison.OrdinalIgnoreCase)
                || string.Equals(text, "-" + ExpressionConstants.InfinityLiteral, StringComparison.OrdinalIgnoreCase)
                || string.Equals(text, ExpressionConstants.NaNLiteral, StringComparison.OrdinalIgnoreCase);
        }

        #endregion
    }
}
