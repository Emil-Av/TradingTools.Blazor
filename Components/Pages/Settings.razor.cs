using Microsoft.AspNetCore.Components;
using MudBlazor;
using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services.Dashboard;
using TradingTools.Blazor.Services.Settings;

namespace TradingTools.Blazor.Components.Pages
{
    public partial class Settings
    {
        [Inject] private ISettingsService SettingsService { get; set; } = default!;
        [Inject] private ISnackbar Snackbar { get; set; } = default!;
        [Inject] private IDialogService DialogService { get; set; } = default!;

        private bool _loading = true;
        private bool _busy;

        private SampleSizeType _defaultAccount = SettingsDefaults.Account;

        // What's typed in the fields (null while a field is empty).
        private readonly Dictionary<ESymbol, double?> _spreads = Enum.GetValues<ESymbol>().ToDictionary(s => s, _ => (double?)0);
        private readonly Dictionary<SampleSizeType, double?> _amounts = [];

        // What's saved: the money added and withdrawn per account, for the list under its fields.
        private readonly Dictionary<SampleSizeType, AccountEquitySettings> _accounts = [];

        /// <summary>The fields to add or withdraw money with.</summary>
        private sealed class FundsForm
        {
            public DateTime? Date { get; set; } = Today;
            public double? Amount { get; set; }
        }

        private readonly Dictionary<SampleSizeType, FundsForm> _funds = DashboardSelection.Accounts.ToDictionary(a => a, _ => new FundsForm());

        private static DateTime Today => DateTime.Today;

        private OpenYear _openYear = new(DateTime.Today.Year, 0, default, null);

        protected override async Task OnInitializedAsync()
        {
            _defaultAccount = await SettingsService.GetDefaultAccountAsync();
            var spreads = await SettingsService.GetSpreadsAsync();
            foreach (var symbol in Enum.GetValues<ESymbol>())
            {
                _spreads[symbol] = spreads.For(symbol.ToString());
            }

            await LoadYearAsync();
            _loading = false;
        }

        /// <summary>The open year and what the accounts start it with.</summary>
        private async Task LoadYearAsync()
        {
            _openYear = await SettingsService.GetOpenYearAsync();
            foreach (var account in DashboardSelection.Accounts)
            {
                await LoadAccountAsync(account);
            }
        }

        private async Task CloseYearAsync()
        {
            int year = _openYear.Year;
            bool? confirmed = await DialogService.ShowMessageBoxAsync(
                $"Close {year}?",
                $"Trades, deposits and withdrawals up to {DashboardFormat.ShortDate(_openYear.LastDay)} belong to {year}, later ones to {year + 1}. " +
                $"Nothing is deleted, and you can reopen {year} as long as {year + 1} has no trades.",
                yesText: $"Close {year}", cancelText: "Cancel");
            if (confirmed != true) return;

            await ChangeYearAsync(() => SettingsService.CloseYearAsync(year), $"{year} is closed.");
        }

        private Task ReopenYearAsync(int year) => ChangeYearAsync(() => SettingsService.ReopenYearAsync(year), $"{year} is open again.");

        private async Task ChangeYearAsync(Func<Task> change, string done)
        {
            _busy = true;
            try
            {
                await change();
                await LoadYearAsync();
                Snackbar.Add(done, Severity.Success);
            }
            catch (Exception ex)
            {
                Snackbar.Add($"Saving failed: {ex.Message}", Severity.Error);
            }
            finally
            {
                _busy = false;
            }
        }

        private async Task SetDefaultAccountAsync(SampleSizeType account)
        {
            if (account == _defaultAccount) return;

            _busy = true;
            try
            {
                await SettingsService.SaveDefaultAccountAsync(account);
                _defaultAccount = account;
                Snackbar.Add($"Default account: {Shared.MyEnumConverter.AccountLabel(account)}.", Severity.Success);
            }
            catch (Exception ex)
            {
                Snackbar.Add($"Saving failed: {ex.Message}", Severity.Error);
            }
            finally
            {
                _busy = false;
            }
        }

        private async Task LoadAccountAsync(SampleSizeType account)
        {
            var settings = await SettingsService.GetAccountAsync(account);
            _accounts[account] = settings;
            _amounts[account] = settings.AmountOf(_openYear.Year);
        }

        private async Task SaveAsync()
        {
            _busy = true;
            try
            {
                foreach (var account in DashboardSelection.Accounts)
                {
                    if (_amounts[account] is not > 0)
                    {
                        Snackbar.Add($"The {Shared.MyEnumConverter.AccountLabel(account)} start amount must be more than 0.", Severity.Error);
                        return;
                    }
                }

                // An empty spread field counts as no spread.
                await SettingsService.SaveSpreadsAsync(_spreads.ToDictionary(pair => pair.Key, pair => pair.Value ?? 0));

                foreach (var account in DashboardSelection.Accounts)
                {
                    await SettingsService.SaveStartAmountAsync(account, _openYear.Year, _amounts[account]!.Value);
                    await LoadAccountAsync(account);
                }

                foreach (var symbol in _spreads.Keys.ToList()) _spreads[symbol] ??= 0;
                Snackbar.Add("Settings saved.", Severity.Success);
            }
            catch (Exception ex)
            {
                Snackbar.Add($"Saving failed: {ex.Message}", Severity.Error);
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>Saved right away, unlike the fields above. Those keep what is typed in them.</summary>
        private async Task AddFundsAsync(SampleSizeType account, bool withdrawn)
        {
            var form = _funds[account];
            if (form.Amount is not > 0 || form.Date is not { } date)
            {
                Snackbar.Add($"Enter the date and the amount {(withdrawn ? "withdrawn" : "added")} (more than 0).", Severity.Error);
                return;
            }

            double amount = form.Amount.Value;
            await ChangeFundsAsync(account,
                () => SettingsService.AddFundsAsync(account, DateOnly.FromDateTime(date), withdrawn ? -amount : amount),
                $"{Shared.MyEnumConverter.AccountLabel(account)}: {DashboardFormat.Euro(amount)} {(withdrawn ? "withdrawn" : "added")}.",
                () => form.Amount = null);
        }

        private async Task DeleteFundsAsync(SampleSizeType account, FundsEntry entry)
        {
            string what = $"{DashboardFormat.Euro(Math.Abs(entry.Amount))} {(entry.Amount > 0 ? "added" : "withdrawn")} on {DashboardFormat.ShortDate(entry.Date)}";
            bool? confirmed = await DialogService.ShowMessageBoxAsync("Delete this entry?", $"{what}. The equity curve is drawn without it.", yesText: "Delete", cancelText: "Cancel");
            if (confirmed != true) return;

            await ChangeFundsAsync(account, () => SettingsService.DeleteFundsAsync(entry.Id), $"Deleted: {what}.");
        }

        private async Task ChangeFundsAsync(SampleSizeType account, Func<Task> change, string done, Action? onDone = null)
        {
            _busy = true;
            try
            {
                await change();
                _accounts[account] = await SettingsService.GetAccountAsync(account);
                onDone?.Invoke();
                Snackbar.Add(done, Severity.Success);
            }
            catch (Exception ex)
            {
                Snackbar.Add($"Saving failed: {ex.Message}", Severity.Error);
            }
            finally
            {
                _busy = false;
            }
        }
    }
}
