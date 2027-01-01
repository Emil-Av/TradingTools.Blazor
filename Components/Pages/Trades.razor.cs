using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using Models.RequestModels;
using Models.Trades;
using Models.ViewModels;
using MudBlazor;
using Newtonsoft.Json;
using Shared;
using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services;
using TradingTools.Blazor.Services.AddOns;
using TradingTools.Blazor.Services.Calculation;
using TradingTools.Blazor.Services.Reviews;
using TradingTools.Blazor.Services.Screenshots;
using TradingTools.Blazor.Services.Settings;
using TradingTools.Blazor.Services.Interfaces;
using TradingTools.Blazor.Services.Validation;

namespace TradingTools.Blazor.Components.Pages
{
    public partial class Trades
    {
        [Inject] private ITradesService TradesService { get; set; } = default!;
        [Inject] private ISnackbar Snackbar { get; set; } = default!;
        [Inject] private IDialogService DialogService { get; set; } = default!;
        [Inject] private Ganss.Xss.IHtmlSanitizer HtmlSanitizer { get; set; } = default!;
        [Inject] private IJSRuntime JS { get; set; } = default!;
        [Inject] private ITradeValidationMonitor ValidationMonitor { get; set; } = default!;
        [Inject] private ISettingsService SettingsService { get; set; } = default!;
        [Inject] private IReviewService ReviewService { get; set; } = default!;
        [Inject] private ITradeScreenshotService ScreenshotService { get; set; } = default!;

        /// <summary>Opens this trade directly, e.g. from a row of the dashboard or the history (/trades?tradeId=123).</summary>
        [SupplyParameterFromQuery] public int? TradeId { get; set; }

        /// <summary>Opens this sample size (e.g. from the Reviews page: /trades?sampleSizeId=12&review=First).</summary>
        [SupplyParameterFromQuery] public int? SampleSizeId { get; set; }

        /// <summary>With <see cref="SampleSizeId"/>: the review to open, e.g. "First" or "Summary" (the Review tab opens).</summary>
        [SupplyParameterFromQuery] public string? Review { get; set; }

        private const long MaxFileSizeBytes = 10 * 1024 * 1024;

        private TradesVM? _vm;
        private bool _loading = true;
        private bool _saving;
        private int _tradeIndex;
        private int _screenshotIndex;
        private int _activeTab;

        private object? CurrentTradeObj => _vm?.AllTradesInSampleSize.ElementAtOrDefault(_tradeIndex);
        private BaseTrade? CurrentBase => CurrentTradeObj as BaseTrade;
        private SRS? AsSRS => CurrentTradeObj as SRS;
        private BrunchBreak? AsBrunchBreak => CurrentTradeObj as BrunchBreak;
        private Espresso? AsEspresso => CurrentTradeObj as Espresso;

        // Symbol is stored as plain text (existing free-typed values are left alone), so this maps it
        // to/from the ESymbol select. A missing or older value that isn't one of the 3 options shows as
        // empty (rather than pretending to be DAX), so it matches what the validation reports.
        private ESymbol? CurrentSymbol
        {
            get => CurrentBase?.Symbol is { } symbol && MyEnumConverter.SymbolFromString(symbol) is { Success: true } result
                ? result.Value
                : null;
            set
            {
                if (CurrentBase is null || value is null) return;
                CurrentBase.Symbol = value.ToString();
                RecalculateOutcome(); // the spread depends on the symbol, and with add-ons it decides the outcome
            }
        }

        #region Validation and P&L

        // The spread of each instrument (Settings page): taken off every position's result.
        private SpreadTable _spreads = SpreadTable.None;

        /// <summary>The spread in points of the trade on screen's instrument; 0 when it has none.</summary>
        private double CurrentSpread => _spreads.For(CurrentBase?.Symbol);

        /// <summary>What the trade on screen won or lost with the spread taken off - the same calculation as the dashboard and the history.</summary>
        private TradeResultSummary? CurrentResult => CurrentBase is null ? null : TradeResults.Calculate(CurrentBase, CurrentSpread);

