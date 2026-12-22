## 5. Core Semantics
### 5.1 Evaluation
- **Strict evaluation**, **left to right**, operands before arguments; the order is completely determined (no C-style freedom in evaluation order).
- All expressions are expressions; `if`/`match`/`cond` all return values. `when`/`for`/`while` return `Unit`. `and`/`or` are short-circuit left-to-right; `(and)` is `true`, `(or)` is `false`.
- No exceptions, no stack unwinding. Errors take only two forms: **trap** (deterministic termination) and `Res`/`Opt` (handleable values).
- **Tail positions for `recur`**: within the body of a `loop`, the last expression of the body is in tail position. If an expression is in tail position, the following subexpressions are also in tail position: both branches of `if`; the result expression of each `cond` clause (including `else`); the last expression of each `match` clause; the last expression of a `let` body. No other positions are tail positions (notably: binding initializers, `fn` bodies, `for`/`for_collect`/`while`/`when` bodies, `and`/`or` operands, and call arguments are not). `recur` is legal only in a tail position of its directly enclosing `loop`; it must have exactly as many arguments as the `loop` has bindings; arguments are evaluated left-to-right before rebinding.
- `recur` is a primitive form, not a first-class function.
- **`for`/`for_collect` iteration domains**: `Vec`/`Arr` (index order), `List` (head to tail), `Set` (ascending `cmp`), and `Map` (each element is the tuple `(k v)` in ascending key order). `Str` and `Bytes` are not iterated directly (use `chars`/`bytes`). Iteration is left-to-right and deterministic.
### 5.2 Trap (Well-Defined Termination)
The following situations trigger a trap; the program prints a structured error to stderr and exits with code 1:
| Situation | Notes |
|---|---|
| `div`/`mod` with zero divisor (or overflow on fixed-width) | `minInt div -1` also traps for fixed-width |
| `/` with zero divisor for `Int`/`Rat` | `F64` division follows IEEE 754 instead |
| `at` out of bounds / `Map` key missing | Use `get` for an `Opt` version |
| Fixed-width integer overflow (`+ - * neg abs` and `div`/`mod`) | The `wrap+` family provides wrapping semantics |
| Stack overflow (ordinary recursion) | Default depth is configurable; `loop`/`recur` uses no stack |
| `assert!` failure / `assert=` failure / `assert_close!` failure / explicit `panic` | |
| Invalid arguments to standard library functions | Per-function boundary rules in Section 7 (e.g. negative `n`, out-of-range indices, empty `heap_pop!`, `chr` on a surrogate, `pow` with negative exponent, `toInt` on NaN/infinity) |
| `fmt` placeholder/argument count mismatch | |
| `--safe` rejects any expression that may trap | See 9.2 |
**The duality of `at` and `get`**: `at` is the "partial but well-defined" accessor, and `get` is its totalization (returning `Opt`).
```lisp
(at v i)  ; traps on out-of-bounds
(get v i) ; returns Opt T
(at m k)  ; traps on missing key
(get m k) ; returns Opt V
```
Trap conditions not listed here or in Section 7 do not occur: for example `F64` operations produce IEEE results (NaN/infinity) instead of trapping.
### 5.3 Numeric Semantics (Mathematical Accuracy)
| Operation | Precise definition |
|---|---|
| `div` / `mod` | **Euclidean division**: `a = b * div(a,b) + mod(a,b)`, with `0 <= mod(a,b) < |b|`. When `b > 0`, `div` rounds toward negative infinity; when `b < 0`, `div` rounds toward positive infinity. `b = 0` traps. Defined for `Int` and fixed-width integers of the same type. |
| `/` | **Exact division**: `Int / Int → Rat` (and mixed `Int`/`Rat` promotes to `Rat`); `Rat / Rat → Rat`; `F64 / F64 → F64`. There is no integer-division semantics for `/` on `Int`; you must write `div`. Fixed-width integers do not support `/` (compile error). Division by zero traps for `Int`/`Rat`; for `F64` IEEE 754 applies. |
| `pow` | `(pow base exp)`, `exp : Int` must be non-negative; negative exponent traps. Defined for `Int`, `Rat`, `F64` (fixed-width not supported, compile error). `(pow 0 0) = 1`. |
| `F64` | Strict IEEE 754 binary64; `=` is always false for NaN; `-0.0 = 0.0` is true; `< <= > >=` use IEEE comparison semantics (any NaN operand makes them false); `nan?` tests NaN; `total_cmp` provides a total order (`-0 < +0`, NaN has a fixed position) usable for sorting. |
| `Rat` | Always reduced to lowest terms with positive denominator; printed as `p/q`, and as `p` when `q = 1`. `Rat` arithmetic is exact; division by zero traps. |
| Fixed-width | `I8 I16 I32 I64 U8 U16 U32 U64`: `+ - * neg abs div mod` trap on overflow; `wrap+ wrap- wrap*` wrap modulo 2^width; `div`/`mod` use Euclidean semantics; shifts or other bitwise operations are not part of v1. |
| `sort` | **Stable sort** by total order `cmp`. |
| `sort_by` | Comparator must be a strict weak order; stability holds when the comparator is a valid strict weak order. Violating the contract is a precondition violation (not a legal program; implementations are not required to detect it). `sort_by_key` has no such precondition because keys use `cmp`. |
**Conversions and rounding (explicit, deterministic)**:
| Function | Signature | Semantics and boundaries |
|---|---|---|
| `toF64` | `(-> T F64)` for `T ∈ {Int, Rat, F64}` | `Rat` rounds to nearest binary64, ties-to-even; overflow yields `±inf`. |
| `toRat` | `(-> T Rat)` for `T ∈ {Int, Rat, F64}` | `F64` must be finite: converts the exact binary value to a rational (e.g. `0.1f64` becomes `3602879701896397/36028797018963968`); NaN/`±inf` trap. |
| `toInt` | `(-> T Int)` for `T ∈ {Int, 定宽整数, Rat, F64}` | Fixed-width widens exactly; `Rat`/`F64` truncate toward zero; NaN/`±inf` trap. |
| `floor` `ceil` `trunc` | `F64 -> F64`; `Rat -> Int`; `Int -> Int` | `F64` returns `F64`; `Rat` returns the exact integer result. |
| `round` | `F64 -> F64`; `Rat -> Int`; `Int -> Int` | Nearest integer, ties-to-even. |
| `sqrt` | `(-> F64 F64)` | Negative input yields NaN (IEEE 754). |
| `exp` `log` `sin` `cos` `tan` | `(-> F64 F64)` | IEEE 754; `log 0 = -inf`, `log` of negative is NaN. |
| `pi` `inf` `nan` | `F64` constants | `inf` = positive infinity; `nan` = canonical quiet NaN. |
| `nan?` | `(-> F64 Bool)` | True iff the argument is NaN. |
| `total_cmp` | `(-> F64 F64 Ordering)` | IEEE 754 `totalOrder`: `-0 < +0`, all NaNs occupy a fixed range. |
**Equality and ordering**:
- `=` is structural equality on all comparable types; `F64` uses IEEE semantics (NaN is unequal to everything, including itself; `-0.0 = 0.0`). Functions and opaque handles are non-comparable (compile error). `!=` is binary only and equals `(not (= a b))`.
- `cmp : (-> T T Ordering)` is a total order: `Unit` (`Eq` only), `Bool` (`false < true`), `Ordering` (`Lt < Eq < Gt`), `Int`/fixed-width/`Rat` numeric order, `F64` by `total_cmp`, `Char` by code point, `Str`/`Bytes` lexicographic by code point/byte, `Tuple`/`Vec`/`Arr`/`List` lexicographic (shorter prefix is smaller), `Map`/`Set` lexicographic over their ascending key/element sequences, `Opt` (`None < Some`), `Res` (`Ok < Err`), user `data` lexicographic by constructor declaration order then fields in declaration order.
- Chained comparisons: `(< a b c)` means `(and (< a b) (< b c))`; `(= a b c)` means all equal; `<=`, `>`, `>=` chain analogously. `!=` accepts exactly two arguments.
### 5.4 Mutability, Aliasing, Bindings, and Names
- `Arr`/`Vec`/`Map`/`Set`/`Ref`/`Heap`/`Deque`/`SegTree`/`Fenwick`/`Dsu`/`Graph`/`Rng` have **reference semantics**; assignment and container construction alias (consistent with Python/Java arrays, which LLMs are familiar with).
- **All write operations carry a `!` suffix**: `set!`, `push!`, `sort!`, `insert!`, `erase!`, `heap_push!`, `bit_add!`, etc. Seeing `!` tells you there is a side effect. All `!` functions return `Unit` except extracting operations: `pop!`/`pop_front!`/`pop_back!` return `(Opt T)`, and `heap_pop!` returns `T` (trapping on an empty heap).
- **Local bindings (`let`/`loop`/`fn` parameters/`for`/`match`) are immutable**. `let` is sequential: each initializer can refer to earlier bindings but not to later ones or itself; the initializers of `loop` are evaluated sequentially in the enclosing scope, while `recur` evaluates its arguments in the current scope and rebinds all loop variables simultaneously.
- **Mutable local state uses `Ref`**: `(ref v)` creates a cell; `(at r)` reads it; `(set! (at r) v)` writes it.
```lisp
(let ((dp (vec 5 0))
      (r (ref 0)))
  (set! (at dp 2) 42)      ; write to array
  (set! (at r) (at dp 2))  ; write to Ref
  (at r))                  ; read Ref -> 42
```
- **`set!` accepts only a place**, and the sole form is `(at ...)`: assignable places are `Vec`, `Arr`, `Map`, `Ref` (and chained `(at dp i j)` where the outer target is assignable). `Str`, `Bytes`, `List`, `Tuple` are immutable: writing them is a compile error. `Vec`/`Arr` out-of-bounds traps; `Map` missing key **inserts** the key, existing key updates its value; `Ref` stores the value; `set!` returns `Unit`.
- **Canonical containers are mutable but never structural-shared implicitly**: `(vec n x)` and `(arr n x)` place `n` references to the same `x` (shallow fill); use `for_collect` to build independent rows. `Map`/`Set` are ordered containers: iteration is ascending by key / element under `cmp`, independent of insertion order; `Map` literal duplicate keys keep the last value in evaluation order.
- **Binding and shadowing rules** (all violations are compile errors):
  1. Every binding name in a scope must be unique; duplicate names in one `let`/`loop` binding list, duplicate parameters, or duplicate binders in one pattern are errors.
  2. A local binding may not shadow an enclosing local binding, a top-level `def`/`defn` name, an imported name, or a prelude name. Different `match` clauses, different `for` iterations, and disjoint functions may reuse the same name.
  3. `_` does not bind a name and may appear any number of times.
  4. Top-level `def`/`defn` names may not collide with each other, with imported names, or with prelude names. A top-level name that happens to equal a non-imported standard library function (reachable only as `module::name`) is allowed.
