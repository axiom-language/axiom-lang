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