        /// <summary>Live validation of the trade on screen - the same rules as the Data check page.</summary>
        private IReadOnlyList<TradeValidationIssue> CurrentIssues =>
            CurrentBase is null ? [] : TradeValidator.Validate(CurrentBase, CurrentSpread);

        /// <summary>The most recent trade isn't flagged on the Data check page since it may still be in progress.</summary>
        private bool CurrentIsMostRecentTrade =>
            CurrentBase is not null && ValidationMonitor.LatestReport?.SkippedTradeId == CurrentBase.Id;

        /// <summary>The problems with one field, for its error text; null when there are none.</summary>
        private string? IssueFor(string field)
        {
            var messages = CurrentIssues.Where(i => i.Field == field).Select(i => i.Message).ToList();
            return messages.Count == 0 ? null : string.Join(" ", messages);
        }

        private void OnEntryPriceChanged(double? value)
        {
            if (CurrentBase is null) return;
            CurrentBase.EntryPrice = value;
            RecalculatePnl();
            RecalculateOutcome();
        }

        private void OnExitPriceChanged(double? value)
        {
            if (CurrentBase is null) return;
            CurrentBase.ExitPrice = value;
            RecalculatePnl();
            RecalculateOutcome();
        }

        /// <summary>P&amp;L = |exit - entry|, as long as both prices are there; otherwise it's left as it is.</summary>
        private void RecalculatePnl()
        {
            if (CurrentBase is not null && TradePnl.Points(CurrentBase.EntryPrice, CurrentBase.ExitPrice) is { } points)
                CurrentBase.PnL = points;
        }

        #endregion

        #region Add-ons

        private string? AddOnIssue(int index, string property) => IssueFor(TradeValidator.AddOnField(index, property));

        /// <summary>The whole trade's result in euro (main position + add-ons); null without add-ons or while something is missing.</summary>
        private TradeNetResult? CurrentNet => CurrentBase is { AddOns.Count: > 0 } trade ? TradeNet.Calculate(trade, CurrentSpread) : null;

        /// <summary>
        /// The outcome of the trade on screen, worked out and never typed in (like an add-on's): from the entry price,
        /// exit price and direction; with add-ons it is the net result of the whole trade. Null while something it
        /// needs is missing.
        /// </summary>
        private EOutcome? DeterminedOutcome => CurrentBase is null ? null : TradeNet.DeterminedOutcome(CurrentBase, CurrentSpread);

        /// <summary>
        /// Sets the trade's Outcome to the determined one, as the prices, direction, amount, volumes and symbol are
        /// changed. While it can't be determined yet the Outcome is left as it is.
        /// </summary>
        private void RecalculateOutcome()
        {
            if (CurrentBase is not null && DeterminedOutcome is { } outcome)
                CurrentBase.Outcome = outcome;
        }

        private void AddAddOn()
        {
            if (CurrentBase is null) return;
            CurrentBase.AddOns.Add(TradeAddOns.NewFor(CurrentBase));
            RecalculateOutcome();
        }

        private void RemoveAddOn(TradeAddOn addOn)
        {
            CurrentBase?.AddOns.Remove(addOn);
            RecalculateOutcome();
        }

        private void OnAddOnEntryChanged(TradeAddOn addOn, double? value)
        {
            addOn.EntryPrice = value;
            RecalculateAddOnPnl(addOn);
            RecalculateOutcome();
        }

        private void OnAddOnExitChanged(TradeAddOn addOn, double? value)
        {
            addOn.ExitPrice = value;
            RecalculateAddOnPnl(addOn);
            RecalculateOutcome();
        }

        /// <summary>Same rule as the trade itself: |exit - entry| once both prices are there.</summary>
        private static void RecalculateAddOnPnl(TradeAddOn addOn)
        {
            if (TradePnl.Points(addOn.EntryPrice, addOn.ExitPrice) is { } points)
                addOn.PnL = points;
        }

        #endregion

        /// <summary>The selected year, null for all years; the current one until another is chosen or a link opens one.</summary>
        private int? Year => _vm is null ? _tradingYears.Current : _vm.Year;

