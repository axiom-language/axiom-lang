# AXIOM Language Skill Document
```markdown
---
name: axiom-lang
description: >
  Use this skill when the user asks to write, modify, review, or explain AXIOM (.axm) code,
  or asks to implement an AXIOM lexer/compiler. AXIOM is a statically typed S-expression
  algorithmic language designed for LLM Agents: no infix operators, whitespace-insensitive,
  arbitrary-precision Int, exact rational Rat, enforced match exhaustiveness, ordered
  Map/Set, no shadowing, fully specified standard library, and reproducible program output.
---
# AXIOM User Guide (Agent Operations Manual)
> You write AXIOM code relying on this document alone, without the context of this session.
> This document is organized as "Rules → Templates → Examples → Self-check"; it is not a
> specification paper.
> When you encounter a situation not covered here: **use only the forms and functions listed
> in this document, composing them out of the basic forms — do not invent.**
## 0. When to Activate / Not Activate
**Activate**: the user asks you to write, modify, review, or explain `.axm` files; explicitly says "use AXIOM" or "use this language"; or asks you to implement an AXIOM compiler.
**Do not activate**: when the user wants Python/C++/Rust code, do not switch languages on your own. When the user merely says "write a quicksort" without specifying a language, answer in their default context.
## 1. Design Motivation (30-second version — once you understand it, you don't need to memorize the rules)
Every AXIOM rule corresponds to a typical LLM failure mode:
| Common human/LLM mistake | AXIOM's solution |
|---|---|
| Getting precedence or associativity wrong | No infix operators; operators are functions |
| Misaligned indentation | Whitespace is completely insignificant |
| Null pointers | No `null`, only `Opt T` |
| Implicit conversion losing precision | No implicit conversion except literal overloading |
| Missing a branch | `match`/`cond` enforce exhaustiveness |
| Non-deterministic iteration order | Containers iterate in key order; sorting is stable |
| Integer overflow / division-by-zero UB | `Int` is unbounded; fixed-width integers check overflow; trap behavior is deterministic |
| Macros make source ≠ executed code | No user macros |
| Shadowing making a name ambiguous | No shadowing anywhere; collisions are compile errors |
| Ambiguous library / boundary behavior | Complete signatures and boundary rules in Section 7; canonical output in 5.7 |
| Errors that cannot be auto-repaired | JSON diagnostics + stable error codes |
**In one sentence: the source code is the AST.** No precedence, no indentation, no implicit conversion, no shadowing, no undefined behavior.
## 2. Ten Hard Rules (check each one before writing code)
1. **Everything is a prefix call**: `(+ a (* b c))`. Never write `a + b * c`. No precedence, no associativity.
2. **Whitespace is meaningless**: structure is determined solely by parentheses; never express nesting through indentation.
3. **`defn` must be fully annotated**: `(defn f (x Int) (y Int) -> R body...)`; `->` cannot be omitted.
4. **Local bindings are immutable**: the only write operation is `(set! (at ...) v)`; reading a `Ref` is `(at r)`; mutating function names end with `!`.
5. **Syntax that does not exist**: `break`, `continue`, `return`, `case`, exceptions, `null`, infix operators, user macros.
6. **`match` and `cond` must be exhaustive**; branches guarded with `guard` do not count toward coverage.
7. **No implicit numeric conversion**: `Int` and `F64` cannot be mixed; integer division uses `div`/`mod`, and `/` is exact division.
8. **`at` traps, `get` returns `Opt`**: out-of-bounds, missing key, and division by zero are all deterministic traps (see Section 7 for every other trap condition).
9. **Output must be a pure function of input**: containers are ordered, sorting is stable, output uses canonical form, and random numbers use the fixed seeded algorithm.
10. **Do not invent standard library functions**: use only the names and signatures listed in Section 7.
## 3. Lexical Rules
- **Whitespace** (spaces/tabs/newlines) is completely meaningless. Comments: `;` to end of line, or `#| ... |#`.
- **Three classes of identifiers** (mutually non-conflicting):
| Category | Rule | Purpose | Examples |
|---|---|---|---|
| Value | `[a-z_][a-zA-Z0-9_']*!?` | Functions, variables | `x`, `push!`, `read_int` |
| Type/constructor | `[A-Z][a-zA-Z0-9_']*` | Types, ADT constructors | `Int`, `Vec`, `Some` |
| Symbolic | `[!$%&*+\-./<=>?@^|~]+` | Operator functions | `+`, `<=`, `*` |
| Field accessor | `.` + value identifier | Auto-generated | `.x`, `.lhs` |
| Qualified name | `module::name` | Module qualification | `str::join`, `algo::dsu_find` |
- **Lowercase = value, uppercase = type/constructor, lowercase type variable = type parameter.**
- **`-` is not allowed in value identifiers**: use `_` for multi-word names, e.g. `for_collect`, `read_int`, `push_front!`.
- **Negative literals**: `-` immediately followed by a digit at token start (after whitespace / `(` / `[` / `{`) is a negative numeric literal: `-1`, `-1.5`, `-1e-3`, `-0xFF`. `(- 1 2)` is a call to `-`; `(- x)` is unary minus; `(- -1)` is unary minus applied to `-1`.
- **Reserved words** (cannot be used as identifiers):
  `def defn data use module if when guard let fn loop recur for for_collect while match and or set! cond else _ as at -> true false`
- **Literals**:
  - Integers `123`, `1_000`, `0xFF`, `0b1010`, `0o17`; suffixes `1i64`, `1u32`, etc.; negative `-1`; literal must fit a fixed-width suffix type (compile error otherwise).
  - Decimals `1.5`, `1e9`, `1.5e-3`; suffixes `1.0f32`, `1.0f64`.
  - Booleans `true`/`false`; characters `#\a`, `#\newline`, `#\u{1F600}`; strings `"..."`.
  - Unit `()`.
