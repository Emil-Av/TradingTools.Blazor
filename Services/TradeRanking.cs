using Models.Trades;
using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services.Calculation;
using TradingTools.Blazor.Services.Settings;

namespace TradingTools.Blazor.Services
{
    /// <summary>The trades to learn the most from, the most extreme one first: the Ranking filter of the Trades page and of the trades grid (Dashboard and History).</summary>
    public enum TradeRanking
    {
        /// <summary>The wins, the biggest one in euro first.</summary>
        Best,
        /// <summary>The losses, the biggest one in euro first.</summary>
        Worst,
        /// <summary>The wins that went on after the exit, the one that missed the most points first.</summary>
        BestPotential
    }

    /// <summary>What a trade is ranked by, whatever the page has it loaded as.</summary>
    /// <param name="Euro">The whole trade's result after the spread, add-ons included; null when it isn't known.</param>
    /// <param name="MissedPoints">See <see cref="TradeRankings.MissedPoints"/>.</param>
    public readonly record struct RankingFigures(EOutcome Outcome, double? Euro, double? MissedPoints);

    /// <summary>Which trades are in a ranking, and in what order. The one place this is decided, for every page.</summary>
    public static class TradeRankings
    {
        /// <summary>
        /// How many points further a winner went after its exit: from the exit price to the max price, in the direction
        /// of the trade. Null when it isn't a winner, a price is missing, or the max price isn't beyond the exit.
        /// </summary>
        public static double? MissedPoints(BaseTrade trade)
        {
            if (trade.Outcome != EOutcome.Win || trade.ExitPrice is not > 0 || trade.MaxPrice is not > 0) return null;

            double missed = Math.Round(WentUp(trade) ? trade.MaxPrice.Value - trade.ExitPrice.Value : trade.ExitPrice.Value - trade.MaxPrice.Value, 6);
            return missed > 0 ? missed : null;
        }

        /// <summary>
        /// Whether the winner made its money on a rising price. Its prices say so, also where the Direction was logged
        /// wrong. With add-ons the main position can have lost (the Outcome is the net result), so there the Direction decides.
        /// </summary>
        private static bool WentUp(BaseTrade trade) =>
            trade.AddOns.Count == 0 && trade.EntryPrice is > 0 && trade.ExitPrice != trade.EntryPrice
                ? trade.ExitPrice > trade.EntryPrice
                : trade.Direction == EDirection.Long;

        public static RankingFigures FiguresOf(BaseTrade trade, SpreadTable spreads) =>
            new(trade.Outcome, TradeResults.Calculate(trade, spreads.For(trade.Symbol)).Euro, MissedPoints(trade));

        /// <summary>
        /// The trades that are in the ranking, number 1 first. A trade whose result isn't known comes last. Equal trades
        /// stay in the order they came in.
        /// </summary>
        public static IEnumerable<T> Rank<T>(TradeRanking ranking, IEnumerable<T> trades, Func<T, RankingFigures> figuresOf)
        {
            var all = trades.Select(trade => (Trade: trade, Figures: figuresOf(trade)));
            var ranked = ranking switch
            {
                TradeRanking.Best => all.Where(t => t.Figures.Outcome == EOutcome.Win).OrderByDescending(t => t.Figures.Euro ?? double.MinValue),
                TradeRanking.Worst => all.Where(t => t.Figures.Outcome == EOutcome.Loss).OrderBy(t => t.Figures.Euro ?? double.MaxValue),
                _ => all.Where(t => t.Figures.MissedPoints is not null).OrderByDescending(t => t.Figures.MissedPoints)
            };
            return ranked.Select(t => t.Trade);
        }

        public static string Label(TradeRanking ranking) => ranking switch
        {
            TradeRanking.Best => "Best trades",
            TradeRanking.Worst => "Worst trades",
            _ => "Best potential"
        };

        /// <summary>What number 1 is, e.g. "biggest win first".</summary>
        public static string OrderLabel(TradeRanking ranking) => ranking switch
        {
            TradeRanking.Best => "biggest win first",
            TradeRanking.Worst => "biggest loss first",
            _ => "most points missed first"
        };
    }
}
