using TradingTools.Blazor.Services.Settings;
using static TradingTools.Blazor.Services.Dashboard.DashboardStats;

namespace TradingTools.Blazor.Services.Dashboard
{
    /// <summary>An equity curve and the figures printed with it.</summary>
    /// <param name="StartBalance">The balance at the left end of the curve.</param>
    /// <param name="EndBalance">The balance at the right end.</param>
    /// <param name="NetEuro">What the trades in view won or lost together. Added and withdrawn money is not a result.</param>
    /// <param name="TradeCount">The trades on the curve (those with a euro result).</param>
    /// <param name="Added">The money added in view.</param>
    /// <param name="Withdrawn">The money withdrawn in view (0 or positive).</param>
    public sealed record EquityView(
        IReadOnlyList<EquityPoint> Points, double StartBalance, double EndBalance, double NetEuro, double MaxDrawdown, int TradeCount,
        double Added = 0, double Withdrawn = 0);

    /// <summary>
    /// Builds an account's equity curve: it goes up and down with the trades and with the money added or withdrawn.
    ///
    /// Every year starts over at the amount the account starts it with. On one day, money added counts before the trades
    /// and money withdrawn after them. A date range cuts the curve to those dates but keeps the real balance levels: it
    /// starts at the balance the account had just before the range, or at the start amount when it begins with a new year.
    /// </summary>
    public static class EquityCurves
    {
        /// <param name="trades">Oldest first.</param>
        /// <param name="year">Only this year; null for all of them, one after the other.</param>
        /// <param name="tradingYears">Which year a day belongs to; calendar years when null.</param>
        public static EquityView Build(IReadOnlyList<DashboardTrade> trades, AccountEquitySettings account, DateOnly? from = null, DateOnly? to = null, int? year = null,
            TradingYears? tradingYears = null)
        {
            tradingYears ??= TradingYears.Calendar(DateTime.Today.Year);
            var tradesByYear = trades.ToLookup(t => tradingYears.YearOf(t.Date));
            var fundsByYear = account.Funds.ToLookup(f => tradingYears.YearOf(f.Date));

            int[] years = year is { } only ? [only] : [.. tradesByYear.Select(g => g.Key).Union(fundsByYear.Select(g => g.Key)).Order()];

            var points = new List<EquityPoint>();
            foreach (int y in years)
            {
                var ofYear = CurveOfYear(tradesByYear[y], fundsByYear[y], account.AmountOf(y));
                if (points.Count > 0) ofYear[0] = new EquityPoint(tradingYears.Get(y).First, ofYear[0].Balance, StartOfYear: y);
                points.AddRange(ofYear);
            }
            if (points.Count == 0) points.Add(new EquityPoint(null, account.AmountOf(int.MaxValue)));

            bool InRange(DateOnly date) => (from is null || date >= from) && (to is null || date <= to);

            if (from is not null || to is not null)
            {
                // The balance just before the range; the first point (the start, without a date) is always before it.
                double start = points.Last(p => p.Date is null || (from is { } f && p.Date < f)).Balance;
                var inRange = points.Where(p => p.Date is { } d && InRange(d)).ToList();

                // The range begins with a new year: it starts at that year's amount, not with the step down or up to it.
                if (inRange is [{ StartOfYear: not null } newYear, ..])
                {
                    start = newYear.Balance;
                    inRange.RemoveAt(0);
                }

                points = [new EquityPoint(null, start), .. inRange];
            }

            var inView = trades.Where(t => t.Euro is not null && (year is null || tradingYears.YearOf(t.Date) == year) && InRange(t.Date)).ToList();

            return new EquityView(
                points,
                points[0].Balance,
                points[^1].Balance,
                Cents(inView.Sum(t => t.Euro!.Value)),
                MaxDrawdown(points),
                inView.Count,
                Added: Cents(points.Sum(p => Math.Max(p.Funds ?? 0, 0))),
                Withdrawn: Cents(points.Sum(p => Math.Max(-(p.Funds ?? 0), 0))));
        }

        private static List<EquityPoint> CurveOfYear(IEnumerable<DashboardTrade> trades, IEnumerable<FundsEntry> funds, double startAmount)
        {
            var points = new List<EquityPoint> { new(null, startAmount) };
            var fundsLeft = new Queue<FundsEntry>(funds.OrderBy(f => f.Date).ThenBy(f => f.Amount < 0));
            double moved = 0; // unrounded; rounded to cents only per point, like the net result printed with the curve

            // Until the trades of the day: what was withdrawn on it comes after them.
            void AddFundsUntil(DateOnly day)
            {
                while (fundsLeft.TryPeek(out var next) && (next.Date < day || (next.Date == day && next.Amount > 0)))
                {
                    fundsLeft.Dequeue();
                    moved += next.Amount;
                    points.Add(new EquityPoint(next.Date, Cents(startAmount + Cents(moved)), Funds: next.Amount));
                }
            }

            foreach (var trade in trades)
            {
                if (trade.Euro is not { } euro) continue;
                AddFundsUntil(trade.Date);
                moved += euro;
                points.Add(new EquityPoint(trade.Date, Cents(startAmount + Cents(moved))));
            }
            AddFundsUntil(DateOnly.MaxValue); // the rest

            return points;
        }
    }
}
