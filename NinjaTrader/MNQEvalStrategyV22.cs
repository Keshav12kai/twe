// =============================================================================
// MNQ PROP FIRM EVAL STRATEGY v2.2 — NinjaTrader 8 (NinjaScript)
// Regime-Adaptive: Mean Reversion + Trend Following
// Target: $3,000 | Max DD: $2,000 | MNQ ($2/point)
//
// 1:1 conversion from TradingView Pine Script v5
// =============================================================================

#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Data;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.Indicators;
using NinjaTrader.NinjaScript.DrawingTools;
#endregion

namespace NinjaTrader.NinjaScript.Strategies
{
    public class MNQEvalStrategyV22 : Strategy
    {
        // =====================================================================
        // INDICATOR REFERENCES
        // =====================================================================
        private RSI rsi14;
        private RSI rsi7;
        private EMA emaFast;
        private EMA emaMid;
        private EMA emaSlow;
        private Bollinger bb;
        private ATR atrFast;
        private ATR atrSlow;
        private ROC roc10;

        // =====================================================================
        // VWAP STATE (reset each session)
        // =====================================================================
        private double cumVol;
        private double cumTpVol;
        private double cumTp2Vol;
        private double vwapVal;
        private double vwapStd;
        private double vwapZ;

        // =====================================================================
        // TRADE MANAGEMENT STATE
        // =====================================================================
        private int consecLosses;
        private int barsSinceTrade;
        private int lastClosedTradeCount;
        private DateTime lastSessionDate;

        // =====================================================================
        // ENTRY PRICE TRACKING (for manual trailing stop logic)
        // =====================================================================
        private double entryPrice;
        private string activeSignalName;
        private double trailStopPrice;
        private bool trailActivated;

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description = "MNQ Prop Firm Eval Strategy v2.2 — Regime-Adaptive Mean Reversion + Trend Following";
                Name = "MNQEvalStrategyV22";
                Calculate = Calculate.OnBarClose;          // calc_on_every_tick=false
                EntriesPerDirection = 1;                   // pyramiding=0
                EntryHandling = EntryHandling.AllEntries;
                IsExitOnSessionCloseStrategy = true;
                ExitOnSessionCloseSeconds = 30;
                IsFillLimitOnTouch = false;
                MaximumBarsLookBack = MaximumBarsLookBack.TwoHundredFiftySix;
                OrderFillResolution = OrderFillResolution.Standard;
                Slippage = 1;                              // slippage=1
                StartBehavior = StartBehavior.WaitUntilFlat;
                TimeInForce = TimeInForce.Gtc;
                TraceOrders = false;
                RealtimeErrorHandling = RealtimeErrorHandling.StopCancelClose;
                StopTargetHandling = StopTargetHandling.PerEntryExecution;
                BarsRequiredToTrade = 60;
                IsInstantiatedOnEachOptimizationIteration = true;

                // --- Regime Detection ---
                RegimeLookback = 25;
                ErMrThresh = 0.25;
                ErTrThresh = 0.45;
                RegimeScoreMin = 3.0;

                // --- Mean Reversion ---
                VwapZThresh = 1.2;
                RsiOs = 35;
                RsiOb = 65;
                BbPeriod = 20;
                BbStdDev = 2.0;
                MrStop = 7.0;
                MrTarget = 11.0;
                MrTrailAct = 6.0;

                // --- Trend Following ---
                EmaFastPeriod = 8;
                EmaMidPeriod = 21;
                EmaSlowPeriod = 55;
                PullbackPct = 0.3;
                TrStop = 10.0;
                TrTarget = 25.0;
                TrTrailAct = 10.0;

                // --- Risk Management ---
                TrailDist = 4.0;
                MaxConsecLoss = 3;
                MinBarsBetween = 3;

