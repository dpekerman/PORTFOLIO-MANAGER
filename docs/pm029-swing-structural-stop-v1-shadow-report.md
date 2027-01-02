# Swing structural stop - shadow comparison

Inputs: stored OpportunitySnapshots (scan facts, confirmed support/resistance already computed from verified history at each session). Policy: pm029-swing-structural-stop-v1.
Limitation: stored snapshots do not keep the upper channel rail or open-gap level, so the structural target is the 52-week high only; Market R is therefore an upper bound where a nearer rail/gap would exist (rows with a channel state are counted as 'target partial').

## snap58.json (session 2026-12-09)

- Evaluated candidates (scan available): 218
- Setup coverage (valid or not actionable): before 1 -> after 157
- Stop source: (none)=5, Staged RSI=6, Structural Swing Low=207
- Setup Quality before: Poor=3, Unavailable=215
- Setup Quality after: Caution=41, Good=1, Poor=161, Unavailable=15
- New structural-stop setups: 207 (Market R median 6.07, Conservative R median 0.95, stop ATR median 1.42, risk % median 5.05)
- Raw confirmed swing lows evaluated (no staged stop): 207; below 0.5 ATR: 17; above 4 ATR: 22; above 15% risk: 19
- Rejection reasons after: StopOutsideVolatilityBand=51, NoValidStop=7, DynamicStopMissing=5, StructuralStopUnavailable=5, NoStructuralTarget=3, StopAtOrAboveEntry=2
- Existing RSI setups: 6; identical after: 6
- New structural setups where target evidence is partial (channel state present): 76

  - AVGO: RSI 46.22, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 1.50 ATR, risk 8.35%, Market R 6.76, Conservative R 1.12
  - WDC: RSI 49.95, Unavailable/Unavailable -> Unavailable/Poor, source Structural Swing Low, stop n/a ATR, risk n/a%, Market R n/a, Conservative R n/a
  - ROL: RSI 51.06, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 0.68 ATR, risk 1.90%, Market R 40.52, Conservative R 1.30

## snap59.json (session 2026-12-10)

- Evaluated candidates (scan available): 217
- Setup coverage (valid or not actionable): before 6 -> after 128
- Stop source: (none)=4, Staged RSI=10, Structural Swing Low=203
- Setup Quality before: Caution=4, Poor=2, Unavailable=211
- Setup Quality after: Caution=52, Good=1, Poor=150, Unavailable=14
- New structural-stop setups: 203 (Market R median 5.15, Conservative R median 1.31, stop ATR median 1.49, risk % median 4.64)
- Raw confirmed swing lows evaluated (no staged stop): 203; below 0.5 ATR: 67; above 4 ATR: 8; above 15% risk: 6
- Rejection reasons after: StopOutsideVolatilityBand=84, NoValidStop=4, DynamicStopMissing=4, StructuralStopUnavailable=4, NoStructuralTarget=1
- Existing RSI setups: 10; identical after: 10
- New structural setups where target evidence is partial (channel state present): 69

  - AVGO: RSI 48.54, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 1.19 ATR, risk 6.79%, Market R 7.87, Conservative R 1.07
  - WDC: RSI 45.73, Unavailable/Unavailable -> Unavailable/Poor, source Structural Swing Low, stop n/a ATR, risk n/a%, Market R n/a, Conservative R n/a
  - ROL: RSI 44.74, Unavailable/Unavailable -> Unavailable/Unavailable, source (none), stop n/a ATR, risk n/a%, Market R n/a, Conservative R n/a

## snap60.json (session 2026-12-11)

- Evaluated candidates (scan available): 217
- Setup coverage (valid or not actionable): before 9 -> after 149
- Stop source: (none)=4, Staged RSI=13, Structural Swing Low=200
- Setup Quality before: Caution=5, Poor=4, Unavailable=208
- Setup Quality after: Caution=49, Poor=157, Unavailable=11
- New structural-stop setups: 200 (Market R median 4.75, Conservative R median 0.98, stop ATR median 1.67, risk % median 5.72)
- Raw confirmed swing lows evaluated (no staged stop): 200; below 0.5 ATR: 48; above 4 ATR: 5; above 15% risk: 7
- Rejection reasons after: StopOutsideVolatilityBand=63, NoValidStop=4, DynamicStopMissing=4, StructuralStopUnavailable=4, NoStructuralTarget=1
- Existing RSI setups: 13; identical after: 13
- New structural setups where target evidence is partial (channel state present): 67

  - AVGO: RSI 57.41, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 2.60 ATR, risk 14.27%, Market R 2.88, Conservative R 0.37
  - WDC: RSI 47.58, Unavailable/Unavailable -> ValidCandidate/Caution, source Structural Swing Low, stop 0.61 ATR, risk 4.93%, Market R 33.11, Conservative R 2.73
  - ROL: RSI 50.54, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 3.59 ATR, risk 10.74%, Market R 7.22, Conservative R 0.26

