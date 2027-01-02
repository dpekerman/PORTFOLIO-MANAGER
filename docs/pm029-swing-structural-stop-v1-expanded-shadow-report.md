# Swing structural stop - expanded target-model shadow comparison

Snapshots read: 5; distinct sessions: 2026-12-09, 2026-12-10, 2026-12-11, 2026-12-14; evaluations after removing the duplicate 14 Dec refresh: 869.
Before = 52-week high only (no rail/gap), After = full model (upper channel rail, nearest open gap above, 52-week high) rebuilt from Yahoo daily bars truncated at each session. Policy pm029-swing-structural-stop-v1 is applied to both.

## 1. Data reliability

- Reconstruction status: ClosePriceMismatch=3, Reconstructed=866
- Reconstructed: 866 (99.7%). Rows that are not reconstructed keep the 52-week-high-only result and are excluded from the after-comparison.
- Symbols failing Yahoo after retry: 0 (0%)
- Reconstructed rows with an upper channel rail: 286; with an open gap above: 0; either: 286.
- Caveat: Yahoo returns today's revised history, so bars may differ slightly from those the scanner saw; every row is accepted only when the session bar's close is within 0.5 % of the stored price.

## 2. Staged RSI setups (must be unchanged)

- Staged RSI setups: 45; reconstructable: 43.
- Rebuilt setup equals the stored production setup (kind, stop, target, target source, Market R): 43 of 43. This validates the rail/gap reconstruction against production.
- Stop identical before/after the structural policy: 45 of 45; stop source never replaced: 45 (all staged stops are the scanner stops).
- Staged setups whose Setup Quality changes because of the richer target: 0.

## 3. Structural-stop candidates (no staged stop), reconstructed rows only

- Evaluations: 823; distinct symbols: 214.
- Resolver target source before: (none)=269, 52-week high=554
- Resolver target source after:  (none)=268, 52-week high=457, Upper channel rail=98
- Setup kind before: NotActionable=71, Unavailable=269, ValidCandidate=483
- Setup kind after:  NotActionable=113, Unavailable=268, ValidCandidate=442
- Setup Quality before: Caution=183, Good=3, Poor=599, Unavailable=38
- Setup Quality after:  Caution=177, Good=1, Poor=608, Unavailable=37
- Stop validity: the stop is the confirmed swing low and does not depend on the target; stops identical before/after in 822 of 823; rejected for the stop band 244 both before and after 244.
- NoStructuralTarget rejections before/after: 6 / 5.
- Median Market R before/after: 5.54 / 4.79; median Conservative R before/after: 1.06 / 1.04.
- Rows where the richer model changes the target: 98 (11.9%); Market R lower: 97; Conservative R lower: 32; Conservative R unchanged: 790.
- Valid setups (Market R >= 1.5) that stop being valid with the richer target: 41; the reverse: 0.

Quality transitions (before -> after): Caution->Poor=6; Good->Poor=2; Unavailable->Poor=1

Conservative R is capped by confirmed resistance, so it only changes when the richer target falls below that cap.

## 4. Per session

| Session | Candidates | Quality before | Quality after | Median Market R before/after | Median Cons. R before/after |
|---|---|---|---|---|---|
| 2026-12-09 | 212 | Caution=41, Good=1, Poor=158, Unavailable=12 | Caution=39, Poor=162, Unavailable=11 | 6.07 / 5.18 | 0.95 / 0.95 |
| 2026-12-10 | 207 | Caution=48, Good=1, Poor=148, Unavailable=10 | Caution=47, Poor=150, Unavailable=10 | 5.15 / 4.49 | 1.31 / 1.29 |
| 2026-12-11 | 204 | Caution=44, Poor=153, Unavailable=7 | Caution=42, Poor=155, Unavailable=7 | 4.75 / 4.52 | 0.98 / 0.92 |
| 2026-12-14 | 200 | Caution=50, Good=1, Poor=140, Unavailable=9 | Caution=49, Good=1, Poor=141, Unavailable=9 | 6.26 / 6.01 | 1.20 / 1.20 |

## 5. Distinct symbols (latest session per symbol)

- Symbols: 214; Quality before: Caution=54, Good=1, Poor=148, Unavailable=11; after: Caution=53, Good=1, Poor=149, Unavailable=11.
- Median Conservative R before/after: 1.23 / 1.23; Conservative R >= 1.5 before/after: 55 / 54.
- Symbols whose quality changes in at least one session: 6; in every session: 0.

Repeated sessions: 6 symbols seen in 1 session(s); 4 symbols seen in 2 session(s); 7 symbols seen in 3 session(s); 197 symbols seen in 4 session(s)

## 6. AVGO, WDC, ROL

- AVGO 2026-12-09: Reconstructed; target 52-week high -> 52-week high; Market R 6.76 -> 6.76; Cons. R 1.12 -> 1.12; quality Poor -> Poor
- AVGO 2026-12-10: Reconstructed; target 52-week high -> 52-week high; Market R 7.87 -> 7.87; Cons. R 1.07 -> 1.07; quality Poor -> Poor
- AVGO 2026-12-11: Reconstructed; target 52-week high -> 52-week high; Market R 2.88 -> 2.88; Cons. R 0.37 -> 0.37; quality Poor -> Poor
- AVGO 2026-12-14: Reconstructed; target 52-week high -> 52-week high; Market R 3.10 -> 3.10; Cons. R 0.45 -> 0.45; quality Poor -> Poor
- WDC 2026-12-09: Reconstructed; target none -> none; Market R  -> ; Cons. R  -> ; quality Poor -> Poor
- WDC 2026-12-10: Reconstructed; target none -> none; Market R  -> ; Cons. R  -> ; quality Poor -> Poor
- WDC 2026-12-11: Reconstructed; target 52-week high -> 52-week high; Market R 33.11 -> 33.11; Cons. R 2.73 -> 2.73; quality Caution -> Caution
- WDC 2026-12-14: Reconstructed; target 52-week high -> 52-week high; Market R 18.33 -> 18.33; Cons. R 1.11 -> 1.11; quality Poor -> Poor
- ROL 2026-12-09: Reconstructed; target 52-week high -> 52-week high; Market R 40.52 -> 40.52; Cons. R 1.30 -> 1.30; quality Poor -> Poor
- ROL 2026-12-10: Reconstructed; target none -> none; Market R  -> ; Cons. R  -> ; quality Unavailable -> Unavailable
- ROL 2026-12-11: Reconstructed; target 52-week high -> 52-week high; Market R 7.22 -> 7.22; Cons. R 0.26 -> 0.26; quality Poor -> Poor
- ROL 2026-12-14: Reconstructed; target 52-week high -> 52-week high; Market R 12.22 -> 12.22; Cons. R 0.22 -> 0.22; quality Poor -> Poor
