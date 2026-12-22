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
| Local variables shadowing global variables | **No shadowing at all**: local bindings, module-level bindings, imports and the prelude share one name space (compile error on collision) |
| Unpredictable iteration order → irreproducible results | `Map`/`Set` iterate **in key order**; sorting is stable; random numbers use a fixed, explicitly seeded algorithm |
| Integer overflow / undefined division by zero | `Int` is unbounded; fixed-width integers **check for overflow** by default; `div`/`mod` follow Euclidean semantics |
| Floating-point comparison errors | `F64` has explicit IEEE 754 semantics; `=` is always false for NaN; `total_cmp` is provided |
| Macros / metaprogramming make source diverge from execution | **No user macros**; the core forms are the entire syntax |
| Ambiguous standard library / boundary behavior | Every exported function has a **type signature and boundary semantics** (Section 7); canonical output form is specified (Section 5.6) |
| Error messages that cannot be auto-repaired | Diagnostics are emitted as **JSON** with stable error codes and repair hints |

In one sentence: **AXIOM's source code is its AST.** The parser is only 200 lines, the language has no ambiguities, and the compiler never has to guess.

---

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
| Qualified names | `ident::ident` | Module qualification | `algo::dijkstra` |

+ **Convention**: lowercase = value, uppercase = type/constructor, lowercase type variables = type parameters. This rule lets the compiler distinguish "type" from "value" without consulting a symbol table.
+ **Note on `-`**: `-` is not allowed in value identifiers, so `for-collect` must be written as `for_collect`. `-` by itself is a symbolic identifier (the function `-`). When `-` is immediately followed by a digit and begins a token (the preceding character is absent or is whitespace / `(` / `[` / `{` / another non-identifier delimiter), it starts a **negative numeric literal**: `-1`, `-1.5`, `-1e-3`, `-0xFF`. Thus `(- x 1)` is a call to `-`, `(-1)` is the literal `-1`, and `(- -1)` is unary minus applied to `-1`.

### 2.3 Literals
| Category | Syntax | Notes |
|---|---|---|
| Integer | `123`, `1_000`, `0xFF`, `0b1010`, `0o17` | Underscore separators are ignored |
| Decimal | `1.5`, `1e9`, `1.5e-3` | Defaults to `F64` |
| Negative | `-1`, `-1.5`, `-1e-3`, `-0xFF` | Optional `-` directly before a numeric literal at token start |
| Fixed-width suffix | `1i8 1i16 1i32 1i64 1u8 1u16 1u32 1u64` | Forces the type; value must fit in the type (compile error otherwise) |
| Float suffix | `1.0f32 1.0f64` | Forces the type |
| Boolean | `true` `false` | |
| Character | `#\a`, `#\newline`, `#\tab`, `#\space`, `#\u{1F600}` | Unicode scalar value |
| String | `"..."`, escapes `\n \t \r \" \\ \0 \u{...}` | Immutable UTF-8 |
| Unit | `()` | The sole value of type `Unit` |

**Numeric literals are overloaded** (this is the only implicit polymorphism permitted): integer/decimal literals may stand for any of `Int`/`I64`/`F64`/`Rat` before constraint solving; if ultimately unconstrained, **integer literals default to `Int`, and decimal literals default to `F64`**.

### 2.4 Reserved Words

```
def defn data use module if when guard let fn loop recur for for_collect while match and or set! cond else _ as at -> true false
```

`_` is the wildcard, `at` is the sole indexing/access form, `->` is used only for types and signatures, and `guard` is the sole pattern-guard form (so `when` is never ambiguous). Reserved words cannot be used as identifiers.

---

