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
