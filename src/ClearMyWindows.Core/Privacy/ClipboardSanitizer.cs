using System.Text;
using System.Text.RegularExpressions;
using ClearMyWindows.Core.Models;

namespace ClearMyWindows.Core.Privacy;

/// <summary>
/// 1-click offline tracking-parameter URL sanitizer.
/// Strips utm_*, fbclid, gclid, dclid, msclkid, twclid, igshid, igsh, si, mc_eid, _hsenc, mkt_tok,
/// and related ad-attribution tokens while preserving functional query parameters and #anchors.
/// </summary>
public static partial class ClipboardSanitizer
{
    private static readonly HashSet<string> ExactTrackingParameters = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid",
        "gclid",
        "dclid",
        "gbraid",
        "wbraid",
        "msclkid",
        "twclid",
        "ttclid",
        "yclid",
        "li_fat_id",
        "epik",
        "igshid",
        "igsh",
        "si",
        "mc_eid",
        "mc_cid",
        "_hsenc",
        "_hsmi",
        "mkt_tok",
        "vero_id",
        "vero_conv",
        "oly_anon_id",
        "oly_enc_id",
        "rb_clickid",
        "s_kwcid",
        "_openstat",
        "spm",
        "scm",
        "ref_src",
        "ref_url",
        "wickedid",
        "unicorn_click_id"
    };

    private static readonly string[] TrackingParameterPrefixes =
    [
        "utm_",
        "hsa_",
        "mtm_",
        "pk_"
    ];

    [GeneratedRegex(@"https?://[^\s<>""'\)\]]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HttpUrlRegex();

    public static ClipboardSanitizeResult SanitizeText(string? rawClipboardText)
    {
        if (string.IsNullOrEmpty(rawClipboardText))
        {
            return new ClipboardSanitizeResult
            {
                OriginalText = string.Empty,
                SanitizedText = string.Empty,
                UrlsCleanedCount = 0,
                ParametersStrippedCount = 0,
                StrippedParameterNames = []
            };
        }

        int urlsCleaned = 0;
        int paramsStripped = 0;
        List<string> strippedNames = [];
        HashSet<string> seenNames = new(StringComparer.OrdinalIgnoreCase);

        string sanitized = HttpUrlRegex().Replace(rawClipboardText, match =>
        {
            string rawUrl = match.Value;

            // Preserve trailing punctuation accidentally adjacent to prose URLs
            string trailingPunct = string.Empty;
            while (rawUrl.Length > 0 && rawUrl[^1] is '.' or ',' or ';' or '!')
            {
                trailingPunct = rawUrl[^1] + trailingPunct;
                rawUrl = rawUrl[..^1];
            }

            (string cleanedUrl, List<string> removedKeys) = SanitizeSingleUrl(rawUrl);
            if (removedKeys.Count > 0)
            {
                urlsCleaned++;
                paramsStripped += removedKeys.Count;
                foreach (string key in removedKeys)
                {
                    if (seenNames.Add(key))
                    {
                        strippedNames.Add(key);
                    }
                }
            }

            return cleanedUrl + trailingPunct;
        });

        return new ClipboardSanitizeResult
        {
            OriginalText = rawClipboardText,
            SanitizedText = sanitized,
            UrlsCleanedCount = urlsCleaned,
            ParametersStrippedCount = paramsStripped,
            StrippedParameterNames = strippedNames
        };
    }

    public static (string CleanUrl, List<string> RemovedParameters) SanitizeSingleUrl(string rawUrl)
    {
        List<string> removed = [];
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return (rawUrl, removed);
        }

        int queryIdx = rawUrl.IndexOf('?');
        if (queryIdx < 0)
        {
            return (rawUrl, removed);
        }

        int hashIdx = rawUrl.IndexOf('#', queryIdx);
        string basePart = rawUrl[..queryIdx];
        string queryPart = hashIdx >= 0 ? rawUrl[(queryIdx + 1)..hashIdx] : rawUrl[(queryIdx + 1)..];
        string fragmentPart = hashIdx >= 0 ? rawUrl[hashIdx..] : string.Empty;

        if (string.IsNullOrEmpty(queryPart))
        {
            return (rawUrl, removed);
        }

        string[] pairs = queryPart.Split('&', StringSplitOptions.RemoveEmptyEntries);
        List<string> keptPairs = [];

        foreach (string pair in pairs)
        {
            int eqIdx = pair.IndexOf('=');
            string rawKey = eqIdx >= 0 ? pair[..eqIdx] : pair;
            string decodedKey = Uri.UnescapeDataString(rawKey);

            if (IsTrackingParameter(decodedKey))
            {
                removed.Add(decodedKey);
            }
            else
            {
                keptPairs.Add(pair);
            }
        }

        if (removed.Count == 0)
        {
            return (rawUrl, removed);
        }

        StringBuilder sb = new(rawUrl.Length);
        sb.Append(basePart);
        if (keptPairs.Count > 0)
        {
            sb.Append('?');
            sb.Append(string.Join('&', keptPairs));
        }
        sb.Append(fragmentPart);

        return (sb.ToString(), removed);
    }

    public static bool IsTrackingParameter(string parameterName)
    {
        if (string.IsNullOrWhiteSpace(parameterName))
        {
            return false;
        }

        if (ExactTrackingParameters.Contains(parameterName))
        {
            return true;
        }

        foreach (string prefix in TrackingParameterPrefixes)
        {
            if (parameterName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