        private TradingYears _tradingYears = TradingYears.Calendar(DateTime.Today.Year);

        /// <summary>The Year dropdown: the same strategy, account and timeframe in another year.</summary>
        private Task ChangeYear(int? year) => ReloadAsync(vm => TradesService.LoadTimeFrameAsync(new TradesLoadTimeFrameRequestModel
        {
            Strategy = vm.CurrentSampleSize.Strategy,
            SampleSizeType = vm.CurrentSampleSize.SampleSizeType,
            TimeFrame = vm.CurrentSampleSize.TimeFrame
        }, year));

        private int SampleSizePosition => _vm is null ? 0 : _vm.SampleSizes.FindIndex(s => s.Id == _vm.CurrentSampleSize.Id);
        private bool CanGoPrevSampleSize => !Filtering && SampleSizePosition > 0;
        private bool CanGoNextSampleSize => !Filtering && _vm is not null && SampleSizePosition < _vm.SampleSizes.Count - 1;

        #region Reviews

        /// <summary>Index of the Review tab.</summary>
        private const int ReviewTab = 3;

        /// <summary>The reviews still to do for the sample size on screen; null when there are none.</summary>
        private DueReview? _dueReview;

        /// <summary>The review panels that are open.</summary>
        private readonly HashSet<ReviewKind> _openReviews = [];

        private bool IsDue(ReviewKind kind) => _dueReview?.Reviews.Contains(kind) == true;

        /// <summary>
        /// A sample size is on screen (opened, or navigated to): work out its reviews and open the one that is to be
        /// done, so it is ready when you go to the Review tab.
        /// </summary>
        private async Task OnSampleSizeShownAsync()
        {
            await LoadDueReviewAsync();

            _openReviews.Clear();
            if (_dueReview is { Reviews.Count: > 0 } due) _openReviews.Add(due.Reviews[0]);
        }

        private async Task LoadDueReviewAsync() =>
            _dueReview = _vm is null ? null : await ReviewService.GetDueForSampleSizeAsync(_vm.CurrentSampleSize.Id);

        private void OpenReview(ReviewKind kind)
        {
            _openReviews.Clear();
            _openReviews.Add(kind);
        }

        private void SetReviewOpen(ReviewKind kind, bool open)
        {
            if (open) _openReviews.Add(kind);
            else _openReviews.Remove(kind);
        }

        #endregion

        protected override async Task OnInitializedAsync()
        {
            _openedLink = Link;
            ValidationMonitor.Changed += OnValidationChanged;

            _spreads = await SettingsService.GetSpreadsAsync();
            _tradingYears = await SettingsService.GetYearsAsync();
            await OpenLinkAsync();
        }

        /// <summary>What the address asks for: a trade, or a sample size and its review.</summary>
        private (int? TradeId, int? SampleSizeId, string? Review) Link => (TradeId, SampleSizeId, Review);

        private (int?, int?, string?) _openedLink;

        /// <summary>
        /// The page is already open and the address changes, e.g. a new trade was saved from the header's dialog: it stays
        /// the same page (no OnInitialized), so the trade is opened here. The filter is cleared - it may not match.
        /// </summary>
        protected override async Task OnParametersSetAsync()
        {
            if (Link == _openedLink) return;
            _openedLink = Link;
            if (TradeId is null && SampleSizeId is null) return;

            _loading = true;
            _filter = null;
            _filterAll = false;
            _filterFrom = null;
            _filterTo = null;
            _filterSymbol = null;
            _filterOutcome = null;
            _filterRanking = null;
            _activeTab = 0;
            await OpenLinkAsync();
        }

        /// <summary>Which trade is the most recent one (see <see cref="CurrentIsMostRecentTrade"/>) is only known once the check after a save is done.</summary>
        private void OnValidationChanged() => _ = InvokeAsync(StateHasChanged);

        public void Dispose() => ValidationMonitor.Changed -= OnValidationChanged;

