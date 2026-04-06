# MNQ Prop Firm Eval Strategy v2.2

## Overview
Regime-Adaptive strategy combining **Mean Reversion** and **Trend Following** for MNQ (Micro E-mini Nasdaq 100).

- **Target:** $3,000
- **Max Drawdown:** $2,000
- **Instrument:** MNQ ($2/point, tick size 0.25)

## Files

| File | Description |
|------|-------------|
| `strat` | Original TradingView Pine Script v5 strategy |
| `NinjaTrader/MNQEvalStrategyV22.cs` | 1:1 NinjaTrader 8 (NinjaScript/C#) conversion |

## Strategy Logic

### Regime Detection
The strategy classifies market conditions into three regimes using a composite scoring system:

| Component | Mean Reversion Score | Trend Score |
|-----------|---------------------|-------------|
| **Efficiency Ratio** | ER < 0.25 → +2, ER < 0.40 → +1 | ER > 0.45 → +2, ER > 0.35 → +1 |
| **Autocorrelation** (Hurst proxy) | AC < -0.10 → +3, AC < -0.03 → +1.5 | AC > 0.10 → +3, AC > 0.03 → +1.5 |
| **ATR Ratio** (5/20) | Ratio < 0.80 → +1.5 | Ratio > 1.20 → +1.5, > 1.05 → +0.75 |

- **Mean Reverting**: MR score ≥ 3.0 AND MR score > TR score + 1.0
- **Trending**: TR score ≥ 3.0 AND TR score > MR score + 1.0
- **Choppy**: Neither condition met → **no trades**

### Mean Reversion Entries
Triggered only in **Mean Reversion** regime. Uses confidence scoring based on:
- VWAP Z-score exceeding threshold (±1.2)
- RSI(14) in oversold/overbought territory
- Price at Bollinger Band boundaries
- RSI(7) extremes
- Price reversal candle patterns

**Entry requires:** Z-score condition met AND confidence ≥ 0.25

### Trend Following Entries
Triggered only in **Trending** regime. Uses confidence scoring based on:
- EMA alignment (8/21/55 stacked)
- Price pulling back to fast/mid EMA
- Rate of Change momentum
- EMA spread confirmation
- Higher low (longs) / lower high (shorts) structure

**Entry requires:** EMA alignment + pullback detected AND confidence ≥ 0.35

### Exit Management

| Parameter | Mean Reversion | Trend |
|-----------|---------------|-------|
| **Stop Loss** | 7 points | 10 points |
| **Profit Target** | 11 points | 25 points |
| **Trail Activation** | 6 points | 10 points |
| **Trail Distance** | 4 points | 4 points |

### Risk Controls
- **Circuit Breaker:** Stops trading after 3 consecutive losses
- **Min Bars Between Trades:** 3 bars minimum spacing
- **Session Filter:** Only trades during defined ET windows (9:30–10:00, 10:00–14:00, 14:00–16:00)
- **New Day Reset:** Consecutive loss counter decrements by 1 each new day

## Installing in NinjaTrader 8

1. Open NinjaTrader 8
2. Go to **New → NinjaScript Editor**
3. Right-click in the editor → **New → Strategy**
4. Replace the generated code with the contents of `NinjaTrader/MNQEvalStrategyV22.cs`
5. Press **F5** or click **Compile** (the ▶ button)
6. If it compiles without errors, the strategy is ready

### Running a Backtest

1. Open a **chart** for MNQ (use the same timeframe you tested on TradingView)
2. Right-click the chart → **Strategy Analyzer** (or go to **New → Strategy Analyzer**)
3. Select **MNQEvalStrategyV22** from the strategy list
4. Configure:
   - **Instrument:** MNQ (pick the same contract month)
   - **Data range:** Match your TradingView backtest period
   - **Commission:** $0.62/contract (already set in defaults)
   - **Initial capital:** $100,000 (matches Pine default)
5. Adjust parameters in the Properties panel (defaults match the Pine Script exactly)
6. Click **Run**

### Important Notes for 1:1 Comparison

- **Timeframe:** Make sure the chart timeframe matches what you used on TradingView
- **Time Zone:** NinjaTrader session times should be set to US Eastern Time. The session filter parameters use ET
- **VWAP:** The strategy calculates its own VWAP from scratch (not using NinjaTrader's built-in VWAP indicator) to match Pine's rolling calculation exactly
- **Trailing Stop:** Pine's `trail_points`/`trail_offset` is replicated via manual trailing stop management in `ManageTrailingStop()`. The trail activates after the specified profit threshold and then ratchets the stop using the trail distance
- **Data Differences:** Small differences in results are expected due to:
  - Data feed differences (TradingView vs your NinjaTrader data provider)
  - Exact bar timestamp alignment
  - Fill simulation differences between platforms
  - Volume data differences (especially for VWAP calculations)

## Parameter Reference

All parameters are exposed in NinjaTrader's strategy properties panel with the same defaults as the Pine Script:

| Group | Parameter | Default |
|-------|-----------|---------|
| Regime Detection | Regime Lookback | 25 |
| Regime Detection | ER Mean Revert Threshold | 0.25 |
| Regime Detection | ER Trend Threshold | 0.45 |
| Regime Detection | Min Score for Classification | 3.0 |
| Mean Reversion | VWAP Z-Score Threshold | 1.2 |
| Mean Reversion | RSI Oversold | 35 |
| Mean Reversion | RSI Overbought | 65 |
| Mean Reversion | Bollinger Period | 20 |
| Mean Reversion | Bollinger Std Dev | 2.0 |
| Mean Reversion | MR Stop (points) | 7.0 |
| Mean Reversion | MR Target (points) | 11.0 |
| Mean Reversion | MR Trail Activation | 6.0 |
| Trend Following | EMA Fast | 8 |
| Trend Following | EMA Mid | 21 |
| Trend Following | EMA Slow | 55 |
| Trend Following | Pullback % | 0.3 |
| Trend Following | Trend Stop (points) | 10.0 |
| Trend Following | Trend Target (points) | 25.0 |
| Trend Following | Trend Trail Activation | 10.0 |
| Risk Management | Trail Distance (points) | 4.0 |
| Risk Management | Max Consecutive Losses | 3 |
| Risk Management | Min Bars Between Trades | 3 |
| Session Filter | Enable Session Filter | true |
| Session Filter | Open Session | 09:30–10:00 ET |
| Session Filter | Midday Session | 10:00–14:00 ET |
| Session Filter | Close Session | 14:00–16:00 ET |
| Trade Size | Default Quantity | 3 |
