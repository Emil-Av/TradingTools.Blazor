using SharedEnums.Enums;

namespace Models
{
    /// <summary>
    /// The amount in euro one account (Real, Demo, ...) starts a year with: where the equity curve of that year starts.
    /// It counts from <see cref="Year"/> on, until a later year has its own. What is added or withdrawn during the year
    /// is a <see cref="FundsChange"/>.
    /// </summary>
    public class AccountSetting
    {
        public int Id { get; set; }

        public SampleSizeType AccountType { get; set; }

        /// <summary>The first year the amount counts for. 0: from the beginning (amounts saved before they were kept per year).</summary>
        public int Year { get; set; }

        public double AccountAmount { get; set; }
    }
}
