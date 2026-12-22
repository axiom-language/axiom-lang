## 10. Pre-Output Self-Check List
Check each item; output code only when all pass:
- [ ] Are all operations prefix calls? No infix expressions anywhere?
- [ ] Does every `defn` have `->` and full parameter annotations? Is `defn` without parameters written `(defn f -> R ...)`?
- [ ] No `break`/`continue`/`return`/`case`/exceptions/`null`?
- [ ] Are all `match`/`cond` exhaustive? Do `guard` branches have a fallback?
- [ ] Are numeric types consistent? No mixing `Int` with `F64`? Integer division uses `div`/`mod`? F64 infinity not used in Int containers?
- [ ] No shared references among mutable containers? 2-D arrays generated with `for_collect`?
- [ ] Are all write operations of the form `(set! (at ...) v)`, with no assignment to `let` bindings? Is every `Ref` read written `(at r)`?
- [ ] Are all local/imported/top-level names collision-free (no shadowing)?
- [ ] Are `guard` (not `when`) used for pattern guards? Do all `for` patterns irrefutable?
- [ ] Are imports written `(use module [names])` or `(use module *)`, including `(use io [...])` for IO?
- [ ] Are only standard library functions/signatures listed in Section 7 used? Is every called function imported or in the prelude?
- [ ] Does `recur` appear only in a legal tail position with matching arity and types?
- [ ] Is the top-level order correct: all `def`/`defn`/`data`/`use` first, with top-level expressions written last?
- [ ] Is the output a pure function of the input (no unseeded randomness, no order dependence, canonical output form)?
