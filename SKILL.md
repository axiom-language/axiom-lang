# AXIOM Language Skill Document
```markdown
---
name: axiom-lang
description: >
  Use this skill when the user asks to write, modify, review, or explain AXIOM (.axm) code,
  or asks to implement an AXIOM lexer/compiler. AXIOM is a statically typed S-expression
  algorithmic language designed for LLM Agents: no infix operators, whitespace-insensitive,
  arbitrary-precision Int, exact rational Rat, enforced match exhaustiveness, ordered
  Map/Set, and reproducible program output.
---
# AXIOM User Guide (Agent Operations Manual)
> You write AXIOM code relying on this document alone, without the context of this session.
> This document is organized as "Rules → Templates → Examples → Self-check"; it is not a
> specification paper.
> When you encounter a situation not covered here: **use only the forms and functions listed
> in this document, composing them out of the basic forms — do not invent.**
## 0. When to Activate / Not Activate
**Activate**: the user asks you to write, modify, or review `.axm` files; explicitly says "use AXIOM" or "use this language"; or asks you to implement an AXIOM compiler.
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
| Errors that cannot be auto-repaired | JSON diagnostics + stable error codes |
**In one sentence: the source code is the AST.** No precedence, no indentation, no implicit conversion, no undefined behavior.
## 2. Ten Hard Rules (check each one before writing code)
1. **Everything is a prefix call**: `(+ a (* b c))`. Never write `a + b * c`. No precedence, no associativity.
2. **Whitespace is meaningless**: structure is determined solely by parentheses; never express nesting through indentation.
3. **`defn` must be fully annotated**: `(defn f (x Int) (y Int) -> R body...)`; `->` cannot be omitted.
4. **Local bindings are immutable**: the only write operation is `(set! (at ...) v)`; mutating function names end with `!`.
5. **Syntax that does not exist**: `break`, `continue`, `return`, `case`, exceptions, `null`, infix operators, user macros.
6. **`match` and `cond` must be exhaustive**; guarded branches do not count toward coverage.
7. **No implicit numeric conversion**: `Int` and `F64` cannot be mixed; integer division uses `div`/`mod`, and `/` is exact division.
8. **`at` traps, `get` returns `Opt`**: out-of-bounds, missing key, and division by zero are all deterministic traps.
9. **Output must be a pure function of input**: containers are ordered, sorting is stable, and random numbers must be explicitly seeded.
10. **Do not invent standard library functions**: use only the function names listed in Section 7.
## 3. Lexical Rules
- **Whitespace** (spaces/tabs/newlines) is completely meaningless. Comments: `;` to end of line, or `#| ... |#`.
- **Three classes of identifiers** (mutually non-conflicting):
| Category | Rule | Purpose | Examples |
|---|---|---|---|
| Value | `[a-z_][a-zA-Z0-9_']*!?` | Functions, variables | `x`, `push!`, `read_int` |
| Type/constructor | `[A-Z][a-zA-Z0-9_']*` | Types, ADT constructors | `Int`, `Vec`, `Some` |
| Symbolic | `[!$%&*+\-./<=>?@^|~]+` | Operator functions | `+`, `<=`, `*` |
| Field accessor | `.` + value identifier | Auto-generated | `.x`, `.lhs` |
| Qualified name | `module::name` | Module qualification | `graph::bfs` |
- **Lowercase = value, uppercase = type/constructor, lowercase type variable = type parameter.**
- **`-` is not an identifier character**: use `_` for multi-word names, e.g. `for_collect`, `read_int`, `push_front!`.
- **Reserved words** (cannot be used as identifiers):
  `def defn data use mod if when let fn loop recur for for_collect while match and or set! cond else _ as at -> true false`
- **Literals**:
  - Integers `123`, `1_000`, `0xFF`, `0b1010`, `0o17`; suffixes `1i64`, `1u32`, etc.
  - Decimals `1.5`, `1e9`, `1.5e-3`; suffixes `1.0f32`, `1.0f64`.
  - Booleans `true`/`false`; characters `#\a`, `#\newline`, `#\u{1F600}`; strings `"..."`.
  - Unit `()`.
