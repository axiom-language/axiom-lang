## 12. Open Questions (v2)
1. **Generic constraints**: currently `=`/`cmp` are built-in polymorphic; if custom comparisons are needed, a minimal `Eq`/`Ord` interface must be introduced.
2. **`Rat` performance**: division with large denominators is slow; a `--fast-rat` switch may be needed.
3. **Array views**: `slice` currently returns a copy; views would be more efficient in competitive programming.
4. **Parallelism**: currently fully serial; if needed, consider explicit `par_map` rather than implicit parallelism.
5. **Module system**: v1 is "one file per module + selective/star imports with collision errors" — adequate, but not very expressive.
6. **O(n log n) invariants for custom comparators**: `sort_by` relies on a strict weak order precondition that is not mechanically verified.
