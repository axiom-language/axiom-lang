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