## 3. Syntax (EBNF)
```ebnf
program ::= form*
form ::= def | expr
def ::= "(" "defn" ident param* "->" type expr+ ")"     ; parameters must be annotated; zero params allowed
      | "(" "def" ident type expr ")"
      | "(" "data" Uident "(" ident* ")" ctor* ")"       ; type variable list is mandatory
      | "(" "use" modid ( "[" ident* "]" | "*" ) ")"     ; canonical import form
      | "(" "module" modid form* ")"                     ; module declaration (formerly `mod`)
param ::= "(" ident type ")"                             ; defn: annotation required
fparam ::= ident | "(" ident type ")"                    ; fn: annotation optional
ctor ::= Uident | "(" Uident field* ")"
field ::= type | "(" ident type ")"                      ; named fields generate a .name accessor
type ::= Uident                                          ; Int / user types
      | "(" ")"                                          ; Unit
      | "(" "->" type* type ")"                          ; function type, last one is return type; (-> R) is zero-arg
      | "(" "Tuple" type* ")"
      | "(" Uident type* ")"                             ; (Vec Int) (Map K V) (Opt T)
      | ident                                            ; type variable (lowercase)
literal ::= number | string | char | "true" | "false" | "()"
expr ::= literal | ident | qualid
      | "()" | "(" expr expr* ")"                        ; call (including zero-argument calls)
      | "(" "at" expr+ ")"                               ; indexing/access expression (Ref read with one arg)
      | "(" "if" expr expr expr ")"
      | "(" "when" expr expr+ ")"                        ; returns Unit
      | "(" "let" "(" binding* ")" expr+ ")"
      | "(" "fn" "(" fparam* ")" ("->" type)? expr+ ")"
      | "(" "loop" "(" binding* ")" expr+ ")"
      | "(" "recur" expr* ")"                            ; only in tail position of loop (see 5.1)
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
         | Uident                                        ; nullary constructor pattern (e.g. None, Nil)
         | "(" Uident pattern* ")"                       ; constructor pattern
         | "(" pattern+ ")"                              ; tuple pattern (first element not uppercase)
         | "(" "as" ident pattern ")"                    ; binding alias
         | "(" "guard" pattern expr ")"                  ; guarded pattern (does not count toward coverage)
place ::= "(" "at" expr+ ")"                             ; the only assignable place
```
**Unambiguity**: the three keyword forms of `pattern` begin with reserved words, so they are naturally distinguished from tuple patterns; in `type`, uppercase means constructor and lowercase means type variable; the parameter list of `defn` is explicitly terminated by `->`. After token classification the grammar is LL(1). For implementation, it is recommended to first use a generic S-expression reader and then perform a "dispatch by head" syntax reduction pass.
**Additional static constraints**:
- The `pattern` of `for`/`for_collect` must be irrefutable (a variable, `_`, tuple pattern of irrefutable patterns, or `as` pattern of an irrefutable pattern); constructor and literal patterns are compile errors.
- `match` clauses must cover all values of the scrutinee type (Section 5.5); `guard` clauses do not contribute to coverage.
- `recur` may only appear in a tail position of its directly enclosing `loop` (Section 5.1).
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
| `List T` | Immutable singly linked list (structural sharing); constructors `Nil` / `(Cons x xs)` |
| `Set T` | Ordered mutable set, iterated in ascending key order |
| `Map K V` | Ordered mutable map, iterated in ascending key order |
| `Ref T` | Single-element mutable cell; read with `(at r)`, write with `(set! (at r) v)` |
| `Opt T` | `Some T` \| `None` |
| `Res T E` | `Ok T` \| `Err E` |
| `Ordering` | `Lt` \| `Eq` \| `Gt`; returned by `cmp` / `total_cmp` |
| `(Tuple A B ...)` | Tuple (length >= 2); immutable fields |
| `(-> A B R)` | Fixed-arity function type, **last one is the return type**; `(-> R)` denotes a zero-argument function |
| Opaque stdlib handles | `Dsu`, `(Heap T)`, `(Deque T)`, `(SegTree T)`, `(Fenwick T)`, `Graph`, `Rng`; mutable handles created only by the constructors in Section 7; non-comparable with `=`/`cmp` (compile error); canonical print is a fixed tag such as `#<Heap>` |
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
- **All user types automatically derive structural equality `=` and total order `cmp`** (types containing function types or opaque handles are non-comparable, which is a compile-time error).
- User constructors and fields are ordered: constructors in declaration order, fields in declaration order.
### 4.3 Key Points of the Type Rules
1. **`defn` must be fully annotated** (parameters and return type). This is deliberate: the signature is the LLM's "contract," and writing the signature before the implementation significantly reduces the error rate.
2. **`fn` parameters may be inferred** (monomorphic local inference in the HM style), but may be annotated when needed.
3. **`let` bindings are inferred**, but may be explicitly annotated.
4. **Numeric literal overloading**: integer literals ∈ `{Int, I64, F64, Rat}`, decimal literals ∈ `{F64, Rat}`; after solving, unconstrained literals are typed according to the default rules. Fixed-width float literals with suffix `f32`/`f64` are typed `F32`/`F64`. A literal whose value does not fit its fixed-width type is a compile-time error.
5. **Mixed arithmetic permits only exact promotion**: `Int` may be promoted to `Rat` (lossless); `Int → F64` and `Rat → F64` are **not allowed**. To convert to floating point, you must use `toF64` explicitly. Fixed-width types do not participate in mixed arithmetic.
6. **Value restriction**: only syntactic (non-expansive) values — `fn`, atomic literals, and immutable constructor applications (`Some`, `Ok`, `Err`, `Nil`, `Cons`, user `data` constructors, `tuple` of values, `list` of values) — are generalized. Mutable literals (`[...]`, `{...}`, `#{...}`) and constructor calls (`vec`, `arr`, `set`, `ref`, `heap`, `deque`, ...) are expansive and are **not** generalized; empty mutable containers must be annotated or inferred from subsequent use.
7. **No shadowing**: value names (prelude, imports, top-level `def`/`defn`, local bindings) live in one namespace; see Section 5.4 for the exact binding and collision rules.
```lisp
(+ 1 (/ 1 2))  ; Rat, Int is exactly promoted to Rat
(+ 1.0 1)      ; Compile error: F64 and Int do not match
(+ 1.0 1.0)    ; F64
```
---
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
---
## 6. Core Forms Quick Reference
| Form | Semantics | Example |
|---|---|---|
| `(if c a b)` | Ternary; both branches must have the same type and both must be present | `(if (< x 0) 0 x)` |
| `(when c e...)` | Conditional execution, returns `Unit` | `(when (even? x) (println x))` |
| `(let ((x e) (y T e)) body...)` | **Sequential** binding, immutable | `(let ((n (read_int))) (* n n))` |
| `(fn ((x T) y) -> R body...)` | Anonymous function: one parameter list; each parameter is `x` or `(x T)`; `-> R` optional | `(fn (x) (* x x))` |
| `(loop ((i 0) (acc 1)) body)` | Tail-recursive loop; `recur` guarantees TCO | See below |
| `(recur e...)` | Only in `loop` tail position (5.1); arity must match | |
| `(for (pat coll) body...)` | Iteration, returns `Unit`; `pat` must be irrefutable | `(for (i (range 0 n)) ...)` |
| `(for_collect (pat coll) body)` | Iterate and collect into a `Vec` | `(for_collect (x xs) (* x x))` |
| `(while c body...)` | Loop, returns `Unit` | |
| `(match e clause...)` | Pattern matching with **exhaustiveness checking** | |
| `(cond (c e)... (else e))` | Multi-way branch; `else` is required | |
| `(and e...)` / `(or e...)` | Short-circuit, returns `Bool` | |
| `(set! place e)` | Write to a mutable place `(at ...)`, returns `Unit` | |
| `[1 2 3]` / `{1 "a" 2 "b"}` / `#{1 2}` | Vec / Map / Set literals (expansive, not generalized) | |
**`loop`/`recur` example** (guarantees tail-call optimization, no stack overflow):
```lisp
(loop ((i 0) (acc 0))
  (if (= i n) acc (recur (+ i 1) (+ acc i))))
```
**`match` example** (with guards and destructuring):
```lisp
(match x
  ((guard (Some n) (> n 0)) n)   ; pattern with guard (`guard` is distinct from `when`)
  ((Some n) (neg n))
  (None 0))
```
Guarded patterns are **not counted toward coverage** during exhaustiveness checking, so the `None` branch above is required. Coverage rules: constructor patterns must cover every constructor of the matched data type (recursively in arguments); tuple patterns cover component-wise; `(as x p)` covers exactly what `p` covers; `_` and variable patterns cover everything; `true`/`false` together cover `Bool`; `()` covers `Unit`; any other literal pattern (`Int`, `Str`, `Char`, `F64`, fixed-width) is refutable and never counts toward coverage.
---
## 7. Standard Library
**Visibility and naming rules**
- Prelude names (7.1) are always visible. Every other function/type must be imported: `(use module [name...])` or `(use module *)`. The square-bracket form is the canonical syntax; the old flat form is not accepted.
- `at` and `set!` are **core forms** (Section 3 / Section 6), always available and never imported; do not put them in `use` lists (a `use` list accepts only lowercase value identifiers).
- `module::name` is a qualified reference to a binding of a `use`d module; both the qualified name and the imported unqualified name are available.
- Within one file, prelude names, imported names, and top-level `def`/`defn` names share one value namespace. Duplicate/conflicting names are compile errors (no silent override). Importing the same name from the same module twice is deduplicated. Importing the same name from two different modules is a compile error; use the qualified name and import a different binding, or use selective import lists.
- Operators used as values take their binary form: `+ : (-> T T T)`; unary negation is `neg`. `(- x)` is unary minus, `(- a b ...)` is left-associative subtraction.
- Any type used with `=`, `cmp`, `Map`/`Set` elements/keys, `sort`, or ordered traversal must be comparable (5.3); function types and opaque handles are compile errors in those positions.
- Signatures below use `T`, `K`, `V`, `A`, `B` for type variables; `定宽` means a fixed-width integer type; "numeric T" means `Int`, `Rat`, `F64`, or a fixed-width type where explicitly allowed. Only `Int`/`Rat` mix (promoting to `Rat`); any other mix is a compile error. A `!` function mutates and returns `Unit` unless stated otherwise.

