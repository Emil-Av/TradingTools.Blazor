using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services;
using TradingTools.Blazor.Services.Dashboard;
using TradingTools.Blazor.Services.Settings;
using static TradingTools.Blazor.Tests.TestTrades;

namespace TradingTools.Blazor.Tests.Spreads
{
    /// <summary>
    /// The equity curve of an account: its start amount per year, the trades, the money added and withdrawn, and the date range.
    /// </summary>
    public class EquityCurvesTests
    {
        /// <summary>A trade of the given euro result (volume 1) in 2026.</summary>
        private static DashboardTrade T(double euro, int month, int day) => On(euro, 2026, month, day);

        private static DashboardTrade On(double euro, int year, int month, int day) =>
            euro >= 0 ? Win(euro, 1, new DateOnly(year, month, day)) : Loss(euro, 1, new DateOnly(year, month, day));

        private static FundsEntry Funds(double amount, int month, int day, int year = 2026) => new(0, new DateOnly(year, month, day), amount);

        private static AccountEquitySettings Account(double amount, params FundsEntry[] funds) =>
            new(SampleSizeType.DemoTrading, [new YearAmount(0, amount)], funds);

        private static double[] Balances(EquityView view) => [.. view.Points.Select(p => p.Balance)];

        #region Trades only

        [Fact]
        public void The_curve_starts_at_the_start_amount_not_at_a_fixed_2000()
        {
            var view = EquityCurves.Build([T(100, 9, 1), T(-30, 9, 2)], Account(5000));

            Balances(view).Should().Equal(5000, 5100, 5070);
            view.StartBalance.Should().Be(5000);
            view.EndBalance.Should().Be(5070);
            view.NetEuro.Should().Be(70);
            view.TradeCount.Should().Be(2);
        }

        [Fact]
        public void No_trades_is_just_the_starting_point()
        {
            var view = EquityCurves.Build([], Account(2000));

            Balances(view).Should().Equal(2000);
            view.NetEuro.Should().Be(0);
            view.TradeCount.Should().Be(0);
        }

        [Fact]
        public void Trades_without_a_euro_result_are_not_on_the_curve()
        {
            var view = EquityCurves.Build([T(100, 9, 1), WithoutPoints(EOutcome.Win)], Account(2000));

            Balances(view).Should().Equal(2000, 2100);
            view.TradeCount.Should().Be(1);
        }

        #endregion

        #region Money added and withdrawn

        [Fact]
        public void Money_added_and_withdrawn_moves_the_curve_on_its_date()
        {
            var view = EquityCurves.Build([T(100, 9, 1), T(-20, 9, 10), T(50, 9, 20)], Account(2000, Funds(500, 9, 5), Funds(-300, 9, 15)));

            Balances(view).Should().Equal(2000, 2100, 2600, 2580, 2280, 2330);
            view.Points.Select(p => p.Funds).Should().Equal(null, null, 500, null, -300, null);
            view.Points[2].Date.Should().Be(new DateOnly(2026, 9, 5));
        }

        [Fact]
        public void Money_added_and_withdrawn_is_not_won_or_lost()
        {
            var view = EquityCurves.Build([T(100, 9, 1), T(-20, 9, 10)], Account(2000, Funds(500, 9, 5), Funds(-300, 9, 15), Funds(-50, 9, 16)));

            view.NetEuro.Should().Be(80);
            view.TradeCount.Should().Be(2);
            view.Added.Should().Be(500);
            view.Withdrawn.Should().Be(350);
            view.EndBalance.Should().Be(view.StartBalance + view.NetEuro + view.Added - view.Withdrawn);
        }

        [Fact]
        public void A_withdrawal_is_not_a_drawdown()
        {
            var view = EquityCurves.Build([T(500, 9, 1), T(-100, 9, 6)], Account(2000, Funds(-1500, 9, 5)));

            Balances(view).Should().Equal(2000, 2500, 1000, 900);
            view.MaxDrawdown.Should().Be(100, "only the -100 trade");
        }

        [Fact]
        public void Money_moved_during_a_drawdown_neither_deepens_nor_hides_it()
        {
            DashboardTrade[] trades = [T(-100, 9, 1), T(-100, 9, 10)];

            EquityCurves.Build(trades, Account(2000, Funds(5000, 9, 5))).MaxDrawdown.Should().Be(200);
            EquityCurves.Build(trades, Account(2000, Funds(-1000, 9, 5))).MaxDrawdown.Should().Be(200);
        }

