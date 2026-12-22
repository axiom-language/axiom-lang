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
