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
