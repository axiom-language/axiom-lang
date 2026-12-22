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
