# AXIOM Language Skill Document

```markdown
---
name: axiom-lang
description: >
  Use this skill when the user asks to write, modify, review, or explain AXIOM (.axm) code,
  or asks to implement an AXIOM lexer/compiler. AXIOM is a statically typed S-expression
  algorithmic language designed for LLM Agents: no infix operators, whitespace-insensitive,
  arbitrary-precision Int, exact rational Rat, enforced match exhaustiveness, ordered
  Map/Set, no shadowing, fully specified standard library, and reproducible program output.
---
```

The full agent guide is split by chapter into modular documents under [`docs/guide/`](docs/guide/README.md).
See also [`docs/README.md`](docs/README.md) for the full documentation index and [`docs/specification/`](docs/specification/README.md) for the language design specification.

## Guide Chapters

| Document | Chapter |
|---|---|
| [introduction.md](docs/guide/introduction.md) | Title and introduction |
| [00-when-to-activate.md](docs/guide/00-when-to-activate.md) | 0. When to Activate / Not Activate |
| [01-design-motivation.md](docs/guide/01-design-motivation.md) | 1. Design Motivation |
| [02-ten-hard-rules.md](docs/guide/02-ten-hard-rules.md) | 2. Ten Hard Rules |
| [03-lexical-rules.md](docs/guide/03-lexical-rules.md) | 3. Lexical Rules |
| [04-type-system.md](docs/guide/04-type-system.md) | 4. Type System |
| [05-syntax-templates.md](docs/guide/05-syntax-templates.md) | 5. Syntax Templates |
| [06-numeric-semantics.md](docs/guide/06-numeric-semantics.md) | 6. Numeric Semantics |
| [07-standard-library.md](docs/guide/07-standard-library.md) | 7. Standard Library Quick Reference |
| [08-idioms.md](docs/guide/08-idioms.md) | 8. Idioms |
| [09-common-mistakes.md](docs/guide/09-common-mistakes.md) | 9. Common Mistakes -> Correct Form |
| [10-pre-output-checklist.md](docs/guide/10-pre-output-checklist.md) | 10. Pre-Output Self-Check List |
| [11-complete-examples.md](docs/guide/11-complete-examples.md) | 11. Complete Examples |
| [12-toolchain-diagnostics.md](docs/guide/12-toolchain-diagnostics.md) | 12. Toolchain, Diagnostics, and Implementation Notes |

## Related project files

- [`docs/README.md`](docs/README.md) — complete documentation index
- [`README.md`](README.md) — design specification index
- [`bcl/`](bcl) — AXIOM-only BCL static library projects (CSV, DataFrame, Stats, Tensor, KMeans, MLP)
- [`scripts/publish-bcl.ps1`](scripts/publish-bcl.ps1) — rebuild BCL static libraries and publish C/C++ headers to `dist/include` and `.lib` archives to `dist/lib`
- [`demo/`](demo) — PCA, MLP and SIMD demo projects
- [`test/`](test) — test fixtures and `run-tests.ps1`