                // --- Session Filter ---
                UseSessionFilter = true;
                SessionStart1 = "09:30";
                SessionEnd1 = "10:00";
                SessionStart2 = "10:00";
                SessionEnd2 = "14:00";
                SessionStart3 = "14:00";
                SessionEnd3 = "16:00";

                // --- Quantity ---
                DefaultQuantity = 3;
            }
            else if (State == State.Configure)
            {
                // No additional data series needed — everything on primary
            }
            else if (State == State.DataLoaded)
            {
                rsi14 = RSI(Close, 14, 3);
                rsi7 = RSI(Close, 7, 3);
                emaFast = EMA(Close, EmaFastPeriod);
                emaMid = EMA(Close, EmaMidPeriod);
                emaSlow = EMA(Close, EmaSlowPeriod);
                bb = Bollinger(Close, BbStdDev, BbPeriod);
                atrFast = ATR(5);
                atrSlow = ATR(20);
                roc10 = ROC(Close, 10);

                AddChartIndicator(emaFast);
                AddChartIndicator(emaMid);
                AddChartIndicator(emaSlow);
                AddChartIndicator(bb);

                // Init state
                cumVol = 0;
                cumTpVol = 0;
                cumTp2Vol = 0;
                consecLosses = 0;
                barsSinceTrade = 999;
                lastClosedTradeCount = 0;
                lastSessionDate = DateTime.MinValue;
                entryPrice = 0;
                activeSignalName = "";
                trailStopPrice = 0;
                trailActivated = false;
            }
        }

        protected override void OnBarUpdate()
        {
            if (CurrentBar < BarsRequiredToTrade)
                return;

            barsSinceTrade++;

            // =================================================================
            // NEW SESSION DETECTION — reset VWAP accumulators
            // =================================================================
            DateTime barDate = Time[0].Date;
            if (barDate != lastSessionDate)
            {
                cumVol = 0;
                cumTpVol = 0;
                cumTp2Vol = 0;
                lastSessionDate = barDate;

                // Pine: consec_losses := math.max(0, consec_losses - 1)
                consecLosses = Math.Max(0, consecLosses - 1);
            }

            // =================================================================
            // VWAP CALCULATION
            // =================================================================
            double tp = (High[0] + Low[0] + Close[0]) / 3.0;
            double vol = Volume[0];
            cumVol += vol;
            cumTpVol += tp * vol;
            cumTp2Vol += tp * tp * vol;

            vwapVal = cumVol > 0 ? cumTpVol / cumVol : Close[0];
            double vwapVar = cumVol > 0 ? Math.Max(cumTp2Vol / cumVol - vwapVal * vwapVal, 0) : 0;
            vwapStd = Math.Sqrt(vwapVar);
            vwapZ = vwapStd > 0.01 ? (Close[0] - vwapVal) / vwapStd : 0;

            // =================================================================
            // REGIME DETECTION
            // =================================================================
            double er = EfficiencyRatio(Close, RegimeLookback);
            double autocorr = Autocorrelation(Close, RegimeLookback, 1);
            double atrRatio = atrSlow[0] > 0 ? atrFast[0] / atrSlow[0] : 1.0;

            // Regime scoring
            double mrScore = 0;
            double trScore = 0;

            mrScore += er < 0.25 ? 2.0 : er < 0.40 ? 1.0 : 0.0;
            trScore += er > 0.45 ? 2.0 : er > 0.35 ? 1.0 : 0.0;

            mrScore += autocorr < -0.10 ? 3.0 : autocorr < -0.03 ? 1.5 : 0.0;
            trScore += autocorr > 0.10 ? 3.0 : autocorr > 0.03 ? 1.5 : 0.0;

            mrScore += atrRatio < 0.80 ? 1.5 : 0.0;
            trScore += atrRatio > 1.20 ? 1.5 : atrRatio > 1.05 ? 0.75 : 0.0;

            bool isMeanRevert = mrScore >= RegimeScoreMin && mrScore > trScore + 1.0;
            bool isTrending = trScore >= RegimeScoreMin && trScore > mrScore + 1.0;

            // =================================================================
            // SIGNAL INDICATORS (already computed via NinjaTrader indicator refs)
            // =================================================================
            double rsiVal = rsi14[0];
            double rsiFast = rsi7[0];
            double bbUpper = bb.Upper[0];
            double bbLower = bb.Lower[0];
            double bbMid = bb.Middle[0];
            double rocVal = roc10[0];

            // =================================================================
            // SESSION FILTER
            // =================================================================
            bool inSession = true;
            if (UseSessionFilter)
            {
                // Times are in Eastern Time; NinjaTrader chart should be set to
                // the exchange time zone (ET for MNQ).
                TimeSpan barTime = Time[0].TimeOfDay;
                TimeSpan s1Start = TimeSpan.Parse(SessionStart1);
                TimeSpan s1End = TimeSpan.Parse(SessionEnd1);
                TimeSpan s2Start = TimeSpan.Parse(SessionStart2);
                TimeSpan s2End = TimeSpan.Parse(SessionEnd2);
                TimeSpan s3Start = TimeSpan.Parse(SessionStart3);
                TimeSpan s3End = TimeSpan.Parse(SessionEnd3);

                bool inOpen = barTime >= s1Start && barTime < s1End;
                bool inMidday = barTime >= s2Start && barTime < s2End;
                bool inClose = barTime >= s3Start && barTime < s3End;
                inSession = inOpen || inMidday || inClose;
            }

            // =================================================================
            // MEAN REVERSION SIGNALS
            // =================================================================

            // MR LONG
            bool mrLongZ = vwapZ < -VwapZThresh;
            bool mrLongBb = Close[0] <= bbLower || Close[0] <= bbLower + (bbMid - bbLower) * 0.1;

            double mrLongConf = 0;
            mrLongConf += mrLongZ ? Math.Min(0.30, (Math.Abs(vwapZ) - 0.8) * 0.15) : 0;
            mrLongConf += rsiVal < 35 ? 0.20 : rsiVal < 45 ? 0.10 : 0;
            mrLongConf += Close[0] <= bbLower ? 0.15 : mrLongBb ? 0.08 : 0;
            mrLongConf += rsiFast < 25 ? 0.15 : 0;
            mrLongConf += (Close[0] > Close[1] && Close[1] < Close[2]) ? 0.10 : 0;

            bool mrLong = isMeanRevert && mrLongZ && mrLongConf >= 0.25;

            // MR SHORT
            bool mrShortZ = vwapZ > VwapZThresh;
            bool mrShortBb = Close[0] >= bbUpper || Close[0] >= bbUpper - (bbUpper - bbMid) * 0.1;

            double mrShortConf = 0;
            mrShortConf += mrShortZ ? Math.Min(0.30, (vwapZ - 0.8) * 0.15) : 0;
            mrShortConf += rsiVal > 65 ? 0.20 : rsiVal > 55 ? 0.10 : 0;
            mrShortConf += Close[0] >= bbUpper ? 0.15 : mrShortBb ? 0.08 : 0;
            mrShortConf += rsiFast > 75 ? 0.15 : 0;
            mrShortConf += (Close[0] < Close[1] && Close[1] > Close[2]) ? 0.10 : 0;

            bool mrShort = isMeanRevert && mrShortZ && mrShortConf >= 0.25;

            // =================================================================
            // TREND SIGNALS
            // =================================================================

            bool emaBull = emaFast[0] > emaMid[0] && emaMid[0] > emaSlow[0];
            bool emaBear = emaFast[0] < emaMid[0] && emaMid[0] < emaSlow[0];

            double distToFastPct = Math.Abs(Close[0] - emaFast[0]) / Close[0] * 100;
            double distToMidPct = Math.Abs(Close[0] - emaMid[0]) / Close[0] * 100;

            bool pullbackToFast = distToFastPct < PullbackPct;
            bool pullbackToMid = distToMidPct < 0.5;

            // Trend LONG
            double trLongConf = 0;
            trLongConf += emaBull && (pullbackToFast || pullbackToMid) ? 0.30 : 0;
            trLongConf += pullbackToFast && Close[0] > emaFast[0] ? 0.15 : 0;
            trLongConf += rocVal > 0.1 ? 0.15 : 0;
            trLongConf += (emaFast[0] - emaSlow[0]) / emaSlow[0] * 100 > 0.2 ? 0.10 : 0;
            trLongConf += Low[0] > LowestLow(5, 1) ? 0.10 : 0;

            bool trLong = isTrending && emaBull && (pullbackToFast || pullbackToMid) && trLongConf >= 0.35;

            // Trend SHORT
            double trShortConf = 0;
            trShortConf += emaBear && (pullbackToFast || pullbackToMid) ? 0.30 : 0;
            trShortConf += pullbackToFast && Close[0] < emaFast[0] ? 0.15 : 0;
            trShortConf += rocVal < -0.1 ? 0.15 : 0;
            trShortConf += (emaSlow[0] - emaFast[0]) / emaSlow[0] * 100 > 0.2 ? 0.10 : 0;
            trShortConf += High[0] < HighestHigh(5, 1) ? 0.10 : 0;

            bool trShort = isTrending && emaBear && (pullbackToFast || pullbackToMid) && trShortConf >= 0.35;

            // =================================================================
            // TRADE MANAGEMENT
            // =================================================================
            bool circuitBreaker = consecLosses >= MaxConsecLoss;
            bool canTrade = inSession && !circuitBreaker && barsSinceTrade >= MinBarsBetween;

            // =================================================================
            // TRAILING STOP MANAGEMENT (manual, mirrors Pine trail logic)
            // =================================================================
            ManageTrailingStop();

            // =================================================================
            // TRACK CONSECUTIVE LOSSES
            // =================================================================
            int currentClosedCount = SystemPerformance.AllTrades.Count;
            if (currentClosedCount > lastClosedTradeCount)
            {
                Trade lastTrade = SystemPerformance.AllTrades[currentClosedCount - 1];
                if (lastTrade.ProfitCurrency < 0)
                    consecLosses++;
                else
                    consecLosses = 0;
                lastClosedTradeCount = currentClosedCount;
            }

            // =================================================================
            // STRATEGY ENTRIES
            // =================================================================
            if (Position.MarketPosition == MarketPosition.Flat)
            {
                // Mean Reversion LONG
                if (mrLong && canTrade)
                {
                    EnterLong(DefaultQuantity, "MR_Long");
                    SetStopLoss("MR_Long", CalculationMode.Ticks, PointsToTicks(MrStop), false);
                    SetProfitTarget("MR_Long", CalculationMode.Ticks, PointsToTicks(MrTarget));
                    barsSinceTrade = 0;
                    activeSignalName = "MR_Long";
                    trailActivated = false;
                }
                // Mean Reversion SHORT
                else if (mrShort && canTrade)
                {
                    EnterShort(DefaultQuantity, "MR_Short");
                    SetStopLoss("MR_Short", CalculationMode.Ticks, PointsToTicks(MrStop), false);
                    SetProfitTarget("MR_Short", CalculationMode.Ticks, PointsToTicks(MrTarget));
                    barsSinceTrade = 0;
                    activeSignalName = "MR_Short";
                    trailActivated = false;
                }
                // Trend LONG
                else if (trLong && canTrade)
                {
                    EnterLong(DefaultQuantity, "TR_Long");
                    SetStopLoss("TR_Long", CalculationMode.Ticks, PointsToTicks(TrStop), false);
                    SetProfitTarget("TR_Long", CalculationMode.Ticks, PointsToTicks(TrTarget));
                    barsSinceTrade = 0;
                    activeSignalName = "TR_Long";
                    trailActivated = false;
                }
                // Trend SHORT
                else if (trShort && canTrade)
                {
                    EnterShort(DefaultQuantity, "TR_Short");
                    SetStopLoss("TR_Short", CalculationMode.Ticks, PointsToTicks(TrStop), false);
                    SetProfitTarget("TR_Short", CalculationMode.Ticks, PointsToTicks(TrTarget));
                    barsSinceTrade = 0;
                    activeSignalName = "TR_Short";
                    trailActivated = false;
                }
            }
        }

        // =====================================================================
        // TRAILING STOP MANAGEMENT
        // =====================================================================
        private void ManageTrailingStop()
        {
            if (Position.MarketPosition == MarketPosition.Flat)
                return;

            double avgEntry = Position.AveragePrice;
            bool isLong = Position.MarketPosition == MarketPosition.Long;
            bool isMrTrade = activeSignalName.StartsWith("MR");
            double trailActivation = isMrTrade ? MrTrailAct : TrTrailAct;

            double unrealizedPts = isLong
                ? Close[0] - avgEntry
                : avgEntry - Close[0];

            if (!trailActivated && unrealizedPts >= trailActivation)
            {
                trailActivated = true;
                trailStopPrice = isLong
                    ? Close[0] - TrailDist
                    : Close[0] + TrailDist;
            }

            if (trailActivated)
            {
                if (isLong)
                {
                    double newStop = Close[0] - TrailDist;
                    if (newStop > trailStopPrice)
                        trailStopPrice = newStop;

                    // Update the stop loss to the trailing level
                    double stopTicks = (avgEntry - trailStopPrice) / TickSize;
                    if (trailStopPrice > avgEntry)
                    {
                        // Stop is above entry — we lock in profit
                        // Use price-based stop
                        SetStopLoss(activeSignalName, CalculationMode.Price, trailStopPrice, false);
                    }
                    else if (stopTicks > 0)
                    {
                        SetStopLoss(activeSignalName, CalculationMode.Ticks, stopTicks, false);
                    }
                }
                else // Short
                {
                    double newStop = Close[0] + TrailDist;
                    if (newStop < trailStopPrice)
                        trailStopPrice = newStop;

                    double stopTicks = (trailStopPrice - avgEntry) / TickSize;
                    if (trailStopPrice < avgEntry)
                    {
                        SetStopLoss(activeSignalName, CalculationMode.Price, trailStopPrice, false);
                    }
                    else if (stopTicks > 0)
                    {
                        SetStopLoss(activeSignalName, CalculationMode.Ticks, stopTicks, false);
                    }
                }
            }
        }

        // =====================================================================
        // HELPER: Efficiency Ratio (identical to Pine version)
        // =====================================================================
        private double EfficiencyRatio(ISeries<double> src, int len)
        {
            if (CurrentBar < len)
                return 0;

            double netChange = Math.Abs(src[0] - src[len]);
            double sumChanges = 0;
            for (int j = 0; j < len; j++)
                sumChanges += Math.Abs(src[j] - src[j + 1]);

            return sumChanges > 0 ? netChange / sumChanges : 0;
        }

        // =====================================================================
        // HELPER: Autocorrelation of returns (Hurst proxy, identical to Pine)
        // =====================================================================
        private double Autocorrelation(ISeries<double> src, int len, int lag)
        {
            if (CurrentBar < len + lag + 2)
                return 0;

            // Build returns array: src[j] - src[j+1] for j = 0..len-1
            double[] returns = new double[len];
            for (int j = 0; j < len; j++)
                returns[j] = src[j] - src[j + 1];

            if (returns.Length < lag + 2)
                return 0;

            int n = returns.Length - lag;
            if (n < 3)
                return 0;

            // r1 = returns[0..n-1], r2 = returns[lag..lag+n-1]
            double mean1 = 0, mean2 = 0;
            for (int j = 0; j < n; j++)
            {
                mean1 += returns[j];
                mean2 += returns[j + lag];
            }
            mean1 /= n;
            mean2 /= n;

            double cov = 0, var1 = 0, var2 = 0;
            for (int j = 0; j < n; j++)
            {
                double d1 = returns[j] - mean1;
                double d2 = returns[j + lag] - mean2;
                cov += d1 * d2;
                var1 += d1 * d1;
                var2 += d2 * d2;
            }

            double denom = Math.Sqrt(var1 * var2);
            return denom > 0 ? cov / denom : 0;
        }

        // =====================================================================
        // HELPER: Lowest low over period, with offset
        //   Pine: ta.lowest(low, 5)[1]  →  LowestLow(5, 1)
        // =====================================================================
        private double LowestLow(int period, int offset)
        {
            if (CurrentBar < period + offset)
                return Low[0];

            double lowest = double.MaxValue;
            for (int j = offset; j < period + offset; j++)
            {
                if (Low[j] < lowest)
                    lowest = Low[j];
            }
            return lowest;
        }

        // =====================================================================
        // HELPER: Highest high over period, with offset
        //   Pine: ta.highest(high, 5)[1]  →  HighestHigh(5, 1)
        // =====================================================================
        private double HighestHigh(int period, int offset)
        {
            if (CurrentBar < period + offset)
                return High[0];

            double highest = double.MinValue;
            for (int j = offset; j < period + offset; j++)
            {
                if (High[j] > highest)
                    highest = High[j];
            }
            return highest;
        }

        // =====================================================================
        // HELPER: Convert points to ticks for MNQ
        //   MNQ tick size = 0.25, so 1 point = 4 ticks
        // =====================================================================
        private double PointsToTicks(double points)
        {
            return points / TickSize;
        }

        // =====================================================================
        // PROPERTIES — Exposed as NinjaTrader user-editable parameters
        // =====================================================================

        #region Regime Detection
        [NinjaScriptProperty]
        [Range(10, 50)]
        [Display(Name = "Regime Lookback", Order = 1, GroupName = "1. Regime Detection")]
        public int RegimeLookback { get; set; }

        [NinjaScriptProperty]
        [Range(0.05, 1.0)]
        [Display(Name = "ER Mean Revert Threshold", Order = 2, GroupName = "1. Regime Detection")]
        public double ErMrThresh { get; set; }

        [NinjaScriptProperty]
        [Range(0.05, 1.0)]
        [Display(Name = "ER Trend Threshold", Order = 3, GroupName = "1. Regime Detection")]
        public double ErTrThresh { get; set; }

        [NinjaScriptProperty]
        [Range(0.5, 10.0)]
        [Display(Name = "Min Score for Classification", Order = 4, GroupName = "1. Regime Detection")]
        public double RegimeScoreMin { get; set; }
        #endregion

        #region Mean Reversion
        [NinjaScriptProperty]
        [Range(0.1, 5.0)]
        [Display(Name = "VWAP Z-Score Threshold", Order = 1, GroupName = "2. Mean Reversion")]
        public double VwapZThresh { get; set; }

        [NinjaScriptProperty]
        [Range(5, 50)]
        [Display(Name = "RSI Oversold", Order = 2, GroupName = "2. Mean Reversion")]
        public int RsiOs { get; set; }

        [NinjaScriptProperty]
        [Range(50, 95)]
        [Display(Name = "RSI Overbought", Order = 3, GroupName = "2. Mean Reversion")]
        public int RsiOb { get; set; }

        [NinjaScriptProperty]
        [Range(5, 50)]
        [Display(Name = "Bollinger Period", Order = 4, GroupName = "2. Mean Reversion")]
        public int BbPeriod { get; set; }

        [NinjaScriptProperty]
        [Range(0.5, 5.0)]
        [Display(Name = "Bollinger Std Dev", Order = 5, GroupName = "2. Mean Reversion")]
        public double BbStdDev { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 50.0)]
        [Display(Name = "MR Stop (points)", Order = 6, GroupName = "2. Mean Reversion")]
        public double MrStop { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 100.0)]
        [Display(Name = "MR Target (points)", Order = 7, GroupName = "2. Mean Reversion")]
        public double MrTarget { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 50.0)]
        [Display(Name = "MR Trail Activation (points)", Order = 8, GroupName = "2. Mean Reversion")]
        public double MrTrailAct { get; set; }
        #endregion

        #region Trend Following
        [NinjaScriptProperty]
        [Range(2, 50)]
        [Display(Name = "EMA Fast Period", Order = 1, GroupName = "3. Trend Following")]
        public int EmaFastPeriod { get; set; }

        [NinjaScriptProperty]
        [Range(5, 100)]
        [Display(Name = "EMA Mid Period", Order = 2, GroupName = "3. Trend Following")]
        public int EmaMidPeriod { get; set; }

        [NinjaScriptProperty]
        [Range(10, 200)]
        [Display(Name = "EMA Slow Period", Order = 3, GroupName = "3. Trend Following")]
        public int EmaSlowPeriod { get; set; }

        [NinjaScriptProperty]
        [Range(0.05, 5.0)]
        [Display(Name = "Pullback % to EMA", Order = 4, GroupName = "3. Trend Following")]
        public double PullbackPct { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 50.0)]
        [Display(Name = "Trend Stop (points)", Order = 5, GroupName = "3. Trend Following")]
        public double TrStop { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 100.0)]
        [Display(Name = "Trend Target (points)", Order = 6, GroupName = "3. Trend Following")]
        public double TrTarget { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 50.0)]
        [Display(Name = "Trend Trail Activation (points)", Order = 7, GroupName = "3. Trend Following")]
        public double TrTrailAct { get; set; }
        #endregion

        #region Risk Management
        [NinjaScriptProperty]
        [Range(0.5, 20.0)]
        [Display(Name = "Trailing Stop Distance (points)", Order = 1, GroupName = "4. Risk Management")]
        public double TrailDist { get; set; }

        [NinjaScriptProperty]
        [Range(1, 20)]
        [Display(Name = "Max Consecutive Losses", Order = 2, GroupName = "4. Risk Management")]
        public int MaxConsecLoss { get; set; }

        [NinjaScriptProperty]
        [Range(1, 50)]
        [Display(Name = "Min Bars Between Trades", Order = 3, GroupName = "4. Risk Management")]
        public int MinBarsBetween { get; set; }
        #endregion

        #region Session Filter
        [NinjaScriptProperty]
        [Display(Name = "Enable Session Filter", Order = 1, GroupName = "5. Session Filter")]
        public bool UseSessionFilter { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Open Session Start (HH:mm ET)", Order = 2, GroupName = "5. Session Filter")]
        public string SessionStart1 { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Open Session End (HH:mm ET)", Order = 3, GroupName = "5. Session Filter")]
        public string SessionEnd1 { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Midday Session Start (HH:mm ET)", Order = 4, GroupName = "5. Session Filter")]
        public string SessionStart2 { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Midday Session End (HH:mm ET)", Order = 5, GroupName = "5. Session Filter")]
        public string SessionEnd2 { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Close Session Start (HH:mm ET)", Order = 6, GroupName = "5. Session Filter")]
        public string SessionStart3 { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Close Session End (HH:mm ET)", Order = 7, GroupName = "5. Session Filter")]
        public string SessionEnd3 { get; set; }
        #endregion

        #region Trade Size
        [NinjaScriptProperty]
        [Range(1, 100)]
        [Display(Name = "Default Quantity", Order = 1, GroupName = "6. Trade Size")]
        public int DefaultQuantity { get; set; }
        #endregion
    }
}