- **Numeric literals are overloaded** (the only implicit polymorphism permitted): integers ∈ `{Int, I64, F64, Rat}`, decimals ∈ `{F64, Rat}`. When unconstrained, **integers default to `Int`, decimals default to `F64`**.
## 4. Type System
| Type | Semantics |
|---|---|
| `Unit` `Bool` `Char` `Str` `Bytes` | Basic types; `Str` is immutable |
| `Int` | **Arbitrary-precision integer, never overflows** (default integer type) |
| `I8 I16 I32 I64` `U8 U16 U32 U64` | Fixed-width integers; arithmetic **checks for overflow** by default (overflow traps) |
| `F32 F64` | IEEE 754; no implicit conversion |
| `Rat` | **Exact rational number**, automatically reduced |
| `Arr T` | Fixed-length mutable array (length is a runtime value) |
| `Vec T` | Variable-length array |
| `List T` | Immutable linked list, constructors `Nil` / `(Cons x xs)` |
| `Set T` `Map K V` | **Mutable, iterated in ascending key order** |
| `Ref T` | Single-element mutable cell |
| `Opt T` | `Some T` / `None` (no null) |
| `Res T E` | `Ok T` / `Err E` |
| `(Tuple A B ...)` | Tuple |
| `(-> A B R)` | Fixed-arity function type, **last one is the return type**; `(-> R)` = zero arguments |
**Key points of the type rules**
- `defn` must annotate parameters and return type; parameters and return type of `fn` may be inferred (or annotated).
- `let` bindings are inferred, or may be annotated as `(x T e)`.
- `Int` may be exactly promoted to `Rat` (lossless); **`Int → F64` and `Rat → F64` require an explicit `toF64`**.
- User `data` types automatically derive structural equality `=` and total order `cmp`.
- `Ordering` is a built-in enum `Lt | Eq | Gt`, which `cmp` returns.
```lisp
(+ 1 (/ 1 2))  ; Rat: Int exactly promoted
(+ 1.0 1)      ; ✗ Compile error: F64 and Int do not match
(+ 1.0 1.0)    ; F64
```
## 5. Syntax Templates (copy as-is)
### 5.1 Definitions
```lisp
; Function: parameters must be annotated, -> is mandatory
(defn name (p1 T1) (p2 T2) -> R body...)
; Zero-argument function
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
; Imports: the import list is grouped with square brackets
(use coll [vec push! at len])
(use algo *)  ; import everything
```
**Naming convention**: values/functions in lowercase (`solve`, `push!`), types/constructors in uppercase (`Expr`, `Some`).
### 5.2 Expressions
```lisp
(if c a b)                                ; ternary; both branches must have the same type and both are required
(when c e1 e2)                            ; conditional execution, returns Unit
(cond (c1 e1) (c2 e2) (else e))           ; else is mandatory
(and e...) (or e...)                      ; short-circuit, returns Bool
(not e)                                   ; ordinary function
```
### 5.3 Bindings and Function Literals
```lisp
; let is a【sequential】binding, and immutable
(let ((x 1) (y (* x 2)) (z Int 3))
  (+ x y z))
; Anonymous functions: parameters may be inferred, or annotated
(fn (x) (* x x))
(fn (x Int) (y Int) -> Int (+ x y))
```
### 5.4 Loops
```lisp
; Iteration, returns Unit; the binder is a【pattern】and may destructure
(for (i (range 0 n)) (println i))
(for ((k v) m) (println k v))             ; ordered Map iteration
(for ((v w) (at adj u)) ...)              ; tuple destructuring
; Iterate and collect into a Vec
(for_collect (x xs) (* x x))
(for_collect (_ (range 0 n)) (vec m 0))   ; the key idiom for producing n independent objects!
; while
(while (< i n)
  (set! (at a i) 0)
  (set! i (+ i 1)))                       ; note: i must be a Ref
; loop/recur: guarantees tail-call optimization, no stack overflow
(loop ((i 0) (acc 0))
  (if (= i n) acc (recur (+ i 1) (+ acc i))))
```
### 5.5 Pattern Matching
```lisp
(match x
  ((Some n) n)                              ; constructor pattern
  ((when (Some n) (> n 0)) n)               ; with guard (does not count toward exhaustiveness)
  ((Add a b) (+ (eval a) (eval b)))         ; nested constructor
  ((a b) a)                                 ; tuple pattern: first element not uppercase
  (0 "zero")                                ; literal pattern
  (_ "other"))                              ; wildcard
; as binding
(match xs
  ((as l (Cons _ _)) (len l))
  (Nil 0))
```
**Rule**: `match` must be exhaustive; branches of the form `(when pattern guard)` **do not count toward coverage**, so a fallback branch is required.
### 5.6 Mutable Places
```lisp
; The only write operation: set! + (at ...)
(set! (at v i) 42)     ; array
(set! (at m k) 42)     ; Map
(set! (at r) 42)       ; Ref
(set! (at dp i j) 5)   ; chained indexing: (at dp i j) ≡ (at (at dp i) j)
```
`let` bindings are **immutable**; `(set! x 5)` is a compile error. When you need mutable local state, use `(ref v)`.
## 6. Numeric Semantics (the easiest place to go wrong)
| Operation | Precise definition | Example |
|---|---|---|
| `div` / `mod` | **Euclidean division**: `a = b*div(a,b) + mod(a,b)`, `0 <= mod < |b|`; `b=0` traps | `(div 7 -2) = -3`, `(mod 7 -2) = 1` |
| `/` | **Exact division**: `Int/Int → Rat`, `Rat/Rat → Rat`, `F64/F64 → F64` | `(/ 1 3)` is exactly 1/3 |
| Integer division | Must write `div`; cannot use `/` | `(div 7 2) = 3` |
| `pow` | Exponent must be non-negative; negative exponent traps | |
| `F64` | Strict IEEE 754; `=` is always false for NaN; use `total_cmp` for sorting | |
| `Rat` | Always reduced; printed as `p/q`, or as `p` when `q=1` | `(harmonic 10)` → `7381/2520` |
| `sort` | Stable; the comparator for `sort_by` must be a strict weak order | |
| `wrap+` etc. | Wrapping arithmetic for fixed-width integers | |
**Fixed-width integers**: `(+ 1i64 1i64)` traps on overflow; use `(wrap+ a b)` when wrapping semantics are wanted.
## 7. Standard Library Quick Reference
### Prelude (auto-imported, no `use` needed)
| Category | Functions |
|---|---|
| Arithmetic | `+` `*` (variadic), `-` (unary/binary), `/` (binary, exact), `div mod pow abs neg min max gcd lcm` |
| Comparison | `=` `!=` `<` `<=` `>` `>=` (variadic chaining), `cmp`, `not and or xor`, `even? odd?` |
| Numeric | `toF64 toRat toInt floor ceil round trunc sqrt exp log sin cos tan pi inf nan nan? total_cmp` |
| Wrapping | `wrap+ wrap- wrap*` |
| Other | `panic` |
### `coll` (collections)
| Category | Functions |
|---|---|
| Construction | `(vec)` `(vec n x)` `(arr n x)` `(list a b c)` `(set ...)` `(map ...)` `(tuple ...)` `(ref v)` |
| Access | `at get len keys values` |
| Mutation | `set! push! pop! insert! erase! clear! sort! reverse!` |
| Transformation | `map filter fold fold_right zip enumerate range slice append concat flat` |
| Aggregation | `sum prod count find index_of contains? min_of max_of` |
| Sorting and searching | `sort sort_by_key sort_by binary_search lower_bound upper_bound` |
| Sequences | `prefix_sums accumulate unique group_by` |
**Signature conventions**
```lisp
(range n)              ; [0,n)
(range a b)            ; [a,b)
(range a b step)       ; step<0 decreases; a mismatched direction returns an empty set; step=0 traps
(fold f init xs)       ; f : (-> Acc Elem Acc); (fold + 0 xs) is valid
(sort xs)              ; returns a new sequence, stable
(sort! xs)             ; sorts in place, returns Unit
(lower_bound xs x)     ; index of the first element >= x, or (len xs) if none
(upper_bound xs x)     ; index of the first element > x
(binary_search xs x)   ; Bool
```
### Other modules
| Module | Contents |
|---|---|
| `math` | `isqrt powmod invmod is_prime factorize sieve ncr npr catalan fib mat matmul matpow transpose identity` |
| `algo` | `dsu find union segtree segtree_set! segtree_fold fenwick bit_add! bit_sum heap heap_push! heap_pop! heap_peek heap_len deque push_front! push_back! pop_front! pop_back! graph add_edge! bfs dfs dijkstra bellman_ford floyd topo_sort scc` |
| `str` | `str chars bytes split join parse_int parse_rat parse_f64 fmt char_at ord chr starts_with? ends_with? find_str trim` |
| `io` | `read_line read_int read_ints read_all read_bytes print println write eprint eprintln flush!` |
| `test` | `assert! assert= assert_close!` |
| `rand` | `(rng seed)` `next_int next_f64 shuffle!` (**must be explicitly seeded**) |
**IO conventions**: `read_int` reads one integer; `read_ints` reads all remaining integers → `(Vec Int)`; `read_line` reads one line; `fmt` uses `{}` placeholders, e.g. `(fmt "{} {}" a b)`; `println` prints the canonical form followed by a newline.
## 8. Idioms
```lisp
; Read n numbers
(let ((n (read_int)) (xs (read_ints))) ...)
; 1-D DP table
(let ((dp (vec (+ n 1) 0)))
  (set! (at dp 0) 1)
  ...)
; 2-D DP table: must use for_collect to produce n【independent】rows
; ✗ (vec n (vec m 0)) — all n rows share the same inner Vec!
(let ((dp (for_collect (_ (range 0 n)) (vec m 0))))
  (set! (at dp i j) 5))
; Summation
(fold + 0 xs)
; First element satisfying a condition
(match (find even? xs)
  ((Some x) (println x))
  (None (println "none")))
; No break/continue: refactor with find / filter / loop, or use a Ref flag
(let ((stop (ref false)))
  (for (x xs)
    (when (not (at stop))
      (when (> x 10) (set! (at stop) true)))))
; Building a graph
(let ((g (graph n)))
  (add_edge! g u v)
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
| `(at m k)` when the key may be missing | `(get m k)` → `Opt` | `at` traps on a missing key |
| `(case x ...)` | `(match x ...)` | No `case` |
| `break` / `continue` | `find`/`loop`/`Ref` flag | Do not exist |
| `(set! x 5)` | `(set! (at r) 5)`, where `r` is a `Ref` | `let` is immutable |
| `(vec n (vec m 0))` | `(for_collect (_ (range 0 n)) (vec m 0))` | Alias sharing |
| `(if c a)` | `(if c a b)` or `(when c a)` | `if` must be ternary |
| `match` with only a `(Some n)` branch | Add `(None ...)` | Exhaustiveness check |
| Local variable named the same as a module-level one | Rename | Compile error (shadowing forbidden) |
| `(set! v (sort! v))` | `(sort! v)` | `!` functions return Unit |
| Continuing to use `v` after `(sort v)` | `(let ((w (sort v))) ...)` | `sort` returns a new sequence |
| Initializing `Vec Int` with `inf` | Use a large-integer sentinel `(def big Int 1000000000000000000)` | `inf` is F64 |
## 10. Pre-Output Self-Check List
Check each item; output code only when all pass:
- [ ] Are all operations prefix calls? No infix expressions anywhere?
- [ ] Does every `defn` have `->` and full parameter annotations?
- [ ] No `break`/`continue`/`return`/`case`/exceptions/`null`?
- [ ] Are all `match`/`cond` exhaustive? Do guarded branches have a fallback?
- [ ] Are numeric types consistent? No mixing `Int` with `F64`? Integer division uses `div`/`mod`?
- [ ] No shared references among mutable containers? 2-D arrays generated with `for_collect`?
- [ ] Are all write operations of the form `(set! (at ...) v)`, with no assignment to `let` bindings?
- [ ] Only standard library functions listed in Section 7 are used?
- [ ] Is the top-level order correct: all `def`/`defn`/`data`/`use` first, with top-level expressions written last?
- [ ] Is the output a pure function of the input (no unseeded randomness, no order dependence)?
## 11. Complete Examples
### 11.1 Recursion + IO
```lisp
(defn fact (n Int) -> Int
  (if (<= n 1) 1 (* n (fact (- n 1)))))
