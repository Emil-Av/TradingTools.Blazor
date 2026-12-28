using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using Models.Trades;
using Models.ViewModels;
using MudBlazor;
using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services;
using TradingTools.Blazor.Services.Interfaces;
using TradingTools.Blazor.Services.Reviews;
using TradingTools.Blazor.Services.Screenshots;
using TradingTools.Blazor.Services.Settings;

namespace TradingTools.Blazor.Components.Pages
{
    public partial class NewTradeDialog
    {
        [Inject] private ISnackbar Snackbar { get; set; } = default!;
        [Inject] private IJSRuntime JS { get; set; } = default!;
        [Inject] private NavigationManager Navigation { get; set; } = default!;
        // The dialog is open on top of a page that has its own (shared) DbContext, with the trades it shows tracked:
        // saving through that one would also save whatever was typed there without pressing Update.
        [Inject] private IServiceScopeFactory ScopeFactory { get; set; } = default!;

        [CascadingParameter] private IMudDialogInstance Dialog { get; set; } = default!;

        /// <summary>
        /// Only the X closes it, so what was filled in isn't lost by accident: not a click beside it, and not Escape, which
        /// is also how an open dropdown is closed.
        /// </summary>
        public static readonly DialogOptions Options = new()
        {
            MaxWidth = MaxWidth.Medium,
            FullWidth = true,
            CloseButton = true,
            CloseOnEscapeKey = false,
            BackdropClick = false
        };

        private const long MaxFileSizeBytes = 10 * 1024 * 1024;

        private readonly SampleSizeViewData _sizeData = new() { Strategy = Strategy.SRS, TimeFrame = TimeFrame.M15, SampleSizeType = SampleSizeType.DemoTrading };
        private readonly List<IBrowserFile> _uploadedFiles = [];

        /// <summary>How many times files were picked; each has its own input.</summary>
        private int _selections;

        private DateTime? _dateAsDateTime = DateTime.Now.Date;
        private ESymbol _symbol = ESymbol.DAX;
        private EDirection _direction = EDirection.Long;
        private double? _amount;
        private ETradeRating _rating = ETradeRating.A;

        private bool _saving;

        protected override async Task OnInitializedAsync()
        {
            // A new trade starts on the default account (Settings): Demo Trading or Trade. It can still be changed above.
            await using var scope = ScopeFactory.CreateAsyncScope();
            _sizeData.SampleSizeType = await scope.ServiceProvider.GetRequiredService<ISettingsService>().GetDefaultAccountAsync();
        }

        private static string InputId(int selection) => $"newTradeScreenshots{selection}";

        // See the matching comment in Trades.razor.cs: clicking the drop zone asks JS to click the
        // hidden <InputFile> directly rather than relying on a <label for="..."> to forward the click.
        private Task TriggerUpload() => _saving ? Task.CompletedTask : JS.InvokeVoidAsync("triggerFileInputClick", InputId(_selections)).AsTask();

        private void OnFilesSelected(InputFileChangeEventArgs e)
        {
            _uploadedFiles.AddRange(e.GetMultipleFiles(20));
            _selections++;

            // Shown, uploaded and saved by date, the oldest first - however they were picked or in what order.
            var sorted = ScreenshotOrder.OldestFirst(_uploadedFiles);
            _uploadedFiles.Clear();
            _uploadedFiles.AddRange(sorted);
        }

        private void RemoveFile(IBrowserFile file) => _uploadedFiles.Remove(file);

        // SRS is always traded on the 15M chart and Espresso on the 5M chart, so picking either one
        // sets its matching timeframe, and vice versa. Other timeframes don't imply a strategy.
        private void OnStrategyChanged(Strategy strategy)
        {
            _sizeData.Strategy = strategy;
            _sizeData.TimeFrame = strategy switch
            {
                Strategy.SRS => TimeFrame.M15,
                Strategy.Espresso => TimeFrame.M5,
                _ => _sizeData.TimeFrame
            };
        }

        private void OnTimeFrameChanged(TimeFrame timeFrame)
        {
            _sizeData.TimeFrame = timeFrame;
            _sizeData.Strategy = timeFrame switch
            {
                TimeFrame.M15 => Strategy.SRS,
                TimeFrame.M5 => Strategy.Espresso,
                _ => _sizeData.Strategy
            };
        }

