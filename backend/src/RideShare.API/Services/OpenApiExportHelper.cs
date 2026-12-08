using System.Globalization;
using System.Text;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;

namespace RideShare.API.Services;

/// <summary>
/// Serializes OpenAPI documents with deterministic LF line endings across Windows and Linux,
/// including newlines embedded inside JSON string values (such as multi-line XML doc summaries).
/// </summary>
public static class OpenApiExportHelper
{
    /// <summary>
    /// Serializes the OpenAPI document to OpenAPI v3 JSON using LF line endings.
    /// </summary>
    public static string SerializeV3(OpenApiDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        using var stringWriter = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var jsonWriter = new OpenApiJsonWriter(stringWriter);
        document.SerializeAsV3(jsonWriter);
        stringWriter.Write("\n");

        return NormalizeLineEndings(stringWriter.ToString());
    }

    /// <summary>
    /// Normalizes raw and JSON-escaped carriage returns (<c>\r\n</c> and <c>\r</c>) to LF (<c>\n</c>).
    /// </summary>
    public static string NormalizeLineEndings(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        var sb = new StringBuilder(json.Length);
        var inString = false;

        for (var i = 0; i < json.Length; i++)
        {
            var c = json[i];

            if (!inString)
            {
                if (c == '\r')
                {
                    if (i + 1 < json.Length && json[i + 1] == '\n')
                    {
                        i++;
                    }

                    sb.Append('\n');
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                }

                sb.Append(c);
                continue;
            }

            if (c == '\\' && i + 1 < json.Length)
            {
                var next = json[i + 1];
                if (next == 'r')
                {
                    // Normalize JSON-escaped \r\n or standalone \r inside string literals to \n.
                    if (i + 3 < json.Length && json[i + 2] == '\\' && json[i + 3] == 'n')
                    {
                        i += 3;
                    }
                    else
                    {
                        i += 1;
                    }

                    sb.Append("\\n");
                    continue;
                }

                // Preserve any other escape sequence verbatim (e.g. \\, \", \n, \t, \uXXXX).
                sb.Append(c);
                sb.Append(next);
                i++;
                continue;
            }

            if (c == '"')
            {
                inString = false;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }
}