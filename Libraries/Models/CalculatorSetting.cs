namespace Models
{
    /// <summary>
    /// What the position size calculator was last used with, kept in a single row. The balance belongs to the
    /// calculator alone: it isn't the account amount of the equity curve (<see cref="AccountSetting"/>).
    /// </summary>
    public class CalculatorSetting
    {
        public int Id { get; set; }

        public decimal Balance { get; set; }

        /// <summary>The risk per trade as a percentage of the balance (1.75 = 1.75%).</summary>
        public decimal RiskPercent { get; set; }

        /// <summary>The same risk in euro.</summary>
        public decimal RiskEuro { get; set; }

        /// <summary>Which of the two was entered last: that one stays when the balance changes, the other follows.</summary>
        public bool RiskInPercent { get; set; }
    }
}
