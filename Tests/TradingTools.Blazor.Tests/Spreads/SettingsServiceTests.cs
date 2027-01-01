using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services.Settings;
using TradingTools.Blazor.Services.Validation;

namespace TradingTools.Blazor.Tests.Spreads
{
    /// <summary>The settings service against an in-memory database: spreads, start amounts, and money added and withdrawn.</summary>
    public class SettingsServiceTests : IDisposable
    {
        private static readonly DateTimeOffset Now = new(2026, 10, 4, 12, 0, 0, TimeSpan.Zero);

        private readonly ApplicationDbContext _db;
        private readonly ITradeValidationMonitor _monitor = Substitute.For<ITradeValidationMonitor>();
        private readonly FakeTimeProvider _time = new(Now);
        private readonly SettingsService _service;

        public SettingsServiceTests()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase($"settings-{Guid.NewGuid()}")
                .Options;
            _db = new ApplicationDbContext(options);
            _service = new SettingsService(_db, _monitor, _time);
        }

        public void Dispose() => _db.Dispose();

        #region Default account

        [Fact]
        public async Task Until_one_is_chosen_the_default_account_is_demo()
        {
            (await _service.GetDefaultAccountAsync()).Should().Be(SampleSizeType.DemoTrading);
        }

        [Theory]
        [InlineData(SampleSizeType.Trade)]
        [InlineData(SampleSizeType.DemoTrading)]
        public async Task The_chosen_default_account_is_read_back(SampleSizeType account)
        {
            await _service.SaveDefaultAccountAsync(account);

            (await _service.GetDefaultAccountAsync()).Should().Be(account);
        }

        [Fact]
        public async Task Switching_back_and_forth_keeps_a_single_preference()
        {
            await _service.SaveDefaultAccountAsync(SampleSizeType.Trade);
            await _service.SaveDefaultAccountAsync(SampleSizeType.DemoTrading);
            await _service.SaveDefaultAccountAsync(SampleSizeType.Trade);

            (await _db.AppPreferences.CountAsync()).Should().Be(1);
            (await _service.GetDefaultAccountAsync()).Should().Be(SampleSizeType.Trade);
        }

        [Theory]
        [InlineData(SampleSizeType.Research)]
        [InlineData(SampleSizeType.PaperTrade)]
        [InlineData((SampleSizeType)99)]
        public async Task Only_demo_trading_or_trade_can_be_the_default(SampleSizeType account)
        {
            await _service.SaveDefaultAccountAsync(SampleSizeType.Trade);

            await FluentActions.Awaiting(() => _service.SaveDefaultAccountAsync(account)).Should().ThrowAsync<ArgumentOutOfRangeException>();

            (await _service.GetDefaultAccountAsync()).Should().Be(SampleSizeType.Trade, "a wrong value changes nothing");
        }

        [Fact]
        public async Task Changing_the_default_account_has_the_data_check_run_again()
        {
            await _service.SaveDefaultAccountAsync(SampleSizeType.Trade);

            _monitor.Received(1).RequestValidation();
        }

        #endregion

        #region Spreads

        [Fact]
        public async Task Nothing_saved_means_no_spread()
        {
            (await _service.GetSpreadsAsync()).For("DAX").Should().Be(0);
        }

        [Fact]
        public async Task Saved_spreads_are_read_back_per_instrument()
        {
            await _service.SaveSpreadsAsync(new Dictionary<ESymbol, double> { [ESymbol.DAX] = 1.2, [ESymbol.US500] = 0.5, [ESymbol.NASDAQ] = 0 });

            var spreads = await _service.GetSpreadsAsync();
            spreads.For("DAX").Should().Be(1.2);
            spreads.For("US500").Should().Be(0.5);
            spreads.For("NASDAQ").Should().Be(0);
        }

