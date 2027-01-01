using System.Text.RegularExpressions;
using Ganss.Xss;

namespace TradingTools.Blazor.Services.Reviews
{
    /// <summary>A review's text made ready to be read on a page, outside the editor.</summary>
    public static partial class ReviewText
    {
        /// <summary>
        /// The sanitized HTML, without the black, white and grey text colours: those came along with pasted text and can't be
        /// read on every background. A real colour, e.g. red for a mistake, stays.
        /// </summary>
        public static string ForReading(string html, IHtmlSanitizer sanitizer) =>
            TextColor().Replace(sanitizer.Sanitize(html), match => IsGrey(match) ? "" : match.Value);

        private static bool IsGrey(Match match)
        {
            int[] rgb = [int.Parse(match.Groups["r"].Value), int.Parse(match.Groups["g"].Value), int.Parse(match.Groups["b"].Value)];
            return rgb.Max() - rgb.Min() <= 20;
        }

        // The sanitizer writes every colour as rgba(r, g, b, a). Not preceded by a letter or hyphen: background-color isn't a text colour.
        [GeneratedRegex(@"(?<![\w-])color:\s*rgba?\(\s*(?<r>\d{1,3})\s*,\s*(?<g>\d{1,3})\s*,\s*(?<b>\d{1,3})\s*(,[^)]*)?\)\s*;?", RegexOptions.IgnoreCase)]
        private static partial Regex TextColor();
    }
}