- **Iteration mutation**: modifying a container while it is being iterated by `for`/`for_collect` is a precondition violation (not a legal program).
### 5.5 Determinism
- `Map`/`Set` iterate in **ascending key order**, independent of insertion order.
- `range`/`for`/`for_collect` traverse in a fixed left-to-right order; `Graph` neighbor traversal is ascending by target vertex (then weight); `scc` components are canonicalized by smallest vertex and vertices sorted ascending.
- Sorting is stable; sorting/searching on `F64` uses `cmp`/`total_cmp` unless otherwise stated.
- There is no global random source; `(rng seed)` uses a fixed algorithm (SplitMix64 seeding + xoshiro256** output; see 7.5) so sequences are reproducible across implementations.
- No wall-clock or environment-dependent evaluation. All library functions have specified boundary semantics (Section 7); results are a pure function of inputs whenever preconditions hold.
**Result: a program's output is a pure function of its input.** This is extremely important for LLM automated testing and self-repair loops.
### 5.6 Canonical Output
`str`, `print`, `println`, `eprint`, `eprintln`, `fmt`'s `{}` placeholders, and `panic` messages all use the same canonical form:
| Type | Canonical output |
|---|---|
| `Unit` | `()` |
| `Bool` | `true` / `false` |
| `Int`, fixed-width integers | Decimal digits, with leading `-` for negative values |
| `Rat` | `p/q` in lowest terms with `q > 0`; just `p` when `q = 1` |
| `F64` | Shortest decimal that round-trips (a fixed Ryu/Grisu implementation); integral finite values include `.0`; special values: `nan`, `inf`, `-inf`, `-0.0` |
| `Char` | The character itself as UTF-8 |
| `Str` | Raw content, without quotes or escaping |
| `(Tuple ...)` | `(e1 e2 ...)` |
| `Vec` / `Arr` | `[e1 e2 ...]` |
| `List` | `(list e1 e2 ...)` |
| `Map` | `{k1 v1 ...}` with keys in ascending `cmp` order |
| `Set` | `#{e1 ...}` with elements in ascending `cmp` order |
| `Opt` | `(Some x)` / `None` |
| `Res` | `(Ok x)` / `(Err e)` |
| `Ordering` | `Lt` / `Eq` / `Gt` |
| user `data` | `(Ctor f1 f2 ...)` with fields in declaration order; nullary `Ctor` |
| opaque handle | `#<Dsu>`, `#<Heap>`, `#<Deque>`, `#<SegTree>`, `#<Fenwick>`, `#<Graph>`, `#<Rng>` |
Function values are not printable (`str`/`print` on a function is a compile error).
