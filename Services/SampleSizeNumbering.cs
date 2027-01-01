using Models;

namespace TradingTools.Blazor.Services
{
    /// <summary>
    /// "Sample size #n" of a year, as the Trades page counts them with that year selected: the position of a sample size among all sample
    /// sizes with the same account type, strategy and timeframe, oldest (lowest id) first. Every year starts at #1 again.
    /// </summary>
    public static class SampleSizeNumbering
    {
        /// <returns>Sample size id -> 1-based number.</returns>
        public static Dictionary<int, int> Number(IEnumerable<SampleSize> sampleSizes, SampleSizeYears years)
        {
            var numbers = new Dictionary<int, int>();

            foreach (var group in sampleSizes.DistinctBy(s => s.Id).GroupBy(s => (s.SampleSizeType, s.Strategy, s.TimeFrame)))
            {
                var lastNumberOfYear = new Dictionary<int, int>();
                int year = 0;
                foreach (var sampleSize in group.OrderBy(s => s.Id))
                {
                    year = years.YearOf(sampleSize.Id) ?? year; // one without trades counts with the one before it
                    numbers[sampleSize.Id] = lastNumberOfYear[year] = lastNumberOfYear.GetValueOrDefault(year) + 1;
                }
            }

            return numbers;
        }
    }
}