- **Numeric literals are overloaded** (the only implicit polymorphism permitted): integers ∈ `{Int, I64, F64, Rat}`, decimals ∈ `{F64, Rat}`. When unconstrained, **integers default to `Int`, decimals default to `F64`**.
## 4. Type System
| Type | Semantics |
|---|---|
| `Unit` `Bool` `Char` `Str` `Bytes` | Basic types; `Str` and `Bytes` are immutable |
| `Int` | **Arbitrary-precision integer, never overflows** (default integer type) |
| `I8 I16 I32 I64` `U8 U16 U32 U64` | Fixed-width integers; arithmetic **checks for overflow** by default (overflow traps) |
| `F32 F64` | IEEE 754; no implicit conversion |
| `Rat` | **Exact rational number**, always reduced, denominator > 0 |
| `Arr T` | Fixed-length mutable array (length is a runtime value; `at` traps out of range) |
| `Vec T` | Variable-length array |
| `List T` | Immutable linked list, constructors `Nil` / `(Cons x xs)` |
| `Set T` `Map K V` | **Mutable, iterated in ascending key order** |
| `Ref T` | Single-element mutable cell: read `(at r)`, write `(set! (at r) v)` |
| `Opt T` | `Some T` / `None` (no null) |
| `Res T E` | `Ok T` / `Err E` |
| `Ordering` | Built-in enum `Lt | Eq | Gt`; returned by `cmp` / `total_cmp` |
| `(Tuple A B ...)` | Tuple, length >= 2, immutable fields |
| `(-> A B R)` | Fixed-arity function type, **last one is the return type**; `(-> R)` = zero arguments |
| Opaque stdlib handles | `Dsu`, `(Heap T)`, `(Deque T)`, `(SegTree T)`, `(Fenwick T)`, `Graph`, `Rng`: created only by constructors in Section 7; cannot be compared with `=`/`cmp`; canonical print is a fixed tag (`#<Heap>`, `#<Graph>`, ...) |
**Key points of the type rules**
- `defn` must annotate parameters and return type; parameters and return type of `fn` may be inferred (or annotated).
- `let` bindings are inferred, or may be annotated as `(x T e)`.
- `Int` may be exactly promoted to `Rat` (lossless); **`Int → F64` and `Rat → F64` require an explicit `toF64`**. Fixed-width types never mix with other numeric types.
- User `data` types automatically derive structural equality `=` and total order `cmp`; constructor order and field order are declaration order. Types containing functions or opaque handles are not comparable.
- **Value restriction**: only syntactic values (`fn`, atomic literals, immutable constructor applications such as `Some`/`Ok`/`Err`/`Nil`/`Cons`/user constructors/`tuple` of values/`list` of values) are generalized. Mutable literals `[...]`, `{...}`, `#{...}` and calls like `vec`/`arr`/`set`/`ref`/`heap` are **not** generalized — annotate empty mutable containers or infer their type from subsequent use.
- **No shadowing**: prelude names, imported names, top-level `def`/`defn` names, and local bindings share one value namespace (rules in 5.3).
```lisp
(+ 1 (/ 1 2))  ; Rat: Int exactly promoted
(+ 1.0 1)      ; ✗ Compile error: F64 and Int do not match
(+ 1.0 1.0)    ; F64
```
## 5. Syntax Templates (copy as-is)
### 5.1 Definitions
```lisp
; Function: parameters must be annotated, -> is mandatory; zero parameters allowed
(defn name (p1 T1) (p2 T2) -> R body...)
(use io [println])
(defn main -> Unit (println "hi"))
; Top-level constant (immutable)
(def limit Int 1000000)
; Algebraic data type: the type variable list is mandatory (write () for no parameters)
(data Expr ()
  (Num (val Int))
  (Add (lhs Expr) (rhs Expr))
  (Neg Expr))
; Generic ADT
(data Option (t)
  (Some t)
  None)
; Imports: canonical square-bracket form only; (use module *) imports everything
(use coll [vec push! len tuple])
(use algo *)
; Qualified reference is available once the module is used
(use str [join])
(str::join "," ["a" "b"])
```
**Naming convention**: values/functions in lowercase (`solve`, `push!`), types/constructors in uppercase (`Expr`, `Some`).
**Import rules**: prelude is automatic; everything else requires `use`. Importing the same name from two different modules, or colliding with a prelude/top-level name, is a compile error. The old flat `(use m a b)` form is not accepted.
### 5.2 Expressions
```lisp
(if c a b)                                ; ternary; both branches must have the same type and both are required
(when c e1 e2)                            ; conditional execution, returns Unit
(cond (c1 e1) (c2 e2) (else e))           ; else is mandatory
(and e...) (or e...)                      ; short-circuit, returns Bool; (and)=true, (or)=false
(not e)                                   ; ordinary function
```
### 5.3 Bindings and Function Literals
```lisp
; let is a【sequential】binding, and immutable; initializers see only earlier bindings
(let ((x 1) (y (* x 2)) (z Int 3))
  (+ x y z))
; Anonymous functions: parameters may be inferred, or annotated
(fn (x) (* x x))
(fn ((x Int) (y Int)) -> Int (+ x y))
```
**Binding / shadowing rules** (violations are compile errors):
- All names bound in overlapping scopes must be distinct: no duplicate binders in one `let`/`loop` list, no duplicate parameters, no duplicate binders in one pattern, and no shadowing of an enclosing local binding.
- Local bindings may not shadow top-level `def`/`defn`, imported names, or prelude names. Different `match` clauses / different functions / different `for` iterations may reuse names.
- `_` binds nothing and may repeat.
- Top-level `def`/`defn` names must be unique and must not collide with prelude or imported names. A top-level name equal to a non-imported module function is allowed (reach it as `module::name`).
- `loop` initial bindings are evaluated sequentially in the enclosing scope; `recur` arguments are evaluated in the current scope and rebind all loop variables simultaneously.
### 5.4 Loops
```lisp
; Iteration, returns Unit; the binder is an【irrefutable】pattern and may destructure
(for (i (range 0 n)) (println i))
(for ((k v) m) (println k v))             ; ordered Map iteration (ascending key)
(for ((v w) (at adj u)) ...)              ; tuple destructuring
; Iterate and collect into a Vec
(for_collect (x xs) (* x x))
(for_collect (_ (range 0 n)) (vec m 0))   ; the key idiom for producing n independent objects!
; while: condition evaluated before each iteration; loop state must be a Ref, read with (at r)
(let ((a (vec n 0)) (i (ref 0)))          ; requires (use coll [vec])
  (while (< (at i) n)
    (set! (at a (at i)) 0)
    (set! (at i) (+ (at i) 1))))
; loop/recur: guarantees tail-call optimization, no stack overflow
(loop ((i 0) (acc 0))
  (if (= i n) acc (recur (+ i 1) (+ acc i))))
```
**`recur` tail-position rule**: inside `loop`, the last expression of the body is tail position. If an expression is in tail position, so are: both branches of `if`; the result expression of each `cond` clause; the last expression of each `match` clause; the last expression of a `let` body. **Nothing else is a tail position**: no initializers, `fn` bodies, `for`/`for_collect`/`while`/`when` bodies, `and`/`or` operands, or call arguments. `recur` is legal only in a tail position of its directly enclosing `loop`, and its argument count and types must match the loop bindings in order.
**Iteration domains**: `for`/`for_collect` accept `Vec`/`Arr` (index order), `List` (head to tail), `Set` (ascending `cmp`), and `Map` (elements are `(k v)` tuples in ascending key order). `Str`/`Bytes` are not iterated directly (use `chars`/`bytes`).
### 5.5 Pattern Matching
```lisp
(match x
  ((Some n) n)                              ; constructor pattern
  ((guard (Some n) (> n 0)) n)              ; guarded pattern (`guard`, not `when`); does NOT count toward coverage
  ((Add a b) (+ (eval a) (eval b)))         ; nested constructor
  ((a b) a)                                 ; tuple pattern: first element not uppercase
  (0 "zero")                                ; literal pattern (refutable)
  (_ "other"))                              ; wildcard
; as binding
(match xs
  ((as l (Cons _ _)) (len l))
  (Nil 0))
```
**Coverage rule**: the snippet above is a syntax showcase (patterns from different scrutinee types); in real code every clause must match the same scrutinee type and the `match` must be exhaustive. Constructor patterns cover a data type by covering every constructor (recursively in arguments); tuple patterns cover component-wise; `(as x p)` covers exactly what `p` covers; `_` and variable patterns cover everything; `true`/`false` together cover `Bool`; `()` covers `Unit`; other literal patterns (`Int`, `Str`, `Char`, `F64`, fixed-width) are refutable and never contribute coverage, so a fallback is required. `guard` clauses **never count toward coverage** and a fallback is required.
### 5.6 Mutable Places
```lisp
; The only write operation: set! + (at ...); returns Unit
(set! (at v i) 42)     ; Vec / Arr
(set! (at m k) 42)     ; Map: missing key INSERTS; existing key updates
(set! (at r) 42)       ; Ref
(set! (at dp i j) 5)   ; chained indexing: (at dp i j) ≡ (at (at dp i) j)
; Reading a Ref is (at r), not r itself
(let ((r (ref 0))) (set! (at r) 5) (at r))   ; -> 5
```
`let` bindings are **immutable**; `(set! x 5)` is a compile error. `Str`, `Bytes`, `List`, `Tuple` are immutable: writing them is a compile error. `Vec`/`Arr` out-of-bounds traps; `Map` missing key inserts. When you need mutable local state, use `(ref v)`. `(vec n x)` / `(arr n x)` repeat references to the same `x`; build independent rows with `for_collect` or `mat`.
### 5.7 Canonical Output
`str`, `print`, `println`, `eprint`, `eprintln`, `fmt`'s `{}` placeholders, and `panic` messages all use one canonical form:
| Type | Output |
|---|---|
| `Unit` / `Bool` | `()` / `true` / `false` |
| `Int`, fixed-width | Decimal (leading `-` if negative) |
| `Rat` | `p/q` reduced, q>0; just `p` when q=1 |
| `F64` | Shortest round-trip decimal; finite integral values include `.0`; `nan`, `inf`, `-inf`, `-0.0` |
| `Char` / `Str` | Character as UTF-8 / raw string without quotes or escaping |
| `Tuple` | `(e1 e2 ...)` |
| `Vec` / `Arr` | `[e1 e2 ...]` |
| `List` | `(list e1 e2 ...)` |
| `Map` | `{k1 v1 ...}` keys ascending by `cmp` |
| `Set` | `#{e1 ...}` ascending by `cmp` |
| `Opt` / `Res` | `(Some x)` / `None`; `(Ok x)` / `(Err e)` |
| `Ordering` / user `data` | `Lt` / `Eq` / `Gt`; `(Ctor f1 f2 ...)` fields in declaration order |
| opaque handle | `#<Dsu>`, `#<Heap>`, `#<Deque>`, `#<SegTree>`, `#<Fenwick>`, `#<Graph>`, `#<Rng>` |
Function values are not printable (`str`/`print` on a function is a compile error).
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
## 7. Standard Library Quick Reference
> LLVM backend note: all names below are available unqualified (the backend ignores `use` imports); see Section 12.5 for the exact set of functions/types implemented by the current LLVM backend and its remaining gaps.
**Rules**: prelude is auto-imported; other modules need `use module [names]` or `use module *`. `at` and `set!` are core forms (Section 6), always available and never imported — never put them in a `use` list. Operators used as values are binary (`+ : (-> T T T)`), so `(fold + 0 xs)` is valid; unary negation is `neg` (or `(- x)`). Signatures use `T`, `K`, `V`, `A`, `B`, `Acc`, `Elem` as type variables. Only `Int`/`Rat` mix (promotes to `Rat`); no other implicit numeric mix. Types used with `=`, `cmp`, `Map`/`Set` keys/elements, `sort`, or ordered traversal must be comparable; function types and opaque handles are compile errors there. `!` functions return `Unit` unless stated otherwise (`pop!`/`pop_front!`/`pop_back!` return `(Opt T)`; `heap_pop!` returns `T`).
### Prelude (auto-imported)
| Function / form | Signature | Semantics / traps |
|---|---|---|
| `+` `-` `*` | `(-> T T T)` variadic >= 2 (`-` also unary) | Same numeric type; `Int`/`Rat` mix promotes to `Rat`; fixed-width overflow traps |
| `/` | see Section 6 | Exact division; F64 by 0 gives IEEE inf/NaN |
| `div` `mod` | `(-> T T T)` | Euclidean; Int/fixed-width same type; zero divisor traps |
| `pow` | `(-> T Int T)` | T ∈ {Int,Rat,F64}; exp<0 traps; `pow 0 0` = 1 |
| `abs` `neg` | `(-> T T)` | Fixed-width min overflows -> trap |
| `min` `max` | `(-> T T T)` variadic >= 2 | Total order by `cmp` (F64 uses total_cmp) |
| `gcd` `lcm` | `(-> Int Int Int)` | Non-negative; gcd(0,0)=0; lcm(x,0)=0 |
| `=` | `(-> T T Bool)` chainable | Structural; F64 IEEE (NaN unequal to all); no functions/handles |
| `!=` | `(-> T T Bool)` exactly 2 | `(not (= a b))` |
| `<` `<=` `>` `>=` | `(-> T T Bool)` chainable | Adjacent chaining `(< a b c)`; F64 IEEE comparisons |
| `cmp` | `(-> T T Ordering)` | Total order; F64 via `total_cmp`; containers lexicographic; `None < Some`; `Ok < Err` |
| `not` `xor` | `(-> Bool Bool Bool)` for xor; `not : Bool->Bool` | Boolean |
| `and` `or` | special forms | Short-circuit; `(and)`=true, `(or)`=false |
| `even?` `odd?` | `(-> Int Bool)` | Parity |
| `toF64` `toRat` `toInt` | see Section 6 | Explicit only |
| `floor` `ceil` `trunc` `round` | `F64->F64`; `Rat->Int`; `Int->Int` | `round` ties-to-even |
| `sqrt` `exp` `log` `sin` `cos` `tan` | `(-> F64 F64)` | IEEE; no traps on domain |
| `pi` `inf` `nan` | `F64` constants | Not functions |
| `nan?` | `(-> F64 Bool)` | True iff NaN |
| `total_cmp` | `(-> F64 F64 Ordering)` | IEEE totalOrder (-0 < +0) |
| `wrap+` `wrap-` `wrap*` | `(-> T T T)` | Fixed-width only, wrapping |
| `panic` | `(-> Str T)` | Traps with message |
| `toI8 toI16 toI32 toI64 toU8 toU16 toU32 toU64` | `(-> T T')` | T = Int or fixed-width; out of range traps |
### `coll` (collections)
**Map construction**: literal `{}` / `{k1 v1 ...}` only (there is no `(map ...)` constructor). Duplicate literal keys keep the last value. `map` is the higher-order function.
**Construction**
| Function | Signature | Semantics / traps |
|---|---|---|
| `(vec)` | `(-> (Vec T))` | Empty Vec |
| `vec` | `(-> Int T (Vec T))` | `n>=0` else trap; `n` references to `x` (shallow fill) |
| `arr` | `(-> Int T (Arr T))` | Fixed length, same shallow fill; `n>=0` else trap |
| `list` | `(-> T* (List T))` | `(list)` = Nil |
| `set` | `(-> T* (Set T))` | Ordered set, duplicates collapse by `=` |
| `tuple` | `(-> T1 T2 ... (Tuple ...))` | At least 2 args (compile error otherwise) |
| `ref` | `(-> T (Ref T))` | New Ref cell |
**Access**
| Function | Signature | Semantics / traps |
|---|---|---|
| `at` | place/value | Vec/Arr index OOB traps; Str code-point index -> Char; Bytes index -> U8; Map missing key traps; Tuple index OOB traps; Ref `(at r)` reads; chained `(at x i j)`; List not indexable |
| `get` | total `at` | Returns `(Opt T)`; OOB/negative/missing -> None; supports Vec/Arr/Str/Bytes/Map/Tuple; not Ref/List |
| `len` | `(-> T Int)` | Str code points; Bytes bytes; Vec/Arr/List/Set/Map element count; Heap/Deque count; Graph vertices |
| `keys` `values` | `(-> (Map K V) (Vec K))` / `(Vec V)` | Ascending key order |
**Mutation** (`set!` writes: Vec/Arr OOB traps, Map missing inserts, Ref writes; `set!` returns Unit)
| Function | Signature | Semantics / traps |
|---|---|---|
| `set!` | special form | `(set! (at ...) e)` |
| `push!` | `(-> (Vec T) T ())` | Append |
| `pop!` | `(-> (Vec T) (Opt T))` | Remove/return last, None if empty |
| `insert!` | `(-> (Vec T) Int T ())` | Insert before index `0..len` else trap |
| `erase!` | `(Vec T) Int -> ()`; `(Map K V) K -> ()`; `(Set T) T -> ()` | Vec OOB traps; Map/Set remove if present, else no-op |
| `clear!` | `Vec/Map/Set/Heap/Deque -> ()` | Remove all |
| `sort!` | `(-> (Vec T) ())` | In-place stable ascending `cmp` |
| `reverse!` | `(-> (Vec T) ())` | In-place |
**Transformation**
| Function | Signature | Semantics |
|---|---|---|
| `map` | `(-> (-> A B) (Vec A) (Vec B))` | New Vec, order preserved |
| `filter` | `(-> (-> A Bool) (Vec A) (Vec A))` | New Vec |
| `fold` | `(-> (-> Acc Elem Acc) Acc (Vec Elem) Acc)` | Left fold |
| `fold_right` | `(-> (-> Elem Acc Acc) Acc (Vec Elem) Acc)` | Right fold |
| `zip` | `(-> (Vec A) (Vec B) (Vec (Tuple A B)))` | Truncates to shorter |
| `enumerate` | `(-> (Vec A) (Vec (Tuple Int A)))` | `(i, x)` from 0 |
| `range` | `(-> Int (Vec Int))`; `(-> Int Int (Vec Int))`; `(-> Int Int Int (Vec Int))` | Eager Vec. `(range n)`: `[0,n)` step 1, empty if n<0; `(range a b)`: step 1 `[a,b)`, empty if a>=b; `(range a b step)`: step=0 traps; positive requires a<b, negative requires a>b, else empty |
| `slice` | `(Vec A) Int Int -> (Vec A)`; `Str Int Int -> Str` | Copy `[start,end)`; `0<=start<=end<=len` else trap |
| `append` | `(Vec A) (Vec A) -> (Vec A)`; `Str Str -> Str` | New concatenated value |
| `concat` | `(-> (Vec (Vec A)) (Vec A))` | Flatten one level |
| `flat` | `(-> (-> A (Vec B)) (Vec A) (Vec B))` | Map to Vec then concatenate |
**Aggregation**
| Function | Signature | Semantics |
|---|---|---|
| `sum` `prod` | `(-> (Vec T) T)` | Numeric T; empty sum = 0, empty product = 1 (in T) |
| `count` | `(-> (-> A Bool) (Vec A) Int)` | Count matching |
| `find` | `(-> (-> A Bool) (Vec A) (Opt A))` | First matching |
| `index_of` | `(-> (Vec A) A (Opt Int))` | First index with `=` |
| `contains?` | `(Vec A) A -> Bool`; `(Set T) T -> Bool`; `(Map K V) K -> Bool` | Membership/key presence |
| `min_of` `max_of` | `(-> (Vec T) (Opt T))` | By `cmp`; None if empty |
**Sorting / searching**
| Function | Signature | Semantics |
|---|---|---|
| `sort` | `(-> (Vec T) (Vec T))` | New stable ascending `cmp` |
| `sort_by_key` | `(-> (-> A K) (Vec A) (Vec A))` | New stable; key called once per element left-to-right |
| `sort_by` | `(-> (-> A A Ordering) (Vec A) (Vec A))` | New stable; comparator must be a strict weak order (precondition) |
| `binary_search` | `(-> (Vec T) T Bool)` | Sorted input required; membership under `cmp` |
| `lower_bound` | `(-> (Vec T) T Int)` | First `i` with `xs[i] >= x` (by cmp), else len |
| `upper_bound` | `(-> (Vec T) T Int)` | First `i` with `xs[i] > x` (by cmp), else len |
**Sequences**
| Function | Signature | Semantics |
|---|---|---|
| `prefix_sums` | `(-> (Vec T) (Vec T))` | Length len+1: `r[0]=0`, `r[i+1]=r[i]+xs[i]` |
| `accumulate` | `(-> (-> Acc Elem Acc) Acc (Vec Elem) (Vec Acc))` | Length len+1: `r[0]=init`, `r[i+1]=f(r[i],xs[i])` |
| `unique` | `(-> (Vec T) (Vec T))` | Dedupe by `=`, first occurrence preserved |
| `group_by` | `(-> (-> A K) (Vec A) (Map K (Vec A)))` | Key called once per element left-to-right; stable groups; Map ordered |
### `math` (number theory, combinatorics, matrices as `(Vec (Vec T))` with independent rows)
| Function | Signature | Semantics / traps |
|---|---|---|
| `isqrt` | `(-> Int Int)` | n>=0 else trap; floor sqrt |
| `powmod` | `(-> Int Int Int Int)` | `(powmod a e m)`: e>=0, m>=1 else trap; result in `[0,m)` |
| `invmod` | `(-> Int Int (Opt Int))` | `(invmod a m)`: m>=1 else trap; inverse or None |
| `is_prime` | `(-> Int Bool)` | n<2 false; exact |
| `factorize` | `(-> Int (Map Int Int))` | n>=1 else trap; prime->exponent ascending; `factorize 1` = `{}` |
| `sieve` | `(-> Int (Vec Int))` | Primes `<= n` ascending; n<2 -> `[]` |
| `ncr` `npr` | `(-> Int Int Int)` | n>=0 else trap; k<0 or k>n -> 0 |
| `catalan` | `(-> Int Int)` | n>=0 else trap; C_0=1 |
| `fib` | `(-> Int Int)` | n>=0 else trap; F_0=0, F_1=1 |
| `mat` | `(-> Int Int T (Vec (Vec T)))` | n,m>=0 else trap; n independent rows of m refs to x |
| `matmul` | `(Vec (Vec T)) (Vec (Vec T)) -> (Vec (Vec T))` | Inner dims equal else trap; new matrix |
| `matpow` | `(-> (Vec (Vec T)) Int (Vec (Vec T)))` | Square, e>=0 else trap; e=0 identity |
| `transpose` | `(-> (Vec (Vec T)) (Vec (Vec T)))` | Equal row lengths else trap |
| `identity` | `(-> Int (Vec (Vec T)))` | n>=0 else trap; T from context, default Int |
### `algo` (indices 0-based; opaque handles)
| Function | Signature | Semantics / traps |
|---|---|---|
| `dsu` | `(-> Int Dsu)` | n>=0 else trap; elements 0..n-1 |
| `dsu_find` | `(-> Dsu Int Int)` | Representative (path compression); invalid index traps |
| `dsu_union` | `(-> Dsu Int Int Bool)` | Merge sets; true iff merged; invalid index traps |
| `segtree` | `(-> Int (-> T T T) T (SegTree T))` | n>=0 else trap; f associative and e identity (precondition); leaves start at e |
| `segtree_set!` | `(-> (SegTree T) Int T ())` | 0<=i<n else trap |
| `segtree_fold` | `(-> (SegTree T) Int Int T)` | `[l,r)`, 0<=l<=r<=n else trap; l=r returns e |
| `fenwick` | `(-> Int (Fenwick T))` | n>=0 else trap; zeros in T (T from context, default Int) |
| `bit_add!` | `(-> (Fenwick T) Int T ())` | 0<=i<n else trap; adds delta |
| `bit_sum` | `(-> (Fenwick T) Int T)` | Sum of `[0,i)`, 0<=i<=n else trap |
| `heap` | `(-> (Heap T))` | Empty min-heap by `cmp` |
| `heap_push!` | `(-> (Heap T) T ())` | Insert |
| `heap_pop!` | `(-> (Heap T) T)` | Remove/return min; empty traps |
| `heap_peek` | `(-> (Heap T) T)` | Min without removing; empty traps |
| `heap_len` | `(-> (Heap T) Int)` | Size |
| `deque` | `(-> (Deque T))` | Empty deque |
| `push_front!` `push_back!` | `(-> (Deque T) T ())` | Insert at end |
| `pop_front!` `pop_back!` | `(-> (Deque T) (Opt T))` | Remove/return end, None if empty |
| `graph` | `(-> Int Graph)` | n>=0 else trap; directed simple weighted graph, vertices 0..n-1 |
| `add_edge!` | `(-> Graph Int Int Int ())` | `(add_edge! g u v w)`: edge u->v weight w; indices in range else trap; duplicate (u,v) replaces weight |
| `bfs` | `(-> Graph Int (Vec Int))` | Edge-count distances from s (weights ignored), -1 unreachable; s in range else trap |
| `dfs` | `(-> Graph Int (Vec Int))` | Preorder from s, neighbors ascending by target; s in range else trap |
| `dijkstra` | `(-> Graph Int (Vec (Opt Int)))` | Non-negative weights required; any negative edge traps; unreachable None |
| `bellman_ford` | `(-> Graph Int (Opt (Vec (Opt Int))))` | None if negative cycle reachable from s; else Some distances |
| `floyd` | `(-> Graph (Opt (Vec (Vec (Opt Int)))))` | All-pairs; None if any negative cycle |
| `topo_sort` | `(-> Graph (Opt (Vec Int)))` | Kahn; smallest index tie-break; None if cyclic |
| `scc` | `(-> Graph (Vec (Vec Int)))` | Components canonical: vertices ascending; components by smallest vertex ascending |
### `str` / `io` / `test` / `rand`
| Module | Function | Signature | Semantics / traps |
|---|---|---|---|
| `str` | `str` | `(-> T Str)` | Canonical form (5.7) |
| `str` | `chars` | `(-> Str (Vec Char))` | Code points |
| `str` | `bytes` | `(-> Str Bytes)` | UTF-8 encoding |
| `str` | `split` | `(-> Str Str (Vec Str))` | Empty separator traps; empty parts preserved |
| `str` | `join` | `(-> Str (Vec Str) Str)` | Insert separator; empty Vec -> `""` |
| `str` | `parse_int` | `(-> Str (Opt Int))` | Strict optional sign + ASCII digits; failure None |
| `str` | `parse_rat` | `(-> Str (Opt Rat))` | `p` or `p/q` optional signs + digits; q=0/malformed None |
| `str` | `parse_f64` | `(-> Str (Opt F64))` | Literal decimal forms + `inf`/`-inf`/`nan`; nearest-even; malformed None |
| `str` | `fmt` | `(-> Str T* Str)` | `{}` replaced by canonical form; `{{`/`}}` escapes; count mismatch traps |
| `str` | `char_at` | `(-> Str Int (Opt Char))` | Code-point index; invalid None |
| `str` | `ord` | `(-> Char Int)` | Code point |
| `str` | `chr` | `(-> Int Char)` | Invalid scalar/surrogate traps |
| `str` | `starts_with?` `ends_with?` | `(-> Str Str Bool)` | Prefix/suffix |
| `str` | `find_str` | `(-> Str Str (Opt Int))` | First code-point index; empty needle Some 0; absent None |
| `str` | `trim` | `(-> Str Str)` | Strip Unicode White_Space ends |
| `io` | `read_line` | `(-> (Opt Str))` | Line without trailing newline; None at EOF |
| `io` | `read_int` | `(-> Int)` | Next whitespace-delimited signed decimal; EOF/malformed traps |
| `io` | `read_ints` | `(-> (Vec Int))` | All remaining tokens; EOF -> empty Vec; malformed traps |
| `io` | `read_all` | `(-> Str)` | Remaining stdin strict UTF-8; invalid traps |
| `io` | `read_bytes` | `(-> Bytes)` | Remaining stdin bytes |
| `io` | `print` `println` | `(-> T ())` | Canonical form to stdout, optional newline |
| `io` | `write` | `(-> Str ())` | Raw string to stdout, no newline |
| `io` | `eprint` `eprintln` | `(-> T ())` | Canonical form to stderr |
| `io` | `flush!` | `(-> Unit)` | Flush stdout/stderr |
| `test` | `assert!` | `(-> Bool ())` | Traps on false |
| `test` | `assert=` | `(-> T T ())` | Traps on `(= a b)` false (NaN fails) |
| `test` | `assert_close!` | `(-> F64 F64 F64 ())` | eps>=0 finite else trap; traps if not `|a-b| <= eps` |
| `rand` | `rng` | `(-> Int Rng)` | Fixed algorithm: SplitMix64 seed expansion + xoshiro256** |
| `rand` | `next_int` | `(-> Rng Int)` | Next 64-bit unsigned output in `[0, 2^64)` |
| `rand` | `next_f64` | `(-> Rng F64)` | `(next_u64 >> 11) * 2^-53` in `[0,1)` |
| `rand` | `shuffle!` | `(-> Rng (Vec T) ())` | Fisher-Yates: i from len-1 down to 1, j = next_u64 mod (i+1) |
**IO conventions**: `println` prints canonical form + newline; `fmt "{} {}" a b`; `read_ints` reads all remaining integers into `(Vec Int)`; `read_line` returns `Opt Str` (None at EOF). Basic IO functions are in `io`, not the prelude: write `(use io [read_int println])` when you use them.
### `simd` — SIMD vectors (LLVM backend extension, prelude builtins)
Fixed-width SIMD vectors lower to LLVM `<N x T>` so numeric loops process multiple lanes per operation. No new syntax and no `use` are required: vector types are ordinary type applications and all SIMD operations are prelude functions.
**Types**: `(V2 T)` `(V4 T)` `(V8 T)` `(V16 T)` where lane type `T` ∈ `{F64, F32, I64/U64, I32/U32, I16/U16, I8/U8}`; `(VN Bool)` is the comparison-mask type (LLVM `<N x i1>`). Lane types are explicit: scalar/vector mixing and mixed vector types are compile errors — use a splat builtin to broadcast a scalar.
| Function / form | Signature / semantics |
|---|---|
| `v2` `v4` `v8` `v16` | `(vN x0 ... xN-1)` construct a vector from N scalar lanes (all same type, numeric or Bool) |
| `v2_splat` `v4_splat` `v8_splat` `v16_splat` | `(vN_splat x)` broadcast a scalar to all N lanes |
| `v2_load` `v4_load` `v8_load` `v16_load` | `(vN_load arr i)` load N consecutive elements from `(Arr T)`/`(Vec T)` at element index i (element-aligned, no bounds checks) |
| `v2_store` `v4_store` `v8_store` `v16_store` | `(vN_store arr i v)` store N lanes to `arr[i .. i+N-1]`; returns `Unit` |
| `+` `-` `*` `/` | element-wise on identical vector types (`-` unary allowed; `/` only F32/F64 lanes) |
| `neg` `abs` `min` `max` | element-wise unary/min/max |
| `fma` | `(fma a b c)` fused multiply-add on scalar or vector F32/F64 (`llvm.fma`) |
| `sqrt` | `(sqrt x)` IEEE sqrt on scalar or vector F32/F64 (`llvm.sqrt`) |
| `=` `!=` `<` `<=` `>` `>=` | exactly 2 vector operands -> mask `(VN Bool)`; no chaining; IEEE float predicates (NaN => `< <= > >= =` false, `!=` true) |
| `vsel` | `(vsel mask a b)` lane-wise select (`mask` true picks `a`, else `b`) |
| `hsum` `hmax` `hmin` | `(hsum v)` etc. horizontal reduction in lane order `0..N-1` to the scalar lane type (deterministic left-to-right, same semantics as scalar `+`/`min`/`max`) |
| `at` | `(at v literal-index)` extract one lane; index must be an integer literal in `[0, N-1]` (else compile error); masks allowed (returns `Bool`) |
| `toF64` `toF32` | lane-wise explicit numeric conversion for scalars or vectors (`F32->F64`, `F64->F32`, integer->float) |
**Restrictions**: vectors are immutable (no `set!`); `div`/`mod`, `toInt`, printing a vector, chained vector comparisons and `(Arr (V... T))` are compile errors (`G0001`/`G0003`); combine masks with nested `vsel` (no vector logical operators); exported library APIs cannot pass/return vectors across the C ABI — export `(Arr F64)`/`(Arr F32)` buffers and call `vN_load`/`vN_store` inside. Vector loads/stores emit no bounds checks.
```lisp
(use io [println])
(defn dot4 (a (V4 F64)) (b (V4 F64)) -> F64
  (hsum (* a b)))
(println (toInt (dot4 (v4 1.0 2.0 3.0 4.0) (v4 5.0 6.0 7.0 8.0))))   ; 70
(let ((d (v4 1.0 2.0 3.0 4.0)) (m (< d (v4_splat 2.5))))
  (vsel m (v4_splat 1.0) (v4_splat 0.0)))   ; lanes true for 1.0,2.0 -> [1.0 1.0 0.0 0.0]
```
## 8. Idioms
（下列每条为独立片段，不是同一个程序；需要时按需补 `use`）
```lisp
; Read n numbers
(use io [read_int read_ints])
(let ((n (read_int)) (xs (read_ints))) ...)
; 1-D DP table
(use coll [vec])
(let ((dp (vec (+ n 1) 0)))
  (set! (at dp 0) 1)
  ...)
; 2-D DP table: must use for_collect to produce n【independent】rows
; ✗ (vec n (vec m 0)) — all n rows share the same inner Vec!
(use coll [vec range])                   ; for_collect is a form, not an import
(let ((dp (for_collect (_ (range 0 n)) (vec m 0))))
  (set! (at dp i j) 5))
; Summation
(use coll [fold])
(fold + 0 xs)
; First element satisfying a condition
(use coll [find])
(match (find even? xs)
  ((Some x) (println x))
  (None (println "none")))
; No break/continue: refactor with find / filter / loop, or use a Ref flag
(let ((stop (ref false)))
  (for (x xs)
    (when (not (at stop))
      (when (> x 10) (set! (at stop) true)))))
; Building a graph: (add_edge! g u v w), weight w : Int; dijkstra returns (Vec (Opt Int))
(use algo [graph add_edge! dijkstra])
(let ((g (graph n)))
  (add_edge! g u v 1)
  (dijkstra g s))
```
## 9. Common Mistakes → Correct Form
| ✗ Wrong | ✓ Correct | Reason |
|---|---|---|
| `a + b * c` | `(+ a (* b c))` | No infix |
| `(defn f (x) ...)` | `(defn f (x Int) -> Int ...)` | Annotation + `->` required |
| `(defn f x Int ...)` | `(defn f (x Int) -> Int ...)` | Parameters are `(name type)` |
| `(+ 1.0 1)` | `(+ 1.0 1.0)` | No implicit Int→F64 |
| `(/ 7 2)` as integer division | `(div 7 2)` | `/` is exact → Rat |
| `(at m k)` when the key may be missing | `(get m k)` → `Opt` | `at` traps on missing key |
| `(case x ...)` | `(match x ...)` | No `case` |
| `break` / `continue` | `find`/`loop`/`Ref` flag | Do not exist |
| `(set! x 5)` | `(set! (at r) 5)` with `r` a `Ref` | `let` is immutable |
| `(set! i (+ i 1))` on a `Ref` | `(set! (at i) (+ (at i) 1))` | `set!` needs a `(at ...)` place; Ref read is `(at i)` |
| `((when (Some n) (> n 0)) n)` | `((guard (Some n) (> n 0)) n)` | `guard` is the pattern-guard keyword; `when` is conditional only |
| `(map 1 2)` building a Map | `{1 "a" 2 "b"}` | Map constructor removed; `map` is higher-order |
| `(find d x)` / `(union d a b)` for DSU | `(dsu_find d x)` / `(dsu_union d a b)` | Avoids collision with `coll::find` |
| `(add_edge! g u v)` | `(add_edge! g u v 1)` | `add_edge!` takes 4 args including weight |
| `(vec n (vec m 0))` | `(for_collect (_ (range 0 n)) (vec m 0))` | Alias sharing |
| `(if c a)` | `(if c a b)` or `(when c a)` | `if` must be ternary |
| `match` with only a `(Some n)` branch | Add `(None ...)` | Exhaustiveness check |
| Local variable named the same as a module/prelude binding | Rename | Compile error (no shadowing) |
| `(set! v (sort! v))` | `(sort! v)` | `!` functions return Unit |
| Continuing to use `v` after `(sort v)` | `(let ((w (sort v))) ...)` | `sort` returns a new sequence |
| Initializing `Vec Int` with `inf` | Large-integer sentinel `(def big Int 1000000000000000000)` | `inf` is F64 |
| `(use coll vec)` | `(use coll [vec])` | Square-bracket import form is canonical |
| `(use coll [at])` | `(use coll [vec])` | `at` is a core form, never imported |
| `(use io [])` omitted before `println` | `(use io [println])` | IO functions are in the `io` module |
| `(read_line)` treated as `Str` | Handle `(Opt Str)` | `read_line` returns `None` at EOF |
| `(pop! v)` treated as element | Handle `(Opt T)` | `pop!` returns `Opt T` (None if empty) |
| `(range cap w -1)` excluding `w` in knapsack | `(range cap (- w 1) -1)` | Descending `range` excludes its end; include `w` explicitly |
## 10. Pre-Output Self-Check List
Check each item; output code only when all pass:
- [ ] Are all operations prefix calls? No infix expressions anywhere?
- [ ] Does every `defn` have `->` and full parameter annotations? Is `defn` without parameters written `(defn f -> R ...)`?
- [ ] No `break`/`continue`/`return`/`case`/exceptions/`null`?
- [ ] Are all `match`/`cond` exhaustive? Do `guard` branches have a fallback?
- [ ] Are numeric types consistent? No mixing `Int` with `F64`? Integer division uses `div`/`mod`? F64 infinity not used in Int containers?
- [ ] No shared references among mutable containers? 2-D arrays generated with `for_collect`?
- [ ] Are all write operations of the form `(set! (at ...) v)`, with no assignment to `let` bindings? Is every `Ref` read written `(at r)`?
- [ ] Are all local/imported/top-level names collision-free (no shadowing)?
- [ ] Are `guard` (not `when`) used for pattern guards? Do all `for` patterns irrefutable?
- [ ] Are imports written `(use module [names])` or `(use module *)`, including `(use io [...])` for IO?
- [ ] Are only standard library functions/signatures listed in Section 7 used? Is every called function imported or in the prelude?
- [ ] Does `recur` appear only in a legal tail position with matching arity and types?
- [ ] Is the top-level order correct: all `def`/`defn`/`data`/`use` first, with top-level expressions written last?
- [ ] Is the output a pure function of the input (no unseeded randomness, no order dependence, canonical output form)?
## 11. Complete Examples
### 11.1 Recursion + IO
```lisp
(use io [read_int println])
(defn fact (n Int) -> Int
  (if (<= n 1) 1 (* n (fact (- n 1)))))
(println (fact (read_int)))
```
### 11.2 0-1 Knapsack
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
### 11.3 ADT + Exhaustive Matching (expression evaluation)
> Note: user-defined `data` declarations are not yet lowered by the LLVM backend; built-in `Opt`/`Res`/`List`/tuple `match` and the `test/Valid/stdlib_features.axm` fixture show the supported forms.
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
    ((Neg a) (neg (eval a)))))
