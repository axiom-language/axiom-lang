## 10. Compiler Implementation Roadmap
| Stage | Content | Deliverable |
|---|---|---|
| **M0** | Lexer + generic S-expression reader + canonical printer | Round-trip tests pass |
| **M1** | Syntax reduction (S-Expr → AST) | Complete AST + error codes |
| **M2** | Type checker (bidirectional + HM + literal overloading + value restriction + name/shadowing checks + exhaustiveness) | Typed AST |
| **M3** | Tree-walking interpreter | Can run all examples |
| **M4** | Standard library (bignum via GMP or self-implemented; ordered containers via B-Trees; all signatures/boundaries of Section 7) | Algorithm problems solvable |
| **M5** | C backend (or bytecode VM) + optimization | Usable performance |
| **M6** | `--safe` analysis, diagnostic polish, documentation | 1.0 |
### Implementation Notes
1. **Value representation**: `Int` is a bignum; tagged pointers plus a small-integer fast path are recommended; the first version may simply use an `enum Value` union — simplicity first.
2. **`loop/recur`**: compiled to loops, consuming no stack; ordinary recursion retains the call stack with depth checking.
3. **Testing strategy**:
   - Lexing/parsing: round-trip (parse → print → parse → identical AST).
   - Type/name checks: compile-time tests for shadowing, exhaustive matching, value restriction, and all static constraints in Section 3.
   - Numeric semantics: **differential testing** against Python's `fractions` / `sympy`; boundary tests for every conversion and trap table row.
   - Standard library: per-function conformance tests generated from the Section 7 tables (including exact trap conditions and canonical output form).
   - Property testing: `div`/`mod` identities, `Rat` reduction, sort stability, `Map` ordering, `rng` reproducibility vectors.
