using DataAccess.Data;
using DataAccess.Repository;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Trades;
using Models.ViewModels;
using NSubstitute;
using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services;
using TradingTools.Blazor.Services.AddOns;
using TradingTools.Blazor.Services.Validation;
using Utilities.Trade;

namespace TradingTools.Blazor.Tests
{
    /// <summary>
    /// Every year is a blank one: its own sample sizes, numbered from #1, and its own view on the Trades page. Against an
    /// in-memory database; the current year is 2027.
    /// </summary>
    public class YearTests : IDisposable
    {
        private readonly FailingSave _saving = new();
        private readonly ApplicationDbContext _db;

        public YearTests() => _db = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase($"years-{Guid.NewGuid()}").AddInterceptors(_saving).Options);

        public void Dispose() => _db.Dispose();

        private TradesService Trades(TradingYears? years = null)
        {
            var unitOfWork = new UnitOfWork(_db);
            return new TradesService(unitOfWork, Substitute.For<IWebHostEnvironment>(), new DeleteTradeService(unitOfWork), Substitute.For<ITradeValidationMonitor>(),
                Substitute.For<ITradeAddOnStore>(), _db, TestSettings.WithDefaultAccount(SampleSizeType.DemoTrading, years ?? TradingYears.Calendar(2027)));
        }

        private void Add(int sampleSizeId, int count, DateOnly from, Strategy strategy = Strategy.SRS, SampleSizeType type = SampleSizeType.DemoTrading, TimeFrame timeFrame = TimeFrame.M15)
        {
            _db.SampleSizes.Add(new SampleSize { Id = sampleSizeId, Strategy = strategy, SampleSizeType = type, TimeFrame = timeFrame });
            for (int i = 0; i < count; i++)
            {
                BaseTrade trade = strategy == Strategy.Espresso ? new Espresso() : new SRS();
                trade.SampleSizeId = sampleSizeId;
                trade.Date = from.AddDays(i);
                trade.Journal = new Journal();
                _db.Add(trade);
            }
            _db.SaveChanges();
        }

        private static readonly DateOnly In2026 = new(2026, 12, 1);
        private static readonly DateOnly In2027 = new(2027, 1, 4);

        private async Task<int> LogAsync(DateOnly date)
        {
            var trade = new SRS { Date = date, Symbol = "DAX" };
            var vm = new NewTradeVM { SRSTrade = trade, SampleSizeViewData = new() };
            vm.SampleSizeViewData.Strategy = Strategy.SRS;
            vm.SampleSizeViewData.TimeFrame = TimeFrame.M15;
            vm.SampleSizeViewData.SampleSizeType = SampleSizeType.DemoTrading;
            await new NewTradeService(new UnitOfWork(_db), Substitute.For<IWebHostEnvironment>(), Substitute.For<ITradeValidationMonitor>(), _db).SaveTradeAsync(vm, []);
            return trade.SampleSizeId;
        }

        #region New trades

        [Fact]
        public async Task The_first_trade_of_a_year_starts_a_new_sample_size_even_when_the_last_one_is_not_full()
        {
            Add(1, 16, In2026);

            int first = await LogAsync(In2027);

            first.Should().NotBe(1);
            (await LogAsync(In2027.AddDays(1))).Should().Be(first, "the year's trades fill it up");
        }

        [Fact]
        public async Task A_trade_of_last_year_logged_late_goes_to_last_years_sample_size()
        {
            Add(1, 16, In2026);
            Add(2, 1, In2027);

            (await LogAsync(new DateOnly(2026, 12, 30))).Should().Be(1);
            (await LogAsync(In2027)).Should().Be(2);
        }

        [Fact]
        public async Task Within_a_year_a_sample_size_is_filled_up_to_20()
        {
            Add(1, 19, In2026);

            (await LogAsync(new DateOnly(2026, 12, 30))).Should().Be(1);
            (await LogAsync(new DateOnly(2026, 12, 31))).Should().NotBe(1);
        }

        #endregion

        #region A trade's date is corrected

