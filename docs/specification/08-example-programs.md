## 8. Example Programs
### 8.1 Longest Increasing Subsequence (O(n log n))
```lisp
(use coll [vec push! len lower_bound])
(defn lis (xs (Vec Int)) -> Int
  (let ((tails (Vec Int) (vec)))
    (for (x xs)
      (let ((p (lower_bound tails x)))
        (if (= p (len tails))
            (push! tails x)
            (set! (at tails p) x))))
    (len tails)))
```
### 8.2 0-1 Knapsack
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
### 8.3 Expression Evaluation (ADT + Exhaustive Matching)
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
    ((Neg a) (- 0 (eval a)))))
```
### 8.4 Exact Rationals: Harmonic Series
```lisp
(use coll [fold range])
(use io [println])
(defn harmonic (n Int) -> Rat
  (fold (fn (acc i) (+ acc (/ 1 i))) 0 (range 1 (+ n 1))))
(println (harmonic 10))  ; Outputs 7381/2520 (exact value, not a floating-point approximation)
```
### 8.5 Dijkstra
```lisp
(use coll [vec push! len tuple])
(use algo [heap heap_push! heap_pop! heap_len])
(def big Int 1000000000000000000)  ; Int sentinel: unbounded Int never overflows
(defn dijkstra (n Int) (adj (Vec (Vec (Tuple Int Int)))) (s Int) -> (Vec Int)
  (let ((dist (vec n big))
        (done (vec n false))
        (h (heap)))
    (set! (at dist s) 0)
    (heap_push! h (tuple 0 s))
    (while (< 0 (heap_len h))
      (let ((du (heap_pop! h)))
        (let ((d (at du 0)) (u (at du 1)))
          (when (not (at done u))
            (set! (at done u) true)
            (for ((v w) (at adj u))          ; tuple pattern destructuring
              (when (< (+ d w) (at dist v))
                (set! (at dist v) (+ d w))
                (heap_push! h (tuple (at dist v) v))))))))
    dist))
```
