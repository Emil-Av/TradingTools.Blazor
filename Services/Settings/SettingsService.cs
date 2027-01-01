using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Trades;
using Shared;
using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services.Validation;

namespace TradingTools.Blazor.Services.Settings
{
    /// <summary>
    /// Reads and writes the settings tables (spreads, start amounts, added and withdrawn funds, closed years) on the same scoped
    /// <see cref="ApplicationDbContext"/> as the rest of the app. Reads don't track what they load, and what a
    /// write touches is detached again afterwards, so a long-lived circuit never holds stale settings.
    /// </summary>
    public class SettingsService(ApplicationDbContext db, ITradeValidationMonitor validationMonitor, TimeProvider timeProvider) : ISettingsService
    {
        private readonly ApplicationDbContext _db = db;
        private readonly ITradeValidationMonitor _validationMonitor = validationMonitor;
        private readonly TimeProvider _timeProvider = timeProvider;

        public async Task<SampleSizeType> GetDefaultAccountAsync(CancellationToken cancellationToken = default)
        {
            var preference = await _db.AppPreferences.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(cancellationToken);
            return preference?.DefaultAccount ?? SettingsDefaults.Account;
        }

        public async Task SaveDefaultAccountAsync(SampleSizeType account, CancellationToken cancellationToken = default)
        {
            if (!SettingsDefaults.Accounts.Contains(account))
                throw new ArgumentOutOfRangeException(nameof(account), "The default account is either Demo or Real.");

            var preference = await _db.AppPreferences.OrderBy(p => p.Id).FirstOrDefaultAsync(cancellationToken);
            if (preference is null) _db.AppPreferences.Add(new AppPreference { DefaultAccount = account });
            else preference.DefaultAccount = account;

            await SaveAndDetachAsync(cancellationToken);

            // The Data check covers the default account's trades, so it has to look again.
            _validationMonitor.RequestValidation();
        }

        public async Task<SpreadTable> GetSpreadsAsync(CancellationToken cancellationToken = default)
        {
            var rows = await _db.InstrumentSpreads.AsNoTracking().ToListAsync(cancellationToken);
            return new SpreadTable(rows.Select(r => KeyValuePair.Create(r.Symbol, r.Spread)));
        }

        public async Task SaveSpreadsAsync(IReadOnlyDictionary<ESymbol, double> spreads, CancellationToken cancellationToken = default)
        {
            foreach (var (symbol, spread) in spreads)
            {
                if (!double.IsFinite(spread) || spread < 0)
                    throw new ArgumentOutOfRangeException(nameof(spreads), $"The spread of {symbol} must be 0 or more.");
            }

            var saved = await _db.InstrumentSpreads.ToListAsync(cancellationToken);
            foreach (var (symbol, spread) in spreads)
            {
                string name = MyEnumConverter.SymbolFromEnum(symbol);
                var row = saved.FirstOrDefault(r => r.Symbol == name);
                if (row is null) _db.InstrumentSpreads.Add(new InstrumentSpread { Symbol = name, Spread = spread });
                else row.Spread = spread;
            }

            await SaveAndDetachAsync(cancellationToken);

            // Every trade's result (and so what the Data check judges) depends on the spreads.
            _validationMonitor.RequestValidation();
        }

        public async Task<AccountEquitySettings> GetAccountAsync(SampleSizeType account, CancellationToken cancellationToken = default)
        {
            var amounts = await _db.AccountSettings.AsNoTracking()
                .Where(a => a.AccountType == account)
                .OrderBy(a => a.Year)
                .Select(a => new YearAmount(a.Year, a.AccountAmount))
                .ToListAsync(cancellationToken);
            var funds = await _db.FundsChanges.AsNoTracking()
                .Where(f => f.AccountType == account)
                .OrderBy(f => f.Date).ThenBy(f => f.Id)
                .Select(f => new FundsEntry(f.Id, f.Date, f.Amount))
                .ToListAsync(cancellationToken);

            return new AccountEquitySettings(account, amounts, funds);
        }

