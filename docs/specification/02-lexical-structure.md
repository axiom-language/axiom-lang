## 2. Lexical Structure
Source files are UTF-8, but the **syntax uses only ASCII**; non-ASCII characters are permitted only inside strings, character literals, and comments.
### 2.1 Whitespace and Comments
- Whitespace (spaces, tabs, LF, CR) is **completely insignificant**.
- Line comments: `;` to end of line.
- Block comments: `#| ... |#`, non-nesting.
### 2.2 Identifiers (Three Non-Conflicting Namespaces)
| Category | Rule | Purpose | Examples |
|---|---|---|---|
| Value identifiers | `[a-z_][a-zA-Z0-9_']*!?` | Functions, variables | `x`, `push!`, `read_int` |
| Types / constructors | `[A-Z][a-zA-Z0-9_']*` | Types, ADT constructors | `Int`, `Vec`, `Some` |
| Symbolic identifiers | `[!$%&*+\-./<=>?@^|~]+` | Operator functions | `+`, `<=`, `*` |
| Field accessors | `.[a-zA-Z_][a-zA-Z0-9_']*` | Auto-generated record field access | `.x`, `.lhs` |
| Qualified names | `ident::ident` | Module qualification | `algo::dijkstra` |

+ **Convention**: lowercase = value, uppercase = type/constructor, lowercase type variables = type parameters. This rule lets the compiler distinguish "type" from "value" without consulting a symbol table.
+ **Note on `-`**: `-` is not allowed in value identifiers, so `for-collect` must be written as `for_collect`. `-` by itself is a symbolic identifier (the function `-`). When `-` is immediately followed by a digit and begins a token (the preceding character is absent or is whitespace / `(` / `[` / `{` / another non-identifier delimiter), it starts a **negative numeric literal**: `-1`, `-1.5`, `-1e-3`, `-0xFF`. Thus `(- x 1)` is a call to `-`, `(-1)` is the literal `-1`, and `(- -1)` is unary minus applied to `-1`.

### 2.3 Literals
| Category | Syntax | Notes |
|---|---|---|
| Integer | `123`, `1_000`, `0xFF`, `0b1010`, `0o17` | Underscore separators are ignored |
| Decimal | `1.5`, `1e9`, `1.5e-3` | Defaults to `F64` |
| Negative | `-1`, `-1.5`, `-1e-3`, `-0xFF` | Optional `-` directly before a numeric literal at token start |
| Fixed-width suffix | `1i8 1i16 1i32 1i64 1u8 1u16 1u32 1u64` | Forces the type; value must fit in the type (compile error otherwise) |
| Float suffix | `1.0f32 1.0f64` | Forces the type |
| Boolean | `true` `false` | |
| Character | `#\a`, `#\newline`, `#\tab`, `#\space`, `#\u{1F600}` | Unicode scalar value |
| String | `"..."`, escapes `\n \t \r \" \\ \0 \u{...}` | Immutable UTF-8 |
| Unit | `()` | The sole value of type `Unit` |

**Numeric literals are overloaded** (this is the only implicit polymorphism permitted): integer/decimal literals may stand for any of `Int`/`I64`/`F64`/`Rat` before constraint solving; if ultimately unconstrained, **integer literals default to `Int`, and decimal literals default to `F64`**.

### 2.4 Reserved Words

```
def defn data use module if when guard let fn loop recur for for_collect while match and or set! cond else _ as at -> true false
```

`_` is the wildcard, `at` is the sole indexing/access form, `->` is used only for types and signatures, and `guard` is the sole pattern-guard form (so `when` is never ambiguous). Reserved words cannot be used as identifiers.
