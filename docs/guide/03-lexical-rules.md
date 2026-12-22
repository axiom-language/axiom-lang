## 3. Lexical Rules
- **Whitespace** (spaces/tabs/newlines) is completely meaningless. Comments: `;` to end of line, or `#| ... |#`.
- **Three classes of identifiers** (mutually non-conflicting):
| Category | Rule | Purpose | Examples |
|---|---|---|---|
| Value | `[a-z_][a-zA-Z0-9_']*!?` | Functions, variables | `x`, `push!`, `read_int` |
| Type/constructor | `[A-Z][a-zA-Z0-9_']*` | Types, ADT constructors | `Int`, `Vec`, `Some` |
| Symbolic | `[!$%&*+\-./<=>?@^|~]+` | Operator functions | `+`, `<=`, `*` |
| Field accessor | `.` + value identifier | Auto-generated | `.x`, `.lhs` |
| Qualified name | `module::name` | Module qualification | `str::join`, `algo::dsu_find` |
- **Lowercase = value, uppercase = type/constructor, lowercase type variable = type parameter.**
- **`-` is not allowed in value identifiers**: use `_` for multi-word names, e.g. `for_collect`, `read_int`, `push_front!`.
- **Negative literals**: `-` immediately followed by a digit at token start (after whitespace / `(` / `[` / `{`) is a negative numeric literal: `-1`, `-1.5`, `-1e-3`, `-0xFF`. `(- 1 2)` is a call to `-`; `(- x)` is unary minus; `(- -1)` is unary minus applied to `-1`.
- **Reserved words** (cannot be used as identifiers):
  `def defn data use module if when guard let fn loop recur for for_collect while match and or set! cond else _ as at -> true false`
- **Literals**:
  - Integers `123`, `1_000`, `0xFF`, `0b1010`, `0o17`; suffixes `1i64`, `1u32`, etc.; negative `-1`; literal must fit a fixed-width suffix type (compile error otherwise).
  - Decimals `1.5`, `1e9`, `1.5e-3`; suffixes `1.0f32`, `1.0f64`.
  - Booleans `true`/`false`; characters `#\a`, `#\newline`, `#\u{1F600}`; strings `"..."`.
  - Unit `()`.
- **Numeric literals are overloaded** (the only implicit polymorphism permitted): integers ∈ `{Int, I64, F64, Rat}`, decimals ∈ `{F64, Rat}`. When unconstrained, **integers default to `Int`, decimals default to `F64`**.