        private async Task OpenLinkAsync()
        {
            if (TradeId is { } tradeId && await TradesService.GetSampleSizeIdOfTradeAsync(tradeId) is { } sampleSizeId)
            {
                _vm = await TradesService.LoadSampleSizeNumberAsync(sampleSizeId, Year);
                ResetIndexes();
                await OnSampleSizeShownAsync();
                int index = _vm.AllTradesInSampleSize.FindIndex(t => t is BaseTrade trade && trade.Id == tradeId);
                if (index >= 0) _tradeIndex = index;
            }
            else if (SampleSizeId is { } reviewSampleSizeId && await TradesService.SampleSizeExistsAsync(reviewSampleSizeId))
            {
                _vm = await TradesService.LoadSampleSizeNumberAsync(reviewSampleSizeId, Year);
                ResetIndexes();
                await OnSampleSizeShownAsync();

                // Coming from the Reviews page: the review that is to be done is open, on the Review tab.
                if (Enum.TryParse<ReviewKind>(Review, ignoreCase: true, out var kind))
                {
                    _activeTab = ReviewTab;
                    OpenReview(kind);
                }
            }
            else
            {
                _vm = await TradesService.InitializeTradesViewModelAsync(Year);
                ResetIndexes();
                await OnSampleSizeShownAsync();
            }
            _loading = false;
        }

        #region Full-screen review

        // Full screen goes through every trade: the trade arrows go on into the next or previous sample size at the ends.
        // Nothing here may show the loading bar: it would take the carousel - the full-screen element - off the page,
        // and the browser would leave full screen.
        private bool _browsing;

        private BrowseStep? NextTradeStep => _vm is null ? null
            : TradeBrowsing.NextTrade(_tradeIndex, _vm.AllTradesInSampleSize.Count, SampleSizePosition, _vm.SampleSizes.Count, acrossSampleSizes: !Filtering);

        private BrowseStep? PrevTradeStep => _vm is null ? null
            : TradeBrowsing.PrevTrade(_tradeIndex, SampleSizePosition, acrossSampleSizes: !Filtering);

        private BrowseStep? NextSampleSizeStep => _vm is null || Filtering ? null : TradeBrowsing.NextSampleSize(SampleSizePosition, _vm.SampleSizes.Count);

        private BrowseStep? PrevSampleSizeStep => _vm is null || Filtering ? null : TradeBrowsing.PrevSampleSize(SampleSizePosition);

        /// <summary>The outcome and result after the spread of the trade on screen, for the box in the bottom left corner.</summary>
        private ResultBadge? CurrentBadge => CurrentBase is null ? null : TradeBrowsing.Result(CurrentBase.Outcome, CurrentResult);

        private Task BrowseNextTradeAsync() => BrowseAsync(NextTradeStep);
        private Task BrowsePrevTradeAsync() => BrowseAsync(PrevTradeStep);
        private Task BrowseNextSampleSizeAsync() => BrowseAsync(NextSampleSizeStep);
        private Task BrowsePrevSampleSizeAsync() => BrowseAsync(PrevSampleSizeStep);

        private async Task BrowseAsync(BrowseStep? step)
        {
            if (step is null || _vm is null || _browsing) return;

            if (step.TradeIndex is { } index)
            {
                _tradeIndex = index;
                _screenshotIndex = 0;
                await OnFilteredTradeShownAsync();
                return;
            }

            if (step.SampleSizePosition is not { } position || position < 0 || position >= _vm.SampleSizes.Count) return;

            _browsing = true;
            try
            {
                _vm = await TradesService.LoadSampleSizeNumberAsync(_vm.SampleSizes[position].Id, Year);
                _tradeIndex = step.AtLastTrade ? Math.Max(0, _vm.AllTradesInSampleSize.Count - 1) : 0;
                _screenshotIndex = 0;
                await OnSampleSizeShownAsync();
            }
            finally
            {
                _browsing = false;
            }
        }

        #endregion

        #region Filter

        // The filter bar: all parts apply together. With any part set the trade arrows go through the matching trades of
        // the selected strategy, account and timeframe, across their sample sizes: oldest first, or number 1 of the ranking first.
        private bool _filterAll;
        private DateTime? _filterFrom;
        private DateTime? _filterTo;
        private ESymbol? _filterSymbol;
        private EOutcome? _filterOutcome;
        private TradeRanking? _filterRanking;