        [Fact]
        public async Task Saving_again_updates_the_same_rows()
        {
            await _service.SaveSpreadsAsync(new Dictionary<ESymbol, double> { [ESymbol.DAX] = 1.2 });
            await _service.SaveSpreadsAsync(new Dictionary<ESymbol, double> { [ESymbol.DAX] = 2.5 });

            (await _service.GetSpreadsAsync()).For("DAX").Should().Be(2.5);
            (await _db.InstrumentSpreads.CountAsync()).Should().Be(1, "one row per instrument");
        }

        [Theory]
        [InlineData(-0.1)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        public async Task A_spread_must_be_zero_or_more(double spread)
        {
            var save = () => _service.SaveSpreadsAsync(new Dictionary<ESymbol, double> { [ESymbol.DAX] = spread });

            await save.Should().ThrowAsync<ArgumentOutOfRangeException>();
            (await _db.InstrumentSpreads.CountAsync()).Should().Be(0, "nothing is saved when one value is wrong");
        }

        [Fact]
        public async Task Saving_spreads_has_the_trades_checked_again()
        {
            await _service.SaveSpreadsAsync(new Dictionary<ESymbol, double> { [ESymbol.DAX] = 1 });

            _monitor.Received(1).RequestValidation();
        }

        #endregion

        #region Start amounts

        private Task<AccountEquitySettings> Demo() => _service.GetAccountAsync(SampleSizeType.DemoTrading);

        [Fact]
        public async Task An_account_without_a_saved_amount_starts_every_year_with_the_old_2000()
        {
            var account = await Demo();

            account.AmountOf(2026).Should().Be(2000);
            account.Funds.Should().BeEmpty();
        }

        [Fact]
        public async Task The_start_amount_is_saved_per_account()
        {
            await _service.SaveStartAmountAsync(SampleSizeType.DemoTrading, 2026, 5000);
            await _service.SaveStartAmountAsync(SampleSizeType.Trade, 2026, 800);
            await _service.SaveStartAmountAsync(SampleSizeType.DemoTrading, 2026, 5500);

            (await Demo()).AmountOf(2026).Should().Be(5500);
            (await _service.GetAccountAsync(SampleSizeType.Trade)).AmountOf(2026).Should().Be(800);
            (await _db.AccountSettings.CountAsync()).Should().Be(2);
        }

        [Fact]
        public async Task The_start_amount_counts_for_the_current_year_and_the_years_before_keep_theirs()
        {
            // An amount from before amounts were kept per year.
            _db.AccountSettings.Add(new Models.AccountSetting { AccountType = SampleSizeType.DemoTrading, AccountAmount = 2200 });
            await _db.SaveChangesAsync();

            _time.SetUtcNow(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
            await _service.SaveStartAmountAsync(SampleSizeType.DemoTrading, 2027, 3000);
            await _service.SaveStartAmountAsync(SampleSizeType.DemoTrading, 2027, 3500);

            var account = await Demo();
            account.AmountOf(2026).Should().Be(2200);
            account.AmountOf(2027).Should().Be(3500);
            account.AmountOf(2028).Should().Be(3500, "until it gets its own");
        }

        [Fact]
        public async Task Saving_the_same_amount_again_changes_nothing()
        {
            await _service.SaveStartAmountAsync(SampleSizeType.DemoTrading, 2026, 2000);

            (await _db.AccountSettings.CountAsync()).Should().Be(0);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-100)]
        [InlineData(double.NaN)]
        public async Task A_start_amount_must_be_more_than_zero(double amount)
        {
            (await FluentActions.Awaiting(() => _service.SaveStartAmountAsync(SampleSizeType.DemoTrading, 2026, amount))
                .Should().ThrowAsync<ArgumentOutOfRangeException>()).Which.ParamName.Should().Be("amount");
        }

        #endregion

        #region Money added and withdrawn

        [Fact]
        public async Task Added_and_withdrawn_money_is_listed_by_date_for_its_own_account()
        {
            await _service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2026, 9, 20), -300);
            await _service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2026, 9, 1), 500.5);
            await _service.AddFundsAsync(SampleSizeType.Trade, new DateOnly(2026, 9, 2), 100);

            (await Demo()).Funds.Select(f => (f.Date.Day, f.Amount)).Should().Equal((1, 500.5), (20, -300));
            (await _service.GetAccountAsync(SampleSizeType.Trade)).Funds.Should().ContainSingle();
        }

        [Fact]
        public async Task A_wrong_entry_can_be_deleted_also_twice()
        {
            await _service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2026, 9, 1), 500);
            await _service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2026, 9, 2), 70);
            int id = (await Demo()).Funds[0].Id;

            await _service.DeleteFundsAsync(id);
            await _service.DeleteFundsAsync(id); // in another tab

            (await Demo()).Funds.Should().ContainSingle().Which.Amount.Should().Be(70);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        public async Task An_entry_needs_an_amount(double amount)
        {
            (await FluentActions.Awaiting(() => _service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2026, 9, 1), amount))
                .Should().ThrowAsync<ArgumentOutOfRangeException>()).Which.ParamName.Should().Be("amount");
        }

        [Fact]
        public async Task An_entry_can_be_of_today_but_not_of_tomorrow()
        {
            await _service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2026, 10, 4), 100);

            (await FluentActions.Awaiting(() => _service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2026, 10, 5), 100))
                .Should().ThrowAsync<ArgumentOutOfRangeException>()).Which.ParamName.Should().Be("date");
            (await Demo()).Funds.Should().ContainSingle();
        }

        #endregion

        #region Closing a year

        private async Task TradeOn(DateOnly date, SampleSizeType account = SampleSizeType.DemoTrading)
        {
            _db.Add(new Models.Trades.SRS { Date = date, SampleSize = new Models.SampleSize { Strategy = Strategy.SRS, SampleSizeType = account } });
            await _db.SaveChangesAsync();
            _db.ChangeTracker.Clear();
        }

        [Fact]
        public async Task Closing_the_year_opens_the_next_one_blank_with_its_own_start_amount()
        {
            await TradeOn(new DateOnly(2026, 9, 1));
            (await _service.GetOpenYearAsync()).Should().Be(new OpenYear(2026, 1, new DateOnly(2026, 10, 3), null));

            await _service.CloseYearAsync(2026);
            await _service.SaveStartAmountAsync(SampleSizeType.DemoTrading, 2027, 3000);

            (await _service.GetOpenYearAsync()).Should().Be(new OpenYear(2027, 0, new DateOnly(2026, 10, 3), Reopenable: 2026));
            (await Demo()).AmountOf(2026).Should().Be(2000);
            (await Demo()).AmountOf(2027).Should().Be(3000);
            _monitor.Received().RequestValidation();
        }

        [Fact]
        public async Task A_year_includes_the_trades_of_the_day_it_is_closed_on()
        {
            await TradeOn(new DateOnly(2026, 10, 4));

            await _service.CloseYearAsync(2026);

            (await _service.GetYearsAsync()).YearOf(new DateOnly(2026, 10, 4)).Should().Be(2026);
            (await _service.GetYearsAsync()).YearOf(new DateOnly(2026, 10, 5)).Should().Be(2027);
        }

        [Fact]
        public async Task A_year_stays_open_until_it_is_closed()
        {
            _db.YearClosings.Add(new Models.YearClosing { Year = 2025, LastDay = new DateOnly(2025, 12, 31) });
            await TradeOn(new DateOnly(2026, 9, 1));
            _time.SetUtcNow(new DateTimeOffset(2027, 1, 9, 12, 0, 0, TimeSpan.Zero));
            await TradeOn(new DateOnly(2027, 1, 4), SampleSizeType.Trade);

            (await _service.GetOpenYearAsync()).Should().Be(new OpenYear(2026, 2, new DateOnly(2027, 1, 8), null));
        }

        [Fact]
        public async Task A_year_without_trades_cannot_be_closed_and_closing_twice_closes_one()
        {
            await TradeOn(new DateOnly(2026, 9, 1), SampleSizeType.Research);
            await FluentActions.Awaiting(() => _service.CloseYearAsync(2026)).Should().ThrowAsync<InvalidOperationException>("research isn't traded");

            await TradeOn(new DateOnly(2026, 9, 1));
            await _service.CloseYearAsync(2026);
            await _service.CloseYearAsync(2026); // in another tab

            (await _service.GetYearsAsync()).Current.Should().Be(2027);
        }

        [Fact]
        public async Task The_start_amount_is_not_saved_for_a_year_that_was_closed_in_another_tab()
        {
            await TradeOn(new DateOnly(2026, 9, 1));
            await _service.CloseYearAsync(2026);

            await FluentActions.Awaiting(() => _service.SaveStartAmountAsync(SampleSizeType.DemoTrading, 2026, 5000)).Should().ThrowAsync<InvalidOperationException>();
            (await Demo()).AmountOf(2027).Should().Be(2000);
        }

        [Fact]
        public async Task A_year_includes_the_money_moved_on_the_day_it_is_closed_but_not_that_of_january()
        {
            await TradeOn(new DateOnly(2026, 9, 1));
            _time.SetUtcNow(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
            await _service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2026, 12, 31), -500);
            (await _service.GetOpenYearAsync()).LastDay.Should().Be(new DateOnly(2026, 12, 31));

            _time.SetUtcNow(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
            await _service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2027, 1, 2), 1000);
            _db.YearClosings.Add(new Models.YearClosing { Year = 2025, LastDay = new DateOnly(2025, 12, 31) });
            _db.SaveChanges();
            (await _service.GetOpenYearAsync()).LastDay.Should().Be(new DateOnly(2027, 1, 1));
        }

        [Fact]
        public async Task A_trade_dated_in_the_future_must_be_corrected_before_closing()
        {
            await TradeOn(new DateOnly(2026, 11, 5));

            (await FluentActions.Awaiting(() => _service.CloseYearAsync(2026)).Should().ThrowAsync<InvalidOperationException>()).WithMessage("*05 Nov 2026*");
            (await _service.GetYearsAsync()).LastClosed.Should().BeNull();
        }

        [Fact]
        public async Task A_withdrawal_that_could_not_be_saved_is_not_saved_later()
        {
            var failing = new FailingSave();
            using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase($"settings-{Guid.NewGuid()}").AddInterceptors(failing).Options);
            var service = new SettingsService(db, _monitor, _time);

            failing.Fail = true;
            await FluentActions.Awaiting(() => service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2026, 9, 1), -500)).Should().ThrowAsync<DbUpdateException>();
            failing.Fail = false;
            await service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2026, 9, 1), -500);

            (await service.GetAccountAsync(SampleSizeType.DemoTrading)).Funds.Should().ContainSingle();
        }

        [Fact]
        public async Task A_closed_year_can_be_reopened_until_the_next_one_has_trades()
        {
            await TradeOn(new DateOnly(2026, 9, 1));
            await _service.CloseYearAsync(2026);
            await _service.ReopenYearAsync(2026);
            (await _service.GetOpenYearAsync()).Year.Should().Be(2026);

            await _service.CloseYearAsync(2026);
            await TradeOn(new DateOnly(2026, 10, 4));

            (await _service.GetOpenYearAsync()).Reopenable.Should().BeNull();
            await FluentActions.Awaiting(() => _service.ReopenYearAsync(2026)).Should().ThrowAsync<InvalidOperationException>();
        }

        #endregion

        [Fact]
        public async Task The_service_does_not_keep_what_it_saved_tracked()
        {
            await _service.SaveDefaultAccountAsync(SampleSizeType.Trade);
            await _service.SaveStartAmountAsync(SampleSizeType.DemoTrading, 2026, 3000);
            await _service.AddFundsAsync(SampleSizeType.DemoTrading, new DateOnly(2026, 9, 1), 500);
            await _service.DeleteFundsAsync((await Demo()).Funds[0].Id);
            await _service.SaveSpreadsAsync(new Dictionary<ESymbol, double> { [ESymbol.DAX] = 1 });

            // A long-lived circuit shares the context: stale tracked settings would hide later changes.
            _db.ChangeTracker.Entries().Should().BeEmpty();
        }
    }
}
