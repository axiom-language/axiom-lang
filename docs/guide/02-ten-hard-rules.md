## 2. Ten Hard Rules (check each one before writing code)
1. **Everything is a prefix call**: `(+ a (* b c))`. Never write `a + b * c`. No precedence, no associativity.
2. **Whitespace is meaningless**: structure is determined solely by parentheses; never express nesting through indentation.
3. **`defn` must be fully annotated**: `(defn f (x Int) (y Int) -> R body...)`; `->` cannot be omitted.
4. **Local bindings are immutable**: the only write operation is `(set! (at ...) v)`; reading a `Ref` is `(at r)`; mutating function names end with `!`.
5. **Syntax that does not exist**: `break`, `continue`, `return`, `case`, exceptions, `null`, infix operators, user macros.
6. **`match` and `cond` must be exhaustive**; branches guarded with `guard` do not count toward coverage.
7. **No implicit numeric conversion**: `Int` and `F64` cannot be mixed; integer division uses `div`/`mod`, and `/` is exact division.
8. **`at` traps, `get` returns `Opt`**: out-of-bounds, missing key, and division by zero are all deterministic traps (see Section 7 for every other trap condition).
9. **Output must be a pure function of input**: containers are ordered, sorting is stable, output uses canonical form, and random numbers use the fixed seeded algorithm.
10. **Do not invent standard library functions**: use only the names and signatures listed in Section 7.
