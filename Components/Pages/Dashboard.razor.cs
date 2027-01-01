using Microsoft.AspNetCore.Components;
using Shared;
using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services;
using TradingTools.Blazor.Services.Dashboard;
using TradingTools.Blazor.Services.Interfaces;
using TradingTools.Blazor.Services.Settings;

namespace TradingTools.Blazor.Components.Pages
{
    public partial class Dashboard
    {
        [Inject] private IDashboardService DashboardService { get; set; } = default!;
        [Inject] private ISettingsService SettingsService { get; set; } = default!;

        private bool _loading = true;
        private bool _accountLoading = true; // the account can't be changed meanwhile: the queries share one database context

        // Every SRS/Espresso trade, oldest first. The dashboard shows one account at a time (each is a
        // separate account starting from its account amount on the Settings page), with both strategies or one,
        // and every instrument or one - of one year, or of all of them.
        private List<DashboardTrade> _allTrades = [];
        private SampleSizeType _account = DashboardSelection.DefaultAccount;
        private Strategy? _strategy; // null = SRS and Espresso together
        private string? _symbol; // null = every instrument
        private List<string> _symbols = []; // to choose from: those traded with the selected account and strategy

        private TradingYears _tradingYears = TradingYears.Calendar(DateTime.Today.Year);
        private int? _year; // null = all years; the page opens on the current one
        private List<int> _years = [];

        private const string All = "All";

        /// <summary>Every trade of the selected account and year. The equity curve is the account's, so it doesn't follow the strategy and the instrument.</summary>
        private List<DashboardTrade> _accountTrades = [];
        private int _accountTradesWithoutResult;

        /// <summary>Those of the selected strategy and instrument: the key figures, the breakdowns (by symbol: of every instrument) and the grid.</summary>
        private List<DashboardTrade> _selectedTrades = [];

        private DashboardStats.Summary? _summary;
        private List<DashboardStats.Breakdown> _byStrategy = [];
        private List<DashboardStats.Breakdown> _bySymbol = [];

        // The equity curve: the whole year, or an optional date range of it. Only the curve (and the figures
        // printed with it) follows the range; the key figures above and the grid below always cover every trade of the year.
        private AccountEquitySettings _accountSettings = AccountEquitySettings.Default(DashboardSelection.DefaultAccount);
        private DateTime? _equityFrom;
        private DateTime? _equityTo;
        private EquityView _equityView = new([new DashboardStats.EquityPoint(null, AccountEquitySettings.DefaultAmount)], AccountEquitySettings.DefaultAmount, AccountEquitySettings.DefaultAmount, 0, 0, 0);

        protected override async Task OnInitializedAsync()
        {
            _allTrades = await DashboardService.GetTradesAsync();
            _tradingYears = await SettingsService.GetYearsAsync();
            _year = _tradingYears.Current;
            // The page opens on the default account (Settings); the switch in the heading still lets you look at the other one.
            await LoadAccountAsync(await SettingsService.GetDefaultAccountAsync());
            _loading = false;
            _accountLoading = false;
        }

        private async Task OnAccountChangedAsync(SampleSizeType account)
        {
            if (_accountLoading || account == _account) return;

            _accountLoading = true;
            try
            {
                await LoadAccountAsync(account);
            }
            finally
            {
                _accountLoading = false;
            }
        }

        /// <summary>Shows the account. Nothing on the page changes until its settings are loaded, so it never shows figures of two accounts.</summary>
        private async Task LoadAccountAsync(SampleSizeType account)
        {
            var settings = await SettingsService.GetAccountAsync(account);
            _account = account;
            _accountSettings = settings;
            Recalculate();
        }

        /// <summary>
        /// The account, year, strategy or instrument changed: the page is worked out again. Nothing is awaited here: the page would
        /// be drawn in between, with the old figures under the new selection.
        /// </summary>
        private void Recalculate()
        {
            var ofAccount = DashboardSelection.Select(_allTrades, _account, strategy: null);
            _years = YearSelection.Options(ofAccount.Select(t => t.Date).Concat(_accountSettings.Funds.Select(f => f.Date)).Select(_tradingYears.YearOf), _tradingYears.Current);
            int? year = YearSelection.KeepIfOffered(_year, _years, _tradingYears.Current);
            if (year != _year) ShowYear(year);

            _accountTrades = [.. ofAccount.Where(t => _year is null || _tradingYears.YearOf(t.Date) == _year)];
            _accountTradesWithoutResult = _accountTrades.Count(t => t.Euro is null);

            // An instrument that wasn't traded with this account and strategy in this year would leave the page empty: back to all of them.
            _symbols = DashboardSelection.Symbols(_accountTrades, _account, _strategy);
            _symbol = DashboardSelection.KeepIfOffered(_symbol, _symbols);

            _selectedTrades = DashboardSelection.Select(_accountTrades, _account, _strategy, _symbol);

            _summary = DashboardStats.Summarize(_selectedTrades);
            _byStrategy = DashboardStats.BreakdownBy(_selectedTrades, t => MyEnumConverter.StrategyFromEnum(t.Strategy));
            _bySymbol = DashboardStats.BreakdownBy(DashboardSelection.Select(_accountTrades, _account, _strategy), t => t.Symbol); // not limited to the selected instrument
            BuildEquity();
        }

        private void OnYearChanged(int? year)
        {
            ShowYear(year);
            Recalculate();
        }

        private void ShowYear(int? year)
        {
            _year = year;
            _equityFrom = null; // a range in another year would leave the curve empty
            _equityTo = null;
        }

        private void OnStrategyChanged(string value)
        {
            _strategy = value == All ? null : Enum.Parse<Strategy>(value);
            Recalculate();
        }

        private void OnSymbolChanged(string value)
        {
            _symbol = value == All ? null : value;
            Recalculate();
        }

        /// <summary>
        /// The average in points in front of "per winning/losing trade", e.g. "+110.2 pts ". Only with one strategy and one
        /// instrument selected: points of different instruments aren't worth the same, so an average over them means nothing.
        /// </summary>
        private string AveragePointsLabel(double? points) =>
            _strategy is not null && _symbol is not null && points is { } p ? $"{DashboardFormat.SignedPoints(p)} " : "";

        /// <summary>The account's curve (and its figures) for the chosen year and date range.</summary>
        private void BuildEquity() =>
            _equityView = EquityCurves.Build(_accountTrades, _accountSettings, ToDateOnly(_equityFrom), ToDateOnly(_equityTo), _year, _tradingYears);

        private static DateOnly? ToDateOnly(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

        private static string StreakLabel(DashboardStats.Streak streak) => streak.Outcome switch
        {
            EOutcome.Win => $"{streak.Length}W",
            EOutcome.Loss => $"{streak.Length}L",
            _ => "—"
        };

        /// <summary>Net result as a share of the starting balance, e.g. "+4.2%".</summary>
        private static string ReturnLabel(double netEuro, double startBalance)
        {
            double ratio = startBalance > 0 ? netEuro / startBalance : 0;
            return $"{(ratio >= 0 ? "+" : "−")}{DashboardFormat.Percent(Math.Abs(ratio))}";
        }
    }
}
