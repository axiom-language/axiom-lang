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
  "outputType": "library",            // or "staticLibrary" (AXIOM-only static .lib, no DLL/interop)
  "references": [ "../bcl/src/Csv/Csv.axproj" ],  // optional referenced staticLibrary projects
  "outputName": "MyLib",
  "outputDirectory": "bin",
  "rootNamespace": "My.Company.Interop",
  "interopModule": "MyLibInterop",
  "interopFile": "bin/MyLibInterop.vb",
  "generateInterop": true,
  "generateHeader": true,
  "headerFile": "bin/MyLib.h",
  "targetTriple": "x86_64-pc-windows-msvc",
  "llvmBinDir": null,
  "sources": { "include": [ "**/*.axm" ], "exclude": [ "bin/**", "obj/**", "ignored/**" ] },
  "exports": [ "add", "fib" ]
}
```
- **Output type**: `library` (aliases `dll`) emits a native DLL + static `.lib` + VB.NET interop; `staticLibrary` (aliases `static_library`/`static-library`) emits only `.ll`/`.obj`/`.lib` for linkage into other AXIOM projects (`generateInterop` is not allowed and defaults to `false`). `outputType`, `outputName`, `outputDirectory`, interop settings and metadata are validated (`J0001` invalid JSON, `J0002` invalid metadata, `J0003` no matching sources, `J0004` project I/O failure). Library projects also generate a C/C++ header for their exported C ABI functions by default (`generateHeader` defaults to `true`, `headerFile` defaults to `<outputDirectory>/<outputName>.h`; set `generateHeader` to `false` to disable).
- **Automatic source discovery (vbproj-like globbing)**: all `.axm` files under the project directory are collected recursively; default include is `**/*.axm`; default excludes are `bin/**`, `obj/**` and the configured output directory; custom `sources.include`/`sources.exclude` (or top-level `exclude`/`excludes`) are supported. Relative paths are sorted deterministically before compilation.
- **Exports**: by default every top-level `defn` from all project sources is exported; a non-empty `exports` list restricts exports to those function names (unknown names fail with `G0002`). Each exported LLVM function uses `dllexport` linkage with symbol `axm_fn_<mangled-name>`.
- **Library initialization**: in library mode there is no executable `main`; a private `axm_library_init` runs top-level `def`/expressions once (guarded by a module flag) and is invoked at the entry of each exported API function. Avoid concurrent first calls to the library (initialization is not atomically synchronized).
- **AXIOM library references (`references`)**: an array of paths (relative to the `.axproj`) to other `staticLibrary` AXIOM projects. Each referenced project is built automatically when its `.lib` is missing or older than its sources; its exported `defn` signatures become callable in the referencing AXIOM source (external LLVM declarations `axm_fn_<name>`), and its `.lib` is linked into the referencing DLL/static archive. Referenced projects must use `outputType: "staticLibrary"`; duplicate/cyclic references are errors (no AXIOM source files of the referenced project are merged into the referencing project).
- **Build artifacts** in `<outputDirectory>`:
  - for `library`: `.ll`, `.obj`, `.dll`, `.lib`, `<outputName>.h`, optional `<InteropModule>.vb`;
  - for `staticLibrary`: `.ll`, `.obj`, `.lib`, `<outputName>.h` only (no `.dll`, no interop module).
  - `<outputName>.ll` — LLVM IR text (single module combining all project sources);
  - `<outputName>.obj` — x86-64 COFF object emitted by `LLVM-C.dll`;
  - `<outputName>.dll` — native x86-64 DLL linked with `clang -shared`, exporting the API symbols (used by VB.NET P/Invoke);
  - `<outputName>.lib` — **true static COFF library archive** (`llvm-lib`) containing `<outputName>.obj`; can be statically linked by a native C/C++ program (the DLL import library produced during linking is intentionally replaced by this static archive);
  - `<outputName>.h` - auto-generated C/C++ header declaring every exported symbol (`axm_fn_<name>`) with an include guard, `#include <stdbool.h>`/`<stdint.h>` and `extern "C"` guards for C++.
    C ABI type mapping: `Int`/`I64` -> `int64_t`, `F64` -> `double`, `F32` -> `float`, `Bool` -> `bool`, `Char`/`Ordering` -> `int32_t`, `Str` -> `const char*` (UTF-8), `(Arr F64)` -> `double*`, and dynamic heap values (`Tuple`/`Vec`/`List`/`Set`/`Map`/`Opt`/`Res`/`Ref`/closures/handles/`Bytes` and tensor/DataFrame objects) -> opaque `void*`.
    Static libraries contain the AXIOM runtime object and can be linked directly into C/C++ programs with the generated header.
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
- **CLI JSON result**: `axc build MyLib.axproj --diags=json` returns `{"ok":true,"mode":"library","project":{...},"sources":[...],"outputs":{"ir":"...","object":"...","staticLibrary":"...","dll":"...","interopModule":"...","header":"..."},"exports":[{"name":"add","symbol":"axm_fn_add","returnType":"Int64","parameters":[{"name":"a","type":"Int64"},...]}],"diags":[]}`; the same subset/limitations of Section 9.3 apply to exported native function signatures. Interop array parameters `(Arr F64)` / `(Vec F64)` become `Double()` in the generated VB wrapper (pinned with `GCHandle` for the duration of the native call; raw ABI is `IntPtr`).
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
- **`str` / `io` / `test` / `rand`**: `str`, `chars`, `split`, `join`, `parse_int`, `parse_f64`, `fmt` (`{}` placeholders, `{{`/`}}` escapes, mismatch traps), `char_at`, `ord`, `chr`, `starts_with?`, `ends_with?`, `find_str`, `trim`, `len`/`slice`/`append` on Str; `read_line`, `read_int`, `read_ints`, `read_all`, `read_file`, `write_file`, `file_exists?`, `print`, `println`, `write`, `eprint`, `eprintln`, `flush!`; `assert!`, `assert=`, `assert_close!`; `rng` (SplitMix64 seeding + xoshiro256**), `next_int`, `next_f64`, `shuffle!`.
- **`algo`**: `dsu`, `dsu_find`, `dsu_union`; `heap`, `heap_push!`, `heap_pop!`, `heap_peek`, `heap_len`, `clear!`; `deque`, `push_front!`, `push_back!`, `pop_front!`, `pop_back!`, `len`, `clear!`; `segtree`, `segtree_set!`, `segtree_fold`; `fenwick`, `bit_add!`, `bit_sum` (Int/F64 elements); `graph`, `add_edge!`, `bfs`, `dfs`, `dijkstra`, `bellman_ford`, `floyd`, `topo_sort`, `scc` (directed weighted graph with Int weights; adjacency-matrix backed).
- **First-class functions**: `fn` expressions/lambdas with capture-by-value closure conversion, indirect calls through function-typed values, top-level functions as values, built-in operators as values; standard-library higher-order functions take and return closures (`map`, `filter`, `fold`, `fold_right`, `sort_by`, `sort_by_key`, `group_by`, `accumulate`, `flat`, `find`, `count`, `segtree`).
- **Built-in ADTs/patterns**: `(Opt T)` with `Some`/`None`, `(Res T E)` with `Ok`/`Err`, `(List T)` with `Nil`/`Cons`, `Ordering` with `Lt`/`Eq`/`Gt`, tuples, plus `match` for variable/wildcard/literal/tuple/constructor/guard/as patterns over these types; `for` supports irrefutable tuple/as patterns for Map/tuple elements.

Not yet implemented (diagnosed as `G0001`/`G0003`): `Rat`/`toRat`/`parse_rat`/integer exact division, `Bytes`/`bytes`/`read_bytes`, `arr` constructor, user-defined `data` declarations and generic type variables, signed/unsigned range checks in fixed-width conversions and overflow traps, `--safe` analysis, and full exhaustiveness checking of `match` (runtime trap if no clause matches). `(Arr T)` stays a raw caller-provided buffer with no metadata or bounds checks.

### 9.9 AXIOM BCL (AXIOM-Only Static Libraries) — CSV
The `axiom-bcl` repository submodule (`bcl/`) hosts AXIOM-language BCL projects under `bcl/src`. They are compiled with `axc` as `outputType: "staticLibrary"` projects (`.lib` only, no VB.NET interop) and consumed by other AXIOM projects through the `.axproj` `references` field.

- **`bcl/src/Csv/Csv.axproj` (`Axiom.BCL.Csv`)**: AXIOM implementation of CSV table I/O with RFC 4180-style quoting (`"` quoting, `""` escaped quotes, embedded commas/CR/LF), CRLF/LF line ending normalization, optional custom delimiter, and file read/write built on the standard-library `read_file`/`write_file` primitives. Exported AXIOM API: `csv_parse`, `csv_parse_delim`, `csv_escape_field`, `csv_encode`, `csv_encode_delim`, `csv_read_file`, `csv_read_file_delim`, `csv_write_file`, `csv_write_file_delim`, `csv_row_count`, `csv_col_count`, `csv_is_rectangular`, `csv_header`, `csv_data_rows`, `csv_row`, `csv_cell`, `csv_column`, `csv_column_index`.
- Core tables are represented as `(Vec (Vec Str))` (rows of field strings); utilities are provided for header/column/rectangular checks and header-name column lookup.
- **Workflow**:
  1. `axc build bcl/src/Csv/Csv.axproj` → `bcl/src/Csv/bin/Axiom.BCL.Csv.lib` (+ `.ll`, `.obj`);
  2. an AXIOM project (e.g. `test/ProjectSamples/CsvTestAxiom/CsvTest.axproj`) lists `"references": ["../../../bcl/src/Csv/Csv.axproj"]`, calls `csv_read_file`/`csv_cell`/etc. directly, and may export its own C-ABI test APIs (`library` output + `generateInterop`) for VB.NET consumers;
  3. referenced static libraries are auto-rebuilt if missing/stale and linked into the referencing project's DLL/archive; no BCL source files need to be copied.
  4. each static library build also emits a C/C++ header (`bin/<outputName>.h`) for native C/C++ consumers; `scripts/publish-bcl.ps1` rebuilds all `bcl/src/*` projects and publishes headers to `dist/include` and static `.lib` archives to `dist/lib`.

### 9.10 AXIOM BCL — DataFrame
`bcl/src/DataFrame/DataFrame.axproj` (`Axiom.BCL.DataFrame`, `outputType: "staticLibrary"`) provides an R-like DataFrame built entirely in AXIOM on top of the CSV BCL (`references: ["../Csv/Csv.axproj"]`).

- **Representation**: `DataFrame = (Tuple (Vec Str) (Vec (Vec Str)))` — ordered column names (field 0) and row-major text data rows (field 1), always rectangular. Manipulation functions return new independent DataFrames (value semantics).
- **API**: construction/CSV IO (`df_new`, `df_from_table`, `df_from_csv`, `df_from_csv_delim`, `df_from_csv_text`, `df_from_csv_text_delim`, `df_to_table`, `df_to_csv`, `df_to_csv_delim`, `df_to_csv_text`, `df_to_csv_text_delim`); metadata/access (`df_nrow`, `df_ncol`, `df_colnames`, `df_rows`, `df_col_index`, `df_has_col`, `df_col`, `df_col_by_name`, `df_row`, `df_cell`, `df_cell_by_name`); typed columns (`df_col_f64`, `df_col_f64_by_name`, `df_col_int`, `df_col_int_by_name`); numeric summaries (`df_col_sum_f64`, `df_col_mean_f64`, `df_col_min_f64`, `df_col_max_f64`); manipulation (`df_select`, `df_drop_col`, `df_rename_col`, `df_mutate_col`, `df_mutate_f64`, `df_filter`, `df_arrange_f64`, `df_arrange_str`, `df_head`, `df_slice_rows`); grouping (`df_group_count`, `df_group_mean_f64`, returning derived DataFrames). Malformed numeric cells/unknown columns/mismatched column lengths trap deterministically.
- **Demo/test**: `demo/DataFrameAxiom/DataFrameDemo.axproj` references the DataFrame BCL and exports VB-friendly test APIs; `demo/VbDataFrameDemo/VbDataFrameDemo.vbproj` reads `demo/bezdekIris.csv` through those APIs and verifies shape/metadata, cell access, column means/sums, `df_filter`, `df_select`, `df_arrange_f64`, `df_group_count`, `df_group_mean_f64`, CSV write/read roundtrip, and constructor/manipulation self-checks.
- **Build/run**:
  ```bash
  axc build bcl/src/DataFrame/DataFrame.axproj
  axc build demo/DataFrameAxiom/DataFrameDemo.axproj
  dotnet build demo/VbDataFrameDemo/VbDataFrameDemo.vbproj
  demo/VbDataFrameDemo/bin/Debug/net10.0/VbDataFrameDemo.exe
  ```

### 9.11 AXIOM BCL — Statistics (t-test and FDR)
`bcl/src/Stats/Stats.axproj` (`Axiom.BCL.Stats`, `outputType: "staticLibrary"`) provides statistical hypothesis testing built entirely in AXIOM on top of the DataFrame/CSV BCL (`references: ["../DataFrame/DataFrame.axproj"]`, transitively exposing DataFrame and CSV exports).

- **Descriptive statistics**: `stats_mean`, `stats_variance` (sample variance with n-1 denominator), `stats_sd`.
- **Special functions**: `stats_lgamma` (Lanczos log-gamma), `stats_betacf` (continued fraction), `stats_betai` (regularized incomplete beta).
- **Student's t distribution p-values**: `stats_t_pvalue_two_sided(t, df)` via `I_{df/(df+t^2)}(df/2, 1/2)`; `stats_t_pvalue_one_sided(t, df)` (upper tail).
- **t-tests** returning `(Tuple F64 F64 F64)` = (t statistic, two-sided p-value, degrees of freedom):
  - `stats_t_test_one_sample(xs, mu0)`
  - `stats_t_test_student(a, b)` (pooled / equal variance)
  - `stats_t_test_welch(a, b)` (unequal variance, Welch–Satterthwaite df)
  - `stats_t_test_ind(a, b, equal_var)`
  - `stats_t_test_paired(a, b)` (paired differences)
- **FDR**: `stats_fdr_bh(pvalues) -> (Vec F64)` Benjamini-Hochberg adjusted p-values: sort by p (ties by original index), raw `p*m/rank` capped at 1, backward cumulative minimum, returned in the original input order.
- **DataFrame/CSV helpers**: `stats_t_test_df_groups(df, value_col, group_col, group_a, group_b, equal_var)` filters two groups from a DataFrame and runs the t-test; `stats_t_test_csv_groups(path, ...)` loads the CSV through `df_from_csv` first. Invalid/too-small samples, malformed numeric cells, missing columns/empty groups trap deterministically.
- **Demo/test**: `demo/StatsAxiom/StatsDemo.axproj` references the Stats BCL and uses the existing DataFrame/CSV APIs to read `demo/bezdekIris.csv`; `demo/VbStatsDemo/VbStatsDemo.vbproj` verifies Student/Welch/paired/one-sample t statistics, p-values and 12-test BH FDR results against reference values, plus explicit BH ordering/monotonic-correction checks.
- **Build/run**:
  ```bash
  axc build bcl/src/Stats/Stats.axproj
  axc build demo/StatsAxiom/StatsDemo.axproj
  dotnet build demo/VbStatsDemo/VbStatsDemo.vbproj
  demo/VbStatsDemo/bin/Debug/net10.0/VbStatsDemo.exe
  ```

### 9.12 AXIOM BCL — Tensor (TensorFlow-like FP64/FP32 tensors)
`bcl/src/Tensor/Tensor.axproj` (`Axiom.BCL.Tensor`, `outputType: "staticLibrary"`) provides an immutable tensor library written entirely in AXIOM (independent of the CSV/DataFrame/Stats layers). Tensors are `(Tuple (Vec Int) (Vec F64))` / `(Tuple (Vec Int) (Vec F32))` as `[shape, flat row-major data]` (rank-0 scalars use an empty shape and one value); every operator copies shape/data and returns a new tensor.

- **Creation**: `tensor_f64_new(shape, values)`, `zeros`, `ones`, `full`, `scalar`, `vector`, `eye(n)`, `arange(start, stop, step)`, `from_rows(rows)` (all mirrored as `tensor_f32_*`).
- **Metadata / cast**: `shape`, `ndim`, `size`, `dtype` (`"F64"`/`"F32"`), `to_vec`, `item`, `tensor_f64_to_f32`, `tensor_f32_to_f64`.
- **Elementwise binary with NumPy/TensorFlow broadcasting** (trailing dimensions, scalar rank-0 included): `add`, `sub`, `mul`, `div`, `maximum`, `minimum`, `pow` (real exponent; negative bases supported for integer exponents).
- **Unary and activations**: `neg`, `abs`, `sqrt`, `exp`, `log`, `sin`, `cos`, `square`, `reciprocal`, `relu`, `sigmoid`, `tanh`, `softmax` (last axis, max-subtracted for numerical stability).
- **Linear algebra**: `matmul` (rank-2), `dot` (rank-1 -> rank-0), `transpose` (reverses all axes; standard matrix transpose at rank 2), `reshape` (supports one `-1` inferred dimension).
- **Reductions**: `reduce_sum`, `reduce_mean`, `reduce_max`, `reduce_min`, `reduce_prod` (all-element -> rank-0); `sum_axis`, `mean_axis`, `max_axis`, `min_axis` (remove the selected axis; negative axes allowed).
- **Indexing**: `at(indices)` (negative indices allowed), `slice(starts, sizes)`, `row(i)`, `concat(other, axis)`.
- **Comparison**: `all_equal`, `all_close(rtol, atol)`.
- **FP32**: native `F32` arithmetic in tensors (elementwise math helpers delegate to F64 per the backend's float math builtins and round back to F32); casts between F64 and F32 preserve shape.
- **Demo/test**: `demo/TensorAxiom/TensorDemo.axproj` references the Tensor BCL, exports VB-friendly wrappers (creation, broadcasting, unary ops, matmul, transpose/reshape, reductions, slice/row/concat/at, softmax, broadcast-bias MLP forward, f32 math/matmul) and an AXIOM selfcheck; `demo/VbTensorDemo/VbTensorDemo.vbproj` validates 255 assertions against analytic reference values and FP32 rounding.
- **Build/run**:
  ```bash
  axc build bcl/src/Tensor/Tensor.axproj
  axc build demo/TensorAxiom/TensorDemo.axproj
  dotnet build demo/VbTensorDemo/VbTensorDemo.vbproj
  demo/VbTensorDemo/bin/Debug/net10.0/VbTensorDemo.exe
  ```

### 9.13 AXIOM BCL — K-Means Clustering (tensor-based)
`bcl/src/KMeans/KMeans.axproj` (`Axiom.BCL.KMeans`, `outputType: "staticLibrary"`, `references: ["../Tensor/Tensor.axproj"]`) provides K-Means clustering implemented on top of `Axiom.BCL.Tensor`.

- **Tensor core**: `kmeans_dist2(x, centroids)` broadcasts `reshape(X, [n 1 d]) - reshape(C, [1 k d])`, squares and applies `sum_axis 2` to produce the `[n k]` squared-distance matrix. `kmeans_update_centroids(x, labels, k, old_centroids)` builds cluster column masks, multiplies `X` by each mask, reduces with `sum_axis 0` and scales by `1/count`; empty clusters keep their previous centroid.
- **Initialization**: `kmeans_kmeanspp_init(x, k, seed)` implements k-means++ with a deterministic LCG PRNG (seeded by the caller).
- **Assignment/inertia**: `kmeans_assign(x, centroids) -> (Vec Int)` selects each row's nearest centroid; `kmeans_inertia(x, centroids, labels) -> F64` sums squared distances for the labels.
- **Fit/predict**: `kmeans_fit_tensor(x, k, max_iters, seed)` and flat-array `kmeans_fit(x_flat, n, d, k, max_iters, seed)` return `(Tuple (Vec Int) (Vec F64) F64 Int)` = (labels, centroids flat row-major, inertia, iterations). `kmeans_predict_tensor` / `kmeans_predict` assign new points to existing centroids.
- **Debugging on Iris**: `demo/KMeansAxiom/KMeansDemo.axproj` references KMeans and DataFrame/CSV BCLs, reads `demo/bezdekIris.csv` via `df_from_csv`/`df_col_f64` (columns D1..D4), and exports fit, predict and purity APIs (purity compares cluster labels to the class column). `demo/VbKMeansDemo/VbKMeansDemo.vbproj` verifies nearest-centroid assignment, independently recomputed WCSS/inertia, purity, prediction consistency, deterministic same-seed output, and k=2 vs k=3 inertia ordering. For k=3, seed 7: inertia `78.85144142614598`, purity `0.8933333333333333`.
- **Build/run**:
  ```bash
  axc build bcl/src/KMeans/KMeans.axproj
  axc build demo/KMeansAxiom/KMeansDemo.axproj
  dotnet build demo/VbKMeansDemo/VbKMeansDemo.vbproj
  demo/VbKMeansDemo/bin/Debug/net10.0/VbKMeansDemo.exe
  ```

### 9.14 AXIOM BCL — Multilayer Perceptron (tensor-based)
`bcl/src/Mlp/Mlp.axproj` (`Axiom.BCL.Mlp`, `outputType: "staticLibrary"`, `references: ["../Tensor/Tensor.axproj"]`) provides a single-hidden-layer MLP classifier built with `Axiom.BCL.Tensor` operators.

- **Model**: `MlpModel = (Tuple F64Tensor F64Tensor F64Tensor F64Tensor Int)` = `(W1, b1, W2, b2, hidden_act)`; `W1 [in hidden]`, `b1 [hidden]`, `W2 [hidden out]`, `b2 [out]`, `hidden_act` 0 = tanh, 1 = sigmoid. `mlp_model_init(in_dim, hidden_dim, out_dim, hidden_act, seed)` initializes Xavier-uniform weights with a deterministic LCG PRNG and zero biases.
- **Forward**: `mlp_forward_logits(model, x)` and `mlp_predict_proba(model, x)` compute dense layers with matmul and broadcast bias add, hidden activation, and final softmax (`[batch out]`). Accessors `mlp_w1`, `mlp_b1`, `mlp_w2`, `mlp_b2`, `mlp_hidden_act` expose the fields.
- **Loss/labels**: `mlp_one_hot(labels, classes)`, `mlp_cross_entropy(probs, y)` (clips probabilities at 1e-12, sums `y*log(p)` and divides by batch), `mlp_loss(model, x, y)`.
- **Prediction/metrics**: `mlp_predict(model, x) -> (Vec Int)` (row-wise argmax), `mlp_accuracy(model, x, labels) -> F64`.
- **Training**: `mlp_train_step(model, x, y, lr)` performs one full-batch gradient-descent step: `dlogits = (probs - y)/batch`, `dW2 = a1^T @ dlogits`, `db2 = sum_axis(dlogits, 0)`, `da1 = dlogits @ W2^T`, `dz1 = da1 * act'(a1)` (tanh: `1 - a1^2`; sigmoid: `a1*(1-a1)`), `dW1 = X^T @ dz1`, `db1 = sum_axis(dz1, 0)`, followed by tensor parameter updates. `mlp_fit(model, x, y, epochs, lr)` repeats the step.
- **Iris flow**: `demo/MlpTensorAxiom/MlpTensorDemo.axproj` reads `demo/bezdekIris.csv` through the DataFrame/CSV BCL, standardizes the four features using tensor mean/sqrt/div operators, builds a stratified 120-train / 30-test split, trains the MLP and exports metrics (train/test accuracy, initial/final loss) plus test labels, predictions and probabilities. `demo/VbMlpTensorDemo/VbMlpTensorDemo.vbproj` verifies XOR selfcheck learning, loss decrease, accuracy, confusion matrix, probability normalization/argmax and same-seed determinism. With `4 -> 16 tanh -> 3`, 600 epochs, lr 0.5, seed 42: train accuracy `0.9833333333333333`, test accuracy `0.9666666666666667`.
- **Build/run**:
  ```bash
  axc build bcl/src/Mlp/Mlp.axproj
  axc build demo/MlpTensorAxiom/MlpTensorDemo.axproj
  dotnet build demo/VbMlpTensorDemo/VbMlpTensorDemo.vbproj
  demo/VbMlpTensorDemo/bin/Debug/net10.0/VbMlpTensorDemo.exe
  ```
