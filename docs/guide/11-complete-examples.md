## 11. Complete Examples
### 11.1 Recursion + IO
```lisp
(use io [read_int println])
(defn fact (n Int) -> Int
  (if (<= n 1) 1 (* n (fact (- n 1)))))
(println (fact (read_int)))
```
### 11.2 0-1 Knapsack
```lisp
(use coll [vec range])
(defn knapsack (n Int) (cap Int) (ws (Vec Int)) (vs (Vec Int)) -> Int
  (let ((dp (vec (+ cap 1) 0)))
    (for (i (range 0 n))
      (for (c (range cap (- (at ws i) 1) -1))
        (set! (at dp c)
              (max (at dp c)
                   (+ (at dp (- c (at ws i))) (at vs i))))))
    (at dp cap)))
```
### 11.3 ADT + Exhaustive Matching (expression evaluation)
> Note: user-defined `data` declarations are not yet lowered by the LLVM backend; built-in `Opt`/`Res`/`List`/tuple `match` and the `test/Valid/stdlib_features.axm` fixture show the supported forms.
```lisp
(data Expr ()
  (Num (val Int))
  (Add (lhs Expr) (rhs Expr))
  (Mul (lhs Expr) (rhs Expr))
  (Neg Expr))
(defn eval (e Expr) -> Int
  (match e
    ((Num n) n)
    ((Add a b) (+ (eval a) (eval b)))
    ((Mul a b) (* (eval a) (eval b)))
    ((Neg a) (neg (eval a)))))
```
### 11.4 Dijkstra
```lisp
(use coll [vec tuple])
(use algo [heap heap_push! heap_pop! heap_len])
(def big Int 1000000000000000000)  ; sentinel: Int is unbounded, so it never overflows
(defn dijkstra (n Int) (adj (Vec (Vec (Tuple Int Int)))) (s Int) -> (Vec Int)
  (let ((dist (vec n big))
        (done (vec n false))
        (h (Heap (Tuple Int Int)) (heap)))  ; LLVM backend needs the element type for (heap)
    (set! (at dist s) 0)
    (heap_push! h (tuple 0 s))
    (while (< 0 (heap_len h))
      (let ((du (heap_pop! h)))
        (let ((d (at du 0)) (u (at du 1)))
          (when (not (at done u))
            (set! (at done u) true)
            (for ((v w) (at adj u))
              (when (< (+ d w) (at dist v))
                (set! (at dist v) (+ d w))
                (heap_push! h (tuple (at dist v) v))))))))
    dist))
```
### 11.5 Exact Rationals
> Note: `Rat`/`toRat`/integer `/` are not yet implemented in the LLVM backend (G0001); use `F64` with `toF64` for floating point or integer `div`/`mod` in the backend subset.
```lisp
(use coll [fold range])
(use io [println])
(defn harmonic (n Int) -> Rat
  (fold (fn (acc i) (+ acc (/ 1 i))) 0 (range 1 (+ n 1))))
(println (harmonic 10))  ; 7381/2520 (exact value, not a floating-point approximation)
```
