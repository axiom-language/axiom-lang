# AXIOM Language Design Specification v1.0
> An algorithm-oriented programming language designed for **LLM Agents**. Working name AXIOM, file extension `.axm`, compiler `axc`.
> Core thesis: **Strip away everything that exists for "human convenience," and keep only what makes machines less error-prone.**
---
## 0. Design Philosophy
When humans write code, what they need most is *readability*; when an LLM writes code, what it needs most is **predictability** — given a piece of source code, the model must be able to determine global semantics from local information. Human failure modes (misspelled variables, forgotten operator precedence, misaligned indentation) occur in LLMs as well, and LLMs cannot "look at the screen" to spot them.
Therefore, every rule in AXIOM corresponds to a specific LLM failure mode:
| Common LLM failure mode | AXIOM's countermeasure |
|---|---|
| Whitespace/indentation sensitivity (Python) | **Whitespace is completely insignificant**; blocks are delimited by parentheses |
| Getting operator precedence or associativity wrong | **No infix operators**; operators are functions: `(+ a (* b c))` |
| Null pointers / uninitialized values | No `null`; `Opt T` is explicit; all bindings must be initialized |
| Precision loss from implicit conversion | **No implicit conversions** except overloaded numeric literals; `Int → F64` must be explicit |
| Missing a branch | `match` enforces **exhaustiveness checking**; `cond` requires `else` |
| Local variables shadowing global variables | **Local variables may not shadow module-level bindings** (compile error) |
| Unpredictable iteration order → irreproducible results | `Map`/`Set` iterate **in key order**; sorting is stable; random numbers must be explicitly seeded |
| Integer overflow / undefined division by zero | `Int` is unbounded; fixed-width integers **check for overflow** by default; `div`/`mod` follow Euclidean semantics |
| Floating-point comparison errors | `F64` has explicit IEEE 754 semantics; `=` is always false for NaN; `total_cmp` is provided |
| Macros / metaprogramming make source diverge from execution | **No user macros**; the core forms are the entire syntax |
| Error messages that cannot be auto-repaired | Diagnostics are emitted as **JSON** with stable error codes and repair hints |
In one sentence: **AXIOM's source code is its AST.** The parser is only 200 lines, the language has no ambiguities, and the compiler never has to guess.
---
## 1. Language Overview
- **Paradigm**: statically typed, expression-oriented, strict evaluation (call-by-value), with local mutable state permitted.
- **Syntax**: S-expressions (Lisp family). Parentheses `()` are the only structural delimiter.
- **Types**: HM-style inference with explicit annotations (`defn` must be annotated; local variables are inferred).
- **Numerics**: `Int` with arbitrary precision, `Rat` for exact rationals, `F64` for explicit IEEE 754. **No implicit narrowing conversions.**
- **Determinism**: the same input always produces the same output (no wall clock, no global randomness, ordered containers).
### 1.1 A Complete Example
```lisp
; Read n, output n!
(defn fact (n Int) -> Int
  (if (<= n 1) 1 (* n (fact (- n 1)))))
(println (fact (read_int)))
```
---
## 2. Lexical Structure
Source files are UTF-8, but the **syntax uses only ASCII**; non-ASCII characters are permitted only inside strings, character literals, and comments.
### 2.1 Whitespace and Comments
- Whitespace (spaces, tabs, LF, CR) is **completely insignificant**.
- Line comments: `;` to end of line.
- Block comments: `#| ... |#`, non-nesting.
### 2.2 Identifiers (Three Non-Conflicting Namespaces)
| Category | Rule | Purpose | Examples |
|---|---|---|---|
| Value identifiers | `[a-z_][a-zA-Z0-9_']*!?` | Functions, variables | `x`, `push!`, `read_int` |
| Types / constructors | `[A-Z][a-zA-Z0-9_']*` | Types, ADT constructors | `Int`, `Vec`, `Some` |
| Symbolic identifiers | `[!$%&*+\-./<=>?@^|~]+` | Operator functions | `+`, `<=`, `*` |
| Field accessors | `.[a-zA-Z_][a-zA-Z0-9_']*` | Auto-generated record field access | `.x`, `.lhs` |
| Qualified names | `ident::ident` | Module qualification | `graph::bfs` |
**Convention**: lowercase = value, uppercase = type/constructor, lowercase type variables = type parameters. This rule lets the compiler distinguish "type" from "value" without consulting a symbol table.
**Note**: `-` is not an identifier character, so `for-collect` must be written as `for_collect`. This is a deliberate design choice — it avoids the lexical ambiguity between `(- x 1)` and `(-x)`.
### 2.3 Literals
| Category | Syntax | Notes |
|---|---|---|
| Integer | `123`, `1_000`, `0xFF`, `0b1010`, `0o17` | Underscore separators are ignored |
| Decimal | `1.5`, `1e9`, `1.5e-3` | Defaults to `F64` |
| Fixed-width suffix | `1i8 1i16 1i32 1i64 1u8 1u16 1u32 1u64` | Forces the type |
| Float suffix | `1.0f32 1.0f64` | Forces the type |
| Boolean | `true` `false` | |
| Character | `#\a`, `#\newline`, `#\tab`, `#\space`, `#\u{1F600}` | |
| String | `"..."`, escapes `\n \t \r \" \\ \0 \u{...}` | Immutable UTF-8 |
| Unit | `()` | The sole value of type `Unit` |
**Numeric literals are overloaded** (this is the only implicit polymorphism permitted): integer/decimal literals may stand for any of `Int`/`I64`/`F64`/`Rat` before constraint solving; if ultimately unconstrained, **integer literals default to `Int`, and decimal literals default to `F64`**.
### 2.4 Reserved Words
```
def defn data use mod if when let fn loop recur for for_collect while match and or set! cond else _ as at -> true false
```
`_` is the wildcard, `at` is the sole indexing/access form, and `->` is used only for types and signatures. Reserved words cannot be used as identifiers.
---
## 3. Syntax (EBNF)
```ebnf
program ::= form*
form ::= def | expr
def ::= "(" "defn" ident param+ "->" type expr+ ")"     ; parameters must be annotated
      | "(" "def" ident type expr ")"
      | "(" "data" Uident "(" ident* ")" ctor* ")"       ; type variable list is mandatory
      | "(" "use" modid (ident | "*")* ")"
      | "(" "mod" modid form* ")"
param ::= "(" ident type ")"                             ; defn: annotation required
fparam ::= ident | "(" ident type ")"                    ; fn: annotation optional
ctor ::= Uident | "(" Uident field* ")"
field ::= type | "(" ident type ")"                      ; named fields generate a .name accessor
type ::= Uident                                          ; Int / user types
      | "(" ")"                                          ; Unit
      | "(" "->" type+ type ")"                          ; function type, last one is the return type
      | "(" "Tuple" type* ")"
      | "(" Uident type* ")"                             ; (Vec Int) (Map K V) (Opt T)
      | ident                                            ; type variable (lowercase)
expr ::= literal | ident | qualid
      | "()" | "(" expr expr* ")"                        ; call (including zero-argument calls)
      | "(" "if" expr expr expr ")"
      | "(" "when" expr expr+ ")"                        ; returns Unit
      | "(" "let" "(" binding* ")" expr+ ")"
      | "(" "fn" "(" fparam* ")" ("->" type)? expr+ ")"
      | "(" "loop" "(" binding* ")" expr+ ")"
      | "(" "recur" expr* ")"                            ; only in tail position of loop
      | "(" "for" "(" pattern expr ")" expr+ ")"         ; returns Unit
      | "(" "for_collect" "(" pattern expr ")" expr ")"  ; returns Vec
      | "(" "while" expr expr+ ")"
      | "(" "match" expr clause+ ")"
      | "(" "and" expr* ")"
      | "(" "or" expr* ")"
      | "(" "set!" place expr ")"
      | "(" "cond" ("(" expr expr ")")* "(" "else" expr ")" ")"
      | "[" expr* "]"                                    ; Vec literal
      | "{" expr* "}"                                    ; Map literal (keys and values alternate)
      | "#{" expr* "}"                                   ; Set literal
binding ::= "(" ident expr ")" | "(" ident type expr ")"
clause ::= "(" pattern expr+ ")"
pattern ::= "_" | ident | literal
         | "(" Uident pattern* ")"                       ; constructor pattern
         | "(" pattern+ ")"                              ; tuple pattern (first element not uppercase)
         | "(" "as" ident pattern ")"                    ; binding alias
         | "(" "when" pattern expr ")"                   ; pattern with guard
place ::= "(" "at" expr+ ")"                             ; the only assignable place
```
**Unambiguity**: the three keyword forms of `pattern` begin with reserved words, so they are naturally distinguished from tuple patterns; in `type`, uppercase means constructor and lowercase means type variable; the parameter list of `defn` is explicitly terminated by `->`. The entire grammar is LL(1). For implementation, it is recommended to first use a generic S-expression reader and then perform a "dispatch by head" syntax reduction pass.
---
## 4. Type System
### 4.1 Built-in Types
| Type | Semantics |
|---|---|
| `Unit` | Unit type, sole value `()` |
| `Bool` | `true` / `false` |
| `Int` | **Arbitrary-precision integer**, never overflows |
| `I8 I16 I32 I64` | Fixed-width two's-complement signed integers; arithmetic **checks for overflow** by default; overflow traps |
| `U8 U16 U32 U64` | Fixed-width unsigned integers; same as above |
| `F32 F64` | IEEE 754 binary32 / binary64; no implicit conversions |
| `Rat` | **Exact rational number**, reduced to gcd=1 with denominator > 0 |
| `Char` | Unicode scalar value |
| `Str` | Immutable Unicode string (semantics based on code point sequences) |
| `Bytes` | Immutable byte string |
| `Arr T` | Fixed-length mutable array (length is a runtime value) |
| `Vec T` | Variable-length array |
| `List T` | Immutable singly linked list (structural sharing) |
| `Set T` | Ordered mutable set, iterated in ascending key order |
| `Map K V` | Ordered mutable map, iterated in ascending key order |
| `Ref T` | Single-element mutable cell |
| `Opt T` | `Some T` \| `None` |
| `Res T E` | `Ok T` \| `Err E` |
| `(Tuple A B ...)` | Tuple |
| `(-> A B R)` | Fixed-arity function type, **last one is the return type**; `(-> R)` denotes a zero-argument function |
### 4.2 Algebraic Data Types
```lisp
; The type variable list is mandatory (it may be empty ())
(data Option (t)
  (Some t)
  None)
(data Expr ()
  (Num (val Int))
  (Add (lhs Expr) (rhs Expr))
  (Neg Expr))
```
- Named fields `(name type)` automatically generate accessor functions `.name`, e.g. `(.val e)`, `(.lhs e)`.
- Fields may also be anonymous (just a type written directly), in which case they can only be accessed positionally via pattern matching.
- **All user types automatically derive structural equality `=` and total order `cmp`** (function types are non-comparable, which is a compile-time error).
### 4.3 Key Points of the Type Rules
1. **`defn` must be fully annotated** (parameters and return type). This is deliberate: the signature is the LLM's "contract," and writing the signature before the implementation significantly reduces the error rate.
2. **`fn` parameters may be inferred** (monomorphic local inference in the HM style), but may be annotated when needed.
3. **`let` bindings are inferred**, but may be explicitly annotated.
4. **Numeric literal overloading**: integer literals ∈ `{Int, I64, F64, Rat}`, decimal literals ∈ `{F64, Rat}`; after solving, unconstrained literals are typed according to the default rules.
5. **Mixed arithmetic permits only exact promotion**: `Int` may be promoted to `Rat` (lossless); `Int → F64` and `Rat → F64` are **not allowed**. To convert to floating point, you must use `toF64` explicitly.
6. **Value restriction**: since `Vec`/`Ref` are mutable, only syntactic values (`fn`, literals, constructor applications) are generalized, avoiding the classic unsoundness of polymorphic mutable references in HM.
```lisp
(+ 1 (/ 1 2))  ; Rat, Int is exactly promoted to Rat
(+ 1.0 1)      ; Compile error: F64 and Int do not match
(+ 1.0 1.0)    ; F64
```
---
## 5. Core Semantics
### 5.1 Evaluation
- **Strict evaluation**, **left to right**, operands before arguments; the order is completely determined (no C-style freedom in evaluation order).
- All expressions are expressions; `if`/`match`/`cond` all return values.
- No exceptions, no stack unwinding. Errors take only two forms: **trap** (deterministic termination) and `Res`/`Opt` (handleable values).
### 5.2 Trap (Well-Defined Termination)
The following situations trigger a trap; the program prints a structured error to stderr and exits with code 1:
| Situation | Notes |
|---|---|
| `div`/`mod` with zero divisor | Undefined under Euclidean semantics |
| `at` out of bounds / `Map` key missing | Use `get` for an `Opt` version |
| Fixed-width integer overflow | The `wrap+` family provides wrapping semantics |
| Forced unwrapping of `Some`/`Ok` | Use pattern matching instead |
| Stack overflow | Default depth is configurable |
| `assert!` failure / explicit `panic` | |
**The duality of `at` and `get`**: `at` is the "partial but well-defined" accessor, and `get` is its totalization (returning `Opt`).
```lisp
(at v i)  ; traps on out-of-bounds
(get v i) ; returns Opt T
(at m k)  ; traps on missing key
(get m k) ; returns Opt V
```
### 5.3 Numeric Semantics (Mathematical Accuracy)
| Operation | Precise definition |
|---|---|
| `div` / `mod` | **Euclidean division**: `a = b * div(a,b) + mod(a,b)`, with `0 <= mod(a,b) < |b|`. When `b > 0`, `div` rounds toward negative infinity; when `b < 0`, `div` rounds toward positive infinity. `b = 0` traps. |
| `/` | **Exact division**: `Int / Int → Rat`; `Rat / Rat → Rat`; `F64 / F64 → F64`. There is no integer-division semantics for `/` on `Int`; you must write `div`. |
| `pow` | Exponent must be non-negative; negative exponent traps (use `(pow (/ 1 b) n)` if `Rat` is desired). |
| `F64` | Strict IEEE 754 binary64; `=` is always false for NaN; provides `nan?` and `total_cmp` (a total order usable for sorting). |
| `Rat` | Always reduced; printed as `p/q`, and as `p` when `q = 1`. |
| `sort` | **Stable sort**; the comparator for `sort_by` must be a strict weak order; if the implementation detects a violation, it traps. |
### 5.4 Mutability and Aliasing
- `Arr`/`Vec`/`Map`/`Set`/`Ref` have **reference semantics**; assignment aliases (consistent with Python/Java arrays, which LLMs are familiar with).
- **All write operations carry a `!` suffix**: `set!`, `push!`, `sort!`, `insert!`, `erase!`. Seeing `!` tells you there is a side effect.
- Local bindings (`let`) are **immutable**; use `Ref` when mutable local state is needed.
- `set!` accepts only a `place`, and the sole form is `(at ...)`, so it is impossible to accidentally "assign to an immutable binding."
```lisp
(let ((dp (vec 5 0)))
  (set! (at dp 2) 42)   ; write to array
  (at dp 2))            ; read from array
```
### 5.5 Determinism
- `Map`/`Set` iterate in **ascending key order**, independent of insertion order.
- Sorting is stable.
- There is no global random source; `rand` must be explicitly seeded.
- No wall-clock or environment-dependent evaluation.
**Result: a program's output is a pure function of its input.** This is extremely important for LLM automated testing and self-repair loops.
---
## 6. Core Forms Quick Reference
| Form | Semantics | Example |
|---|---|---|
| `(if c a b)` | Ternary; both branches must have the same type and both must be present | `(if (< x 0) 0 x)` |
| `(when c e...)` | Conditional execution, returns `Unit` | `(when (even? x) (println x))` |
| `(let ((x e) (y T e)) body...)` | **Sequential** binding, immutable | `(let ((n (read_int))) (* n n))` |
| `(fn (x T) (y) -> R body)` | Anonymous function; parameter/return types optionally annotated | `(fn (x) (* x x))` |
| `(loop ((i 0) (acc 1)) body)` | Tail-recursive loop; `recur` guarantees TCO | See below |
| `(recur e...)` | Only in `loop` tail position; arity must match | |
| `(for (pat coll) body...)` | Iteration, returns `Unit`; `pat` may destructure | `(for (i (range 0 n)) ...)` |
| `(for_collect (pat coll) body)` | Iterate and collect into a `Vec` | `(for_collect (x xs) (* x x))` |
| `(while c body...)` | Loop | |
| `(match e clause...)` | Pattern matching with **exhaustiveness checking** | |
| `(cond (c e)... (else e))` | Multi-way branch; `else` is required | |
| `(and e...)` / `(or e...)` | Short-circuit, returns `Bool` | |
| `(set! place e)` | Write to a mutable place | |
| `[1 2 3]` / `{1 "a" 2 "b"}` / `#{1 2}` | Vec / Map / Set literals | |
**`loop`/`recur` example** (guarantees tail-call optimization, no stack overflow):
```lisp
(loop ((i 0) (acc 0))
  (if (= i n) acc (recur (+ i 1) (+ acc i))))
```
**`match` example** (with guards and destructuring):
```lisp
(match x
  ((when (Some n) (> n 0)) n)   ; pattern with guard
  ((Some n) (- n))
  (None 0))
```
Guarded patterns are **not counted toward coverage** during exhaustiveness checking, so the `None` branch above is required.
---
## 7. Standard Library
### 7.1 Prelude (Automatically Imported)
| Category | Functions |
|---|---|
| Arithmetic | `+ - * / div mod pow abs neg min max gcd lcm` |
| Comparison | `= != < <= > >= cmp not and or xor` (`=`/`<` etc. **support chaining**: `(< a b c)`) |
| Numeric | `toF64 toRat toInt floor ceil round trunc sqrt exp log sin cos pi inf nan nan? total_cmp` |
| Fixed-width | `wrap+ wrap- wrap*` (wrapping arithmetic) |
| Trap | `panic` |
### 7.2 `coll` — Collections
| Category | Functions |
|---|---|
| Construction | `(vec)` `(vec n x)` `(arr n x)` `(list ...)` `(set ...)` `(map ...)` `(tuple ...)` `(ref v)` |
| Access | `at get len` |
| Mutation | `set! push! pop! insert! erase! clear! sort! reverse!` |
| Iteration | `map filter fold fold_right zip enumerate range slice concat flat` |
| Aggregation | `sum prod count find index_of contains? min_of max_of` |
| Sorting and searching | `sort sort_by_key sort_by binary_search lower_bound upper_bound` |
| Sequences | `prefix_sums accumulate unique group_by` |
`range` semantics: `(range n)` = `[0,n)`; `(range a b)` = `[a,b)`; `(range a b step)` decreases when `step < 0`; `step = 0` traps.
### 7.3 `math` — Number Theory and Combinatorics
`isqrt powmod invmod is_prime factorize sieve ncr npr catalan fib`, plus matrices `mat matmul matpow transpose identity`.
### 7.4 `algo` — Graphs and Data Structures
| Structure | API |
|---|---|
| Disjoint-set union | `(dsu n)` `find` `union` |
| Segment tree | `(segtree n f e)` `segtree_set!` `segtree_fold` |
| Fenwick tree | `(fenwick n)` `bit_add!` `bit_sum` |
| Heap | `(heap)` `heap_push!` `heap_pop!` `heap_peek` `heap_len` |
| Deque | `(deque)` `push_front!` `push_back!` `pop_front!` `pop_back!` |
| Graph | `(graph n)` `add_edge!` `bfs` `dfs` `dijkstra` `bellman_ford` `floyd` `topo_sort` `scc` |
### 7.5 `str` / `io` / `test` / `rand`
- `str`: `str chars bytes split join parse_int parse_rat parse_f64 fmt char_at ord chr starts_with? ends_with? find_str trim`
- `io`: `read_line read_int read_ints read_all read_bytes print println write eprint eprintln flush!`
- `test`: `assert! assert= assert_close!` (floating-point approximate assertion: `|a-b| <= eps`)
- `rand`: `(rng seed)` `next_int next_f64 shuffle!` — **must be explicitly seeded** to guarantee reproducibility.
---
## 8. Example Programs
### 8.1 Longest Increasing Subsequence (O(n log n))
```lisp
(use coll [vec push! at len lower_bound])
(defn lis (xs (Vec Int)) -> Int
  (let ((tails (Vec Int) (vec)))
    (for (x xs)
      (let ((p (lower_bound tails x)))
        (if (= p (len tails))
            (push! tails x)
            (set! (at tails p) x))))
    (len tails)))
```
### 8.2 0-1 Knapsack
```lisp
(defn knapsack (n Int) (cap Int) (ws (Vec Int)) (vs (Vec Int)) -> Int
  (let ((dp (vec (+ cap 1) 0)))
    (for (i (range 0 n))
      (for (c (range cap (at ws i) -1))
        (set! (at dp c)
              (max (at dp c)
                   (+ (at dp (- c (at ws i))) (at vs i))))))
    (at dp cap)))
```
### 8.3 Expression Evaluation (ADT + Exhaustive Matching)
```lisp
(data Expr ()
  (Num (val Int))
  (Add (lhs Expr) (rhs Expr))
  (Mul (lhs Expr) (rhs Expr))
  (Neg Expr))
(defn eval (e Expr) -> Int
  (match e
    ((Num n) n)
    ((Add a b) (+ (eval a) (eval b)))
    ((Mul a b) (* (eval a) (eval b)))
    ((Neg a) (- 0 (eval a)))))
```
### 8.4 Exact Rationals: Harmonic Series
```lisp
(defn harmonic (n Int) -> Rat
  (fold (fn (acc i) (+ acc (/ 1 i))) 0 (range 1 (+ n 1))))
(println (harmonic 10))  ; Outputs 7381/2520 (exact value, not a floating-point approximation)
```
### 8.5 Dijkstra
```lisp
(use coll [vec push! at len])
(use algo [heap heap_push! heap_pop! heap_len])
(defn dijkstra (n Int) (adj (Vec (Vec (Tuple Int Int)))) (s Int) -> (Vec Int)
  (let ((dist (vec n inf))
        (done (vec n false))
        (h (heap)))
    (set! (at dist s) 0)
    (heap_push! h (tuple 0 s))
    (while (< 0 (heap_len h))
      (let ((du (heap_pop! h)))
        (let ((d (at du 0)) (u (at du 1)))
          (when (not (at done u))
            (set! (at done u) true)
            (for ((v w) (at adj u))          ; tuple pattern destructuring
              (when (< (+ d w) (at dist v))
                (set! (at dist v) (+ d w))
                (heap_push! h (tuple (at dist v) v))))))))
    dist))
```
---
## 9. Toolchain (Agent-First)
### 9.1 Structured Diagnostics
`axc --diags=json` outputs:
```json
{
  "ok": false,
  "diags": [{
    "file": "main.axm",
    "line": 3, "col": 9, "end_line": 3, "end_col": 11,
    "code": "E1002",
    "severity": "error",
    "msg": "type mismatch: expected `F64`, found `Int`",
    "hint": "integer literals default to `Int`; write `1.0` to get `F64`"
  }]
}
```
Companion commands:
- `axc explain E1002`: prints the full explanation of that error code along with a repair plan.
- `axc --grammar`: exports the complete grammar as JSON (so an agent can "consult the manual" at any time).
- `axc --fmt`: canonical formatting output (parse → print → parse again; the result must be identical).
### 9.2 `--safe` Mode
An optional **trap-elimination** analysis: rejects any expression that could possibly trap (non-constant-index `at`, `div` that could divide by zero, non-exhaustive matches, etc.). Programs that pass `--safe` are **partiality-free**. This provides a nice gradient:
- Default: traps are allowed, but behavior is fully deterministic.
- `--safe`: compile-time proof of no traps.
---
## 10. Compiler Implementation Roadmap
| Stage | Content | Deliverable |
|---|---|---|
| **M0** | Lexer + generic S-expression reader + canonical printer | Round-trip tests pass |
| **M1** | Syntax reduction (S-Expr → AST) | Complete AST + error codes |
| **M2** | Type checker (bidirectional + HM + literal overloading + value restriction) | Typed AST |
| **M3** | Tree-walking interpreter | Can run all examples |
| **M4** | Standard library (bignum via GMP or self-implemented; ordered containers via B-Trees) | Algorithm problems solvable |
| **M5** | C backend (or bytecode VM) + optimization | Usable performance |
| **M6** | `--safe` analysis, diagnostic polish, documentation | 1.0 |
1. **Implementation Notes**
1. **Value representation**: `Int` is a bignum; tagged pointers plus a small-integer fast path are recommended; the first version may simply use an `enum Value` union — simplicity first.
2. **`loop/recur`**: compiled to loops, consuming no stack; ordinary recursion retains the call stack with depth checking.
3. **Testing strategy**:
   - Lexing/parsing: round-trip (parse → print → parse → identical AST).
   - Numeric semantics: **differential testing** against Python's `fractions` / `sympy`.
   - Property testing: `div`/`mod` identities, `Rat` reduction, sort stability, `Map` ordering.
