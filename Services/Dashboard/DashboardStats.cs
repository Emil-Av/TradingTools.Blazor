using Shared.Enums;

namespace TradingTools.Blazor.Services.Dashboard
{
    /// <summary>
    /// Pure calculations behind the dashboard. Every method expects trades in chronological order
    /// (see <see cref="DashboardService.GetTradesAsync"/>).
    /// </summary>
    public static class DashboardStats
    {
        public sealed record Streak(EOutcome? Outcome, int Length);

        /// <param name="AvgWinEuro">Average euro result of the winning trades, add-ons included.</param>
        /// <param name="AvgLossEuro">The same for the losing trades (negative).</param>
        /// <param name="AvgWinPoints">The same as <paramref name="AvgWinEuro"/> in points. Only meaningful for the trades of one strategy on one instrument: a DAX point and a US500 point can't be averaged.</param>
        /// <param name="AvgLossPoints">The same for the losing trades (negative).</param>
        public sealed record Summary(
            int Wins,
            int Losses,
            int Breakevens,
            double? WinRate,
            double NetEuro,
            double? AvgWinEuro,
            double? AvgLossEuro,
            double? AvgWinPoints,
            double? AvgLossPoints,
            Streak CurrentStreak,
            int BestWinStreak,
            int WorstLossStreak,
            int TradesWithoutResult);

        /// <summary>A point of the equity curve (see <see cref="EquityCurves"/>): the balance after a trade. The first one is the start, without a date.</summary>
        /// <param name="StartOfYear">The year that begins here, after another one: the balance jumps to what the account starts that year with (see <see cref="Settings.AccountEquitySettings"/>).</param>
        /// <param name="Funds">Not a trade: money added (more than 0) or withdrawn (less than 0) at this point.</param>
        public sealed record EquityPoint(DateOnly? Date, double Balance, int? StartOfYear = null, double? Funds = null);

        public sealed record Breakdown(string Name, int Trades, int Wins, int Losses, double? WinRate, double NetEuro);

        public static Summary Summarize(IReadOnlyList<DashboardTrade> trades)
        {
            int wins = trades.Count(t => t.Outcome == EOutcome.Win);
            int losses = trades.Count(t => t.Outcome == EOutcome.Loss);
            int breakevens = trades.Count(t => t.Outcome == EOutcome.Breakeven);

            // Breakeven trades are left out of the win rate: it's wins out of decided trades.
            double? winRate = wins + losses == 0 ? null : (double)wins / (wins + losses);

            double netEuro = trades.Sum(t => t.Euro ?? 0); // unrounded; rounded to cents only when reported

            var (current, bestWin, worstLoss) = Streaks(trades);

            return new Summary(
                wins,
                losses,
                breakevens,
                winRate,
                Cents(netEuro),
                AverageOf(trades, EOutcome.Win, t => t.Euro),
                AverageOf(trades, EOutcome.Loss, t => t.Euro),
                AverageOf(trades, EOutcome.Win, t => t.TotalPoints),
                AverageOf(trades, EOutcome.Loss, t => t.TotalPoints),
                current,
                bestWin,
                worstLoss,
                trades.Count(t => t.Euro is null));
        }

        /// <summary>
        /// The average result of the trades with this outcome. A trade's result includes its add-ons: it's still one
        /// trade, with one combined result. Trades whose result isn't known are left out; null when none is left.
        /// </summary>
        private static double? AverageOf(IEnumerable<DashboardTrade> trades, EOutcome outcome, Func<DashboardTrade, double?> result) =>
            trades.Where(t => t.Outcome == outcome).Average(result);

        /// <summary>
        /// Breakeven trades are skipped entirely. A trade whose outcome differs from the previous
        /// (non-breakeven) trade starts a new streak.
        /// </summary>
        public static (Streak Current, int BestWin, int WorstLoss) Streaks(IEnumerable<DashboardTrade> trades)
        {
            EOutcome? outcome = null;
            int length = 0, bestWin = 0, worstLoss = 0;

            foreach (var trade in trades)
            {
                if (trade.Outcome == EOutcome.Breakeven) 
                    continue;

                if (trade.Outcome == outcome)
                {
                    length++;
                }
                else
                {
                    outcome = trade.Outcome;
                    length = 1;
                }

                if (outcome == EOutcome.Win) 
                    bestWin = Math.Max(bestWin, length);

                else 
                    worstLoss = Math.Max(worstLoss, length);
            }

            return (new Streak(outcome, length), bestWin, worstLoss);
        }

        /// <summary>Largest peak-to-trough drop of the balance, in euro (0 or positive). A new year starts the peak over, and money added or withdrawn moves it along: neither is won or lost.</summary>
        public static double MaxDrawdown(IEnumerable<EquityPoint> curve)
        {
            double peak = double.MinValue, maxDrawdown = 0;
            foreach (var point in curve)
            {
                peak = point.StartOfYear is not null ? point.Balance : Math.Max(peak + (point.Funds ?? 0), point.Balance);
                maxDrawdown = Math.Max(maxDrawdown, peak - point.Balance);
            }
            return maxDrawdown;
        }

        public static List<Breakdown> BreakdownBy(IEnumerable<DashboardTrade> trades, Func<DashboardTrade, string> key) =>
            [.. trades
                .GroupBy(key)
                .Select(group =>
                {
                    int wins = group.Count(t => t.Outcome == EOutcome.Win);
                    int losses = group.Count(t => t.Outcome == EOutcome.Loss);
                    return new Breakdown(
                        group.Key,
                        group.Count(),
                        wins,
                        losses,
                        wins + losses == 0 ? null : (double)wins / (wins + losses),
                        Cents(group.Sum(t => t.Euro ?? 0)));
                })
                .OrderByDescending(b => b.Trades)];

        /// <summary>
        /// Money is reported to the cent. Summing doubles leaves residue (0.3 - 0.1 - 0.2 is -2.8e-17),
        /// which would otherwise show a flat result as a negative "−€0.00". Adding 0.0 turns a
        /// rounded -0.0 into +0.0.
        /// </summary>
        internal static double Cents(double euro) => Math.Round(euro, 2, MidpointRounding.AwayFromZero) + 0.0;
    }
}
