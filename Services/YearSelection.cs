namespace TradingTools.Blazor.Services
{
    /// <summary>
    /// The Year dropdown of the Dashboard and the Trades page. Every year is a blank one: it starts without trades and
    /// at the account amount. The current year is the one that isn't closed yet (see
    /// <see cref="TradingYears"/>). The selected year is null for all years together.
    /// </summary>
    public static class YearSelection
    {
        /// <summary>The years to choose from, newest first: those with trades, and always the current one.</summary>
        public static List<int> Options(IEnumerable<int> yearsWithTrades, int currentYear) =>
            [.. yearsWithTrades.Append(currentYear).Distinct().OrderDescending()];

        /// <summary>The selected year, or the current one when it isn't among the offered ones (another account was chosen). All years stays all years.</summary>
        public static int? KeepIfOffered(int? year, IReadOnlyCollection<int> offered, int currentYear) =>
            year is { } y && !offered.Contains(y) ? currentYear : year;
    }
}