        /// <summary>As on the Trades page: the trade comes from the page's own view and is changed there.</summary>
        private async Task<BaseTrade> RedateAsync(int sampleSizeId, int index, DateOnly date)
        {
            var service = Trades();
            var trade = (BaseTrade)(await service.LoadSampleSizeNumberAsync(sampleSizeId, null)).AllTradesInSampleSize[index];
            trade.Date = date;
            await service.UpdateTradeDataAsync(trade);
            return trade;
        }

        private List<int> SampleSizeIds => [.. _db.SampleSizes.AsNoTracking().Select(s => s.Id).OrderBy(id => id)];
        private int SavedCount(int sampleSizeId) => _db.BaseTrades.AsNoTracking().Count(t => t.SampleSizeId == sampleSizeId);

        [Fact]
        public async Task A_trade_moved_to_another_year_goes_to_that_years_last_sample_size()
        {
            Add(1, 5, In2026);
            Add(2, 3, In2027);

            (await RedateAsync(1, 4, In2027.AddDays(5))).SampleSizeId.Should().Be(2);
            (await RedateAsync(2, 0, new DateOnly(2026, 12, 20))).SampleSizeId.Should().Be(1);

            SavedCount(1).Should().Be(5);
            SavedCount(2).Should().Be(3);
            (await Trades().InitializeTradesViewModelAsync(2027)).SampleSizes.Select(s => s.Id).Should().Equal(2);
        }

        [Fact]
        public async Task A_trade_moved_to_a_year_without_room_gets_a_new_sample_size_with_a_review()
        {
            Add(1, 5, In2026);
            (await RedateAsync(1, 4, In2027)).SampleSizeId.Should().Be(SampleSizeIds[^1]).And.NotBe(1);

            Add(50, 20, In2027);
            int created = (await RedateAsync(1, 0, In2027)).SampleSizeId;
            created.Should().NotBe(1).And.NotBe(50, "it is full");
            _db.SampleSizes.AsNoTracking().Single(s => s.Id == created).ReviewId.Should().NotBeNull();
        }

        [Fact]
        public async Task A_sample_size_left_empty_is_deleted_and_one_alone_in_its_new_year_stays()
        {
            Add(1, 5, In2026);
            Add(2, 1, In2027);
            (await RedateAsync(2, 0, new DateOnly(2026, 12, 20))).SampleSizeId.Should().Be(1);
            SampleSizeIds.Should().Equal(1);

            Add(3, 1, In2027, Strategy.Espresso);
            (await RedateAsync(3, 0, new DateOnly(2026, 12, 20))).SampleSizeId.Should().Be(3);
            SampleSizeIds.Should().Equal(1, 3);
        }

        [Fact]
        public async Task A_new_date_in_the_same_year_moves_nothing()
        {
            Add(1, 20, new DateOnly(2026, 3, 1));
            Add(2, 3, In2026);

            (await RedateAsync(1, 0, new DateOnly(2026, 12, 30))).SampleSizeId.Should().Be(1);
        }

        [Fact]
        public async Task When_saving_the_move_fails_it_can_be_saved_again()
        {
            Add(1, 5, In2026);
            Add(2, 1, In2027, Strategy.Espresso);
            var service = Trades();

            var trade = (BaseTrade)(await service.LoadSampleSizeNumberAsync(1, null)).AllTradesInSampleSize[4];
            trade.Date = In2027;
            _saving.Fail = true;
            await FluentActions.Awaiting(() => service.UpdateTradeDataAsync(trade)).Should().ThrowAsync<DbUpdateException>();
            trade.SampleSizeId.Should().Be(1);

            _saving.Fail = false;
            await service.UpdateTradeDataAsync(trade);

            trade.SampleSizeId.Should().NotBe(1);
            SampleSizeIds.Should().HaveCount(3, "the failed attempt left nothing behind");
            SavedCount(trade.SampleSizeId).Should().Be(1);
        }

        #endregion

        #region Numbering and years