## snap61.json (session 2026-12-14)

- Evaluated candidates (scan available): 217
- Setup coverage (valid or not actionable): before 13 -> after 149
- Stop source: (none)=7, Staged RSI=16, Structural Swing Low=194
- Setup Quality before: Caution=9, Poor=3, Unavailable=205
- Setup Quality after: Caution=59, Good=1, Poor=143, Unavailable=14
- New structural-stop setups: 194 (Market R median 6.26, Conservative R median 1.20, stop ATR median 1.41, risk % median 4.82)
- Raw confirmed swing lows evaluated (no staged stop): 194; below 0.5 ATR: 43; above 4 ATR: 8; above 15% risk: 8
- Rejection reasons after: StopOutsideVolatilityBand=60, NoValidStop=7, DynamicStopMissing=7, StructuralStopUnavailable=7, NoStructuralTarget=1
- Existing RSI setups: 16; identical after: 16
- New structural setups where target evidence is partial (channel state present): 66

  - AVGO: RSI 56.41, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 2.47 ATR, risk 13.61%, Market R 3.10, Conservative R 0.45
  - WDC: RSI 50.50, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 1.08 ATR, risk 8.38%, Market R 18.33, Conservative R 1.11
  - ROL: RSI 53.98, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 2.12 ATR, risk 6.14%, Market R 12.22, Conservative R 0.22

## snap62.json (session 2026-12-14)

- Evaluated candidates (scan available): 217
- Setup coverage (valid or not actionable): before 13 -> after 149
- Stop source: (none)=7, Staged RSI=16, Structural Swing Low=194
- Setup Quality before: Caution=9, Poor=3, Unavailable=205
- Setup Quality after: Caution=59, Good=1, Poor=143, Unavailable=14
- New structural-stop setups: 194 (Market R median 6.26, Conservative R median 1.20, stop ATR median 1.41, risk % median 4.82)
- Raw confirmed swing lows evaluated (no staged stop): 194; below 0.5 ATR: 43; above 4 ATR: 8; above 15% risk: 8
- Rejection reasons after: StopOutsideVolatilityBand=60, NoValidStop=7, DynamicStopMissing=7, StructuralStopUnavailable=7, NoStructuralTarget=1
- Existing RSI setups: 16; identical after: 16
- New structural setups where target evidence is partial (channel state present): 66

  - AVGO: RSI 56.41, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 2.47 ATR, risk 13.61%, Market R 3.10, Conservative R 0.45
  - WDC: RSI 50.50, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 1.08 ATR, risk 8.38%, Market R 18.33, Conservative R 1.11
  - ROL: RSI 53.98, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 2.12 ATR, risk 6.14%, Market R 12.22, Conservative R 0.22

## Pooled distinct sessions (4: 2026-12-09, 2026-12-10, 2026-12-11, 2026-12-14)

- Evaluated candidates (scan available): 869
- Setup coverage (valid or not actionable): before 29 -> after 583
- Stop source: (none)=20, Staged RSI=45, Structural Swing Low=804
- Setup Quality before: Caution=18, Poor=12, Unavailable=839
- Setup Quality after: Caution=201, Good=3, Poor=611, Unavailable=54
- New structural-stop setups: 804 (Market R median 5.54, Conservative R median 1.06, stop ATR median 1.45, risk % median 5.03)
- Raw confirmed swing lows evaluated (no staged stop): 804; below 0.5 ATR: 175; above 4 ATR: 43; above 15% risk: 40
- Rejection reasons after: StopOutsideVolatilityBand=258, NoValidStop=22, DynamicStopMissing=20, StructuralStopUnavailable=20, NoStructuralTarget=6, StopAtOrAboveEntry=2
- Existing RSI setups: 45; identical after: 45
- New structural setups where target evidence is partial (channel state present): 278

  - AVGO: RSI 46.22, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 1.50 ATR, risk 8.35%, Market R 6.76, Conservative R 1.12
  - AVGO: RSI 48.54, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 1.19 ATR, risk 6.79%, Market R 7.87, Conservative R 1.07
  - AVGO: RSI 57.41, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 2.60 ATR, risk 14.27%, Market R 2.88, Conservative R 0.37
  - AVGO: RSI 56.41, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 2.47 ATR, risk 13.61%, Market R 3.10, Conservative R 0.45
  - WDC: RSI 49.95, Unavailable/Unavailable -> Unavailable/Poor, source Structural Swing Low, stop n/a ATR, risk n/a%, Market R n/a, Conservative R n/a
  - WDC: RSI 45.73, Unavailable/Unavailable -> Unavailable/Poor, source Structural Swing Low, stop n/a ATR, risk n/a%, Market R n/a, Conservative R n/a
  - WDC: RSI 47.58, Unavailable/Unavailable -> ValidCandidate/Caution, source Structural Swing Low, stop 0.61 ATR, risk 4.93%, Market R 33.11, Conservative R 2.73
  - WDC: RSI 50.50, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 1.08 ATR, risk 8.38%, Market R 18.33, Conservative R 1.11
  - ROL: RSI 51.06, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 0.68 ATR, risk 1.90%, Market R 40.52, Conservative R 1.30
  - ROL: RSI 44.74, Unavailable/Unavailable -> Unavailable/Unavailable, source (none), stop n/a ATR, risk n/a%, Market R n/a, Conservative R n/a
  - ROL: RSI 50.54, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 3.59 ATR, risk 10.74%, Market R 7.22, Conservative R 0.26
  - ROL: RSI 53.98, Unavailable/Unavailable -> ValidCandidate/Poor, source Structural Swing Low, stop 2.12 ATR, risk 6.14%, Market R 12.22, Conservative R 0.22

