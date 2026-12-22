## 6. Numeric Semantics (the easiest place to go wrong)
| Operation | Precise definition | Example |
|---|---|---|
| `div` / `mod` | **Euclidean division**: `a = b*div(a,b) + mod(a,b)`, `0 <= mod < |b|`; `b=0` traps; Int and same-type fixed-width only | `(div 7 -2) = -3`, `(mod 7 -2) = 1` |
| `/` | **Exact division**: `Int/Int → Rat`, `Rat/Rat → Rat`, `F64/F64 → F64`; Int/Rat zero divisor traps; fixed-width unsupported; F64 IEEE | `(/ 1 3)` is exactly 1/3 |
| Integer division | Must write `div`; cannot use `/` | `(div 7 2) = 3` |
| `pow` | `(pow base exp)`, `exp Int >= 0`; negative exponent traps; `(pow 0 0) = 1`; `Int`/`Rat`/`F64` only | |
| `F64` | Strict IEEE 754; `=` is false for NaN and `-0.0 = 0.0` is true; `< <= > >=` IEEE (NaN => false); `total_cmp`/`cmp` for total order | |
| `Rat` | Always reduced; printed as `p/q`, or `p` when `q=1` | `(harmonic 10)` → `7381/2520` |
| `round` | nearest integer, ties-to-even (`F64->F64`, `Rat->Int`) | |
| `sqrt`, `exp`, `log`, `sin`, `cos`, `tan` | `F64->F64` only; domain violations give NaN/`-inf`, never trap | `(sqrt -1.0)` → NaN |
| `toF64` / `toRat` / `toInt` | explicit conversions; `toRat` on non-finite F64 traps; `toInt` truncates toward zero and traps on NaN/inf | |
| `sort` / `sort_by` | Stable; `sort_by` comparator must be a strict weak order (precondition; not detected) | |
| `wrap+` `wrap-` `wrap*` | Wrapping arithmetic for fixed-width integers (mod 2^width) | |
**Fixed-width integers**: `(+ 1i64 1i64)` traps on overflow; `neg`/`abs` on the minimum value trap; `div`/`mod` `minInt div -1` traps; use `(wrap+ a b)` when wrapping semantics are wanted. Conversions `toI8 ... toU64` trap if out of range.