### 7.1 Prelude (Automatically Imported)
| Function / form | Type signature | Semantics and boundaries |
|---|---|---|
| `+` | `(-> T T T)` variadic >= 2 | Numeric T (same type; `Int`/`Rat` mix promotes to `Rat`); left-associative; fixed-width overflow traps. |
| `-` | `(-> T T)` / `(-> T T T)` variadic >= 2 | Unary negation or left-associative subtraction; fixed-width overflow traps. |
| `*` | `(-> T T T)` variadic >= 2 | Same numeric rules as `+`. |
| `/` | `(-> Int Int Rat)`, `(-> Rat Rat Rat)`, `(-> F64 F64 F64)` (+ `Int`/`Rat` mixes -> `Rat`) | Exact division; zero divisor traps for `Int`/`Rat`, IEEE for `F64`; not defined for fixed-width (compile error). |
| `div`, `mod` | `(-> T T T)` | `T` is `Int` or fixed-width same type; Euclidean; divisor zero traps; fixed-width overflow (`minInt div -1`) traps. |
| `pow` | `(-> T Int T)` | `T ∈ {Int, Rat, F64}`; exponent >= 0 else trap; `(pow 0 0) = 1`. |
| `abs`, `neg` | `(-> T T)` | Numeric T; `abs`/`neg` on fixed-width minimum trap on overflow. |
| `min`, `max` | `(-> T T T)` variadic >= 2 | Same comparable type T; uses `cmp` (so `F64` NaN follows `total_cmp`, deterministic). |
| `gcd`, `lcm` | `(-> Int Int Int)` | Non-negative results; `gcd(x,0)=abs(x)`, `gcd(0,0)=0`; `lcm(x,0)=0`. |
| `=` | `(-> T T Bool)` chainable | Structural equality; comparable T only; `F64` IEEE (`NaN` unequal to all); chained form requires all adjacent equal. |
| `!=` | `(-> T T Bool)` | Exactly two args; `(not (= a b))`. |
| `<` `<=` `>` `>=` | `(-> T T Bool)` chainable | Numeric/comparable order; `F64` uses IEEE comparisons (NaN => false); chain means adjacent pairs. |
| `cmp` | `(-> T T Ordering)` | Total order as defined in 5.3; `F64` uses `total_cmp`. |
| `not` | `(-> Bool Bool)` | Boolean negation. |
| `and`, `or` | special forms, `Bool` operands | Short-circuit left-to-right; `(and)` = `true`, `(or)` = `false`. |
| `xor` | `(-> Bool Bool Bool)` | Boolean exclusive-or. |
| `even?`, `odd?` | `(-> Int Bool)` | Integer parity. |
| `toF64`, `toRat`, `toInt` | see 5.3 | Explicit numeric conversions only. |
| `floor`, `ceil`, `trunc`, `round` | see 5.3 | Rounding with ties-to-even for `round`. |
| `sqrt`, `exp`, `log`, `sin`, `cos`, `tan` | `(-> F64 F64)` | IEEE 754; domain violations yield NaN/`-inf`, never trap. |
| `pi`, `inf`, `nan` | `F64` constants | Not functions; reference directly. |
| `nan?` | `(-> F64 Bool)` | True iff NaN. |
| `total_cmp` | `(-> F64 F64 Ordering)` | IEEE total order. |
| `wrap+`, `wrap-`, `wrap*` | `(-> T T T)` | Fixed-width T only; wrapping two's-complement arithmetic (no trap). |
| `panic` | `(-> Str T)` | Traps with the canonical string message; polymorphic return type. |
| Fixed-width conversions | `toI8 toI16 toI32 toI64 toU8 toU16 toU32 toU64 : (-> T T')` | `T` is `Int` or any fixed-width integer; out-of-range value traps; `toX` from the same type is identity. |

### 7.2 `coll` — Collections
`Map` is constructed with the literal `{}` / `{k1 v1 ...}` (there is no `(map ...)` constructor; `map` is the higher-order function). Map literal keys are evaluated left-to-right; duplicate keys keep the last value. `at` in the access table is a core form (not imported); the other names in these tables are `coll` exports.
**Construction**
| Function | Signature | Semantics and boundaries |
|---|---|---|
| `(vec)` | `(-> (Vec T))` | Empty Vec. |
| `(vec n x)` | `(-> Int T (Vec T))` | `n >= 0` else trap; `n` references to `x` (shallow fill; mutable `x` aliases). |
| `arr` | `(-> Int T (Arr T))` | Same as `vec` with fixed length; `n >= 0` else trap. |
| `list` | `(-> T* (List T))` | `(list)` is `Nil`; elements left-to-right. |
| `set` | `(-> T* (Set T))` | Ordered set; duplicate elements (by `=`) collapse. |
| `tuple` | `(-> T1 T2 ... (Tuple T1 T2 ...))` | At least 2 arguments (compile error otherwise). |
| `ref` | `(-> T (Ref T))` | New mutable cell. |
**Access**
| Function | Signature | Semantics and boundaries |
|---|---|---|
| `at` | place or value; see below | `Vec`/`Arr`: index `0 <= i < len`, else trap; `Str`: code-point index, returns `Char`, else trap; `Bytes`: byte index, returns `U8`, else trap; `Map`: key present else trap; `Tuple`: constant index in range else trap; `Ref`: `(at r)` reads the cell. Chained `(at x i j)` = `(at (at x i) j)`. `List` is not indexable. |
| `get` | total version of `at` | `(get coll i)` returns `(Opt T)`; out-of-range/negative/missing key returns `None`. Supports `Vec`/`Arr`/`Str`/`Bytes`/`Map`/`Tuple`; not `Ref` (use `at`) and not `List`. |
| `len` | `(-> T Int)` | `Str` code points, `Bytes` bytes, `Vec`/`Arr`/`List`/`Set`/`Map` element count, `Heap`/`Deque` count, `Graph` vertex count. |
| `keys`, `values` | `(-> (Map K V) (Vec K))`, `(-> (Map K V) (Vec V))` | New Vec in ascending `cmp` key order. |
**Mutation** (`set!` place rules in 5.4; `Vec`/`Arr` out-of-bounds trap, `Map` missing key inserts, `Ref` writes)
| Function | Signature | Semantics |
|---|---|---|
| `set!` | special form | `(set! (at ...) e) -> Unit`. |
| `push!` | `(-> (Vec T) T ())` | Append to the end. |
| `pop!` | `(-> (Vec T) (Opt T))` | Remove and return the last element, or `None` if empty. |
| `insert!` | `(-> (Vec T) Int T ())` | Insert before index `i`, `0 <= i <= len` else trap; shifts right. |
| `erase!` | `(-> (Vec T) Int ())`; `(-> (Map K V) K ())`; `(-> (Set T) T ())` | Vec: remove index `i`, OOB traps. Map/Set: remove key/element if present, no-op otherwise. |
| `clear!` | `(-> (Vec T) ())` / `(-> (Map K V) ())` / `(-> (Set T) ())` / `(-> (Heap T) ())` / `(-> (Deque T) ())` | Remove all elements. |
| `sort!` | `(-> (Vec T) ())` | In-place stable ascending sort by `cmp`. |
| `reverse!` | `(-> (Vec T) ())` | Reverse in place. |
**Transformation**
| Function | Signature | Semantics |
|---|---|---|
| `map` | `(-> (-> A B) (Vec A) (Vec B))` | New Vec, order preserved. |
| `filter` | `(-> (-> A Bool) (Vec A) (Vec A))` | New Vec preserving order. |
| `fold` | `(-> (-> Acc Elem Acc) Acc (Vec Elem) Acc)` | Left fold; `(fold + 0 xs)` works since `+` as a value is binary. |
| `fold_right` | `(-> (-> Elem Acc Acc) Acc (Vec Elem) Acc)` | Right fold. |
| `zip` | `(-> (Vec A) (Vec B) (Vec (Tuple A B)))` | Length = min of lengths; truncates the longer. |
| `enumerate` | `(-> (Vec A) (Vec (Tuple Int A)))` | Pairs `(i, x)` with `i` starting at 0. |
| `range` | `(-> Int (Vec Int))`; `(-> Int Int (Vec Int))`; `(-> Int Int Int (Vec Int))` | Eager materialized Vec. `(range n)`: `[0,n)` with step 1 (empty if `n<0`); `(range a b)`: step +1 `[a,b)` (empty if `a>=b`); `(range a b step)`: `step=0` traps; positive step requires `a<b` else empty; negative step requires `a>b` else empty. |
| `slice` | `(-> (Vec A) Int Int (Vec A))`; `(-> Str Int Int Str)` | Copy of half-open `[start,end)`; requires `0 <= start <= end <= len` else trap. |
| `append` | `(-> (Vec A) (Vec A) (Vec A))`; `(-> Str Str Str)` | New concatenated value. |
| `concat` | `(-> (Vec (Vec A)) (Vec A))` | Flatten one level (new Vec). |
| `flat` | `(-> (-> A (Vec B)) (Vec A) (Vec B))` | Map each element to a Vec left-to-right, then concatenate. |
**Aggregation**
| Function | Signature | Semantics |
|---|---|---|
| `sum`, `prod` | `(-> (Vec T) T)` | Numeric T; empty sum is zero of T, empty product is one of T. |
| `count` | `(-> (-> A Bool) (Vec A) Int)` | Number of elements satisfying predicate. |
| `find` | `(-> (-> A Bool) (Vec A) (Opt A))` | First satisfying element, else `None`. |
| `index_of` | `(-> (Vec A) A (Opt Int))` | First index equal (`=`) to value, else `None`. |
| `contains?` | `(-> (Vec A) A Bool)`; `(-> (Set T) T Bool)`; `(-> (Map K V) K Bool)` | Membership by `=` (Vec/Set) or key presence (Map). |
| `min_of`, `max_of` | `(-> (Vec T) (Opt T))` | Using `cmp` total order; `None` on empty. |
**Sorting and searching** (all use `cmp`, ascending)
| Function | Signature | Semantics |
|---|---|---|
| `sort` | `(-> (Vec T) (Vec T))` | New Vec, stable. |
| `sort_by_key` | `(-> (-> A K) (Vec A) (Vec A))` | New stable Vec; key function evaluated once per element, left-to-right. |
| `sort_by` | `(-> (-> A A Ordering) (Vec A) (Vec A))` | New stable Vec; comparator must be a strict weak order (precondition). |
| `binary_search` | `(-> (Vec T) T Bool)` | Requires sorted ascending by `cmp`; membership under `cmp` (`Eq`). |
| `lower_bound` | `(-> (Vec T) T Int)` | First index `i` with `cmp(xs[i], x) != Lt`, or `len xs`. |
| `upper_bound` | `(-> (Vec T) T Int)` | First index `i` with `cmp(xs[i], x) == Gt`, or `len xs`. |
**Sequences**
| Function | Signature | Semantics |
|---|---|---|
| `prefix_sums` | `(-> (Vec T) (Vec T))` | Numeric T; returns length `len+1`: `r[0]=0`, `r[i+1]=r[i]+xs[i]`. |
| `accumulate` | `(-> (-> Acc Elem Acc) Acc (Vec Elem) (Vec Acc))` | Returns length `len+1`: `r[0]=init`, `r[i+1]=f(r[i], xs[i])`. |
| `unique` | `(-> (Vec T) (Vec T))` | New Vec; removes duplicates by `=`, preserving first occurrences. |
| `group_by` | `(-> (-> A K) (Vec A) (Map K (Vec A)))` | Key function evaluated once per element left-to-right; group Vecs preserve order; Map ordered by key `cmp`. |

