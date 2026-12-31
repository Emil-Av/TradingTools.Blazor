namespace TradingTools.Blazor.Services.Calculator
{
    /// <summary>A volume and what is lost with it when the stop is hit.</summary>
    /// <param name="Volume">In steps of <see cref="PositionSize.Step"/>.</param>
    /// <param name="Loss">In euro, to the cent.</param>
    /// <param name="LossPercent">The loss as a share of the balance (1.75 = 1.75%); null without a balance.</param>
    public sealed record SizedPosition(decimal Volume, decimal Loss, decimal? LossPercent);

    /// <summary>The volume for a risk and a stop distance.</summary>
    /// <param name="Points">The distance between the entry and the stop.</param>
    /// <param name="IsLong">The stop is below the entry; above it the trade is a short.</param>
    /// <param name="Position">The volume, rounded up to the next step.</param>
    /// <param name="Lower">
    /// The volume one step lower, when rounding up made the loss higher than the risk that was asked for. Null when it
    /// didn't, and when there is nothing lower to trade.
    /// </param>
    public sealed record PositionSizeResult(decimal Points, bool IsLong, SizedPosition Position, SizedPosition? Lower);

    /// <summary>
    /// How much volume to trade so that hitting the stop loses about the wanted amount. As everywhere in the app, one
    /// point at volume 1 is one euro. The spread is left out on purpose.
    ///
    /// In decimals, not doubles: a result that is exactly on a step has to stay there instead of being rounded up to the
    /// next one because of a tiny binary error.
    /// </summary>
    public static class PositionSize
    {
        /// <summary>The smallest volume, and the steps it goes up in.</summary>
        public const decimal Step = 0.1m;

        /// <summary>Anything outside these is a typing mistake; they also keep the calculation within what a decimal can hold.</summary>
        public const decimal MinInput = 0.0001m;
        public const decimal MaxInput = 1_000_000_000m;

        /// <summary>Null while something is missing, or when the stop is at the entry.</summary>
        public static PositionSizeResult? Calculate(decimal? riskEuro, decimal? entryPrice, decimal? stopPrice, decimal? balance = null)
        {
            if (!IsUsable(riskEuro) || !IsUsable(entryPrice) || !IsUsable(stopPrice)) return null;

            decimal points = Distance(entryPrice!.Value, stopPrice!.Value);
            if (points == 0) return null;

            decimal volume = Math.Ceiling(riskEuro!.Value / Step / points) * Step;
            var position = At(volume, points, balance);
            var lower = position.Loss > riskEuro && volume > Step ? At(volume - Step, points, balance) : null;

            return new PositionSizeResult(points, stopPrice < entryPrice, position, lower);
        }

        /// <summary>Filled in, more than 0 and not absurdly large.</summary>
        public static bool IsUsable(decimal? value) => value is >= MinInput and <= MaxInput;

        /// <summary>The points between two prices. No instrument is quoted finer than this.</summary>
        public static decimal Distance(decimal entryPrice, decimal stopPrice) => Math.Round(Math.Abs(entryPrice - stopPrice), 4);

        private static SizedPosition At(decimal volume, decimal points, decimal? balance)
        {
            decimal loss = Math.Round(volume * points, 2, MidpointRounding.AwayFromZero);
            return new SizedPosition(volume, loss, IsUsable(balance) ? loss / balance!.Value * 100 : null);
        }
    }
}
