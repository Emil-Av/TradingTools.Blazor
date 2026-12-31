namespace TradingTools.Blazor.Services.Calculator
{
    /// <summary>
    /// What is filled in in the calculator, and what follows from it. The risk can be entered as a percentage of the
    /// balance or in euro: the one entered last counts, and the other always follows from it and the balance.
    /// </summary>
    public sealed class RiskCalculator
    {
        /// <summary>The calculator's own balance; it has nothing to do with the accounts on the Settings page.</summary>
        public decimal? Balance { get; private set; }

        public decimal? RiskPercent { get; private set; }

        public decimal? RiskEuro { get; private set; }

        /// <summary>Whether the percentage was entered last (so it stays when the balance changes), or the euro amount.</summary>
        public bool RiskInPercent { get; private set; } = true;

        public decimal? EntryPrice { get; set; }

        public decimal? StopPrice { get; set; }

        public void SetBalance(decimal? balance)
        {
            Balance = balance;
            UpdateOtherRisk();
        }

        public void SetRiskPercent(decimal? percent)
        {
            RiskPercent = percent;
            RiskInPercent = true;
            UpdateOtherRisk();
        }

        public void SetRiskEuro(decimal? euro)
        {
            RiskEuro = euro;
            RiskInPercent = false;
            UpdateOtherRisk();
        }

        public PositionSizeResult? Result => PositionSize.Calculate(RiskEuro, EntryPrice, StopPrice, Balance);

        /// <summary>What to do to get a result; null when there is one.</summary>
        public string? Hint
        {
            get
            {
                if (Result is not null) return null;
                if (new[] { Balance, RiskPercent, RiskEuro, EntryPrice, StopPrice }.Any(v => v > PositionSize.MaxInput)) return "One of the numbers is too large.";
                if (!PositionSize.IsUsable(Balance) && !PositionSize.IsUsable(RiskInPercent ? RiskPercent : RiskEuro)) return "Enter the account balance and the risk per trade to see the volume.";
                if (RiskInPercent && PositionSize.IsUsable(RiskPercent) && !PositionSize.IsUsable(Balance)) return "Enter the account balance to see the volume.";
                if (!PositionSize.IsUsable(RiskEuro)) return "Enter the risk per trade, in % or in €, to see the volume.";
                if (!PositionSize.IsUsable(EntryPrice)) return "Enter the entry price to see the volume.";
                if (!PositionSize.IsUsable(StopPrice)) return "Enter the stop price to see the volume.";
                return "The stop price is the same as the entry price.";
            }
        }

        /// <summary>What is kept for the next time; null while the balance or the risk isn't filled in.</summary>
        public CalculatorValues? Values =>
            Balance is { } balance && RiskPercent is { } percent && RiskEuro is { } euro
            && new CalculatorValues(balance, percent, euro, RiskInPercent) is { IsValid: true } values
                ? values
                : null;

        /// <summary>Starts with what was kept the last time.</summary>
        public void Restore(CalculatorValues values)
        {
            Balance = values.Balance;
            if (values.RiskInPercent) SetRiskPercent(values.RiskPercent);
            else SetRiskEuro(values.RiskEuro);
        }

        /// <summary>
        /// Rounded to what the field shows (cents, hundredths of a percent), so the calculation never uses anything other
        /// than the numbers on the screen.
        /// </summary>
        private void UpdateOtherRisk()
        {
            if (RiskInPercent) RiskEuro = Follow(RiskPercent, (percent, balance) => balance * percent / 100);
            else RiskPercent = Follow(RiskEuro, (euro, balance) => euro / balance * 100);
        }

        private decimal? Follow(decimal? entered, Func<decimal, decimal, decimal> convert) =>
            entered is >= 0 and <= PositionSize.MaxInput && PositionSize.IsUsable(Balance)
                ? Math.Round(convert(entered.Value, Balance!.Value), 2, MidpointRounding.AwayFromZero)
                : null;
    }
}