### 7.3 `math` — Number Theory, Combinatorics, Matrices
Matrices are represented as `(Vec (Vec T))` with independent rows.
| Function | Signature | Semantics and boundaries |
|---|---|---|
| `isqrt` | `(-> Int Int)` | `n >= 0` else trap; floor of the square root. |
| `powmod` | `(-> Int Int Int Int)` | `(powmod a e m)`: `e >= 0`, `m >= 1` else trap; exact `a^e mod m` in `[0, m)`. |
| `invmod` | `(-> Int Int (Opt Int))` | `(invmod a m)`: `m >= 1` else trap; inverse in `[0, m)` if `gcd(a,m)=1`, else `None`. |
| `is_prime` | `(-> Int Bool)` | Exact deterministic test; `n < 2` returns `false`. |
| `factorize` | `(-> Int (Map Int Int))` | `n >= 1` else trap; prime factorization as sorted `Map` prime -> exponent; `factorize 1` is `{}`. |
| `sieve` | `(-> Int (Vec Int))` | All primes `<= n` in ascending order; `n < 2` yields `[]`. |
| `ncr`, `npr` | `(-> Int Int Int)` | `n >= 0` else trap; `k < 0` or `k > n` returns `0`. |
| `catalan` | `(-> Int Int)` | `n >= 0` else trap; `C_0 = 1`. |
| `fib` | `(-> Int Int)` | `n >= 0` else trap; `F_0 = 0`, `F_1 = 1`. |
| `mat` | `(-> Int Int T (Vec (Vec T)))` | `n,m >= 0` else trap; `n` independent rows, each `m` references to `x`. |
| `matmul` | `(-> (Vec (Vec T)) (Vec (Vec T)) (Vec (Vec T)))` | Numeric T; requires inner dimensions equal else trap; returns new matrix; no alias. |
| `matpow` | `(-> (Vec (Vec T)) Int (Vec (Vec T)))` | Square matrix required and `e >= 0` else trap; returns new matrix; `e = 0` is the identity. |
| `transpose` | `(-> (Vec (Vec T)) (Vec (Vec T)))` | Rectangular rows must all have equal length else trap; returns new matrix. |
| `identity` | `(-> Int (Vec (Vec T)))` | `n >= 0` else trap; `n×n` identity with `1`/`0` in T (T inferred from context, default `Int`). |

### 7.4 `algo` — Graphs and Data Structures
Opaque handle types (`Dsu`, `Heap T`, `Deque T`, `SegTree T`, `Fenwick T`, `Graph`) are created only by their constructors; indices are 0-based.
**Disjoint-set union (`Dsu`)**
| Function | Signature | Semantics |
|---|---|---|
| `dsu` | `(-> Int Dsu)` | `n >= 0` else trap; elements `0..n-1`; each in its own set. |
| `dsu_find` | `(-> Dsu Int Int)` | Representative with path compression; invalid index traps. |
| `dsu_union` | `(-> Dsu Int Int Bool)` | Merge sets of two valid indices; returns `true` iff they were different and merged; invalid index traps. |
**Segment tree (`SegTree T`)**
| Function | Signature | Semantics |
|---|---|---|
| `segtree` | `(-> Int (-> T T T) T (SegTree T))` | `n >= 0` else trap; `f` must be associative and `e` its identity (precondition); all leaves initialize to `e`. |
| `segtree_set!` | `(-> (SegTree T) Int T ())` | `0 <= i < n` else trap; sets leaf `i` and updates ancestors in left-to-right order of `f`. |
| `segtree_fold` | `(-> (SegTree T) Int Int T)` | `0 <= l <= r <= n` else trap; fold over `[l,r)` in index order; `l == r` returns `e`. |
**Fenwick tree (`Fenwick T`, T numeric)**
| Function | Signature | Semantics |
|---|---|---|
| `fenwick` | `(-> Int (Fenwick T))` | `n >= 0` else trap; initial array of `n` zeros in T (T inferred from use/annotation, default `Int`). |
| `bit_add!` | `(-> (Fenwick T) Int T ())` | `0 <= i < n` else trap; adds delta to position `i`. |
| `bit_sum` | `(-> (Fenwick T) Int T)` | `0 <= i <= n` else trap; sum of positions `[0, i)`; `i = 0` is the zero of T. |
**Min-heap (`Heap T` by `cmp`)**
| Function | Signature | Semantics |
|---|---|---|
| `heap` | `(-> (Heap T))` | Empty min-heap ordered by `cmp`. |
| `heap_push!` | `(-> (Heap T) T ())` | Insert. |
| `heap_pop!` | `(-> (Heap T) T)` | Remove and return min; empty traps. |
| `heap_peek` | `(-> (Heap T) T)` | Return min without removing; empty traps. |
| `heap_len` | `(-> (Heap T) Int)` | Number of elements. |
**Deque (`Deque T`)**
| Function | Signature | Semantics |
|---|---|---|
| `deque` | `(-> (Deque T))` | Empty deque. |
| `push_front!`, `push_back!` | `(-> (Deque T) T ())` | Insert at front/back. |
| `pop_front!`, `pop_back!` | `(-> (Deque T) (Opt T))` | Remove and return end element, or `None` if empty. |
**Graph (`Graph`, directed, simple, weighted with `Int` edges)**
| Function | Signature | Semantics |
|---|---|---|
| `graph` | `(-> Int Graph)` | `n >= 0` else trap; `n` vertices `0..n-1`, no edges. |
| `add_edge!` | `(-> Graph Int Int Int ())` | `(add_edge! g u v w)`: directed edge `u -> v` with weight `w`; `u,v` in range else trap; an existing `(u,v)` edge is replaced by `w` (no parallel edges). |
| `bfs` | `(-> Graph Int (Vec Int))` | Unweighted edge-count distances from `s` (weights ignored); `-1` if unreachable; `s` in range else trap. Neighbors scanned ascending by target. |
| `dfs` | `(-> Graph Int (Vec Int))` | Preorder of vertices reachable from `s`; neighbors ascending by target; `s` in range else trap. |
| `dijkstra` | `(-> Graph Int (Vec (Opt Int)))` | Shortest distances from `s` as `Some d`/`None` unreachable; `s` in range else trap; traps if the graph contains any negative-weight edge (precondition checked over all edges). |
| `bellman_ford` | `(-> Graph Int (Opt (Vec (Opt Int))))` | Distances from `s`; `None` if a negative cycle is reachable from `s`; otherwise `Some` distance Vec with `None` for unreachable; `s` in range else trap. |
| `floyd` | `(-> Graph (Opt (Vec (Vec (Opt Int)))))` | All-pairs shortest paths; `None` if any negative cycle exists; otherwise matrix with `None` for unreachable and diagonal `0`. |
| `topo_sort` | `(-> Graph (Opt (Vec Int)))` | Kahn's algorithm; among available vertices pick the smallest index (min-heap order); `None` if the graph has a cycle; weights ignored. |
| `scc` | `(-> Graph (Vec (Vec Int)))` | Strongly connected components; vertices inside each component sorted ascending; components sorted by their smallest vertex ascending; weights ignored. |