        /// <summary>The filter in use; null while the page shows its sample sizes as usual.</summary>
        private TradeFilter? _filter;

        private bool Filtering => _filter is { IsSet: true };

        private TradeFilter FilterFromBar() => new(
            _filterAll,
            _filterFrom is { } from ? DateOnly.FromDateTime(from) : null,
            _filterTo is { } to ? DateOnly.FromDateTime(to) : null,
            _filterSymbol,
            _filterOutcome,
            Year is { } year ? _tradingYears.Get(year) : null,
            _filterRanking);

        /// <summary>"All": every trade, whatever its date - the dates are cleared.</summary>
        private async Task ToggleAllDatesAsync()
        {
            _filterAll = !_filterAll;
            if (_filterAll)
            {
                _filterFrom = null;
                _filterTo = null;
            }
            await ApplyFilterAsync();
        }

        /// <summary>Picking a date ends "All": a period is chosen instead.</summary>
        private async Task SetFilterFromAsync(DateTime? from)
        {
            _filterFrom = from;
            if (from is not null) _filterAll = false;
            await ApplyFilterAsync();
        }

        private async Task SetFilterToAsync(DateTime? to)
        {
            _filterTo = to;
            if (to is not null) _filterAll = false;
            await ApplyFilterAsync();
        }

        private async Task SetFilterSymbolAsync(ESymbol? symbol)
        {
            _filterSymbol = symbol;
            await ApplyFilterAsync();
        }

        private async Task SetFilterOutcomeAsync(EOutcome? outcome)
        {
            _filterOutcome = outcome;
            if (outcome is not null) _filterRanking = null;
            await ApplyFilterAsync();
        }

        /// <summary>A ranking is of wins or of losses already, so it ends the choice of a result - and the other way round.</summary>
        private async Task SetFilterRankingAsync(TradeRanking? ranking)
        {
            _filterRanking = ranking;
            if (ranking is not null) _filterOutcome = null;
            await ApplyFilterAsync();
        }

        /// <summary>How far the winner on screen went on after its exit; only while the best potential trades are on show.</summary>
        private double? CurrentMissedPoints =>
            _filter?.Ranking == TradeRanking.BestPotential && CurrentBase is not null ? TradeRankings.MissedPoints(CurrentBase) : null;

        /// <summary>
        /// Shows the matching trades, oldest first, staying on the trade on screen when it matches. A ranking starts at
        /// its number 1, unless <paramref name="stayOnTrade"/>. Without any filter it goes back to the sample sizes,
        /// staying on the sample size of the trade that was on screen.
        /// </summary>
        private async Task ApplyFilterAsync(bool stayOnTrade = false)
        {
            if (_vm is null) return;

            var filter = FilterFromBar();
            if (!filter.IsSet)
            {
                await ClearFilterAsync();
                return;
            }

            _loading = true;
            var shownTradeId = CurrentBase?.Id;
            _filter = filter;
            var sampleSize = _vm.CurrentSampleSize;
            _vm.AllTradesInSampleSize = await TradesService.LoadFilteredTradesAsync(sampleSize.Strategy, sampleSize.SampleSizeType, sampleSize.TimeFrame, filter);

            int index = filter.Ranking is null || stayOnTrade
                ? _vm.AllTradesInSampleSize.FindIndex(t => t is BaseTrade trade && trade.Id == shownTradeId)
                : 0;
            _tradeIndex = Math.Max(0, index);
            _screenshotIndex = 0;
            await OnFilteredTradeShownAsync();
            _loading = false;
        }

        /// <summary>Applies the filter again after something reloaded the trades (another strategy, account, timeframe, a delete).</summary>
        private async Task ReapplyFilterAsync(bool stayOnTrade = false)
        {
            if (Filtering) await ApplyFilterAsync(stayOnTrade);
        }