```
### 11.4 Dijkstra
```lisp
(use coll [vec tuple])
(use algo [heap heap_push! heap_pop! heap_len])
(def big Int 1000000000000000000)  ; sentinel: Int is unbounded, so it never overflows
(defn dijkstra (n Int) (adj (Vec (Vec (Tuple Int Int)))) (s Int) -> (Vec Int)
  (let ((dist (vec n big))
        (done (vec n false))
        (h (Heap (Tuple Int Int)) (heap)))  ; LLVM backend needs the element type for (heap)
    (set! (at dist s) 0)
    (heap_push! h (tuple 0 s))
    (while (< 0 (heap_len h))
      (let ((du (heap_pop! h)))
        (let ((d (at du 0)) (u (at du 1)))
          (when (not (at done u))
            (set! (at done u) true)
            (for ((v w) (at adj u))
              (when (< (+ d w) (at dist v))
                (set! (at dist v) (+ d w))
                (heap_push! h (tuple (at dist v) v))))))))
    dist))
```
### 11.5 Exact Rationals
> Note: `Rat`/`toRat`/integer `/` are not yet implemented in the LLVM backend (G0001); use `F64` with `toF64` for floating point or integer `div`/`mod` in the backend subset.
```lisp
(use coll [fold range])
(use io [println])
(defn harmonic (n Int) -> Rat
  (fold (fn (acc i) (+ acc (/ 1 i))) 0 (range 1 (+ n 1))))