        [Fact]
        public void Sample_sizes_are_numbered_per_year()
        {
            SampleSize[] sampleSizes = [.. new[] { 1, 2, 3, 4, 5 }.Select(id => new SampleSize { Id = id, Strategy = Strategy.SRS })];
            // 2 reaches into 2027: it stays one of 2026. 4 has no trades.
            var years = new SampleSizeYears([(1, In2026), (2, In2026), (2, In2027), (3, In2027), (5, In2027)], TradingYears.Calendar(2027));

            SampleSizeNumbering.Number(sampleSizes, years).Should().Equal(
                new Dictionary<int, int> { [1] = 1, [2] = 2, [3] = 1, [4] = 2, [5] = 3 });
            years.IsIn(2, 2026).Should().BeTrue();
            years.IsIn(2, 2027).Should().BeTrue();
            years.IsIn(1, 2027).Should().BeFalse();
            years.IsIn(1, null).Should().BeTrue();
        }

        [Fact]
        public void The_current_year_is_always_offered_and_replaces_a_year_that_is_not()
        {
            YearSelection.Options([2025, 2026, 2026], 2027).Should().Equal(2027, 2026, 2025);
            YearSelection.KeepIfOffered(2025, [2027, 2026], 2027).Should().Be(2027);
            YearSelection.KeepIfOffered(2026, [2027, 2026], 2027).Should().Be(2026);
            YearSelection.KeepIfOffered(null, [2027], 2027).Should().BeNull("all years");
        }

        #endregion

        #region Closed years

        private static DateOnly D(int year, int month, int day) => new(year, month, day);

        [Fact]
        public void The_year_after_the_last_closed_one_is_open()
        {
            TradingYears.Calendar(2027).Current.Should().Be(2027);
            new TradingYears([(2025, D(2025, 12, 31))], 2027).Current.Should().Be(2026, "the calendar doesn't close a year");
            new TradingYears([(2026, D(2026, 12, 31)), (2025, D(2025, 12, 31))], 2027).Current.Should().Be(2027);
        }

        [Fact]
        public void An_open_year_goes_on_past_december()
        {
            var years = new TradingYears([(2025, D(2025, 12, 31))], 2027);

            years.YearOf(D(2027, 1, 4)).Should().Be(2026);
            years.YearOf(D(2025, 6, 1)).Should().Be(2025);
            years.YearOf(D(2024, 6, 1)).Should().Be(2024, "before the first closed year it's the calendar");
            years.Get(2026).Should().Be(new TradingYear(2026, D(2026, 1, 1), DateOnly.MaxValue));
        }

        [Fact]
        public void A_closed_year_ends_on_its_last_day_early_or_late()
        {
            var years = new TradingYears([(2025, D(2025, 12, 18)), (2026, D(2027, 1, 8))], 2027);

            years.YearOf(D(2025, 12, 18)).Should().Be(2025);
            years.YearOf(D(2025, 12, 19)).Should().Be(2026);
            years.YearOf(D(2027, 1, 8)).Should().Be(2026);
            years.YearOf(D(2027, 1, 9)).Should().Be(2027);
            years.Get(2026).Should().Be(new TradingYear(2026, D(2025, 12, 19), D(2027, 1, 8)));
        }

        [Fact]
        public async Task New_trades_fill_the_open_year_until_it_is_closed()
        {
            _db.YearClosings.Add(new YearClosing { Year = 2025, LastDay = D(2025, 12, 31) });
            Add(1, 16, In2026);
            (await LogAsync(D(2027, 1, 4))).Should().Be(1, "2026 is still open");

            _db.YearClosings.Add(new YearClosing { Year = 2026, LastDay = D(2027, 1, 4) });
            _db.SaveChanges();

            (await LogAsync(D(2027, 1, 5))).Should().NotBe(1);
            (await LogAsync(D(2027, 1, 4))).Should().Be(1, "logged late, it still belongs to 2026");
        }

        [Fact]
        public async Task The_trades_page_follows_the_closed_years()
        {
            Add(1, 16, In2026);
            Add(2, 3, In2027);

            var open = await Trades(new TradingYears([(2025, D(2025, 12, 31))], 2027)).InitializeTradesViewModelAsync(2026);
            open.Years.Should().Equal(2026);
            open.SampleSizes.Select(s => s.Id).Should().Equal(1, 2);

            var closed = await Trades(new TradingYears([(2026, D(2026, 12, 31))], 2027)).InitializeTradesViewModelAsync(2027);
            closed.Years.Should().Equal(2027, 2026);
            closed.SampleSizes.Select(s => s.Id).Should().Equal(2);
        }

