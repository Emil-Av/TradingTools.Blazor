using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace TradingTools.Blazor.Services
{
    /// <summary>One trading year: its first and last day (both included; the current year has no last day yet).</summary>
    public sealed record TradingYear(int Year, DateOnly First, DateOnly Last);

    /// <summary>
    /// Which year a day belongs to. A year doesn't end with the calendar but when it is closed (Settings page): until then it
    /// is the current one and every new trade belongs to it. Years from before the first closed one are calendar years, and so
    /// are all of them while none was closed.
    /// </summary>
    public sealed class TradingYears
    {
        private readonly List<TradingYear> _closed = [];

        /// <param name="closings">The closed years with their last day.</param>
        /// <param name="calendarYear">The current year while none was closed.</param>
        public TradingYears(IEnumerable<(int Year, DateOnly LastDay)> closings, int calendarYear)
        {
            foreach (var (year, lastDay) in closings.OrderBy(c => c.Year))
            {
                var first = _closed.Count == 0 ? new DateOnly(year, 1, 1) : _closed[^1].Last.AddDays(1);
                _closed.Add(new TradingYear(year, first, lastDay));
            }

            Current = _closed.Count == 0 ? calendarYear : _closed[^1].Year + 1;
        }

        /// <summary>No year was closed: calendar years.</summary>
        public static TradingYears Calendar(int currentYear) => new([], currentYear);

        /// <summary>The open year.</summary>
        public int Current { get; }

        /// <summary>The year closed last; null while none was.</summary>
        public int? LastClosed => _closed.Count == 0 ? null : _closed[^1].Year;

        public int YearOf(DateOnly date)
        {
            if (_closed.Count == 0 || date < _closed[0].First) return date.Year;
            return _closed.FirstOrDefault(y => date <= y.Last)?.Year ?? Current;
        }

        public TradingYear Get(int year)
        {
            if (_closed.Find(y => y.Year == year) is { } closed) return closed;
            if (_closed.Count > 0 && year == Current) return new TradingYear(year, _closed[^1].Last.AddDays(1), DateOnly.MaxValue);
            return new TradingYear(year, new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        }

        public static async Task<TradingYears> LoadAsync(ApplicationDbContext db, int calendarYear, CancellationToken cancellationToken = default)
        {
            var closings = await db.YearClosings.AsNoTracking().ToListAsync(cancellationToken);
            return new TradingYears(closings.Select(c => (c.Year, c.LastDay)), calendarYear);
        }
    }
}
