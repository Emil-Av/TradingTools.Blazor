using Models;
using Models.Trades;
using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services;
using TradingTools.Blazor.Services.Dashboard;
using TradingTools.Blazor.Services.Settings;

namespace TradingTools.Blazor.Tests
{
    /// <summary>The rankings of the Trades page: best and worst trades in euro, best potential in points missed after the exit.</summary>
    public class TradeRankingTests
    {
        private static SRS T(int id, EOutcome outcome, double entry, double exit, double? max = null, double? volume = 1, string symbol = "DAX",
            EDirection direction = EDirection.Long, params TradeAddOn[] addOns) => new()
        {
            Id = id, Date = new DateOnly(2026, 3, id), Symbol = symbol, Outcome = outcome, Direction = direction,
            EntryPrice = entry, ExitPrice = exit, MaxPrice = max, PnL = Math.Abs(exit - entry), Amount = volume, AddOns = [.. addOns]
        };

        private static IEnumerable<int> Ids(TradeFilter filter, SpreadTable spreads, params SRS[] trades) => filter.Apply(trades, spreads).Select(t => t.Id);
        private static IEnumerable<int> Ids(TradeRanking ranking, params SRS[] trades) => Ids(new TradeFilter(Ranking: ranking), SpreadTable.None, trades);

        [Fact]
        public void A_ranking_alone_is_a_filter()
        {
            new TradeFilter(Ranking: TradeRanking.Best).IsSet.Should().BeTrue();
        }

        [Fact]
        public void Best_trades_are_the_wins_by_euro_not_by_points()
        {
            Ids(TradeRanking.Best,
                T(1, EOutcome.Win, 100, 150),
                T(2, EOutcome.Win, 100, 120, volume: 3, symbol: "US500"), // 20 points, 60 euro
                T(3, EOutcome.Loss, 100, 10),
                T(4, EOutcome.Win, 100, 190),
                T(5, EOutcome.Breakeven, 100, 100)).Should().Equal(4, 2, 1);
        }

        [Fact]
        public void Worst_trades_are_the_losses_the_biggest_first()
        {
            Ids(TradeRanking.Worst,
                T(1, EOutcome.Loss, 100, 50),
                T(2, EOutcome.Loss, 100, 80, volume: 3),
                T(3, EOutcome.Win, 100, 500),
                T(4, EOutcome.Loss, 100, 10)).Should().Equal(4, 2, 1);
        }

        [Fact]
        public void Add_ons_and_the_spread_count()
        {
            var withAddOn = T(1, EOutcome.Win, 100, 110, addOns: new TradeAddOn { EntryPrice = 100, ExitPrice = 140, Volume = 1, PnL = 40 }); // 50
            var spreads = new SpreadTable([new("US500", 5)]);

            Ids(new TradeFilter(Ranking: TradeRanking.Best), spreads,
                withAddOn,
                T(2, EOutcome.Win, 100, 145),                               // 45
                T(3, EOutcome.Win, 100, 120, volume: 3, symbol: "US500"))   // 60 before the spread, (20 - 5) * 3 = 45 after it
                .Should().Equal(1, 2, 3);
        }

        [Fact]
        public void A_result_that_is_not_known_comes_last()
        {
            Ids(TradeRanking.Best, T(1, EOutcome.Win, 100, 900, volume: null), T(2, EOutcome.Win, 100, 101)).Should().Equal(2, 1);
            Ids(TradeRanking.Worst, T(1, EOutcome.Loss, 900, 100, volume: null), T(2, EOutcome.Loss, 101, 100)).Should().Equal(2, 1);
        }

        [Fact]
        public void Best_potential_are_the_winners_by_points_from_exit_to_max_price()
        {
            Ids(TradeRanking.BestPotential,
                T(1, EOutcome.Win, 100, 150, max: 160),
                T(2, EOutcome.Win, 100, 110, max: 300),
                T(3, EOutcome.Win, 300, 250, max: 150, direction: EDirection.Short),
                T(4, EOutcome.Loss, 100, 50, max: 900),
                T(5, EOutcome.Breakeven, 100, 100, max: 900),
                T(6, EOutcome.Win, 100, 120, max: 125, volume: 100)).Should().Equal(2, 3, 1, 6);
        }

        [Fact]
        public void A_winner_that_missed_nothing_or_has_no_max_price_has_no_potential()
        {
            TradeRankings.MissedPoints(T(1, EOutcome.Win, 100, 150, max: 150)).Should().BeNull();
            TradeRankings.MissedPoints(T(1, EOutcome.Win, 100, 150, max: 140)).Should().BeNull();
            TradeRankings.MissedPoints(T(1, EOutcome.Win, 100, 150)).Should().BeNull();
            TradeRankings.MissedPoints(T(1, EOutcome.Win, 7505, 7489, max: 7842, direction: EDirection.Short)).Should().BeNull("the max price is on the wrong side");
        }