        #endregion

        #region Trades page

        [Fact]
        public async Task A_new_year_is_blank_and_the_old_one_can_be_chosen()
        {
            Add(1, 20, new DateOnly(2026, 3, 1));
            Add(2, 16, In2026);
            var service = Trades();

            var vm = await service.InitializeTradesViewModelAsync(2027);

            vm.AllTradesInSampleSize.Should().BeEmpty();
            vm.SampleSizes.Should().BeEmpty();
            vm.Years.Should().Equal(2027, 2026);
            vm.CurrentSampleSize.Strategy.Should().Be(Strategy.SRS, "the selection is kept");

            vm = await service.LoadStrategyAsync(Strategy.SRS, SampleSizeType.DemoTrading, 2026);
            vm.CurrentSampleSize.Id.Should().Be(2);
            vm.SampleSizes.Select(s => s.Id).Should().Equal(1, 2);
        }

        [Fact]
        public async Task Only_the_sample_sizes_of_the_year_are_shown()
        {
            Add(1, 16, In2026);
            Add(2, 3, In2027);
            var service = Trades();

            var vm = await service.InitializeTradesViewModelAsync(2027);
            vm.SampleSizes.Select(s => s.Id).Should().Equal(2);
            vm.AllTradesInSampleSize.Should().HaveCount(3);

            vm = await service.InitializeTradesViewModelAsync(null);
            vm.SampleSizes.Select(s => s.Id).Should().Equal(1, 2);
            vm.Year.Should().BeNull();
        }

        [Fact]
        public async Task A_link_to_another_year_switches_to_it()
        {
            Add(1, 16, In2026);
            Add(2, 3, In2027);

            (await Trades().LoadSampleSizeNumberAsync(1, 2027)).Year.Should().Be(2026);
            (await Trades().LoadSampleSizeNumberAsync(2, 2027)).Year.Should().Be(2027);
            (await Trades().LoadSampleSizeNumberAsync(1, null)).Year.Should().BeNull();
        }

        [Fact]
        public async Task A_strategy_without_trades_in_the_year_is_shown_empty_not_replaced()
        {
            Add(1, 5, In2026, Strategy.Espresso, timeFrame: TimeFrame.M5);
            Add(2, 5, In2027);

            var vm = await Trades().LoadStrategyAsync(Strategy.Espresso, SampleSizeType.DemoTrading, 2027);

            vm.AllTradesInSampleSize.Should().BeEmpty();
            vm.CurrentSampleSize.Strategy.Should().Be(Strategy.Espresso);
            vm.AvailableStrategies.Should().Equal(Strategy.SRS, Strategy.Espresso);
            vm.AvailableTimeframes.Should().Equal(TimeFrame.M5);
        }

        [Fact]
        public async Task Another_account_shows_its_own_years_and_strategies()
        {
            Add(1, 5, In2026);
            Add(2, 5, In2026, Strategy.Espresso, timeFrame: TimeFrame.M5);
            Add(3, 5, new DateOnly(2025, 12, 1), type: SampleSizeType.PaperTrade);
            var service = Trades();

            var paper = await service.LoadTypeAsync(SampleSizeType.PaperTrade, Strategy.Espresso, null);
            paper.CurrentSampleSize.Id.Should().Be(3, "Espresso was never traded there");
            paper.AvailableStrategies.Should().Equal(Strategy.SRS);
            paper.Years.Should().Equal(2027, 2025);

            var demo = await service.LoadTypeAsync(SampleSizeType.DemoTrading, Strategy.SRS, 2025);
            demo.Year.Should().Be(2027, "the account has no 2025");

            var real = await service.LoadTypeAsync(SampleSizeType.Trade, Strategy.SRS, 2027);
            real.AllTradesInSampleSize.Should().BeEmpty();
            real.CurrentSampleSize.SampleSizeType.Should().Be(SampleSizeType.Trade);
        }

        #endregion
    }
}