## Expanded analysis (pooled distinct sessions)

### 1. Funnel: 804 structural-stop proposals -> final classification

| Outcome | Rows | Setup Quality |
|---|---|---|
| Valid setup (R >= 1.5 to nearest target) | 483 (60.1%) | Caution=183, Good=3, Poor=297 |
| Rejected: stop outside 0.5-4 ATR / 15 % risk | 244 (30.3%) | Poor=236, Unavailable=8 |
| Valid stop, market R < 1.5 (NotActionable) | 71 (8.8%) | Poor=66, Unavailable=5 |
| Rejected: no structural target | 6 (0.7%) | Unavailable=6 |

Quality x kind for ALL structural proposals: Caution: 183 (valid/notActionable 183, rejected 0); Good: 3 (valid/notActionable 3, rejected 0); Poor: 599 (valid/notActionable 363, rejected 236); Unavailable: 19 (valid/notActionable 5, rejected 14)

### 2. Conservative R by Setup Quality (structural setups with a computable R)

| Quality | Rows | With Conservative R | Min | P25 | Median | P75 | Max | R < 1.5 |
|---|---|---|---|---|---|---|---|---|
| Caution | 183 | 183 | 1.51 | 1.89 | 2.39 | 3.25 | 6.35 | 0 |
| Good | 3 | 3 | 2.04 | 2.04 | 2.30 | 2.67 | 2.67 | 0 |
| Poor | 599 | 363 | 0.00 | 0.45 | 0.73 | 1.05 | 1.48 | 363 |
| Unavailable | 19 | 0 | n/a | n/a | n/a | n/a | n/a | 0 |

Why Poor (599): out-of-band stop 236 (39.4%); calculable but Conservative R < 1.5 363 (60.6%); other 0.

### 3. Distinct symbols vs repeated evaluations

- Structural evaluations: 804; distinct symbols: 210; average evaluations per symbol: 3.83.
- Latest session per symbol (210 symbols): quality Caution=55, Good=1, Poor=151, Unavailable=3; outcome Valid setup (R >= 1.5 to nearest target)=128, Rejected: stop outside 0.5-4 ATR / 15 % risk=64, Valid stop, market R < 1.5 (NotActionable)=17, Rejected: no structural target=1
- Latest-session Conservative R: n=144, median 1.23, below 1.5: 88.
- Symbols whose quality never changed across their sessions: 94 (44.8%); symbols observed in all 4 sessions: 191.

### 4. Target evidence: 52-week high vs nearest confirmed resistance

- Setups with a target and confirmed resistance: 549; confirmed resistance is NEARER than the resolver target in 530 (96.5%).
- Median Market R (resolver target): 5.66; median Conservative R (target capped by confirmed resistance): 1.06.
- Market R >= 1.5 (ValidCandidate): 483; Conservative R >= 1.5: 186 of 549.
- Setups that look favourable on the 52-week-high target but not once capped by nearby resistance: 297.
- Setups whose target source evidence is partial (a channel state exists, so a nearer rail may exist): 278 of 804.
- Upper channel rail / open-gap evidence: not recoverable per historical session (see report text); the nearest-confirmed-resistance cap is the only nearer-target evidence available without look-ahead.

