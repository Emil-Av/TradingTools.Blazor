using System.Text.RegularExpressions;
using TradingTools.Blazor.Components;

namespace TradingTools.Blazor.Tests
{
    /// <summary>Numbers typed the German or the English way.</summary>
    public partial class NumberInputTests
    {
        [Theory]
        [InlineData("0,5", 0.5)]
        [InlineData("0.5", 0.5)]
        [InlineData("7012,3", 7012.3)]
        [InlineData("0,25", 0.25)]
        [InlineData(",5", 0.5)]
        [InlineData("1,", 1)]
        [InlineData("25000", 25000)]
        [InlineData("25.000,5", 25000.5)]
        [InlineData("25,000.5", 25000.5)]
        [InlineData("1.000.000", 1000000)]
        [InlineData("1.000.000,25", 1000000.25)]
        [InlineData(" 2 000 € ", 2000)]
        [InlineData("-3", -3)]
        public void Comma_and_dot_are_both_understood(string text, double expected)
        {
            NumberInput.Any.ConvertBack(text).Should().Be(expected);
            NumberInput.TwoDecimals.ConvertBack(text).Should().Be(expected);
            NumberInput.Decimal.ConvertBack(text).Should().Be((decimal)expected);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData(",")]
        [InlineData("abc")]
        [InlineData("99999999999999999999999999999999")]
        public void Anything_else_is_no_number(string? text)
        {
            NumberInput.Any.ConvertBack(text).Should().BeNull();
            NumberInput.Decimal.ConvertBack(text).Should().BeNull();
        }

        [Fact]
        public void Numbers_are_shown_with_a_dot_in_the_fields_format()
        {
            NumberInput.Any.Convert(0.1 + 0.2).Should().Be("0.3");
            NumberInput.Any.Convert(25000).Should().Be("25000");
            NumberInput.UpToTwoDecimals.Convert(0.4).Should().Be("0.4");
            NumberInput.TwoDecimals.Convert(7012.3).Should().Be("7012.30");
            NumberInput.Decimal.Convert(1.50m).Should().Be("1.5");
            NumberInput.Any.Convert(null).Should().BeNull();
        }

        /// <summary>A new field without the converter would bring the comma problem back, unnoticed.</summary>
        [Fact]
        public void Every_decimal_number_field_of_the_app_uses_it()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "TradingTools.Blazor.csproj"))) root = Path.GetDirectoryName(root)!;

            var fields = Directory.GetFiles(Path.Combine(root, "Components"), "*.razor", SearchOption.AllDirectories)
                .SelectMany(file => NumericField().Matches(File.ReadAllText(file)).Select(m => (File: Path.GetFileName(file), Tag: m.Value)))
                .Where(field => !field.Tag.Contains("T=\"int"))
                .ToList();

            fields.Should().NotBeEmpty();
            fields.Where(field => !field.Tag.Contains("Converter=\"NumberInput.")).Should().BeEmpty();
        }

        // Up to the end of the tag; a ">" inside a quoted value ("v => ...") doesn't end it.
        [GeneratedRegex("<MudNumericField(?:\"[^\"]*\"|[^\">])*>")]
        private static partial Regex NumericField();
    }
}