(println (harmonic 10))  ; 7381/2520 (exact value, not a floating-point approximation)
```
## 12. Toolchain, Diagnostics, and Implementation Notes
### 12.1 Toolchain
```bash
axc run main.axm                 # parse → IR → LLVM x64 exe → execute (returns program exit code)
axc build main.axm               # parse → IR → LLVM x64 exe (default: main.exe, IR: main.ll)
axc build MyLib.axproj           # project build: DLL + static .lib + .obj + .ll + generated VB.NET interop module
axc --ir main.axm [--out x.ll]   # emit textual LLVM IR from the AST/IR objects
axc --fmt main.axm               # canonical formatting (parse → print → parse must be identical)
axc --diags=json main.axm        # JSON diagnostics
axc --ast main.axm               # JSON AST + diagnostics
axc --tokens main.axm            # JSON tokens + diagnostics
axc --debug main.axm             # tokens + AST + diagnostics JSON
axc --safe main.axm              # (M6 analysis not implemented yet; reports S0001)
axc --grammar                    # export the JSON grammar and diagnostic catalog
axc explain E1002                # explain a diagnostic code and repair plan
```
**LLVM build/run conventions**: `build` and `run` accept `--out <exe>` and `--ir-out <file.ll>`; a `.ll` and `.obj` are created alongside the executable by default. Top-level `def`/expressions execute in source order in an LLVM `main`; a zero-argument `defn main` is called automatically and an `Int` return becomes the process exit code (e.g. `(defn main -> Int 42)` exits 42). The LLVM backend compiles through the embedded C runtime (`axiom_rt.c`), lowerings in `LlvmIRGenerator.StdLib*.vb` and closure conversion in `LlvmIRGenerator.Closures.vb`. Supported today: `Int` (native i64), `I*`/`U*` storage, `F32`/`F64`, `Bool`, `Char`, `Str`, `Ordering`, `Unit`, caller-provided raw `(Arr T)` buffers (`(Arr F64)` maps to `Double()` in interop), dynamic `(Vec T)`, `(Opt T)`, `(Res T E)`, `(List T)`, `(Set T)`, `(Map K V)`, `(Ref T)`, `(Tuple ...)`, `(-> ...)` function values/closures, opaque handles (`Dsu`, `(Heap T)`, `(Deque T)`, `(SegTree T)`, `(Fenwick T)`, `Graph`, `Rng`), and fixed-width SIMD vectors `(V2/V4/V8/V16 T)` with prelude SIMD builtins. Supported forms: `defn`/`def`/`use`/`module`, `let`, `if`/`when`/`cond`, `and`/`or`, `loop`/`recur`, `while`, `fn` expressions, `for`/`for_collect` over `range`/`Vec`/`List`/`Set`/`Map`, collection literals `[...]`/`{...}`/`#{...}`, `match` over built-in types/tuples/literals/guards, chained `(at ...)`/`(set! (at ...) v)` places, closures/HOFs, and the standard library of Section 7 (see 12.5). `use` is accepted for compatibility but all standard-library names resolve globally; `Arr` remains a raw caller buffer (no length/bounds checks) while dynamic containers trap on invalid indexes. Not implemented in the LLVM backend: `Rat`/`toRat`/`parse_rat`/integer exact division, `Bytes`/`bytes`/`read_bytes`, the `arr` constructor, user-defined `data` declarations/generic type variables, arbitrary-precision `Int`, fixed-width overflow traps/signed-unsigned range checking, `--safe` analysis, and full exhaustiveness checking (non-matching `match` traps at runtime). Unsupported constructs produce structured `G0001`/`G0003` diagnostics.
**AXIOM project libraries (*.axproj)**: a JSON project file in the source folder (keys: `name`, `version`, `description`, `author`, `outputType`. Must be `library`; `outputName`, `outputDirectory` default `bin`, `rootNamespace`, `interopModule`, `interopFile`, `generateInterop`, `sources.include/exclude` default `**/*.axm` and excludes `bin/**`, `obj/**` + output dir, `exports`, `targetTriple` = `x86_64-pc-windows-msvc`, `llvmBinDir`). `axc build MyLib.axproj` recursively discovers matching `.axm` files (sorted deterministically), compiles them as one library module (no executable `main`; top-level `def`/expressions run once through an `axm_library_init` guard called from each exported API), and emits in `outputDirectory`: `<outputName>.ll`, `.obj`, `.dll` (dllexport `axm_fn_<name>` symbols, linked by `clang -shared`), `.lib` (true static COFF archive from `llvm-lib` containing the `.obj`), and `<InteropModule>.vb` (unless disabled). Exported functions default to all top-level `defn`, or exactly the names in `exports`; unknown exports fail with `G0002`. The generated VB module is `Namespace Global.<rootNamespace>` / `Public Module <interopModule>` with `Public Const LibraryFile`, private `DllImport(..., EntryPoint:="axm_fn_...", CallingConvention:=CallingConvention.Cdecl, ExactSpelling:=True)` raw entry points and public typed wrappers: Int→Long, F64→Double, Bool↔Byte/Boolean, Str↔UTF-8 `String` (`Marshal.StringToCoTaskMemUTF8`/`FreeCoTaskMem` for params; `PtrToStringUTF8` for return). Place the DLL beside the .NET assembly or on the DLL search path. Project diagnostics are `J0001` invalid JSON, `J0002` invalid metadata, `J0003` no sources, `J0004` project I/O failure; `axc build MyLib.axproj --diags=json` returns `ok`, `project`, `sources`, `outputs`, `exports`, `diags`.
### 12.2 Diagnostic Format
```json
{"ok": false,
 "diags": [{
   "file": "main.axm", "line": 3, "col": 9,
   "code": "E1002", "severity": "error",
   "msg": "type mismatch: expected `F64`, found `Int`",
   "hint": "integer literals default to `Int`; write `1.0` to get `F64`"
 }]}
```
**When repairing, rely on `msg` and `hint`**; do not guess from the error code.
### 12.3 Program Structure Conventions
1. `(use ...)` imports;
2. `data` type declarations;
3. `defn` functions (all annotated);
4. `def` constants;
5. **Finally**, top-level expressions (executed in source order).
`defn`/`data`/`use` are order-independent (collected first); `def` and top-level expressions are executed **strictly in source order**, so do not call code that depends on a `def` before that `def`.
### 12.4 Implementer Notes (clarifications relative to the v1.0 specification)
- `use` has one canonical form: `(use module [name ...])` or `(use module *)`; the flat form is not accepted. Qualified access is `module::name`.
- `at` applies to `Arr`/`Vec`/`Map`/`Str`/`Bytes`/`Tuple`/`Ref` and supports chained multi-level indexing `(at dp i j)`. `get` is the total `Opt` version for `Vec`/`Arr`/`Map`/`Str`/`Bytes`/`Tuple`. `List` is not indexable. `set!` writes only `Vec`/`Arr`/`Map`/`Ref`; `Map` missing key inserts; other immutable types are compile errors.
- `Ref` reads are `(at r)` and writes are `(set! (at r) v)`.
- `Map` has no constructor function: use `{}` / `{k v ...}` literals. `map` is the higher-order function.
- `append` concatenates two collections/strings of the same type; `concat` flattens `(Vec (Vec A))` one level; `flat` is map-then-concat.
- `!` functions return `Unit` except `pop!`/`pop_front!`/`pop_back!` returning `(Opt T)` and `heap_pop!` returning `T` (trapping on empty).
- Pattern guards use the reserved word `guard`: `((guard pattern expr) body...)`; `when` is only conditional execution.
- `defn` may have zero parameters: `(defn main -> Unit ...)`. Function types allow zero parameters: `(-> R)`.
- Numeric boundary semantics, equality/ordering, canonical output, and all trap conditions are exactly those in Sections 5.7, 6, and 7.
- LLVM backend diagnostics: `G0001` unsupported construct/type, `G0002` undefined name, `G0003` backend type mismatch/operand mismatch, `G0004` internal IR-generation failure, `G0005` LLVM-C/clang compile-link failure. `axc explain <CODE>` prints repair guidance for each; `--ir`/`build`/`run` report these in the same JSON diagnostic envelope (`mode`, `output`, `ir` extra fields). The backend requires `LLVM-C.dll` and `clang.exe` in `C:\clang+llvm-23.1.7-x86_64-pc-windows-msvc\bin` (or `LLVM_BIN_DIR`/`LLVM_HOME`/`llvmBinDir`), matching the process architecture.
- A worked project-library demo lives in `demo/PcaAxiom` (AXIOM PCA via `(Arr F64)` buffers and Jacobi eigendecomposition) and `demo/VbPcaDemo` (VB.NET consumer reading `demo/bezdekIris.csv`, calling generated `PcaDemoInterop.pca_fit`, printing loadings, eigenvalues, explained variance ratios and PCA scores). Build order: `axc build demo/PcaAxiom/PcaDemo.axproj`, then `dotnet build demo/VbPcaDemo/VbPcaDemo.vbproj`.
- A more complete MLP demo lives in `demo/MlpAxiom` (AXIOM `mlp_init` / `mlp_train_epoch` / `mlp_predict_proba`: 4→h ReLU→3 softmax, deterministic LCG initialization, online SGD cross-entropy, AXIOM-implemented `exp`/`log`) and `demo/VbMlpDemo` (VB.NET stratified 80/20 Iris training + inference, 300 epochs, reports loss/accuracy/confusion matrix/probabilities and asserts ≥90% accuracy). Build order: `axc build demo/MlpAxiom/MlpDemo.axproj`, then `dotnet build demo/VbMlpDemo/VbMlpDemo.vbproj`.
- When adding a new feature to the language, first return to the "Ten Hard Rules": any proposal that introduces precedence, implicit conversion, non-determinism, shadowing, or non-local control flow is rejected outright.