        private async Task ClearFilterAsync()
        {
            _filterAll = false;
            _filterFrom = null;
            _filterTo = null;
            _filterSymbol = null;
            _filterOutcome = null;
            _filterRanking = null;
            if (!Filtering || _vm is null) return;

            _filter = null;
            _loading = true;
            var shown = CurrentBase;
            var scope = _vm.CurrentSampleSize;
            // Back on the trade's own sample size; with no trade on screen (nothing matched), on the same strategy, account and timeframe.
            _vm = shown is not null
                ? await TradesService.LoadSampleSizeNumberAsync(shown.SampleSizeId, Year)
                : await TradesService.LoadTimeFrameAsync(new TradesLoadTimeFrameRequestModel
                {
                    Strategy = scope.Strategy,
                    SampleSizeType = scope.SampleSizeType,
                    TimeFrame = scope.TimeFrame
                }, Year);
            ResetIndexes();
            int index = _vm.AllTradesInSampleSize.FindIndex(t => t is BaseTrade trade && trade.Id == shown?.Id);
            if (index >= 0) _tradeIndex = index;
            await OnSampleSizeShownAsync();
            _loading = false;
        }

        /// <summary>The filtered trades come from several sample sizes: the one of the trade on screen is the current one (Review tab).</summary>
        private async Task OnFilteredTradeShownAsync()
        {
            if (!Filtering || _vm is null || CurrentBase?.SampleSize is not { } sampleSize || sampleSize.Id == _vm.CurrentSampleSize.Id) return;
            _vm.CurrentSampleSize = sampleSize;
            await OnSampleSizeShownAsync();
        }

        #endregion

        private void ResetIndexes()
        {
            _tradeIndex = (_vm?.AllTradesInSampleSize.Count ?? 0) - 1;
            if (_tradeIndex < 0) _tradeIndex = 0;
            _screenshotIndex = 0;
        }

        private async Task PrevTrade()
        {
            if (_tradeIndex <= 0) return;
            _tradeIndex--;
            _screenshotIndex = 0;
            await OnFilteredTradeShownAsync();
        }

        private async Task NextTrade()
        {
            if (_vm is null || _tradeIndex >= _vm.AllTradesInSampleSize.Count - 1) return;
            _tradeIndex++;
            _screenshotIndex = 0;
            await OnFilteredTradeShownAsync();
        }

        private void PrevScreenshot() { if (_screenshotIndex > 0) _screenshotIndex--; }
        private void NextScreenshot() { if (CurrentBase?.Screenshots is { } shots && _screenshotIndex < shots.Count - 1) _screenshotIndex++; }

        private async Task PrevSampleSize()
        {
            if (!CanGoPrevSampleSize || _vm is null) return;
            _loading = true;
            _vm = await TradesService.LoadSampleSizeNumberAsync(_vm.SampleSizes[SampleSizePosition - 1].Id, Year);
            ResetIndexes();
            await OnSampleSizeShownAsync();
            _loading = false;
        }

        private async Task NextSampleSize()
        {
            if (!CanGoNextSampleSize || _vm is null) return;
            _loading = true;
            _vm = await TradesService.LoadSampleSizeNumberAsync(_vm.SampleSizes[SampleSizePosition + 1].Id, Year);
            ResetIndexes();
            await OnSampleSizeShownAsync();
            _loading = false;
        }

        private Task ChangeStrategy(Strategy strategy) =>
            ReloadAsync(vm => TradesService.LoadStrategyAsync(strategy, vm.CurrentSampleSize.SampleSizeType, Year));

        private Task ChangeType(SampleSizeType type) =>
            ReloadAsync(vm => TradesService.LoadTypeAsync(type, vm.CurrentSampleSize.Strategy, Year));

        private Task ChangeTimeFrame(TimeFrame timeFrame) =>
            ReloadAsync(vm => TradesService.LoadTimeFrameAsync(new TradesLoadTimeFrameRequestModel
            {
                Strategy = vm.CurrentSampleSize.Strategy,
                SampleSizeType = vm.CurrentSampleSize.SampleSizeType,
                TimeFrame = timeFrame
            }, Year));

