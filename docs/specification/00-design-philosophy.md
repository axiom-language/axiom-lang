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