(println (fact (read_int)))
```
### 11.2 0-1 Knapsack
```lisp
(use coll [vec at range])
(defn knapsack (n Int) (cap Int) (ws (Vec Int)) (vs (Vec Int)) -> Int
  (let ((dp (vec (+ cap 1) 0)))
    (for (i (range 0 n))
      (for (c (range cap (at ws i) -1))
        (set! (at dp c)
              (max (at dp c)
                   (+ (at dp (- c (at ws i))) (at vs i))))))
    (at dp cap)))
```
### 11.3 ADT + Exhaustive Matching (expression evaluation)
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
(use coll [vec at])
(use algo [heap heap_push! heap_pop! heap_len])
(def big Int 1000000000000000000)  ; sentinel: Int is unbounded, so it never overflows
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
            (for ((v w) (at adj u))
              (when (< (+ d w) (at dist v))
                (set! (at dist v) (+ d w))
                (heap_push! h (tuple (at dist v) v))))))))
    dist))
```
### 11.5 Exact Rationals
```lisp
(defn harmonic (n Int) -> Rat
  (fold (fn (acc i) (+ acc (/ 1 i))) 0 (range 1 (+ n 1))))
(println (harmonic 10))  ; 7381/2520 (exact value, not a floating-point approximation)
```
## 12. Toolchain, Diagnostics, and Implementation Notes
### 12.1 Toolchain
```bash
axc run main.axm            # compile and run
axc build main.axm          # compile
axc --fmt main.axm          # canonical formatting (parse → print → parse must be identical)
axc --diags=json main.axm   # JSON diagnostics
axc --safe main.axm         # extra checks: reject any expression that could trap
axc --grammar               # export the JSON grammar
```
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
- In this document, `use` import lists are uniformly written as `(use module [name...])` (square-bracket grouping). The flat form `(use m a b)` in the v1.0 EBNF is equivalent, but **the compiler implementation should treat the square-bracket form as canonical**.
- `at` applies to `Arr`/`Vec`/`Map`/`Ref`/`Tuple` (tuple indices start at 0) and supports chained multi-level indexing `(at dp i j)`.
- `append` concatenates two collections of the same type; `concat` concatenates a collection of collections.
- Apart from extracting operations such as `pop!`/`heap_pop!`, all `!` functions return `Unit`.
- When adding a new feature to the language, first return to the "Ten Hard Rules": any proposal that introduces precedence, implicit conversion, non-determinism, or non-local control flow is rejected outright.
```