### 7.5 `str` / `io` / `test` / `rand`
**`str` module**
| Function | Signature | Semantics and boundaries |
|---|---|---|
| `str` | `(-> T Str)` | Canonical form (5.6) of a printable value. |
| `chars` | `(-> Str (Vec Char))` | Code points in order. |
| `bytes` | `(-> Str Bytes)` | UTF-8 encoding. |
| `split` | `(-> Str Str (Vec Str))` | Split on non-empty separator; empty separator traps; consecutive separators produce empty parts. |
| `join` | `(-> Str (Vec Str) Str)` | Insert separator between elements; empty Vec yields `""`. |
| `parse_int` | `(-> Str (Opt Int))` | Strict decimal: optional `+`/`-` then ASCII digits; no whitespace/underscores; failure returns `None`. |
| `parse_rat` | `(-> Str (Opt Rat))` | `p` or `p/q` with optional signs and ASCII digits; `q = 0` or malformed returns `None`; result reduced. |
| `parse_f64` | `(-> Str (Opt F64))` | Same lexical decimal/scientific forms as literals, plus `inf`, `-inf`, `nan`; correctly rounded to nearest ties-to-even; malformed returns `None`. |
| `fmt` | `(-> Str T* Str)` | Each `{}` replaced left-to-right by canonical form of the corresponding arg; `{{`/`}}` produce literal `{`/`}`; argument count mismatch traps. |
| `char_at` | `(-> Str Int (Opt Char))` | Code-point index; negative/out-of-range returns `None`. |
| `ord` | `(-> Char Int)` | Unicode scalar value. |
| `chr` | `(-> Int Char)` | Invalid scalar value (out of range or surrogate `0xD800..0xDFFF`) traps. |
| `starts_with?`, `ends_with?` | `(-> Str Str Bool)` | Prefix/suffix test. |
| `find_str` | `(-> Str Str (Opt Int))` | First code-point index of needle; empty needle returns `Some 0`; absent returns `None`. |
| `trim` | `(-> Str Str)` | Remove leading/trailing Unicode `White_Space`. |
**`io` module**
| Function | Signature | Semantics and boundaries |
|---|---|---|
| `read_line` | `(-> (Opt Str))` | Next line without trailing `\n`/`\r\n`; `None` at EOF. |
| `read_int` | `(-> Int)` | Skip whitespace, parse one signed decimal integer; EOF or malformed token traps. |
| `read_ints` | `(-> (Vec Int))` | Read all remaining whitespace-separated tokens as integers; EOF gives empty Vec; malformed token traps. |
| `read_all` | `(-> Str)` | Remaining stdin decoded as strict UTF-8; invalid UTF-8 traps. |
| `read_bytes` | `(-> Bytes)` | Remaining stdin as bytes. |
| `print`, `println` | `(-> T ())` | Canonical form (no newline / plus `\n`) to stdout; printable T. |
| `write` | `(-> Str ())` | Raw string to stdout, no newline. |
| `eprint`, `eprintln` | `(-> T ())` | Same as `print`/`println` to stderr. |
| `flush!` | `(-> Unit)` | Flush stdout/stderr. |
**`test` module**
| Function | Signature | Semantics |
|---|---|---|
| `assert!` | `(-> Bool ())` | Traps if `false`. |
| `assert=` | `(-> T T ())` | Traps if `(= a b)` is `false` (NaN never passes). |
| `assert_close!` | `(-> F64 F64 F64 ())` | `eps >= 0` and finite else trap; passes iff `|a-b| <= eps` (NaN fails). |
**`rand` module** (fixed algorithm, reproducible across implementations)
| Function | Signature | Semantics |
|---|---|---|
| `rng` | `(-> Int Rng)` | Seed a generator: SplitMix64 expands the 64-bit two's-complement seed into xoshiro256** state; output uses xoshiro256**. |
| `next_int` | `(-> Rng Int)` | Next 64-bit unsigned output as `Int` in `[0, 2^64)`. |
| `next_f64` | `(-> Rng F64)` | `(next_u64 >> 11) * 2^-53` in `[0, 1)`. |
| `shuffle!` | `(-> Rng (Vec T) ())` | In-place Fisher-Yates: for `i` from `len-1` down to `1`, `j = next_u64 mod (i+1)`, swap positions `i` and `j`. |
---
## 8. Example Programs
### 8.1 Longest Increasing Subsequence (O(n log n))
```lisp
(use coll [vec push! len lower_bound])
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
(use coll [vec range])
(defn knapsack (n Int) (cap Int) (ws (Vec Int)) (vs (Vec Int)) -> Int
  (let ((dp (vec (+ cap 1) 0)))
    (for (i (range 0 n))
      (for (c (range cap (- (at ws i) 1) -1))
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
(use coll [fold range])
(use io [println])
(defn harmonic (n Int) -> Rat
  (fold (fn (acc i) (+ acc (/ 1 i))) 0 (range 1 (+ n 1))))
(println (harmonic 10))  ; Outputs 7381/2520 (exact value, not a floating-point approximation)
```
### 8.5 Dijkstra
```lisp
(use coll [vec push! len tuple])
(use algo [heap heap_push! heap_pop! heap_len])
(def big Int 1000000000000000000)  ; Int sentinel: unbounded Int never overflows
(defn dijkstra (n Int) (adj (Vec (Vec (Tuple Int Int)))) (s Int) -> (Vec Int)
  (let ((dist (vec n big))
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
- `axc --ir main.axm [--out main.ll]` (alias `--emit-ir`): lowers the AST to LLVM IR objects and emits textual LLVM IR.
- `axc build main.axm [--out program.exe] [--ir-out main.ll]`: generates IR, verifies it with LLVM, and compiles/links a native x86-64 executable through `LLVM-C.dll` + `clang`.
- `axc run main.axm [--out program.exe] [--ir-out main.ll]`: compiles as in `build`, executes the native program, and returns its exit code. Top-level expressions execute in source order; a zero-argument `defn main` is called automatically, and an `Int` return from `main` becomes the process exit code.
### 9.2 `--safe` Mode
An optional **trap-elimination** analysis: rejects any expression that could possibly trap (non-constant-index `at`, `div` that could divide by zero, non-exhaustive matches, and the per-function boundary traps in Section 7). Programs that pass `--safe` are **partiality-free**. This provides a nice gradient:
- Default: traps are allowed, but behavior is fully deterministic.
- `--safe`: compile-time proof of no traps.
### 9.3 LLVM Backend (Implemented Subset)
The current `Axiom.LLVM` backend (in `Axiom.vbproj`, through `VisualStudio.NET5.vbproj`'s LLVM wrapper) parses AXIOM, infers backend types, lowers the AST to `IRModule`/`IRFunction`/`IRInstruction` objects, renders IR text, verifies it via `LLVM-C.dll`, and links an x64 executable with the LLVM toolchain in `C:\clang+llvm-23.1.7-x86_64-pc-windows-msvc\bin` (override with `LLVM_BIN_DIR`/`LLVM_HOME` or `llvmBinDir`).
Supported today:
- Types: `Int` (lowered to signed `i64`), `I8/I16/I32/I64`, `U8/U16/U32/U64` (same-width integer storage; operations use signed semantics), `F32`/`F64`, `Bool`, `Char`, `Str`, `Ordering`, `Unit`, caller-provided one-dimensional arrays `(Arr T)` (raw `ptr` buffers; `(Arr F64)` is supported in interop APIs as `Double()`), dynamic vectors `(Vec T)`, optionals `(Opt T)`, results `(Res T E)`, lists `(List T)`, ordered sets `(Set T)`, ordered maps `(Map K V)`, references `(Ref T)`, tuples `(Tuple A B ...)`, first-class function values `(-> A B R)`, opaque standard-library handles (`Dsu`, `(Heap T)`, `(Deque T)`, `(SegTree T)`, `(Fenwick T)`, `Graph`, `Rng`), and fixed-width SIMD vectors `(V2 T)` / `(V4 T)` / `(V8 T)` / `(V16 T)` (lowered to LLVM `<N x T>`; see 9.7).
- Forms: top-level `defn`, `def`, `use`, `module` (flattened; `use` is accepted for compatibility but names resolve globally), `let`, `if`, `when`, `cond`, `and`/`or` (short-circuit), `loop`/`recur`, `while`, `fn` expressions/closures, `for`/`for_collect` over `(range ...)`, `Vec`, `List`, `Set` and `Map`, collection literals `[...]` / `{...}` / `#{...}`, `match` over built-in `Opt`/`Res`/`List`/tuple/literal/guard patterns, top-level expressions, and zero-argument `main` entry convention.
- Expressions/builtins: prelude numeric/math helpers (`pow gcd lcm floor ceil trunc round exp log sin cos tan sqrt fma nan? total_cmp cmp wrap+/wrap-/wrap* toI8..toU64 toF64 toF32 toInt even? odd?`), Euclidean `div`/`mod`, `min`/`max`/`abs`/`neg`, chained comparisons, SIMD constructors/splat/load/store/vsel/reductions, the standard library `coll` / `math` / `str` / `io` / `test` / `rand` / `algo` functions (see 9.8), array/vector/map/string/tuple/ref indexing `(at ...)` and `set!` (including chained places), string interpolation via `fmt`, canonical printing `str`/`print`/`println`/`eprint`/`eprintln`/`write`, and SIMD lane extraction `(at vector literal-index)`.
- Standard-library runtime: an embedded C runtime (`src/Axiom/Runtime/axiom_rt.c`) is compiled with the toolchain `clang.exe` and linked into every executable or library; no external AXIOM runtime library is required.
Limitations (reported as structured `G0001`/`G0003` diagnostics):
- `Int` is not yet arbitrary precision (64-bit native); fixed-width overflow traps are not emitted; `Rat`/`toRat`/`parse_rat` and `Int / Int -> Rat` are not implemented.
- `Bytes`/`bytes`/`read_bytes`, the `arr` constructor (use `(Vec T)` and `vec`; `(Arr T)` remains a raw interop buffer), user-defined `data` declarations/generic type variables, and full HM type inference/name-shadowing/exhaustiveness checks are not yet lowered. Empty or element-type-erased containers (`(vec)`, `(heap)`, `(deque)`, `(fenwick n)`, `[]`, `{}`, `#{}`) need a type annotation or other expected-type context unless noted.
- `(Arr T)` remains a caller-provided flat buffer with no length/bounds checks; dynamic `Vec`/`Map`/`Set`/handles trap on invalid indexes as specified. `--safe` trap elimination remains roadmap work.
### 9.4 AXIOM Project Files (`*.axproj`) and VB.NET Interop
An AXIOM library project is a JSON file (`*.axproj`, vbproj-style metadata) placed in the folder containing its `.axm` sources. Build it with:
```bash
axc build MyLib.axproj --diags=json
```
Project schema (all keys except `name`/`outputName` have defaults; keys are case-insensitive; comments/trailing commas allowed; a nested `metadata` object may supply `name`/`version`/`description`/`author`):
```json
{
  "name": "MyLib",
  "version": "1.0.0",
  "description": "Native math library consumed from VB.NET.",
  "author": "...",
  "outputType": "library",
  "outputName": "MyLib",
  "outputDirectory": "bin",
  "rootNamespace": "My.Company.Interop",
  "interopModule": "MyLibInterop",
  "interopFile": "bin/MyLibInterop.vb",
  "generateInterop": true,
  "targetTriple": "x86_64-pc-windows-msvc",
  "llvmBinDir": null,
  "sources": { "include": [ "**/*.axm" ], "exclude": [ "bin/**", "obj/**", "ignored/**" ] },
  "exports": [ "add", "fib" ]
}
```
- **Output type**: currently only `library` (aliases `staticLibrary`/`dll`) is supported. `outputType`, `outputName`, `outputDirectory`, interop settings and metadata are validated (`J0001` invalid JSON, `J0002` invalid metadata, `J0003` no matching sources, `J0004` project I/O failure).
- **Automatic source discovery (vbproj-like globbing)**: all `.axm` files under the project directory are collected recursively; default include is `**/*.axm`; default excludes are `bin/**`, `obj/**` and the configured output directory; custom `sources.include`/`sources.exclude` (or top-level `exclude`/`excludes`) are supported. Relative paths are sorted deterministically before compilation.
- **Exports**: by default every top-level `defn` from all project sources is exported; a non-empty `exports` list restricts exports to those function names (unknown names fail with `G0002`). Each exported LLVM function uses `dllexport` linkage with symbol `axm_fn_<mangled-name>`.
- **Library initialization**: in library mode there is no executable `main`; a private `axm_library_init` runs top-level `def`/expressions once (guarded by a module flag) and is invoked at the entry of each exported API function. Avoid concurrent first calls to the library (initialization is not atomically synchronized).
- **Build artifacts** in `<outputDirectory>`:
  - `<outputName>.ll` — LLVM IR text (single module combining all project sources);
  - `<outputName>.obj` — x86-64 COFF object emitted by `LLVM-C.dll`;
  - `<outputName>.dll` — native x86-64 DLL linked with `clang -shared`, exporting the API symbols (used by VB.NET P/Invoke);
  - `<outputName>.lib` — **true static COFF library archive** (`llvm-lib`) containing `<outputName>.obj`; can be statically linked by a native C/C++ program (the DLL import library produced during linking is intentionally replaced by this static archive);
  - `<InteropModule>.vb` — auto-generated VB.NET P/Invoke module (path from `interopFile`, default `<outputDirectory>/<interopModule>.vb`; disable with `"generateInterop": false`).