        [Fact]
        public void On_one_day_money_is_added_before_the_trades_and_withdrawn_after_them()
        {
            DashboardTrade[] trades = [T(100, 9, 5), T(20, 9, 5), T(7, 9, 6)];

            Balances(EquityCurves.Build(trades, Account(2000, Funds(500, 9, 5)))).Should().Equal(2000, 2500, 2600, 2620, 2627);
            Balances(EquityCurves.Build(trades, Account(2000, Funds(-100, 9, 5)))).Should().Equal(2000, 2100, 2120, 2020, 2027);
            Balances(EquityCurves.Build(trades, Account(2000, Funds(-100, 9, 5), Funds(500, 9, 5)))).Should().Equal(2000, 2500, 2600, 2620, 2520, 2527);
        }

        [Fact]
        public void Money_added_while_nothing_was_traded_shows() =>
            Balances(EquityCurves.Build([], Account(2000, Funds(500, 9, 5)), year: 2026)).Should().Equal(2000, 2500);

        [Fact]
        public void Cents_add_up_exactly() =>
            EquityCurves.Build([T(0.1, 9, 1)], Account(2000, Funds(0.1, 9, 2), Funds(0.1, 9, 3))).EndBalance.Should().Be(2000.3);

        #endregion

        #region Years

        private static EquityView Year(int? year, AccountEquitySettings account, params DashboardTrade[] trades) =>
            EquityCurves.Build(trades, account, year: year);

        private static readonly DashboardTrade[] TwoYears = [On(500, 2026, 3, 1), On(-100, 2026, 12, 30), On(40, 2027, 1, 4)];

        [Fact]
        public void Every_year_starts_over_at_the_start_amount()
        {
            Balances(Year(2026, Account(2000), TwoYears)).Should().Equal(2000, 2500, 2400);
            Balances(Year(2027, Account(2000), TwoYears)).Should().Equal(2000, 2040);
            Year(2027, Account(2000), TwoYears).NetEuro.Should().Be(40);
        }

        [Fact]
        public void A_year_without_trades_is_blank()
        {
            var view = Year(2027, Account(2000), On(500, 2026, 3, 1));

            Balances(view).Should().Equal(2000);
            view.NetEuro.Should().Be(0);
            view.MaxDrawdown.Should().Be(0);
        }

        [Fact]
        public void Every_year_can_start_with_its_own_amount()
        {
            var account = Account(2000) with { Amounts = [new YearAmount(0, 2000), new YearAmount(2027, 3000)] };

            Balances(Year(2026, account, TwoYears)).Should().Equal(2000, 2500, 2400);
            Balances(Year(2027, account, TwoYears)).Should().Equal(3000, 3040);
            Balances(Year(2028, account, TwoYears)).Should().Equal([3000], "a year goes on with the last amount until it gets its own");
        }

        [Fact]
        public void All_years_follow_each_other_and_each_starts_over()
        {
            var view = Year(null, Account(2000), TwoYears);

            Balances(view).Should().Equal(2000, 2500, 2400, 2000, 2040);
            view.Points.Single(p => p.StartOfYear == 2027).Date.Should().Be(new DateOnly(2027, 1, 1));
            view.NetEuro.Should().Be(440);
            view.MaxDrawdown.Should().Be(100, "starting over is not a loss");
        }

        [Fact]
        public void All_years_end_with_the_last_trade_while_the_new_year_has_none() =>
            Balances(Year(null, Account(2000), On(500, 2026, 3, 1))).Should().Equal(2000, 2500);

        [Fact]
        public void A_year_lasts_until_it_was_closed()
        {
            // 2026 was closed on 20 December: what comes after is already 2027.
            var years = new TradingYears([(2026, new DateOnly(2026, 12, 20))], 2026);
            var account = Account(2000, Funds(700, 12, 24));

            Balances(EquityCurves.Build(TwoYears, account, year: 2026, tradingYears: years)).Should().Equal(2000, 2500);
            Balances(EquityCurves.Build(TwoYears, account, year: 2027, tradingYears: years)).Should().Equal(2000, 2700, 2600, 2640);

            var all = EquityCurves.Build(TwoYears, account, tradingYears: years);
            all.Points.Single(p => p.StartOfYear == 2027).Date.Should().Be(new DateOnly(2026, 12, 21));
        }

        [Fact]
        public void Money_added_counts_only_for_the_year_it_was_added_in()
        {
            var account = Account(2000, Funds(700, 12, 31, year: 2026));

            Balances(Year(2026, account, TwoYears)).Should().Equal(2000, 2500, 2400, 3100);
            Balances(Year(2027, account, TwoYears)).Should().Equal(2000, 2040);
            Year(2027, account, TwoYears).Added.Should().Be(0);
        }

        #endregion

        #region Date range

