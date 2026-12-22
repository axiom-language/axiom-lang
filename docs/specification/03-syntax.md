## 3. Syntax (EBNF)
```ebnf
program ::= form*
form ::= def | expr
def ::= "(" "defn" ident param* "->" type expr+ ")"     ; parameters must be annotated; zero params allowed
      | "(" "def" ident type expr ")"
      | "(" "data" Uident "(" ident* ")" ctor* ")"       ; type variable list is mandatory
      | "(" "use" modid ( "[" ident* "]" | "*" ) ")"     ; canonical import form
      | "(" "module" modid form* ")"                     ; module declaration (formerly `mod`)
param ::= "(" ident type ")"                             ; defn: annotation required
fparam ::= ident | "(" ident type ")"                    ; fn: annotation optional
ctor ::= Uident | "(" Uident field* ")"
field ::= type | "(" ident type ")"                      ; named fields generate a .name accessor
type ::= Uident                                          ; Int / user types
      | "(" ")"                                          ; Unit
      | "(" "->" type* type ")"                          ; function type, last one is return type; (-> R) is zero-arg
      | "(" "Tuple" type* ")"
      | "(" Uident type* ")"                             ; (Vec Int) (Map K V) (Opt T)
      | ident                                            ; type variable (lowercase)
literal ::= number | string | char | "true" | "false" | "()"
expr ::= literal | ident | qualid
      | "()" | "(" expr expr* ")"                        ; call (including zero-argument calls)
      | "(" "at" expr+ ")"                               ; indexing/access expression (Ref read with one arg)
      | "(" "if" expr expr expr ")"
      | "(" "when" expr expr+ ")"                        ; returns Unit
      | "(" "let" "(" binding* ")" expr+ ")"
      | "(" "fn" "(" fparam* ")" ("->" type)? expr+ ")"
      | "(" "loop" "(" binding* ")" expr+ ")"
      | "(" "recur" expr* ")"                            ; only in tail position of loop (see 5.1)
      | "(" "for" "(" pattern expr ")" expr+ ")"         ; returns Unit
      | "(" "for_collect" "(" pattern expr ")" expr ")"  ; returns Vec
      | "(" "while" expr expr+ ")"
      | "(" "match" expr clause+ ")"
      | "(" "and" expr* ")"
      | "(" "or" expr* ")"
      | "(" "set!" place expr ")"
      | "(" "cond" ("(" expr expr ")")* "(" "else" expr ")" ")"
      | "[" expr* "]"                                    ; Vec literal
      | "{" expr* "}"                                    ; Map literal (keys and values alternate)
      | "#{" expr* "}"                                   ; Set literal
binding ::= "(" ident expr ")" | "(" ident type expr ")"
clause ::= "(" pattern expr+ ")"
pattern ::= "_" | ident | literal
         | Uident                                        ; nullary constructor pattern (e.g. None, Nil)
         | "(" Uident pattern* ")"                       ; constructor pattern
         | "(" pattern+ ")"                              ; tuple pattern (first element not uppercase)
         | "(" "as" ident pattern ")"                    ; binding alias
         | "(" "guard" pattern expr ")"                  ; guarded pattern (does not count toward coverage)
place ::= "(" "at" expr+ ")"                             ; the only assignable place
```
**Unambiguity**: the three keyword forms of `pattern` begin with reserved words, so they are naturally distinguished from tuple patterns; in `type`, uppercase means constructor and lowercase means type variable; the parameter list of `defn` is explicitly terminated by `->`. After token classification the grammar is LL(1). For implementation, it is recommended to first use a generic S-expression reader and then perform a "dispatch by head" syntax reduction pass.
**Additional static constraints**:
- The `pattern` of `for`/`for_collect` must be irrefutable (a variable, `_`, tuple pattern of irrefutable patterns, or `as` pattern of an irrefutable pattern); constructor and literal patterns are compile errors.
- `match` clauses must cover all values of the scrutinee type (Section 5.5); `guard` clauses do not contribute to coverage.
- `recur` may only appear in a tail position of its directly enclosing `loop` (Section 5.1).