### 12.5 Standard Library Availability (LLVM Backend)
The standard library of Section 7 is implemented in the LLVM backend through the embedded C runtime (`src/Axiom/Runtime/axiom_rt.c`) and lowering in `LlvmIRGenerator.StdLib*.vb` / `LlvmIRGenerator.Closures.vb`. **All standard-library names are available unqualified in every file** (`use` is accepted but imports are not enforced by the backend). Practical rules:

- **Annotations for empty/type-erased containers**: `(vec)`, `(heap)`, `(deque)`, `(fenwick n)`, `[]`, `{}`, `#{}` need an expected type (a `let`/`defn` type annotation or a typed parameter), e.g. `(let ((xs (Vec Int) (vec))) ...)`, `(let ((h (Heap Int) (heap))) ...)`, `(let ((f (Fenwick Int) (fenwick 8))) ...)`. `(identity n)` defaults to `(Vec (Vec Int))` unless annotated, e.g. `(Vec (Vec F64)) (identity 2)`. `(vec n x)` and `[...]` literals infer their element type from their arguments.
- **Prelude additions**: `pow` (Int/F32/F64), `gcd lcm isqrt powmod invmod is_prime factorize sieve ncr npr catalan fib` (Int; `integer` values are i64 in this backend), `floor ceil trunc round` (F64 ties-to-even; Int identity), `exp log sin cos tan sqrt fma`, `nan?`, `total_cmp`, `cmp`, `wrap+ wrap- wrap*`, `toI8..toI64 toU8..toU64 toF64 toF32 toInt`, `assert! assert= assert_close!`, `panic`, `str`, `fmt`, constants `pi inf nan`, `min/max` (total order for F64), comparisons `= != < <= > >=` on all comparable types. Operators/`cmp` can be used as function values (`(fold + 0 xs)`, `(sort_by cmp xs)`).
- **`coll`**: `vec list set tuple ref len get keys values push! pop! insert! erase! clear! sort! reverse! sort sort_by sort_by_key binary_search lower_bound upper_bound map filter fold fold_right count find zip enumerate range slice append concat flat sum prod index_of contains? min_of max_of prefix_sums accumulate unique group_by`; literals `[...]`, `{k v}`, `#{...}`; `for`/`for_collect` iterate `range`, `Vec`, `List`, `Set`, `Map` (Map yields 2-tuples; use `(for ((k v) m) ...)`).
- **`math`**: `isqrt powmod invmod is_prime factorize sieve ncr npr catalan fib mat matmul matpow transpose identity`; matrices are `(Vec (Vec T))` with `T` in `{Int, F64}` for arithmetic.
- **`str` / `io` / `test` / `rand`**: `str chars split join parse_int parse_f64 fmt` (`{}` placeholders, `{{`/`}}` escapes, mismatch traps), `char_at ord chr starts_with? ends_with? find_str trim`, plus Str `len`/`slice`/`append`; `read_line read_int read_ints read_all print println write eprint eprintln flush!`; `assert! assert= assert_close!`; `rng next_int next_f64 shuffle!` (SplitMix64 + xoshiro256**, deterministic).
- **`algo`**: `dsu dsu_find dsu_union`; `heap heap_push! heap_pop! heap_peek heap_len clear!`; `deque push_front! push_back! pop_front! pop_back! len clear!`; `segtree segtree_set! segtree_fold`; `fenwick bit_add! bit_sum` (Int or F64 elements); `graph add_edge! bfs dfs dijkstra bellman_ford floyd topo_sort scc` (Int-weighted directed graph; adjacency-matrix backed; Dijkstra traps on negative edges).
- **Built-in ADTs / patterns / closures**: `(Opt T)` = `Some`/`None`; `(Res T E)` = `Ok`/`Err`; `(List T)` = `Nil`/`Cons`; `Ordering` = `Lt`/`Eq`/`Gt`; tuples; `match` supports variable/wildcard/literal/tuple/constructor/guard/`as` patterns over these types (runtime trap if no clause matches; exhaustiveness is not statically checked); `(fn (params...) body...)` creates a closure capturing enclosing locals by value, function values are called like `(f args...)`, and standard HOFs accept named functions, lambdas, or operators (e.g. `(map (fn (x) (* x 2)) xs)`, `(fold + 0 xs)`, `(sort_by_key (fn (x) (neg x)) xs)`). Parameter types of a lambda may be omitted when the calling HOF determines them (e.g. `map/filter/fold/sort_by/sort_by_key/group_by/accumulate/flat/find/count/segtree`).
- **Not available in this backend (G0001/G0003)**: `Rat`/`toRat`/`parse_rat`/exact integer `/`, `Bytes`/`bytes`/`read_bytes`, `arr` constructor, user-defined `data` declarations/generic type variables, arbitrary-precision `Int`, fixed-width overflow traps/signed-unsigned conversion checks, `--safe` analysis, and static `match` exhaustiveness checks. `(Arr T)` is still a raw caller buffer without length/bounds checks; use `(Vec T)` for dynamic arrays. Test fixture: `test/Valid/stdlib_features.axm`.

```