- **Generated VB.NET module**: emits `Namespace Global.<rootNamespace>` (when non-empty) and `Public Module <interopModule>` with `Public Const LibraryFile As String = "<outputName>.dll"`. For each exported AXIOM function it emits a private blittable `DllImport(..., EntryPoint:="<symbol>", CallingConvention:=CallingConvention.Cdecl, ExactSpelling:=True)` raw entry plus a public typed wrapper:
  - `Int`/`I64`/`U64` → `Long`; `I32`/`U32` → `Integer`; `I16`/`U16` → `Short`; `I8`/`U8` → `SByte`; `F32` → `Single`; `F64` → `Double`; `Unit` → `Sub`;
  - `Bool` → one-byte `Byte` in the raw ABI and `Boolean` in the public wrapper (`CByte(1)/CByte(0)`, `<> 0`);
  - `Str` → `IntPtr` in the raw ABI and `String` in the public wrapper using `Marshal.StringToCoTaskMemUTF8` / `Marshal.FreeCoTaskMem` for parameters (null-terminated UTF-8; the callee must not retain the pointer) and `Marshal.PtrToStringUTF8` for returned pointers (null → `Nothing`).
  Place `<outputName>.dll` next to the .NET assembly or configure a DLL search path. Example generated declaration:
```vbnet
<DllImport("MyLib.dll", EntryPoint:="axm_fn_add", CallingConvention:=CallingConvention.Cdecl, ExactSpelling:=True)>
Private Function __axm_raw_axm_fn_add(a As Long, b As Long) As Long
End Function
Public Function add(a As Long, b As Long) As Long
    Return __axm_raw_axm_fn_add(a, b)
End Function
```
- **CLI JSON result**: `axc build MyLib.axproj --diags=json` returns `{"ok":true,"mode":"library","project":{...},"sources":[...],"outputs":{"ir":"...","object":"...","staticLibrary":"...","dll":"...","interopModule":"..."},"exports":[{"name":"add","symbol":"axm_fn_add","returnType":"Int64","parameters":[{"name":"a","type":"Int64"},...]}],"diags":[]}`; the same subset/limitations of Section 9.3 apply to exported native function signatures. Interop array parameters `(Arr F64)` / `(Vec F64)` become `Double()` in the generated VB wrapper (pinned with `GCHandle` for the duration of the native call; raw ABI is `IntPtr`).
### 9.5 Demo: PCA Dimensionality Reduction
- `demo/PcaAxiom/PcaDemo.axproj` + `demo/PcaAxiom/pca.axm`: AXIOM library implementing generic covariance PCA (feature means, covariance matrix, Jacobi eigendecomposition with Newton-based square root, descending eigenvalue order, explained variance ratios, loadings and scores) over caller-provided `(Arr F64)` buffers. Exported API:
  `pca_fit(samples (Arr F64), n Int, d Int, k Int, scores (Arr F64), loadings (Arr F64), means (Arr F64), explained (Arr F64), eigenvalues (Arr F64), workspace (Arr F64)) -> Unit`.
