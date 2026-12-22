# AXIOM Language Design Specification v1.0

> An algorithm-oriented programming language designed for **LLM Agents**. Working name AXIOM, file extension `.axm`, compiler `axc`.
> Core thesis: **Strip away everything that exists for "human convenience," and keep only what makes machines less error-prone.**

This specification is split by chapter into modular documents under [`docs/specification/`](docs/specification/README.md).
See also [`docs/README.md`](docs/README.md) for the full documentation index and [`docs/guide/`](docs/guide/README.md) for the agent learning guide.

## Chapters

| Document | Chapter |
|---|---|
| [introduction.md](docs/specification/introduction.md) | Title and introduction |
| [00-design-philosophy.md](docs/specification/00-design-philosophy.md) | 0. Design Philosophy |
| [01-language-overview.md](docs/specification/01-language-overview.md) | 1. Language Overview |
| [02-lexical-structure.md](docs/specification/02-lexical-structure.md) | 2. Lexical Structure |
| [03-syntax.md](docs/specification/03-syntax.md) | 3. Syntax (EBNF) |
| [04-type-system.md](docs/specification/04-type-system.md) | 4. Type System |
| [05-core-semantics.md](docs/specification/05-core-semantics.md) | 5. Core Semantics |
| [06-core-forms.md](docs/specification/06-core-forms.md) | 6. Core Forms Quick Reference |
| [07-standard-library.md](docs/specification/07-standard-library.md) | 7. Standard Library |
| [08-example-programs.md](docs/specification/08-example-programs.md) | 8. Example Programs |
| [09-toolchain.md](docs/specification/09-toolchain.md) | 9. Toolchain (Agent-First) |
| [10-implementation-roadmap.md](docs/specification/10-implementation-roadmap.md) | 10. Compiler Implementation Roadmap |
| [11-omitted-features.md](docs/specification/11-omitted-features.md) | 11. Intentionally Omitted Features (and Why) |
| [12-open-questions.md](docs/specification/12-open-questions.md) | 12. Open Questions (v2) |
| [summary.md](docs/specification/summary.md) | Summary: The Three Things This Language Gives Agents |

## Related project files

- [`docs/README.md`](docs/README.md) — complete documentation index
- [`SKILL.md`](SKILL.md) — skill metadata and guide index
- [`bcl/`](bcl) — AXIOM-only BCL static library projects (CSV, DataFrame, Stats, Tensor, KMeans, MLP)
- [`scripts/publish-bcl.ps1`](scripts/publish-bcl.ps1) — rebuild BCL static libraries and publish C/C++ headers to `dist/include` and `.lib` archives to `dist/lib`
- [`demo/`](demo) — PCA, MLP and SIMD demo projects
- [`test/`](test) — test fixtures and `run-tests.ps1`