        public async Task SaveStartAmountAsync(SampleSizeType account, int year, double amount, CancellationToken cancellationToken = default)
        {
            if (!double.IsFinite(amount) || amount <= 0)
                throw new ArgumentOutOfRangeException(nameof(amount), "The start amount must be more than 0.");

            if ((await GetYearsAsync(cancellationToken)).Current != year)
                throw new InvalidOperationException($"{year} is no longer the current year. Load the page again.");
            if ((await GetAccountAsync(account, cancellationToken)).AmountOf(year) == amount) return;

            var row = await _db.AccountSettings.FirstOrDefaultAsync(a => a.AccountType == account && a.Year == year, cancellationToken);
            if (row is null) _db.AccountSettings.Add(new AccountSetting { AccountType = account, Year = year, AccountAmount = amount });
            else row.AccountAmount = amount;

            await SaveAndDetachAsync(cancellationToken);
        }

        public Task<TradingYears> GetYearsAsync(CancellationToken cancellationToken = default) => TradingYears.LoadAsync(_db, Today.Year, cancellationToken);

        public async Task<OpenYear> GetOpenYearAsync(CancellationToken cancellationToken = default)
        {
            var years = await GetYearsAsync(cancellationToken);
            var open = years.Get(years.Current);
            var dates = await _db.Set<BaseTrade>().AsNoTracking()
                .Where(t => t.SampleSize!.SampleSizeType != SampleSizeType.Research && t.Date >= open.First && t.Date <= open.Last)
                .Select(t => t.Date)
                .ToListAsync(cancellationToken);

            // Money moved after December is for the next year, also when this one is closed late.
            var december = new DateOnly(open.Year, 12, 31);
            var funds = await _db.FundsChanges.AsNoTracking()
                .Where(f => f.Date >= open.First && f.Date <= december)
                .Select(f => f.Date)
                .ToListAsync(cancellationToken);

            return new OpenYear(
                open.Year,
                dates.Count,
                dates.Concat(funds).Append(Today.AddDays(-1)).Max(),
                dates.Count == 0 ? years.LastClosed : null);
        }

        public async Task CloseYearAsync(int year, CancellationToken cancellationToken = default)
        {
            var open = await GetOpenYearAsync(cancellationToken);
            if (open.Year != year) return; // already closed, e.g. in another tab
            if (open.TradeCount == 0) throw new InvalidOperationException($"{year} has no trades yet, so it can't be closed.");
            if (open.LastDay > Today)
                throw new InvalidOperationException($"A trade is dated {Dashboard.DashboardFormat.ShortDate(open.LastDay)}, in the future. Correct its date first.");

            _db.YearClosings.Add(new YearClosing { Year = year, LastDay = open.LastDay });
            await SaveAndDetachAsync(cancellationToken);
            _validationMonitor.RequestValidation(); // the sample sizes are numbered per year
        }

        public async Task ReopenYearAsync(int year, CancellationToken cancellationToken = default)
        {
            if ((await GetOpenYearAsync(cancellationToken)).Reopenable != year)
                throw new InvalidOperationException($"{year} can't be reopened: the year after it already has trades.");

            _db.YearClosings.Remove(await _db.YearClosings.FirstAsync(y => y.Year == year, cancellationToken));
            await SaveAndDetachAsync(cancellationToken);
            _validationMonitor.RequestValidation();
        }

        public async Task AddFundsAsync(SampleSizeType account, DateOnly date, double amount, CancellationToken cancellationToken = default)
        {
            if (!double.IsFinite(amount) || amount == 0)
                throw new ArgumentOutOfRangeException(nameof(amount), "The amount added or withdrawn must be more than 0.");
            if (date > Today)
                throw new ArgumentOutOfRangeException(nameof(date), "The date can't be in the future.");

            _db.FundsChanges.Add(new FundsChange { AccountType = account, Date = date, Amount = amount });
            await SaveAndDetachAsync(cancellationToken);
        }

        public async Task DeleteFundsAsync(int id, CancellationToken cancellationToken = default)
        {
            var row = await _db.FundsChanges.FirstOrDefaultAsync(f => f.Id == id, cancellationToken);
            if (row is null) return; // already removed, e.g. in another tab

            _db.FundsChanges.Remove(row);
            await SaveAndDetachAsync(cancellationToken);
        }

        private DateOnly Today => DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

        private async Task SaveAndDetachAsync(CancellationToken cancellationToken)
        {
            var touched = _db.ChangeTracker.Entries()
                .Where(e => e.Entity is InstrumentSpread or AccountSetting or FundsChange or YearClosing or AppPreference)
                .ToList();

            try
            {
                await _db.SaveChangesAsync(cancellationToken);
            }
            finally
            {
                // Also after a failed save: left behind, the change would be written by the next save, whatever that one is for.
                foreach (var entry in touched) entry.State = EntityState.Detached;
            }
        }
    }
}