        /// <summary>Another year, strategy, account or timeframe: its latest sample size, with the filter applied again.</summary>
        private async Task ReloadAsync(Func<TradesVM, Task<TradesVM>> load)
        {
            if (_vm is null || _loading) return; // the queries share one database context
            _loading = true;
            _vm = await load(_vm);
            ResetIndexes();
            await OnSampleSizeShownAsync();
            await ReapplyFilterAsync();
            _loading = false;
        }

        /// <summary>Whether any of the journal's four fields has text (the empty editor's markup doesn't count).</summary>
        private bool JournalHasText => CurrentBase?.Journal is { } journal
            && new[] { journal.Pre, journal.During, journal.Exit, journal.Post }.Any(ReviewSchedule.IsFilled);

        /// <summary>A journal field's panel title: its name, with a green dot when it has text.</summary>
        private static RenderFragment JournalTitle(string name, string? text) => builder =>
        {
            builder.OpenElement(0, "span");
            builder.AddAttribute(1, "style", "display:inline-flex; align-items:center; gap:8px;");
            builder.AddContent(2, name);
            if (ReviewSchedule.IsFilled(text))
            {
                builder.OpenElement(3, "span");
                builder.AddAttribute(4, "class", "app-filled-dot");
                builder.AddAttribute(5, "title", "Has text");
                builder.CloseElement();
            }
            builder.CloseElement();
        };

        private string? Sanitize(string? html) => string.IsNullOrWhiteSpace(html) ? html : HtmlSanitizer.Sanitize(html);

        /// <summary>The trade's new date is in another year, so it is now in a sample size of that year: shown there.</summary>
        private async Task FollowMovedTradeAsync(BaseTrade moved)
        {
            _vm = await TradesService.LoadSampleSizeNumberAsync(moved.SampleSizeId, Year);
            ResetIndexes();
            int index = _vm.AllTradesInSampleSize.FindIndex(t => t is BaseTrade trade && trade.Id == moved.Id);
            if (index >= 0) _tradeIndex = index;
            await OnSampleSizeShownAsync();
            await ReapplyFilterAsync(stayOnTrade: true);
            Snackbar.Add($"The trade is now in a sample size of {_tradingYears.YearOf(moved.Date)}.", Severity.Info);
        }

        private async Task UpdateAsync()
        {
            if (_vm is null || CurrentBase is null) return;
            _saving = true;
            try
            {
                switch (_activeTab)
                {
                    case 0:
                        RecalculateOutcome(); // a trade saved from here always carries its determined outcome
                        int sampleSizeId = CurrentBase.SampleSizeId;
                        await TradesService.UpdateTradeDataAsync(CurrentBase);
                        if (CurrentBase.SampleSizeId != sampleSizeId) await FollowMovedTradeAsync(CurrentBase);
                        break;
                    case 1:
                        await TradesService.UpdateResearchData(new UpdateResearchDataModel
                        {
                            Strategy = _vm.CurrentSampleSize.Strategy,
                            Data = JsonConvert.SerializeObject(CurrentTradeObj)
                        });
                        break;
                    case 2:
                        if (CurrentBase.Journal is { } journal)
                        {
                            journal.Pre = Sanitize(journal.Pre);
                            journal.During = Sanitize(journal.During);
                            journal.Exit = Sanitize(journal.Exit);
                            journal.Post = Sanitize(journal.Post);
                            await TradesService.UpdateJournalAsync(journal);
                        }
                        break;
                    case 3:
                        if (_vm.CurrentSampleSize.Review is { } review)
                        {
                            review.First = Sanitize(review.First);
                            review.Second = Sanitize(review.Second);
                            review.Third = Sanitize(review.Third);
                            review.Forth = Sanitize(review.Forth);
                            review.Summary = Sanitize(review.Summary);
                            await TradesService.UpdateReviewAsync(review);

                            // What is still to do may have changed; the panels stay as they are (the one you wrote stays open).
                            await LoadDueReviewAsync();
                        }
                        break;
                }
                Snackbar.Add("Updated.", Severity.Success);
            }
            catch (Exception ex)
            {
                Snackbar.Add($"Error while updating: {ex.Message}", Severity.Error);
            }
            finally
            {
                _saving = false;
            }
        }