---
## 11. Intentionally Omitted Features (and Why)
| Feature | Why not |
|---|---|
| Infix operators and precedence | Precedence is one of the classic sources of LLM errors; prefix calls are zero-ambiguity |
| Significant whitespace | Eliminates indentation errors while completely decoupling formatting from parsing |
| User macros | Macros make "source ≠ executed code," breaking local reasoning |
| Exceptions / stack unwinding | Non-local control flow is hard to reason about; replaced by `Res`/`Opt` + trap |
| `null` | Absence is expressed explicitly with `Opt T` |
| Implicit numeric conversion | Precision loss must be explicit |
| Subtyping / inheritance | High complexity, low benefit |
| Operator overloading | Creates ambiguity; operators are just ordinary functions |
| Type classes | Replaced by "built-in polymorphism + automatically derived structural equality/total order" to reduce compiler complexity |
**An honest note about the syntax choice**: S-expressions are not humanity's favorite syntax, but they are **the only syntax that simultaneously achieves "zero precedence, zero indentation, zero ambiguity, and a 200-line parser."** LLMs have ample prior exposure to the Lisp family, and generating `(f x y)` is as reliable as generating `f(x, y)` — while the former never fails on precedence or indentation.
---
## 12. Open Questions (v2)
1. **Generic constraints**: currently `=`/`cmp` are built-in polymorphic; if custom comparisons are needed, a minimal `Eq`/`Ord` interface must be introduced.
2. **`Rat` performance**: division with large denominators is slow; a `--fast-rat` switch may be needed.
3. **Array views**: `slice` currently returns a copy; views would be more efficient in competitive programming.
4. **Parallelism**: currently fully serial; if needed, consider explicit `par_map` rather than implicit parallelism.
5. **Module system**: v1 is "one file per module + flat imports" — adequate, but not very expressive.
---
## Summary: The Three Things This Language Gives Agents
1. **Determinism** — source is AST, with no whitespace, no precedence, no implicit conversions, and no undefined behavior. The model can reason globally from local information alone.
2. **Mathematical accuracy** — unbounded integers, exact rationals, Euclidean division, explicit IEEE floating point, and exhaustiveness checking.
3. **Repairability** — JSON diagnostics, stable error codes, `--explain`, `--grammar`, and `--safe` mode together form a closed loop in which an agent can self-correct.
