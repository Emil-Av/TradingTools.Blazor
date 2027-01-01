using Shared.Enums;
using SharedEnums.Enums;

namespace TradingTools.Blazor.Services.Settings
{
    /// <summary>Money added to (more than 0) or withdrawn from (less than 0) an account.</summary>
    public sealed record FundsEntry(int Id, DateOnly Date, double Amount);

    /// <summary>The amount an account starts with from a year on. Year 0: from the beginning.</summary>
    public sealed record YearAmount(int Year, double Amount);

    /// <summary>An account's equity settings: what it starts each year with, and the money added or withdrawn, oldest first.</summary>
    public sealed record AccountEquitySettings(SampleSizeType Account, IReadOnlyList<YearAmount> Amounts, IReadOnlyList<FundsEntry> Funds)
    {
        /// <summary>The start amount used while nothing was entered - what was once hard-coded.</summary>
        public const double DefaultAmount = 2000;

        /// <summary>What the account starts the year with: the amount saved for it, or else for the last year before it.</summary>
        public double AmountOf(int year) => Amounts.Where(a => a.Year <= year).MaxBy(a => a.Year)?.Amount ?? DefaultAmount;

        public static AccountEquitySettings Default(SampleSizeType account) => new(account, [], []);
    }

    /// <summary>The open year, for closing it.</summary>
    /// <param name="TradeCount">Its trades, of every account. Without any it can't be closed.</param>
    /// <param name="LastDay">Its last day if it is closed today: yesterday, or the day of its latest trade, deposit or withdrawal when that is later.</param>
    /// <param name="Reopenable">The year closed last, while the open one has no trades yet; null otherwise.</param>
    public sealed record OpenYear(int Year, int TradeCount, DateOnly LastDay, int? Reopenable);

    /// <summary>Defaults for what hasn't been set.</summary>
    public static class SettingsDefaults
    {
        /// <summary>The account the app works with until another is chosen: the demo account.</summary>
        public const SampleSizeType Account = SampleSizeType.DemoTrading;

        /// <summary>The accounts to choose from: Demo and Real. Paper trading is no longer used.</summary>
        public static readonly IReadOnlyList<SampleSizeType> Accounts = [SampleSizeType.Trade, SampleSizeType.DemoTrading];
    }

    /// <summary>The settings page's data: the default account, the spread per instrument, and the equity settings per account.</summary>
    public interface ISettingsService
    {
        /// <summary>
        /// The account the app works with: the Dashboard, the History, the Data check and the Trades pages show
        /// its trades. <see cref="SettingsDefaults.Account"/> until one is chosen.
        /// </summary>
        Task<SampleSizeType> GetDefaultAccountAsync(CancellationToken cancellationToken = default);

        /// <summary>Chooses the default account (Demo or Real). The Data check is run again for it.</summary>
        Task SaveDefaultAccountAsync(SampleSizeType account, CancellationToken cancellationToken = default);

        /// <summary>The spread of every instrument, in points.</summary>
        Task<SpreadTable> GetSpreadsAsync(CancellationToken cancellationToken = default);

        /// <summary>Saves the spread of each instrument (0 = none). Trades are re-checked afterwards.</summary>
        Task SaveSpreadsAsync(IReadOnlyDictionary<ESymbol, double> spreads, CancellationToken cancellationToken = default);

        /// <summary>The equity settings of one account; the default when nothing was saved yet.</summary>
        Task<AccountEquitySettings> GetAccountAsync(SampleSizeType account, CancellationToken cancellationToken = default);

        /// <summary>Which year a day belongs to, and which one is open.</summary>
        Task<TradingYears> GetYearsAsync(CancellationToken cancellationToken = default);

        Task<OpenYear> GetOpenYearAsync(CancellationToken cancellationToken = default);

        /// <summary>Closes the open year, for every account: the next one opens, without trades. Nothing is deleted. Does nothing when the year isn't the open one (any more).</summary>
        Task CloseYearAsync(int year, CancellationToken cancellationToken = default);

        /// <summary>Takes the closing of the last closed year back, as long as the year after it has no trades.</summary>
        Task ReopenYearAsync(int year, CancellationToken cancellationToken = default);

        /// <summary>Saves what the account starts the year with, which must be the current one. The years before keep the amount they had.</summary>
        Task SaveStartAmountAsync(SampleSizeType account, int year, double amount, CancellationToken cancellationToken = default);

        /// <summary>Records money added to (more than 0) or withdrawn from (less than 0) the account on a day.</summary>
        Task AddFundsAsync(SampleSizeType account, DateOnly date, double amount, CancellationToken cancellationToken = default);

        /// <summary>Removes an entry that was wrong.</summary>
        Task DeleteFundsAsync(int id, CancellationToken cancellationToken = default);
    }
}
