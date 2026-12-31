using System.Globalization;
using MudBlazor;

namespace TradingTools.Blazor.Components
{
    /// <summary>
    /// For every field with a decimal number: understands a comma as well as a dot. On its own MudNumericField takes the
    /// comma for a thousands separator, so "0,5" on a German keyboard became 5. A single separator is always the decimal
    /// one ("25.000" is 25); with both, or the same one several times, the thousands are recognised: "25.000,5",
    /// "25,000.5", "1.000.000". Shown with a dot, like every number in the app.
    ///
    /// Give it to the field as its Converter. The field's own Format is ignored then, so the format is chosen here.
    /// </summary>
    public static class NumberInput
    {
        /// <summary>As many decimals as were entered, e.g. a volume.</summary>
        public static readonly IReversibleConverter<double?, string?> Any = new DoubleInput("0.##########");

        /// <summary>At most two decimals, e.g. a spread.</summary>
        public static readonly IReversibleConverter<double?, string?> UpToTwoDecimals = new DoubleInput("0.##");

        /// <summary>Always two decimals, e.g. a price on the Trades page.</summary>
        public static readonly IReversibleConverter<double?, string?> TwoDecimals = new DoubleInput("F2");

        /// <summary>For the calculator, which works in decimals.</summary>
        public static readonly IReversibleConverter<decimal?, string?> Decimal = new DecimalInput("0.####");

        /// <summary>Null for anything that isn't a number.</summary>
        public static decimal? Parse(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;

            text = string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c != '€' && c != '%'));
            int last = text.LastIndexOfAny(['.', ',']);
            if (last >= 0)
            {
                bool isDecimal = text.IndexOf(text[last]) == last;
                string whole = text[..last].Replace(".", "").Replace(",", "");
                text = isDecimal ? $"{whole}.{text[(last + 1)..]}" : whole + text[(last + 1)..];
            }

            return decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)
                ? value
                : null;
        }

        private sealed class DoubleInput(string format) : IReversibleConverter<double?, string?>
        {
            public string? Convert(double? value) => value?.ToString(format, CultureInfo.InvariantCulture);

            public double? ConvertBack(string? text) => (double?)Parse(text);
        }

        private sealed class DecimalInput(string format) : IReversibleConverter<decimal?, string?>
        {
            public string? Convert(decimal? value) => value?.ToString(format, CultureInfo.InvariantCulture);

            public decimal? ConvertBack(string? text) => Parse(text);
        }
    }
}
