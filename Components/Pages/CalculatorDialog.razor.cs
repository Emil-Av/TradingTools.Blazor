using System.Globalization;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using TradingTools.Blazor.Services.Calculator;
using TradingTools.Blazor.Services.Dashboard;

namespace TradingTools.Blazor.Components.Pages
{
    public partial class CalculatorDialog
    {
        [Inject] private ISnackbar Snackbar { get; set; } = default!;
        // The dialog is open on top of a page that uses the shared DbContext, possibly at this very moment, so it reads
        // and saves through one of its own.
        [Inject] private IServiceScopeFactory ScopeFactory { get; set; } = default!;

        /// <summary>The X and a click beside it close it, like the New trade dialog.</summary>
        public static readonly DialogOptions Options = new()
        {
            MaxWidth = MaxWidth.Small,
            FullWidth = true,
            CloseButton = true,
            CloseOnEscapeKey = false,
            BackdropClick = true
        };

        /// <summary>How long after the last change the balance and the risk are saved.</summary>
        private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(600);

        private readonly RiskCalculator _calculator = new();
        private readonly SemaphoreSlim _saving = new(1, 1);
        private CalculatorValues? _saved;
        private CancellationTokenSource? _delay;
        private bool _loading = true;

        protected override async Task OnInitializedAsync()
        {
            try
            {
                await using var scope = ScopeFactory.CreateAsyncScope();
                _saved = await scope.ServiceProvider.GetRequiredService<ICalculatorStore>().GetAsync();
                if (_saved is not null) _calculator.Restore(_saved);
            }
            catch (Exception ex)
            {
                // It still calculates, only without what was entered the last time.
                Snackbar.Add($"The last balance and risk couldn't be loaded: {ex.Message}", Severity.Error);
            }
            finally
            {
                _loading = false;
            }
        }

        private void OnBalanceChanged(decimal? balance)
        {
            if (balance == _calculator.Balance) return;
            _calculator.SetBalance(balance);
            SaveSoon();
        }

        // A field can report the value it was given (when it is left, for example). That isn't an entry: taking it for one
        // would change which of the two stays when the balance changes.
        private void OnRiskPercentChanged(decimal? percent)
        {
            if (percent == _calculator.RiskPercent) return;
            _calculator.SetRiskPercent(percent);
            SaveSoon();
        }

        private void OnRiskEuroChanged(decimal? euro)
        {
            if (euro == _calculator.RiskEuro) return;
            _calculator.SetRiskEuro(euro);
            SaveSoon();
        }

        /// <summary>Saves once nothing was typed for a moment, not at every key.</summary>
        private async void SaveSoon()
        {
            _delay?.Cancel();
            var delay = _delay = new CancellationTokenSource();
            try
            {
                await Task.Delay(SaveDelay, delay.Token);
                await SaveAsync();
            }
            catch (OperationCanceledException)
            {
                // Typed on, or closed: the later save has the newer values.
            }
        }

        private async Task SaveAsync()
        {
            await _saving.WaitAsync();
            try
            {
                if (_calculator.Values is not { } values || values == _saved) return;

                await using var scope = ScopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ICalculatorStore>().SaveAsync(values);
                _saved = values;
            }
            catch (Exception ex)
            {
                Snackbar.Add($"The balance and risk couldn't be saved: {ex.Message}", Severity.Error);
            }
            finally
            {
                _saving.Release();
            }
        }

        /// <summary>Closed right after typing: what is still waiting to be saved is saved now.</summary>
        public async ValueTask DisposeAsync()
        {
            _delay?.Cancel();
            await SaveAsync();
            GC.SuppressFinalize(this);
        }

        private static string Number(decimal value) => value.ToString("#,0.####", CultureInfo.InvariantCulture);

        private static string Volume(SizedPosition position) => position.Volume.ToString("#,0.0", CultureInfo.InvariantCulture);

        private static string Loss(SizedPosition position) =>
            DashboardFormat.Euro((double)position.Loss)
            + (position.LossPercent is { } percent ? $" ({percent.ToString("#,0.##", CultureInfo.InvariantCulture)}%)" : "");
    }
}
