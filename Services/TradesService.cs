using DataAccess.Repository.IRepository;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Models;
using Models.RequestModels;
using Microsoft.EntityFrameworkCore;
using Models.Screenshots;
using Models.Trades;
using Models.ViewModels;
using Newtonsoft.Json;
using SharedEnums.Enums;
using System.Diagnostics;
using TradingTools.Blazor.Services.AddOns;
using TradingTools.Blazor.Services.Interfaces;
using TradingTools.Blazor.Services.Reviews;
using TradingTools.Blazor.Services.Screenshots;
using TradingTools.Blazor.Services.Settings;
using TradingTools.Blazor.Services.Validation;
using Utilities.Trade;

namespace TradingTools.Blazor.Services
{
    public class TradesService(
        IUnitOfWork unitOfWork,
        IWebHostEnvironment webHostEnvironment,
        DeleteTradeService deleteTradeService,
        ITradeValidationMonitor validationMonitor,
        ITradeAddOnStore addOnStore,
        DataAccess.Data.ApplicationDbContext db,
        ISettingsService settings) : ITradesService
    {
        private readonly ISettingsService _settings = settings;
        private readonly IUnitOfWork _unitOfWork = unitOfWork;
        private readonly ITradeAddOnStore _addOnStore = addOnStore;
        private readonly DataAccess.Data.ApplicationDbContext _db = db;
        private readonly IWebHostEnvironment webHostEnvironment = webHostEnvironment;
        private readonly DeleteTradeService _deleteTradeService = deleteTradeService;
        private readonly ITradeValidationMonitor _validationMonitor = validationMonitor;
        private readonly TradesVM _tradesVM = new();

        private async Task<SampleSizeYears> LoadYearsAsync() => await SampleSizeYears.LoadAsync(_db, await _settings.GetYearsAsync());

        public async Task<TradesVM> LoadTypeAsync(SampleSizeType sampleSizeType, Strategy strategy, int? year)
        {
            var sampleSizes = await GetAllSampleSizes();
            bool traded = sampleSizes.Any(s => s.SampleSizeType == sampleSizeType && s.Strategy == strategy);

            // A strategy the account never traded: the latest one it did.
            return await ShowLatestAsync(sampleSizes, sampleSizeType, traded ? strategy : null, timeFrame: null, year);
        }

        public async Task<TradesVM> LoadStrategyAsync(Strategy strategy, SampleSizeType sampleSizeType, int? year) =>
            await ShowLatestAsync(await GetAllSampleSizes(), sampleSizeType, strategy, timeFrame: null, year);

        public async Task<TradesVM> LoadTimeFrameAsync(TradesLoadTimeFrameRequestModel requestModel, int? year) =>
            await ShowLatestAsync(await GetAllSampleSizes(), requestModel.SampleSizeType, requestModel.Strategy, requestModel.TimeFrame, year);

        public async Task<TradesVM> LoadSampleSizeNumberAsync(int sampleSizeId, int? year)
        {
            var sampleSizes = await GetAllSampleSizes();
            var years = await LoadYearsAsync();

            // Opened from a link, it may be one of another year than the selected one.
            if (!years.IsIn(sampleSizeId, year)) year = years.YearOf(sampleSizeId);

            await ShowAsync(sampleSizes, years, sampleSizes.First(s => s.Id == sampleSizeId), year);
            return _tradesVM;
        }

        /// <summary>
        /// The page's first view: the latest trade of the default account (Settings) in the year. The year, type, strategy
        /// and timeframe can still be changed on the page. Falls back to the account of the latest trade while the
        /// default account has none yet.
        /// </summary>
        public async Task<TradesVM> InitializeTradesViewModelAsync(int? year)
        {
            var sampleSizes = await GetAllSampleSizes();
            var account = await _settings.GetDefaultAccountAsync();
            if (sampleSizes.Count > 0 && !sampleSizes.Any(s => s.SampleSizeType == account)) account = sampleSizes[^1].SampleSizeType;

            return await ShowLatestAsync(sampleSizes, account, strategy: null, timeFrame: null, year);
        }

        /// <summary>
        /// Shows the latest sample size of the selection in the year. A strategy or timeframe that is null isn't chosen: the
        /// latest one is taken. Without trades in the year the page is empty, with the selection kept to choose another.
        /// </summary>
        private async Task<TradesVM> ShowLatestAsync(List<SampleSize> sampleSizes, SampleSizeType type, Strategy? strategy, TimeFrame? timeFrame, int? year)
        {
            var years = await LoadYearsAsync();
            var matching = sampleSizes
                .Where(s => s.SampleSizeType == type && (strategy is null || s.Strategy == strategy) && (timeFrame is null || s.TimeFrame == timeFrame))
                .ToList();

            year = YearSelection.KeepIfOffered(year, YearsOf(sampleSizes, years, type), years.CurrentYear);
            var latest = matching.LastOrDefault(s => years.IsIn(s.Id, year));
            await ShowAsync(sampleSizes, years, latest ?? new SampleSize
            {
                SampleSizeType = type,
                Strategy = strategy ?? matching.LastOrDefault()?.Strategy ?? Strategy.SRS,
                TimeFrame = timeFrame ?? matching.LastOrDefault()?.TimeFrame ?? TimeFrame.M15
            }, year);

            return _tradesVM;
        }

        /// <param name="current">The sample size to show; one that isn't saved (id 0) stands for a selection without trades.</param>
        private async Task ShowAsync(List<SampleSize> sampleSizes, SampleSizeYears years, SampleSize current, int? year)
        {
            var ofAccount = sampleSizes.Where(s => s.SampleSizeType == current.SampleSizeType).ToList();
            var ofStrategy = ofAccount.Where(s => s.Strategy == current.Strategy).ToList();

            _tradesVM.Year = year;
            _tradesVM.Years = YearsOf(sampleSizes, years, current.SampleSizeType);
            _tradesVM.CurrentSampleSize = current;
            _tradesVM.SampleSizes = [.. ofStrategy.Where(s => s.TimeFrame == current.TimeFrame && years.IsIn(s.Id, year))];

            // Of all years, so a strategy or timeframe can also be chosen while the year has no trades of it yet.
            _tradesVM.AvailableStrategies = [.. ofAccount.Select(s => s.Strategy).Append(current.Strategy).Distinct().Order()];
            _tradesVM.AvailableTimeframes = [.. ofStrategy.Select(s => s.TimeFrame).Append(current.TimeFrame).Distinct().Order()];

            if (current.Id == 0) _tradesVM.AllTradesInSampleSize = [];
            else await SetCurrentTrade();
        }

        private static List<int> YearsOf(List<SampleSize> sampleSizes, SampleSizeYears years, SampleSizeType type) =>
            YearSelection.Options(years.Of(sampleSizes.Where(s => s.SampleSizeType == type).Select(s => s.Id)), years.CurrentYear);

        public TradesVM InitializeNewTradeTradesViewModel()
        {
            return new();
        }

        public async Task UpdateTradeDataAsync(BaseTrade tradeData)
        {
            await _unitOfWork.BaseTrade.UpdateAsync(tradeData);
            await _addOnStore.StageReplaceAsync(tradeData.Id, tradeData.AddOns);
            var undoMove = await StageMoveToItsYearAsync(tradeData.Id);
            try
            {
                await _unitOfWork.SaveAsync();
            }
            catch
            {
                undoMove?.Invoke();
                throw;
            }

            tradeData.SampleSizeId = (await _db.BaseTrades.FindAsync(tradeData.Id))!.SampleSizeId;
            tradeData.SortAddOns(); // new add-ons now have their ids
            _validationMonitor.RequestValidation();
        }

        /// <summary>
        /// A sample size holds the trades of one year. When the trade's date was changed to another trading year, it goes where a
        /// new trade of that date would (see <see cref="NewTradeService"/>): to the year's last sample size, or a new one when
        /// that is full or the year has none. A sample size left without trades is deleted, as when its last trade is deleted.
        /// Only stages the changes; they are saved together with the trade.
        /// </summary>
        /// <returns>Takes the staged move back, for when saving fails; null when the trade stays where it is.</returns>
        private async Task<Action?> StageMoveToItsYearAsync(int tradeId)
        {
            var trade = (await _db.BaseTrades.FindAsync(tradeId))!;
            var tradingYears = await _settings.GetYearsAsync();
            int year = tradingYears.YearOf(trade.Date);
            if (year == tradingYears.YearOf(_db.Entry(trade).Property(t => t.Date).OriginalValue)) return null;

            var old = await _db.SampleSizes.Include(s => s.Review).FirstAsync(s => s.Id == trade.SampleSizeId);
            var alike = await _db.SampleSizes
                .Where(s => s.SampleSizeType == old.SampleSizeType && s.Strategy == old.Strategy && s.TimeFrame == old.TimeFrame)
                .OrderBy(s => s.Id)
                .ToListAsync();
            var ids = alike.Select(s => s.Id).ToList();
            var others = await _db.BaseTrades.AsNoTracking()
                .Where(t => ids.Contains(t.SampleSizeId) && t.Id != tradeId)
                .Select(t => new { t.SampleSizeId, t.Date })
                .ToListAsync();

            var years = new SampleSizeYears(others.Select(t => (t.SampleSizeId, t.Date)), tradingYears);
            bool alone = others.All(t => t.SampleSizeId != old.Id);
            var target = alike.LastOrDefault(s => years.YearOf(s.Id) == year);
            if (target is not null && others.Count(t => t.SampleSizeId == target.Id) >= ReviewSchedule.TradesPerSampleSize) target = null;
            if (target == old || (target is null && alone)) return null;

            bool isNew = target is null;
            target ??= new SampleSize { SampleSizeType = old.SampleSizeType, Strategy = old.Strategy, TimeFrame = old.TimeFrame, Review = new Review() };
            if (isNew) _db.SampleSizes.Add(target);
            trade.SampleSize = target;
            _db.ChangeTracker.DetectChanges();

            if (alone)
            {
                _db.SampleSizes.Remove(old);
                if (old.Review is not null) _db.Remove(old.Review);
            }

            return () =>
            {
                if (alone)
                {
                    if (old.Review is not null) _db.Entry(old.Review).State = EntityState.Unchanged;
                    _db.Entry(old).State = EntityState.Unchanged;
                }
                trade.SampleSize = old;
                _db.ChangeTracker.DetectChanges();
                if (isNew)
                {
                    var review = target.Review!;
                    _db.Entry(target).State = EntityState.Detached;
                    _db.Entry(review).State = EntityState.Detached;
                }
            };
        }

        public async Task UpdateResearchData([FromBody] UpdateResearchDataModel updateResearchData)
        {
            switch (updateResearchData.Strategy)
            {
                case Strategy.SRS:
                    await UpdateSRSResearchData(updateResearchData);
                    break;

                case Strategy.BrunchBreak:
                    await UpdateBrunchBreakResearchData(updateResearchData);
                    break;

                case Strategy.Espresso:
                    await UpdateEspressoResearchData(updateResearchData);
                    break;
            }
            _validationMonitor.RequestValidation();
        }

        private async Task UpdateEspressoResearchData(UpdateResearchDataModel updateResearchData)
        {
            Espresso espresso = JsonConvert.DeserializeObject<Espresso>(updateResearchData.Data!)!;
            await _unitOfWork.Espresso.UpdateAsync(espresso);
            await _unitOfWork.SaveAsync();
        }

        private async Task UpdateBrunchBreakResearchData(UpdateResearchDataModel updateResearchData)
        {
            BrunchBreak brunchBreak = JsonConvert.DeserializeObject<BrunchBreak>(updateResearchData.Data!)!;
            await _unitOfWork.BrunchBreak.UpdateAsync(brunchBreak);
            await _unitOfWork.SaveAsync();
        }

        private async Task UpdateSRSResearchData(UpdateResearchDataModel updateResearchData)
        {
            SRS srs = JsonConvert.DeserializeObject<SRS>(updateResearchData.Data!)!;
            await _unitOfWork.SRS.UpdateAsync(srs);
            await _unitOfWork.SaveAsync();
        }

        public async Task UpdateReviewAsync(Review review)
        {
            await _unitOfWork.Review.UpdateAsync(review);
            await _unitOfWork.SaveAsync();
        }

        public async Task UpdateJournalAsync(Journal journal)
        {
            await _unitOfWork.Journal.UpdateAsync(journal);
            await _unitOfWork.SaveAsync();
        }

        #region Helper Methods - General

        private static T WithSortedAddOns<T>(T trade) where T : BaseTrade
        {
            trade.SortAddOns();
            TradeScreenshots.Sort(trade.Screenshots);
            return trade;
        }

        private async Task<List<SampleSize>> GetAllSampleSizes()
        {
            return [.. (await _unitOfWork.SampleSize
                .GetAllAsync(sampleSize => sampleSize.SampleSizeType != SampleSizeType.Research, includeProperties: "Review")
                ).OrderBy(sampleSize => sampleSize.Id)];
        }

        private async Task SetCurrentTrade()
        {
            switch (_tradesVM.CurrentSampleSize.Strategy)
            {
                case Strategy.SRS:
                    await SetSRSCurrentTrade();
                    break;

                case Strategy.BrunchBreak:
                    await SetBrunchBreakCurrentTrade();
                    break;

                case Strategy.Espresso:
                    await SetEspressoCurrentTrade();
                    break;
                default:
                    throw new ArgumentException($"Strategy {_tradesVM.CurrentSampleSize.Strategy.ToString()} not implemented in {nameof(TradesService)}.{nameof(SetCurrentTrade)}");
            }
        }

        private async Task SetEspressoCurrentTrade()
        {
            _tradesVM.AllTradesInSampleSize = [.. (await _unitOfWork.Espresso.GetAllAsync(trade => trade.SampleSizeId == _tradesVM.CurrentSampleSize.Id,
                                                                                            includeProperties: "Journal," + TradeAddOns.Include + "," + nameof(BaseTrade.Screenshots))).OrderBy(t => t.Id).Select(t => WithSortedAddOns(t)).Cast<object>()];

            _tradesVM.CurrentTrade = _tradesVM.AllTradesInSampleSize.Last() as BaseTrade;
            _tradesVM.EspressoTrade = _tradesVM.AllTradesInSampleSize.Last() as Espresso;
        }

        private async Task SetBrunchBreakCurrentTrade()
        {
            _tradesVM.AllTradesInSampleSize = [.. (await _unitOfWork.BrunchBreak.GetAllAsync(trade => trade.SampleSizeId == _tradesVM.CurrentSampleSize.Id,
                                                                                            includeProperties: "Journal," + TradeAddOns.Include + "," + nameof(BaseTrade.Screenshots))).OrderBy(t => t.Id).Select(t => WithSortedAddOns(t)).Cast<object>()];

            _tradesVM.CurrentTrade = _tradesVM.AllTradesInSampleSize.Last() as BaseTrade;
            _tradesVM.BrunchBreakTrade = _tradesVM.AllTradesInSampleSize.Last() as BrunchBreak;
        }

        private async Task SetSRSCurrentTrade()
        {
            _tradesVM.AllTradesInSampleSize = [.. (await _unitOfWork.SRS.GetAllAsync(trade => trade.SampleSizeId == _tradesVM.CurrentSampleSize.Id,
                                                                                            includeProperties: "Journal," + TradeAddOns.Include + "," + nameof(BaseTrade.Screenshots))).OrderBy(t => t.Id).Select(t => WithSortedAddOns(t)).Cast<object>()];

            _tradesVM.CurrentTrade = _tradesVM.AllTradesInSampleSize.Last() as BaseTrade;
            _tradesVM.SRSTrade = _tradesVM.AllTradesInSampleSize.Last() as SRS;
        }

        #endregion

        public async Task DeleteTrade(DeleteTradeRequestModel deleteTradeRequest)
        {
            // The Trades page keeps the trades it loaded tracked for the whole circuit, while
            // DeleteTradeService (shared with the Razor Pages app, which got a fresh context per request)
            // loads its own untracked copy and removes that - EF refuses a second instance with the same
            // key. The page reloads everything after a delete, so nothing tracked is still needed.
            _db.ChangeTracker.Clear();
            await _deleteTradeService.DeleteTrade(deleteTradeRequest.Strategy, deleteTradeRequest.Id, webHostEnvironment.WebRootPath);
            _validationMonitor.RequestValidation();
        }

        public async Task<List<Screenshot>> UploadScreenshotsAsync(int tradeId, IFormFile[] files)
        {
            if (!await _db.Set<BaseTrade>().AnyAsync(t => t.Id == tradeId)) throw new ArgumentException($"Trade with ID {tradeId} not found.");

            // After the ones the trade has, in the order given.
            var positions = await _db.Screenshots.Where(s => s.BaseTradeId == tradeId).Select(s => s.Position).ToListAsync();
            int next = positions.Count == 0 ? 0 : positions.Max() + 1;

            var added = await TradeScreenshots.FromFilesAsync(files, next);
            foreach (var screenshot in added)
            {
                screenshot.BaseTradeId = tradeId;
                _db.Screenshots.Add(screenshot);
            }
            await _db.SaveChangesAsync();
            TradeScreenshots.ReleaseImages(_db, added);

            return added;
        }

        /// <summary>
        /// The trades of a strategy, account and timeframe that match the filter (dates, symbol, result), across all their sample sizes, oldest
        /// first. Each comes with its sample size (and that one's review), since the trades no longer share one.
        /// </summary>
        public async Task<List<object>> LoadFilteredTradesAsync(Strategy strategy, SampleSizeType sampleSizeType, TimeFrame timeFrame, TradeFilter filter)
        {
            if (!filter.IsSet || filter.IsBackwards) return [];

            const string include = "Journal,SampleSize,SampleSize.Review," + TradeAddOns.Include + "," + nameof(BaseTrade.Screenshots);
            // The dates narrow the query; the symbol and the result are checked by the filter itself.
            DateOnly? from = filter.EffectiveFrom, to = filter.EffectiveTo;
            var spreads = await _settings.GetSpreadsAsync();

            async Task<List<object>> Load<T>(DataAccess.Repository.IRepository.IRepository<T> repository) where T : BaseTrade =>
                [.. filter.Apply(await repository.GetAllAsync(
                        t => t.SampleSize!.Strategy == strategy && t.SampleSize.SampleSizeType == sampleSizeType && t.SampleSize.TimeFrame == timeFrame
                             && (from == null || t.Date >= from) && (to == null || t.Date <= to),
                        include), spreads)
                    .Select(WithSortedAddOns).Cast<object>()];

            return strategy switch
            {
                Strategy.SRS => await Load(_unitOfWork.SRS),
                Strategy.Espresso => await Load(_unitOfWork.Espresso),
                Strategy.BrunchBreak => await Load(_unitOfWork.BrunchBreak),
                _ => []
            };
        }

        public async Task<bool> SampleSizeExistsAsync(int sampleSizeId) =>
            await _unitOfWork.SampleSize.GetAsync(s => s.Id == sampleSizeId && s.SampleSizeType != SampleSizeType.Research) is not null;

        public async Task<int?> GetSampleSizeIdOfTradeAsync(int tradeId) =>
            (await _unitOfWork.BaseTrade.GetAsync(t => t.Id == tradeId))?.SampleSizeId;
    }
}