        // A <label for="..."> wrapping a MudButton doesn't reliably forward its click to the hidden
        // <InputFile> (a nested interactive element breaks the browser's native label-forwarding), so
        // the button click asks JS to click the file input directly instead.
        private Task TriggerUpload() => JS.InvokeVoidAsync("triggerFileInputClick", "uploadMoreInput").AsTask();

        private async Task OnUploadMoreScreenshots(InputFileChangeEventArgs e)
        {
            if (CurrentBase is null) return;
            _saving = true;
            try
            {
                // Uploaded, saved and shown by date, the oldest first - like in the New trade dialog (they follow the screenshots already there).
                var files = ScreenshotOrder.OldestFirst(e.GetMultipleFiles(20));
                var formFiles = await Task.WhenAll(files.Select(f => BrowserFileFormFile.CreateAsync(f, MaxFileSizeBytes)));
                var trade = CurrentBase;
                var added = await TradesService.UploadScreenshotsAsync(trade.Id, formFiles.Cast<Microsoft.AspNetCore.Http.IFormFile>().ToArray());
                // The trade is tracked, so they may already be in its list; never twice.
                foreach (var screenshot in added)
                    if (!trade.Screenshots.Any(s => s.Id == screenshot.Id)) trade.Screenshots.Add(screenshot);
                TradeScreenshots.Sort(trade.Screenshots);
                Snackbar.Add("Screenshots uploaded.", Severity.Success);
            }
            catch (Exception ex)
            {
                Snackbar.Add($"Error while uploading: {ex.Message}", Severity.Error);
            }
            finally
            {
                _saving = false;
            }
        }

        /// <summary>
        /// Deletes the screenshot on show, with its image, after asking. The screenshot is identified by its id, taken
        /// before the dialog opens.
        /// </summary>
        private async Task ConfirmDeleteScreenshotAsync()
        {
            if (CurrentBase is not { } trade || _screenshotIndex < 0 || _screenshotIndex >= trade.Screenshots.Count) return;

            int position = _screenshotIndex;
            int count = trade.Screenshots.Count;
            var screenshot = trade.Screenshots[position];

            bool? confirmed = await DialogService.ShowMessageBoxAsync(
                $"Delete screenshot {position + 1} of {count}?",
                $"{screenshot.FileName} is deleted from this trade. This cannot be undone.",
                yesText: "Delete", cancelText: "Cancel");

            if (confirmed != true) return;

            _saving = true;
            try
            {
                await ScreenshotService.DeleteAsync(trade.Id, screenshot.Id);

                trade.Screenshots.RemoveAll(s => s.Id == screenshot.Id);
                // Only the trade that was on show is updated on screen (it is the one the screenshot belonged to).
                if (CurrentBase?.Id == trade.Id)
                    _screenshotIndex = Math.Max(0, Math.Min(position, trade.Screenshots.Count - 1));

                Snackbar.Add("Screenshot deleted.", Severity.Success);
            }
            catch (Exception ex)
            {
                Snackbar.Add($"Error while deleting the screenshot: {ex.Message}", Severity.Error);
            }
            finally
            {
                _saving = false;
            }
        }

        private async Task ConfirmDeleteAsync()
        {
            if (_vm is null || CurrentBase is null) return;

            bool? confirmed = await DialogService.ShowMessageBoxAsync(
                "Are you sure?",
                "All data including screenshots will be gone.",
                yesText: "Yes", cancelText: "Cancel");

            if (confirmed != true) return;

            _saving = true;
            try
            {
                await TradesService.DeleteTrade(new DeleteTradeRequestModel { Id = CurrentBase.Id, Strategy = _vm.CurrentSampleSize.Strategy });
                Snackbar.Add("Trade deleted.", Severity.Success);
                _vm = await TradesService.InitializeTradesViewModelAsync(Year);
                ResetIndexes();
                await OnSampleSizeShownAsync();
                await ReapplyFilterAsync();
            }
            catch (Exception ex)
            {
                Snackbar.Add($"Error while deleting: {ex.Message}", Severity.Error);
            }
            finally
            {
                _saving = false;
            }
        }
    }
}
