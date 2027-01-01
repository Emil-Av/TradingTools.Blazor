using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Models.Trades;

namespace TradingTools.Blazor.Services
{
    /// <summary>
    /// The years of the sample sizes, from the dates of their trades. A new year starts with a new sample size (see
    /// <see cref="NewTradeService"/>), so a sample size normally has one year. An older one can reach into the next year:
    /// it counts as one of the year it started in, and is shown in both.
    /// </summary>
    public sealed class SampleSizeYears(IEnumerable<(int SampleSizeId, DateOnly Date)> trades, TradingYears tradingYears)
    {
        private readonly Dictionary<int, SortedSet<int>> _years = trades
            .GroupBy(t => t.SampleSizeId)
            .ToDictionary(group => group.Key, group => new SortedSet<int>(group.Select(t => tradingYears.YearOf(t.Date))));

        /// <summary>The open year.</summary>
        public int CurrentYear { get; } = tradingYears.Current;

        /// <summary>The year the sample size started in; null without trades.</summary>
        public int? YearOf(int sampleSizeId) => _years.TryGetValue(sampleSizeId, out var years) ? years.Min : null;

        /// <summary>Whether the sample size has trades of the year (null = all years).</summary>
        public bool IsIn(int sampleSizeId, int? year) =>
            year is not { } y || (_years.TryGetValue(sampleSizeId, out var years) && years.Contains(y));

        public IEnumerable<int> Of(IEnumerable<int> sampleSizeIds) =>
            sampleSizeIds.SelectMany(id => _years.TryGetValue(id, out var years) ? years : Enumerable.Empty<int>()).Distinct();

        public static async Task<SampleSizeYears> LoadAsync(ApplicationDbContext db, TradingYears tradingYears, CancellationToken cancellationToken = default)
        {
            var trades = await db.Set<BaseTrade>().AsNoTracking()
                .Select(t => new { t.SampleSizeId, t.Date })
                .Distinct()
                .ToListAsync(cancellationToken);

            return new SampleSizeYears(trades.Select(t => (t.SampleSizeId, t.Date)), tradingYears);
        }
    }
}