        /// <summary>
        /// The trade just saved may have completed a block of 5 trades (or the whole sample size): then the review of it
        /// is ready, and a notification with a link to it stays on screen until it's dismissed or clicked. Reviews that are
        /// already waiting from earlier are not repeated here - the Reviews page and the menu count show those.
        /// </summary>
        private async Task NotifyIfReviewReadyAsync(IReviewService reviews, BaseTrade saved)
        {
            var due = await reviews.GetDueForSampleSizeAsync(saved.SampleSizeId);
            if (due is null) return;

            var ready = ReviewSchedule.ReachedAt(due.TradeCount).Where(due.Reviews.Contains).ToList();
            if (ready.Count == 0) return;

            string what = string.Join(" and ", ready.Select(kind => ReviewSchedule.Label(kind).ToLowerInvariant()));
            string link = $"trades?sampleSizeId={due.SampleSizeId}&review={due.Reviews[0]}";
            var navigation = Navigation; // the notification outlives this dialog

            Snackbar.Add($"Sample size {due.SampleSizeNumber} has {due.TradeCount} trades: the {what} {(ready.Count == 1 ? "is" : "are")} ready.", Severity.Info, config =>
            {
                config.RequireInteraction = true;
                config.Action = "Open review";
                config.OnClick = _ =>
                {
                    navigation.NavigateTo(link);
                    return Task.CompletedTask;
                };
            });
        }

        private async Task SaveAsync()
        {
            if (_saving) return;
            if (_uploadedFiles.Count == 0)
            {
                Snackbar.Add("No screenshots uploaded.", Severity.Error);
                return;
            }

            _saving = true;
            BaseTrade trade;
            try
            {
                // Closing the dialog now would take away the inputs the screenshots are still being read from.
                await Dialog.SetOptionsAsync(Options with { CloseButton = false });

                var vm = new NewTradeVM { SampleSizeViewData = _sizeData };
                trade = _sizeData.Strategy switch
                {
                    Strategy.SRS => vm.SRSTrade = BuildTrade<SRS>(),
                    Strategy.Espresso => vm.EspressoTrade = BuildTrade<Espresso>(),
                    _ => throw new InvalidOperationException($"Strategy {_sizeData.Strategy} can't be logged here.")
                };

                var formFiles = await Task.WhenAll(_uploadedFiles.Select(f => BrowserFileFormFile.CreateAsync(f, MaxFileSizeBytes)));

                await using var scope = ScopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<INewTradeService>()
                    .SaveTradeAsync(vm, formFiles.Cast<Microsoft.AspNetCore.Http.IFormFile>().ToArray());

                Snackbar.Add("Trade saved.", Severity.Success);
                await NotifyIfReviewReadyAsync(scope.ServiceProvider.GetRequiredService<IReviewService>(), trade);
            }
            catch (Exception ex)
            {
                Snackbar.Add($"Error while saving the trade: {ex.Message}", Severity.Error);
                _saving = false;
                await Dialog.SetOptionsAsync(Options);
                return;
            }

            Dialog.Close();
            Navigation.NavigateTo($"trades?tradeId={trade.Id}");
        }

        private T BuildTrade<T>() where T : BaseTrade, new() => new()
        {
            Date = DateOnly.FromDateTime(_dateAsDateTime ?? DateTime.Now),
            // Symbol stays a plain string column (existing free-text values aren't touched), so the
            // selected enum is saved as its name rather than the underlying int.
            Symbol = _symbol.ToString(),
            Direction = _direction,
            Amount = _amount,
            // The outcome is worked out on the Trades page as soon as the prices are filled in; until then it is Win,
            // like for every trade saved without prices.
            Outcome = EOutcome.Win,
            TradeRating = _rating,
            Status = EStatus.Closed,
        };

        private void ClearForm()
        {
            _uploadedFiles.Clear();
            _dateAsDateTime = DateTime.Now.Date;
            _symbol = ESymbol.DAX;
            _direction = EDirection.Long;
            _amount = null;
            _rating = ETradeRating.A;
        }
    }
}