- `demo/VbPcaDemo/VbPcaDemo.vbproj` + `Program.vb`: VB.NET demo referencing the generated `PcaDemoInterop.vb` and `PcaDemo.dll`; reads `demo/bezdekIris.csv` (150 rows, D1..D4 features), calls `PcaDemoInterop.pca_fit`, prints means, eigenvalues, explained-variance contributions (PC1 ≈ 92.46%, PC2 ≈ 5.31%, cumulative 97.77%), loadings, 2D PCA scores (PC1/PC2), and verifies Iris PCA ratios, orthonormal loadings, and score variance identities.
- Build/run:
  ```bash
  axc build demo/PcaAxiom/PcaDemo.axproj
  dotnet build demo/VbPcaDemo/VbPcaDemo.vbproj
  demo/VbPcaDemo/bin/Debug/net10.0/VbPcaDemo.exe
  ```
### 9.6 Demo: MLP (Multi-Layer Perceptron) Training and Inference
- `demo/MlpAxiom/MlpDemo.axproj` + `demo/MlpAxiom/mlp.axm`: AXIOM library implementing a fully connected classifier `d → h (ReLU) → classes (softmax)` with deterministic LCG weight initialization, online SGD with softmax cross-entropy gradient, and probability inference. Softmax `exp` and cross-entropy `log` are implemented in AXIOM (range-reduced Taylor series) so the library needs no external math runtime. Exported APIs:
  - `mlp_init(w1, b1, w2, b2, d, h, classes, seed) -> Unit` (Xavier-like `[-0.7, 0.7)` LCG initialization, zero biases);
  - `mlp_train_epoch(samples, targets, n, d, h, classes, w1, b1, w2, b2, lr, workspace) -> F64` (one online SGD pass, returns mean cross-entropy loss);
  - `mlp_predict_proba(samples, n, d, h, classes, w1, b1, w2, b2, probs, workspace) -> Unit` (softmax probabilities `n × classes`).
  Arrays are caller-allocated flat `(Arr F64)` buffers; `workspace` requires at least `2*h + 2*classes + 2` values (`a1`, logits, probabilities, hidden deltas, max logit, sumExp).
- `demo/VbMlpDemo/VbMlpDemo.vbproj` + `Program.vb`: VB.NET consumer using the generated `MlpDemoInterop.vb` / `MlpDemo.dll`; reads `demo/bezdekIris.csv`, performs a deterministic stratified 80/20 split (120 train / 30 test), shuffles training rows per epoch, trains a `4 → 10 (ReLU) → 3 (softmax)` MLP for 300 epochs (`lr = 0.05`) through `mlp_train_epoch`, runs inference through `mlp_predict_proba`, prints loss progress, train/test accuracy, test confusion matrix and softmax probability examples, and asserts finite decreasing loss, ≥90% train/test accuracy, valid probabilities summing to 1, and the expected split sizes. Reference run: test accuracy 96.67% (29/30), train accuracy 95.00%.
- Build/run:
  ```bash
  axc build demo/MlpAxiom/MlpDemo.axproj
  dotnet build demo/VbMlpDemo/VbMlpDemo.vbproj
  demo/VbMlpDemo/bin/Debug/net10.0/VbMlpDemo.exe
  ```
### 9.7 SIMD Vectors (LLVM Backend Extension)
The LLVM backend implements fixed-width SIMD vectors as LLVM `<N x T>` values so numeric kernels can process 2/4/8/16 lanes per instruction. SIMD is a backend-level extension to the v1.0 library: it introduces **no new syntax** (vector types are ordinary type applications and SIMD operations are prelude calls), so the lexer, parser and canonical formatter are unchanged.

**Vector types**: `(V2 T)`, `(V4 T)`, `(V8 T)`, `(V16 T)` where lane type `T` is one of `F64`, `F32`, `I64`/`U64`, `I32`/`U32`, `I16`/`U16`, `I8`/`U8`, or `Bool` (comparison masks, LLVM `<N x i1>`). Lane types are explicit: mixing scalar and vector operands or different vector types is a compile error (`G0003`); use a splat builtin to broadcast a scalar.

**Prelude builtins (no `use` required)**:
| Form | Semantics |
|---|---|
| `(v2 a b)` `(v4 a b c d)` `(v8 ...)` `(v16 ...)` | Construct a vector from `N` scalar lane values (all same type) |
| `(v2_splat x)` `(v4_splat x)` `(v8_splat x)` `(v16_splat x)` | Broadcast scalar `x` to all `N` lanes |
| `(v2_load arr i)` `(v4_load arr i)` `(v8_load arr i)` `(v16_load arr i)` | Load `N` consecutive elements from `(Arr T)`/`(Vec T)` starting at element index `i` (element-aligned vector load; no bounds checks) |
| `(v2_store arr i v)` `(v4_store arr i v)` `(v8_store arr i v)` `(v16_store arr i v)` | Store vector `v` into `arr[i .. i+N-1]`; returns `Unit` |
| `+` `-` `*` `/` | Element-wise vector arithmetic with the same rules as scalars (`-` unary allowed; `/` only for F32/F64 lanes) |
| `neg` `abs` `min` `max` | Element-wise unary/min/max |
| `(fma a b c)` | Fused multiply-add `a*b+c` (`llvm.fma`), scalar or vector F32/F64 |
| `(sqrt x)` | IEEE square root (`llvm.sqrt`), scalar or vector F32/F64 |
| `=` `!=` `<` `<=` `>` `>=` | Exactly two vector operands, element-wise comparison returning mask `(VN Bool)`; F32/F64 use IEEE ordered predicates (NaN makes `< <= > >= =` false and `!=` true) |
| `(vsel mask a b)` | Lane-wise selection: `mask` lane true selects `a` lane, otherwise `b` lane |
| `(hsum v)` `(hmax v)` `(hmin v)` | Horizontal reduction to the scalar lane type in lane order `0..N-1` (deterministic left-to-right sequential semantics matching scalar `+`/`min`/`max`) |
| `(at v i)` | Extract lane `i`; `i` must be an integer literal in `[0, N-1]` (compile error otherwise); works on masks too (`Bool`) |
| `(toF64 x)` `(toF32 x)` | Explicit lane-wise numeric conversion for scalars or vectors (`F32→F64`, `F64→F32`, integer→float) |