        private static readonly DashboardTrade[] Trades = [T(100, 9, 1), T(-20, 9, 10), T(50, 9, 20), T(10, 9, 28)];

        [Fact]
        public void The_range_keeps_the_real_balance_levels()
        {
            // From 15 Sep: the account had 2080 just before, so the curve starts there rather than at 2000.
            var view = EquityCurves.Build(Trades, Account(2000), from: new DateOnly(2026, 9, 15));

            Balances(view).Should().Equal(2080, 2130, 2140);
            view.StartBalance.Should().Be(2080);
            view.NetEuro.Should().Be(60, "only the trades inside the range");
            view.TradeCount.Should().Be(2);
        }

        [Fact]
        public void The_end_of_the_range_cuts_off_later_trades()
        {
            var view = EquityCurves.Build(Trades, Account(2000), to: new DateOnly(2026, 9, 10));

            Balances(view).Should().Equal(2000, 2100, 2080);
            view.NetEuro.Should().Be(80);
        }

        [Fact]
        public void Both_ends_of_the_range_include_their_own_day()
        {
            var view = EquityCurves.Build(Trades, Account(2000), from: new DateOnly(2026, 9, 10), to: new DateOnly(2026, 9, 20));

            Balances(view).Should().Equal(2100, 2080, 2130);
            view.TradeCount.Should().Be(2);
        }

        [Fact]
        public void A_range_without_trades_is_just_the_balance_it_starts_at()
        {
            var view = EquityCurves.Build(Trades, Account(2000), from: new DateOnly(2026, 9, 21), to: new DateOnly(2026, 9, 27));

            Balances(view).Should().Equal(2130);
            view.NetEuro.Should().Be(0);
            view.TradeCount.Should().Be(0);
        }

        [Fact]
        public void A_range_before_the_first_trade_starts_at_the_start_amount()
        {
            var view = EquityCurves.Build(Trades, Account(2000), to: new DateOnly(2026, 8, 1));

            Balances(view).Should().Equal(2000);
        }

        [Fact]
        public void The_range_counts_only_the_money_moved_inside_it()
        {
            var account = Account(2000, Funds(500, 9, 5), Funds(-300, 9, 15));

            var view = EquityCurves.Build(Trades, account, from: new DateOnly(2026, 9, 12), to: new DateOnly(2026, 9, 25));

            // Just before the range: 2000 + 100 + 500 - 20.
            Balances(view).Should().Equal(2580, 2280, 2330);
            view.Added.Should().Be(0);
            view.Withdrawn.Should().Be(300);
            view.NetEuro.Should().Be(50);
        }

        [Fact]
        public void The_range_can_span_two_years()
        {
            var view = EquityCurves.Build(TwoYears, Account(2000), from: new DateOnly(2026, 12, 1));

            Balances(view).Should().Equal(2500, 2400, 2000, 2040);
            view.MaxDrawdown.Should().Be(100);
        }

        [Fact]
        public void The_drawdown_is_measured_inside_the_range()
        {
            var trades = new[] { T(500, 9, 1), T(-300, 9, 10), T(100, 9, 20) };

            var whole = EquityCurves.Build(trades, Account(2000));
            var later = EquityCurves.Build(trades, Account(2000), from: new DateOnly(2026, 9, 15));

            whole.MaxDrawdown.Should().Be(300);
            later.MaxDrawdown.Should().Be(0, "inside the range the balance only rises");
        }

        #endregion

        #region Statistics helpers

        [Fact]
        public void A_range_that_begins_with_a_new_year_starts_at_its_start_amount()
        {
            var view = EquityCurves.Build([T(400, 9, 1), On(50, 2027, 1, 5)], Account(1000), from: new DateOnly(2027, 1, 1));

            Balances(view).Should().Equal(1000, 1050);
            view.StartBalance.Should().Be(1000, "not 1400, where 2026 ended");

            Balances(EquityCurves.Build([T(400, 9, 1), T(10, 9, 5), On(50, 2027, 1, 5)], Account(1000), from: new DateOnly(2026, 9, 3)))
                .Should().Equal(1400, 1410, 1000, 1050);
        }

        [Fact]
        public void The_max_drawdown_starts_its_peak_over_in_a_new_year()
        {
            DashboardStats.MaxDrawdown([new(null, 2000), new(null, 3000), new(null, 1000, StartOfYear: 2027), new(null, 900)]).Should().Be(100);
            DashboardStats.MaxDrawdown([new(null, 2000), new(null, 3000), new(null, 1000), new(null, 900)]).Should().Be(2100, "within a year it is a loss");
        }

        #endregion
    }
}
