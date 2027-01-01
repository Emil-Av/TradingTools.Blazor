using SharedEnums.Enums;

namespace Models
{
    /// <summary>
    /// Money added to or withdrawn from a trading account. It moves the equity curve on its date, and is neither won nor lost.
    /// </summary>
    public class FundsChange
    {
        public int Id { get; set; }

        public SampleSizeType AccountType { get; set; }

        public DateOnly Date { get; set; }

        /// <summary>In euro: more than 0 when added, less than 0 when withdrawn.</summary>
        public double Amount { get; set; }
    }
}
