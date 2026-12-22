## 1. Language Overview
- **Paradigm**: statically typed, expression-oriented, strict evaluation (call-by-value), with local mutable state permitted.
- **Syntax**: S-expressions (Lisp family). Parentheses `()` are the only structural delimiter.
- **Types**: HM-style inference with explicit annotations (`defn` must be annotated; local variables are inferred).
- **Numerics**: `Int` with arbitrary precision, `Rat` for exact rationals, `F64` for explicit IEEE 754. **No implicit narrowing conversions.**
- **Determinism**: the same input always produces the same output (no wall clock, no global randomness, ordered containers, canonical printing).
### 1.1 A Complete Example
```lisp
; Read n, output n!
(use io [read_int println])
(defn fact (n Int) -> Int
  (if (<= n 1) 1 (* n (fact (- n 1)))))
(println (fact (read_int)))
```