        [Fact]
        public void The_prices_of_a_win_count_when_its_direction_was_logged_wrong()
        {
            TradeRankings.MissedPoints(T(1, EOutcome.Win, 24893, 24803, max: 24792, direction: EDirection.Long)).Should().Be(11);
        }

        [Fact]
        public void With_add_ons_the_direction_counts_as_the_main_position_may_have_lost()
        {
            var addOn = new TradeAddOn { EntryPrice = 50, ExitPrice = 90, Volume = 1, PnL = 40 };

            TradeRankings.MissedPoints(T(1, EOutcome.Win, 100, 90, max: 130, addOns: addOn)).Should().Be(40);
            TradeRankings.MissedPoints(T(1, EOutcome.Win, 100, 100, max: 130, addOns: addOn)).Should().Be(30);
        }

        [Theory]
        [InlineData(TradeRanking.Best)]
        [InlineData(TradeRanking.Worst)]
        [InlineData(TradeRanking.BestPotential)]
        public async Task The_dashboard_and_the_history_rank_the_trades_like_the_trades_page(TradeRanking ranking)
        {
            var sampleSize = new SampleSize { Id = 1, Strategy = Strategy.SRS, TimeFrame = TimeFrame.M15, SampleSizeType = SampleSizeType.DemoTrading };
            SRS[] trades =
            [
                T(1, EOutcome.Win, 100, 150, max: 170),
                T(2, EOutcome.Win, 100, 120, max: 220, volume: 3, symbol: "US500"),
                T(3, EOutcome.Win, 100, 110, max: 400, addOns: new TradeAddOn { EntryPrice = 100, ExitPrice = 180, Volume = 2, PnL = 80 }),
                T(4, EOutcome.Win, 300, 250, max: 260, direction: EDirection.Short),
                T(5, EOutcome.Loss, 100, 60, max: 105),
                T(6, EOutcome.Loss, 100, 80, max: 101, volume: 3, symbol: "US500"),
                T(7, EOutcome.Loss, 100, 30, max: 110, volume: null),
                T(8, EOutcome.Win, 24893, 24803, max: 24792),
                T(9, EOutcome.Breakeven, 100, 100, max: 500)
            ];
            foreach (var trade in trades) (trade.SampleSize, trade.SampleSizeId, trade.Status) = (sampleSize, 1, EStatus.Closed);

            var dashboard = await new DashboardService(TestUnitOfWork.Create([sampleSize], trades), TestSettings.NoSpreads()).GetTradesAsync();

            var ids = TradeRankings.Rank(ranking, dashboard, t => t.RankingFigures).Select(t => t.Id).ToList();
            ids.Should().Equal(Ids(ranking, trades));
            ids.Should().Equal(ranking switch
            {
                TradeRanking.Best => [3, 8, 2, 1, 4], // 170, 90, 60, 50, 50 euro
                TradeRanking.Worst => [6, 5, 7],      // 60, 40 euro, not known
                _ => new[] { 3, 2, 1, 8 }             // 290, 100, 20, 11 points
            });
        }

        [Fact]
        public void The_other_parts_of_the_filter_still_apply()
        {
            SRS[] trades = [T(1, EOutcome.Win, 100, 110), T(2, EOutcome.Win, 100, 190, symbol: "US500"), T(3, EOutcome.Win, 100, 150), T(9, EOutcome.Win, 100, 199)];

            Ids(new TradeFilter(To: new DateOnly(2026, 3, 5), Symbol: ESymbol.DAX, Ranking: TradeRanking.Best), SpreadTable.None, trades).Should().Equal(3, 1);
            new TradeFilter(Ranking: TradeRanking.Best, Year: TradingYears.Calendar(2027).Get(2027)).Apply(trades, SpreadTable.None).Should().BeEmpty();
        }

        [Fact]
        public void Equal_trades_are_oldest_first()
        {
            Ids(TradeRanking.Best, T(3, EOutcome.Win, 100, 110), T(1, EOutcome.Win, 100, 110), T(2, EOutcome.Win, 100, 110)).Should().Equal(1, 2, 3);
        }

        [Theory]
        [InlineData(TradeRanking.Best, "Best trades · DAX · all dates")]
        [InlineData(TradeRanking.Worst, "Worst trades · DAX · all dates")]
        [InlineData(TradeRanking.BestPotential, "Best potential · DAX · all dates")]
        public void A_ranking_reads_as_what_it_shows(TradeRanking ranking, string expected)
        {
            new TradeFilter(Symbol: ESymbol.DAX, Ranking: ranking).Describe().Should().Be(expected);
        }
    }
}
