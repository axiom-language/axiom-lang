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