**Limitations and notes**:
- Vector values are immutable SSA values; `set!` on a vector is a compile error (use `vN_store`).
- `div`/`mod`, `toInt`, printing vector values, chained vector comparisons, and `(Arr (V... T))` are rejected (`G0001`/`G0003`).
- Comparisons return masks; combine masks with nested `vsel` (there are no vector logical operators).
- Exported library APIs cannot expose vector parameters or return values across the C ABI (`G0001`); export `(Arr F64)`/`(Arr F32)` buffers and use `v4_load`/`v4_store` inside the AXIOM function.
- Loads/stores assume valid element ranges; the backend emits no bounds checks (consistent with existing `Arr` semantics).
- The backend emits straight IR without optimization passes; LLVM legalizes each vector width to the target (baseline x86-64 SSE2, so `(V4 F64)` lowers to SSE2 register pairs while still executing one vector operation per IR instruction).
- Example:
```lisp
(use io [println])
(defn dot4 (a (V4 F64)) (b (V4 F64)) -> F64
  (hsum (* a b)))
(println (toInt (dot4 (v4 1.0 2.0 3.0 4.0) (v4 5.0 6.0 7.0 8.0))))  ; 70
; Clamp negative lanes of 4-wide buffers to zero:
(let ((d (v4_load xs 0))
      (m (< d (v4_splat 0.0))))
  (v4_store ys 0 (vsel m (v4_splat 0.0) d)))
```
### 9.8 Standard Library (LLVM Backend Implementation)
The standard library of Section 7 is implemented through a compiled C runtime (`axiom_rt.c`, embedded in `Axiom.vbproj`) plus LLVM lowering in `LlvmIRGenerator.StdLib*.vb` / `LlvmIRGenerator.Closures.vb`. All standard-library names are available unqualified (the backend accepts `use` declarations but resolves names globally). Supported modules/functions:

- **Prelude additions**: `pow` (Int/F32/F64), `gcd`, `lcm`, `floor`, `ceil`, `trunc`, `round` (F64 round is ties-to-even), `exp`, `log`, `sin`, `cos`, `tan`, `sqrt`, `fma`, `nan?`, `total_cmp`, `cmp`, `wrap+`/`wrap-`/`wrap*`, `toI8..toI64`/`toU8..toU64`, `toF64`/`toF32`/`toInt` (with NaN/infinity/range trap for F64→Int), `assert!`, `assert=`, `assert_close!`, `panic`, `str`, `fmt`, constants `pi`, `inf`, `nan`, comparison operators on all comparable types (IEEE for F64, total order for `cmp`), `min`/`max` using total order for floats. `div`/`mod` are Euclidean. Declared operators can be used as values (e.g. `(fold + 0 xs)`, `(sort_by cmp xs)`).
- **`coll`**: `vec` (0 args with context, or `(vec n x)`), `list`, `set`, `tuple`, `ref`, `len`, `get`, `keys`, `values`, `push!`, `pop!`, `insert!`, `erase!`, `clear!`, `sort!`, `reverse!`, `sort`, `sort_by`, `sort_by_key`, `binary_search`, `lower_bound`, `upper_bound`, `map`, `filter`, `fold`, `fold_right`, `count`, `find`, `zip`, `enumerate`, `range`, `slice`, `append`, `concat`, `flat`, `sum`, `prod`, `index_of`, `contains?`, `min_of`, `max_of`, `prefix_sums`, `accumulate`, `unique`, `group_by`. Collection literals `[a b]`, `{k v}`, `#{...}` construct `Vec`, ordered `Map`, ordered `Set`; `for`/`for_collect` iterate `Vec`, `List`, `Set`, `Map` (Map yields 2-tuples) and `(range ...)`.
- **`math`**: `isqrt`, `powmod`, `invmod`, `is_prime`, `factorize` (Map Int Int), `sieve`, `ncr`, `npr`, `catalan`, `fib`, `mat`, `matmul`, `matpow`, `transpose`, `identity` (matrices are `(Vec (Vec T))`; matrix arithmetic supports Int and F64 elements).
- **`str` / `io` / `test` / `rand`**: `str`, `chars`, `split`, `join`, `parse_int`, `parse_f64`, `fmt` (`{}` placeholders, `{{`/`}}` escapes, mismatch traps), `char_at`, `ord`, `chr`, `starts_with?`, `ends_with?`, `find_str`, `trim`, `len`/`slice`/`append` on Str; `read_line`, `read_int`, `read_ints`, `read_all`, `print`, `println`, `write`, `eprint`, `eprintln`, `flush!`; `assert!`, `assert=`, `assert_close!`; `rng` (SplitMix64 seeding + xoshiro256**), `next_int`, `next_f64`, `shuffle!`.
- **`algo`**: `dsu`, `dsu_find`, `dsu_union`; `heap`, `heap_push!`, `heap_pop!`, `heap_peek`, `heap_len`, `clear!`; `deque`, `push_front!`, `push_back!`, `pop_front!`, `pop_back!`, `len`, `clear!`; `segtree`, `segtree_set!`, `segtree_fold`; `fenwick`, `bit_add!`, `bit_sum` (Int/F64 elements); `graph`, `add_edge!`, `bfs`, `dfs`, `dijkstra`, `bellman_ford`, `floyd`, `topo_sort`, `scc` (directed weighted graph with Int weights; adjacency-matrix backed).
- **First-class functions**: `fn` expressions/lambdas with capture-by-value closure conversion, indirect calls through function-typed values, top-level functions as values, built-in operators as values; standard-library higher-order functions take and return closures (`map`, `filter`, `fold`, `fold_right`, `sort_by`, `sort_by_key`, `group_by`, `accumulate`, `flat`, `find`, `count`, `segtree`).
- **Built-in ADTs/patterns**: `(Opt T)` with `Some`/`None`, `(Res T E)` with `Ok`/`Err`, `(List T)` with `Nil`/`Cons`, `Ordering` with `Lt`/`Eq`/`Gt`, tuples, plus `match` for variable/wildcard/literal/tuple/constructor/guard/as patterns over these types; `for` supports irrefutable tuple/as patterns for Map/tuple elements.

Not yet implemented (diagnosed as `G0001`/`G0003`): `Rat`/`toRat`/`parse_rat`/integer exact division, `Bytes`/`bytes`/`read_bytes`, `arr` constructor, user-defined `data` declarations and generic type variables, signed/unsigned range checks in fixed-width conversions and overflow traps, `--safe` analysis, and full exhaustiveness checking of `match` (runtime trap if no clause matches). `(Arr T)` stays a raw caller-provided buffer with no metadata or bounds checks.

---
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
5. **Module system**: v1 is "one file per module + selective/star imports with collision errors" — adequate, but not very expressive.
6. **O(n log n) invariants for custom comparators**: `sort_by` relies on a strict weak order precondition that is not mechanically verified.
---
## Summary: The Three Things This Language Gives Agents
1. **Determinism** — source is AST, with no whitespace, no precedence, no implicit conversions, canonical printing, and specified trap semantics. The model can reason globally from local information alone.
2. **Mathematical accuracy** — unbounded integers, exact rationals, Euclidean division, explicit IEEE floating point, exhaustive checking, and fully specified numeric boundary behavior.
3. **Repairability** — JSON diagnostics, stable error codes, `--explain`, `--grammar`, and `--safe` mode together form a closed loop in which an agent can self-correct.
