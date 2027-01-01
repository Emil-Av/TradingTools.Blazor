using SharedEnums.Enums;

namespace TradingTools.Blazor.Services.Dashboard
{
    /// <summary>What the dashboard shows: one account, either both strategies or a single one, and every instrument or a single one.</summary>
    public static class DashboardSelection
    {
        /// <summary>
        /// The accounts to choose from, whether or not they have trades yet. Each is a separate account
        /// starting from the account amount set on the Settings page. Paper trading is no longer used.
        /// </summary>
        public static readonly IReadOnlyList<SampleSizeType> Accounts = Settings.SettingsDefaults.Accounts;

        /// <summary>Demo trading is the account currently traded (and the New trade dialog's default).</summary>
        public const SampleSizeType DefaultAccount = Settings.SettingsDefaults.Account;

        /// <summary>The strategies to choose from; null means SRS and Espresso together.</summary>
        public static readonly IReadOnlyList<Strategy?> Strategies = [null, Strategy.SRS, Strategy.Espresso];

        /// <summary>The account's trades, limited to <paramref name="strategy"/> and <paramref name="symbol"/> unless they're null. Keeps the (chronological) order.</summary>
        public static List<DashboardTrade> Select(IEnumerable<DashboardTrade> trades, SampleSizeType account, Strategy? strategy, string? symbol = null) =>
            [.. trades.Where(t => t.AccountType == account
                                  && (strategy is null || t.Strategy == strategy)
                                  && (symbol is null || t.Symbol == symbol))];

        /// <summary>The instruments to choose from: those traded on the account with the strategy (or with either one when it's null), by name.</summary>
        public static List<string> Symbols(IEnumerable<DashboardTrade> trades, SampleSizeType account, Strategy? strategy) =>
            [.. Select(trades, account, strategy).Select(t => t.Symbol).Distinct().Order(StringComparer.Ordinal)];

        /// <summary>The selected instrument, or null (every instrument) when it isn't among the offered ones.</summary>
        public static string? KeepIfOffered(string? symbol, IReadOnlyCollection<string> offered) =>
            symbol is not null && offered.Contains(symbol) ? symbol : null;

        /// <summary>"SRS &amp; Espresso", "SRS" or "Espresso".</summary>
        public static string StrategyLabel(Strategy? strategy) =>
            strategy is { } s ? Shared.MyEnumConverter.StrategyFromEnum(s) : "SRS & Espresso";
    }
}
