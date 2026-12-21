; Licensed to the .NET Foundation under one or more agreements.
; The .NET Foundation licenses this file to you under the MIT license.
; See the LICENSE file in the project root for more information.

; The axioms of the logic. They are assumed by every proof: a false one makes everything provable.
;
; - Each axiom has a name, the reason why it is true, explicit triggers, and a test that fails without it (PreludeTests).
; - A template is instantiated for each list of sorts that a proof uses, so that the solver only sees monomorphic sorts.
; - The functions are total. What is said of a[i] when i is out of range is arbitrary: the translator proves that it is
;   not, before it uses the value.

; ---------------------------------------------------------------------------------------------------------------------
; Integers

; C# truncates towards zero, and SMT-LIB rounds so that the remainder is never negative.
(define int.div ((a Int) (b Int)) Int (ite (<= 0 a) (div a b) (- (div (- a) b))))
(define int.rem ((a Int) (b Int)) Int (ite (<= 0 a) (mod a b) (- (mod (- a) b))))

; The value of x modulo size in the interval that starts at low: the arithmetic of unchecked(...).
(define int.wrap ((x Int) (low Int) (size Int)) Int (+ low (mod (- x low) size)))

; ---------------------------------------------------------------------------------------------------------------------
; The type decimal: n / 10^s, where |n| < 2^96 and 0 <= s <= 28.
;
; The operators +, -, * and / compute the exact real number, then round it: to the greatest scale for which the result
; fits, and to the even neighbor in the middle. "round" is this function; DecimalTests compares it with the runtime. Its
; definition is not given to the solver: the axioms say what the proofs need. They are true for every real number when
; "round" is the identity outside of the range of the type (the translator proves that the exact result is inside).
;
; The only instance is T = Real: the template keeps these axioms out of the proofs without decimal.

(template Decimal (T)
  (function decimal.round<T> (T) T)
  (function decimal.negate<T> (T) T)
  (function decimal.of_int<T> (Int) T)
  (function decimal.truncate<T> (T) Int)
  (function decimal.rem<T> (T T) T)

  ; The rounding keeps the order: a finer scale is only used for smaller numbers.
  (axiom decimal.round_monotone (forall ((x T) (y T))
    (! (=> (<= x y) (<= (decimal.round<T> x) (decimal.round<T> y))) :pattern ((decimal.round<T> x) (decimal.round<T> y)))))

  ; The result of a rounding is a decimal, which a second rounding does not change.
  (axiom decimal.round_twice (forall ((x T))
    (! (= (decimal.round<T> (decimal.round<T> x)) (decimal.round<T> x)) :pattern ((decimal.round<T> x)))))

  ; The error is at most half of a unit of the scale. That is 10^-28 / 2 for the greatest scale. A smaller scale s is only used
  ; when |x| * 10^(s + 1) > 2^96 - 1, so that 10^-s / 2 < |x| * 10^-28. The sum of the two bounds needs no distinction.
  (axiom decimal.round_error (forall ((x T))
    (! (and (<= (- (decimal.round<T> x) x) (* 0.0000000000000000000000000001 (+ 1.0 (ite (<= 0.0 x) x (- x)))))
            (<= (- x (decimal.round<T> x)) (* 0.0000000000000000000000000001 (+ 1.0 (ite (<= 0.0 x) x (- x))))))
      :pattern ((decimal.round<T> x)))))

  ; Zero and the bounds of the type are decimals.
  (axiom decimal.round_zero (= (decimal.round<T> 0.0) 0.0))
  (axiom decimal.round_max (= (decimal.round<T> 79228162514264337593543950335.0) 79228162514264337593543950335.0))
  (axiom decimal.round_min (= (decimal.round<T> (- 79228162514264337593543950335.0)) (- 79228162514264337593543950335.0)))

  ; n / 10^s is a decimal: a proof that a result is exact gives n, like a number of cents. The scales after 8 are left out.
  (axiom decimal.round_scaled (forall ((x T) (n Int))
    (! (=> (and (<= (- 79228162514264337593543950335) n) (<= n 79228162514264337593543950335)
                (or (= (* 1.0 x) (decimal.of_int<T> n)) (= (* 10.0 x) (decimal.of_int<T> n)) (= (* 100.0 x) (decimal.of_int<T> n)) (= (* 1000.0 x) (decimal.of_int<T> n)) (= (* 10000.0 x) (decimal.of_int<T> n)) (= (* 100000.0 x) (decimal.of_int<T> n)) (= (* 1000000.0 x) (decimal.of_int<T> n)) (= (* 10000000.0 x) (decimal.of_int<T> n)) (= (* 100000000.0 x) (decimal.of_int<T> n))))
           (= (decimal.round<T> x) x))
      :pattern ((decimal.round<T> x) (decimal.of_int<T> n)))))

  ; The sign is separate from the number: the opposite of a decimal is exact, and the rounding is symmetric.
  (axiom decimal.negate_value (forall ((x T))
    (! (and (= (decimal.negate<T> x) (- x)) (= (decimal.round<T> (- x)) (- (decimal.round<T> x)))) :pattern ((decimal.negate<T> x)))))

  ; The conversion from an integer is exact. It is a function so that it can be a trigger.
  (axiom decimal.of_int_value (forall ((n Int)) (! (= (decimal.of_int<T> n) (to_real n)) :pattern ((decimal.of_int<T> n)))))
  (axiom decimal.of_int_exact (forall ((n Int))
    (! (=> (and (<= (- 79228162514264337593543950335) n) (<= n 79228162514264337593543950335)) (= (decimal.round<T> (decimal.of_int<T> n)) (decimal.of_int<T> n)))
      :pattern ((decimal.of_int<T> n)))))

  ; The conversion to an integer removes the digits after the point: it goes toward zero.
  (axiom decimal.truncate_value (forall ((x T))
    (! (ite (<= 0.0 x)
         (and (<= (to_real (decimal.truncate<T> x)) x) (< x (+ (to_real (decimal.truncate<T> x)) 1.0)))
         (and (<= x (to_real (decimal.truncate<T> x))) (< (- (to_real (decimal.truncate<T> x)) 1.0) x)))
      :pattern ((decimal.truncate<T> x)))))

  ; The remainder of the division toward zero.
  (axiom decimal.rem_value (forall ((x T) (y T))
    (! (=> (not (= y 0.0)) (= (decimal.rem<T> x y) (- x (* y (to_real (decimal.truncate<T> (/ x y))))))) :pattern ((decimal.rem<T> x y)))))

  ; The remainder of two decimals has at most the scale of the most precise one, and it is smaller than both: it is a decimal.
  (axiom decimal.rem_exact (forall ((x T) (y T))
    (! (=> (and (not (= y 0.0)) (= (decimal.round<T> x) x) (= (decimal.round<T> y) y)) (= (decimal.round<T> (decimal.rem<T> x y)) (decimal.rem<T> x y)))
      :pattern ((decimal.round<T> (decimal.rem<T> x y)))))))

; ---------------------------------------------------------------------------------------------------------------------
; The types double and float of IEEE 754. The number of bits is the first argument of the functions that round: 64 or 32.
;
; A value has a kind: 0 for a number, -1 and 1 for the infinities, 2 for NaN. Two zeros that only differ by their sign are one
; value, and so are two NaN: the translator refuses the operations that see the difference, which are the division by zero and
; the members without contract. "round" gives the nearest number with 53 or 24 significant bits, and the even one in the
; middle, without upper limit: a result over the limit is an infinity. FloatTests compares the axioms with the runtime.
;
; The only instance is T = Floating, a sort without definition.

(template Float (T)
  (function float.kind<T> (T) Int)
  (function float.value<T> (T) Real)
  (function float.round<T> (Int Real) Real)
  (function float.of_real<T> (Int Real) T)
  (function float.of_kind<T> (Int) T)
  (function float.of_int<T> (Int Int) T)
  (function float.to_single<T> (T) T)
  (function float.truncate<T> (T) Int)
  (function float.negate<T> (T) T)
  (function float.add<T> (Int T T) T)
  (function float.subtract<T> (Int T T) T)
  (function float.multiply<T> (Int T T) T)
  (function float.divide<T> (Int T T) T)
  (function float.less<T> (T T) Bool)
  (function float.equal<T> (T T) Bool)

  (axiom float.kind_values (forall ((x T))
    (! (and (<= (- 1) (float.kind<T> x)) (<= (float.kind<T> x) 2)) :pattern ((float.kind<T> x)))))

  ; The limits are the greatest numbers of the types: 1.8 * 10^308 and 3.4 * 10^38.
  (function float.max<T> (Int) Real)
  (axiom float.max_value (and
    (= (float.max<T> 32) 340282346638528859811704183484516925440.0)
    (= (float.max<T> 64) 179769313486231570814527423731704356798070567525844996598917476803157260780028538760589558632766878171540458953514382464234321326889464182768467546703537516986049910576551282076245490090389328944075868508455133942304583236903222948165808559332123348274797826204144723168738177180919299881250404026184124858368.0)))
  (axiom float.value_range (forall ((x T))
    (! (=> (= (float.kind<T> x) 0) (and (<= (- (float.max<T> 64)) (float.value<T> x)) (<= (float.value<T> x) (float.max<T> 64)))) :pattern ((float.value<T> x)))))

  ; The nearest number keeps the order, and it is its own nearest number.
  (axiom float.round_monotone (forall ((b Int) (x Real) (y Real))
    (! (=> (<= x y) (<= (float.round<T> b x) (float.round<T> b y))) :pattern ((float.round<T> b x) (float.round<T> b y)))))
  (axiom float.round_twice (forall ((b Int) (x Real))
    (! (= (float.round<T> b (float.round<T> b x)) (float.round<T> b x)) :pattern ((float.round<T> b x)))))

  ; Half of a unit of the last bit: |x| / 2^53 or |x| / 2^24, and less than 10^-40 for the numbers that are too small to have
  ; all their bits. The constants are greater than the exact ones.
  (axiom float.round_error (forall ((b Int) (x Real))
    (! (and (<= (- (float.round<T> b x) x) (+ 0.0000000000000000000000000000000000000001 (* (ite (= b 32) 0.00000006 0.00000000000000012) (ite (<= 0.0 x) x (- x)))))
            (<= (- x (float.round<T> b x)) (+ 0.0000000000000000000000000000000000000001 (* (ite (= b 32) 0.00000006 0.00000000000000012) (ite (<= 0.0 x) x (- x))))))
      :pattern ((float.round<T> b x)))))
  (axiom float.round_zero (and (= (float.round<T> 64 0.0) 0.0) (= (float.round<T> 32 0.0) 0.0)))

  ; Every number of the type float is a number of the type double.
  (axiom float.round_single (forall ((x Real))
    (! (=> (= (float.round<T> 32 x) x) (= (float.round<T> 64 x) x)) :pattern ((float.round<T> 32 x)))))

  ; Over the limit, a number can still be rounded to it: the kind is then not known.
  (axiom float.of_real_finite (forall ((b Int) (x Real))
    (! (=> (<= (ite (<= 0.0 x) x (- x)) (float.max<T> b)) (= (float.kind<T> (float.of_real<T> b x)) 0))
      :pattern ((float.of_real<T> b x)))))
  (axiom float.of_real_value (forall ((b Int) (x Real))
    (! (and (=> (= (float.kind<T> (float.of_real<T> b x)) 0) (= (float.value<T> (float.of_real<T> b x)) (float.round<T> b x)))
            (=> (= (float.kind<T> (float.of_real<T> b x)) 0)
              (and (<= (- (float.max<T> b)) (float.value<T> (float.of_real<T> b x))) (<= (float.value<T> (float.of_real<T> b x)) (float.max<T> b))))
            (=> (= (float.kind<T> (float.of_real<T> b x)) 1) (< 0.0 x))
            (=> (= (float.kind<T> (float.of_real<T> b x)) (- 1)) (< x 0.0))
            (not (= (float.kind<T> (float.of_real<T> b x)) 2)))
      :pattern ((float.of_real<T> b x)))))
  (axiom float.of_kind_value (forall ((k Int))
    (! (=> (or (= k (- 1)) (= k 1) (= k 2)) (= (float.kind<T> (float.of_kind<T> k)) k)) :pattern ((float.of_kind<T> k)))))

  ; The conversion of a 64-bit integer. The machine can round twice on the way to the type float, so that only the integers
  ; that have no rounding are exact, and the error of the other ones is the double of the one of a rounding.
  (axiom float.of_int_value (forall ((b Int) (n Int))
    (! (=> (and (<= (- 18446744073709551616) n) (<= n 18446744073709551616))
         (and (= (float.kind<T> (float.of_int<T> b n)) 0)
              (= (float.round<T> b (float.value<T> (float.of_int<T> b n))) (float.value<T> (float.of_int<T> b n)))
              (<= (- (float.value<T> (float.of_int<T> b n)) (to_real n)) (* (ite (= b 32) 0.00000012 0.00000000000000024) (to_real (ite (<= 0 n) n (- n)))))
              (<= (- (to_real n) (float.value<T> (float.of_int<T> b n))) (* (ite (= b 32) 0.00000012 0.00000000000000024) (to_real (ite (<= 0 n) n (- n)))))))
      :pattern ((float.of_int<T> b n)))))
  (axiom float.of_int_exact (forall ((b Int) (n Int))
    (! (=> (<= (ite (<= 0 n) n (- n)) (ite (= b 32) 16777216 9007199254740992)) (= (float.value<T> (float.of_int<T> b n)) (to_real n)))
      :pattern ((float.of_int<T> b n)))))

  (axiom float.to_single_value (forall ((x T))
    (! (and (=> (= (float.kind<T> x) 0) (= (float.to_single<T> x) (float.of_real<T> 32 (float.value<T> x))))
            (=> (not (= (float.kind<T> x) 0)) (= (float.kind<T> (float.to_single<T> x)) (float.kind<T> x))))
      :pattern ((float.to_single<T> x)))))

  ; The conversion to an integer goes toward zero.
  (axiom float.truncate_value (forall ((x T))
    (! (ite (<= 0.0 (float.value<T> x))
         (and (<= (to_real (float.truncate<T> x)) (float.value<T> x)) (< (float.value<T> x) (+ (to_real (float.truncate<T> x)) 1.0)))
         (and (<= (float.value<T> x) (to_real (float.truncate<T> x))) (< (- (to_real (float.truncate<T> x)) 1.0) (float.value<T> x))))
      :pattern ((float.truncate<T> x)))))

  ; The sign is separate from the number: the opposite is exact.
  (axiom float.negate_value (forall ((x T))
    (! (and (= (float.kind<T> (float.negate<T> x)) (ite (= (float.kind<T> x) 2) 2 (- (float.kind<T> x))))
            (=> (= (float.kind<T> x) 0) (= (float.value<T> (float.negate<T> x)) (- (float.value<T> x)))))
      :pattern ((float.negate<T> x)))))
  (axiom float.round_symmetric (forall ((b Int) (x T))
    (! (= (float.round<T> b (- (float.value<T> x))) (- (float.round<T> b (float.value<T> x)))) :pattern ((float.negate<T> x) (float.round<T> b (float.value<T> x))))))

  ; An operator rounds the exact result. An operand that is not a number never gives one, except for a divisor.
  (axiom float.add_value (forall ((b Int) (x T) (y T))
    (! (ite (and (= (float.kind<T> x) 0) (= (float.kind<T> y) 0))
         (= (float.add<T> b x y) (float.of_real<T> b (+ (float.value<T> x) (float.value<T> y))))
         (not (= (float.kind<T> (float.add<T> b x y)) 0)))
      :pattern ((float.add<T> b x y)))))
  (axiom float.subtract_value (forall ((b Int) (x T) (y T))
    (! (ite (and (= (float.kind<T> x) 0) (= (float.kind<T> y) 0))
         (= (float.subtract<T> b x y) (float.of_real<T> b (- (float.value<T> x) (float.value<T> y))))
         (not (= (float.kind<T> (float.subtract<T> b x y)) 0)))
      :pattern ((float.subtract<T> b x y)))))
  (axiom float.multiply_value (forall ((b Int) (x T) (y T))
    (! (ite (and (= (float.kind<T> x) 0) (= (float.kind<T> y) 0))
         (= (float.multiply<T> b x y) (float.of_real<T> b (* (float.value<T> x) (float.value<T> y))))
         (not (= (float.kind<T> (float.multiply<T> b x y)) 0)))
      :pattern ((float.multiply<T> b x y)))))
  (axiom float.divide_value (forall ((b Int) (x T) (y T))
    (! (=> (and (= (float.kind<T> y) 0) (not (= (float.value<T> y) 0.0)))
         (ite (= (float.kind<T> x) 0)
           (= (float.divide<T> b x y) (float.of_real<T> b (/ (float.value<T> x) (float.value<T> y))))
           (not (= (float.kind<T> (float.divide<T> b x y)) 0))))
      :pattern ((float.divide<T> b x y)))))

  ; The comparisons are false for NaN. The kinds order the infinities and the numbers.
  (axiom float.less_definition (forall ((x T) (y T))
    (! (= (float.less<T> x y)
          (ite (and (= (float.kind<T> x) 0) (= (float.kind<T> y) 0)) (< (float.value<T> x) (float.value<T> y))
            (and (not (= (float.kind<T> x) 2)) (not (= (float.kind<T> y) 2)) (< (float.kind<T> x) (float.kind<T> y)))))
      :pattern ((float.less<T> x y)))))
  (axiom float.equal_definition (forall ((x T) (y T))
    (! (= (float.equal<T> x y)
          (ite (and (= (float.kind<T> x) 0) (= (float.kind<T> y) 0)) (= (float.value<T> x) (float.value<T> y))
            (and (not (= (float.kind<T> x) 2)) (= (float.kind<T> x) (float.kind<T> y)))))
      :pattern ((float.equal<T> x y))))))

; The unfolding depth of the pure functions: a definition can be used while there is some fuel left.
(sort Fuel)
(function fuel.zero () Fuel)
(function fuel.succ (Fuel) Fuel)

; ---------------------------------------------------------------------------------------------------------------------
; Heap

(sort Ref)
(function null () Ref)

; A member of an object, or an element of an array. The constructors of a datatype are injective and disjoint.
(datatype Field (field (field.id Int)) (element (element.index Int)))

; The heap maps an object and a field to a value of any sort, in a box.
(sort Val)
(sort Heap)
(function heap.read (Heap Ref Field) Val)
(function heap.write (Heap Ref Field Val) Heap)
(function heap.allocated (Heap Ref) Bool)
(function heap.allocate (Heap Ref) Heap)

; Every reference in the heap is allocated, and every field has a value of its type. The translator assumes it for the
; heaps that a C# program can produce, and uses it to guard the axioms about the types of the fields.
(function heap.good (Heap) Bool)

; The exact type of an object, as the number that the translator gives to it.
(function type.of (Ref) Int)

(function array.length (Ref) Int)

; A write is seen by a read of the same field.
(axiom heap.read_written (forall ((h Heap) (r Ref) (f Field) (v Val))
  (! (= (heap.read (heap.write h r f v) r f) v) :pattern ((heap.write h r f v)))))

; A write changes nothing else.
(axiom heap.read_other (forall ((h Heap) (r Ref) (f Field) (v Val) (s Ref) (g Field))
  (! (=> (or (not (= r s)) (not (= f g))) (= (heap.read (heap.write h r f v) s g) (heap.read h s g)))
    :pattern ((heap.read (heap.write h r f v) s g)))))

; A write allocates nothing. The second trigger follows an object to the next states: what was allocated still is.
(axiom heap.allocated_written (forall ((h Heap) (r Ref) (f Field) (v Val) (s Ref))
  (! (= (heap.allocated (heap.write h r f v) s) (heap.allocated h s))
    :pattern ((heap.allocated (heap.write h r f v) s))
    :pattern ((heap.write h r f v) (heap.allocated h s)))))

; An allocation adds one object.
(axiom heap.allocated_allocate (forall ((h Heap) (r Ref) (s Ref))
  (! (= (heap.allocated (heap.allocate h r) s) (or (= r s) (heap.allocated h s))) 
    :pattern ((heap.allocated (heap.allocate h r) s))
    :pattern ((heap.allocate h r) (heap.allocated h s)))))

; An allocation changes no field: what the new object contains was arbitrary before.
(axiom heap.read_allocate (forall ((h Heap) (r Ref) (s Ref) (f Field))
  (! (= (heap.read (heap.allocate h r) s f) (heap.read h s f)) :pattern ((heap.read (heap.allocate h r) s f)))))

; The length of an array is an int, and it is never negative.
(axiom array.length_range (forall ((a Ref))
  (! (and (<= 0 (array.length a)) (<= (array.length a) 2147483647)) :pattern ((array.length a)))))

(template Box (T)
  (function box<T> (T) Val)
  (function unbox<T> (Val) T)

  ; A value can be taken out of its box.
  (axiom unbox_box (forall ((x T)) (! (= (unbox<T> (box<T> x)) x) :pattern ((box<T> x))))))

; ---------------------------------------------------------------------------------------------------------------------
; Strings. They are values: two strings with the same characters are equal, which is never needed to prove a program, so
; that no axiom says it.

; "String" is a built-in sort of Z3, with its own theory.
(sort Str)
(function string.null () Str)
(function string.length (Str) Int)
(function string.at (Str Int) Int)

; The length of a string is an int, and it is never negative.
(axiom string.length_range (forall ((s Str))
  (! (and (<= 0 (string.length s)) (<= (string.length s) 2147483647)) :pattern ((string.length s)))))

; A character has 16 bits.
(axiom string.at_range (forall ((s Str) (i Int))
  (! (and (<= 0 (string.at s i)) (<= (string.at s i) 65535)) :pattern ((string.at s i)))))

; ---------------------------------------------------------------------------------------------------------------------
; Comprehensions. The expression after "=>" is a function of the index, which the translator names and defines. The sums
; also count: the number of k where P is true is the sum of (ite P 1 0).

(sort Closure)
(function closure.at (Closure Int) Int)
(function sum (Closure Int Int) Int)
(function min (Closure Int Int) Int)
(function max (Closure Int Int) Int)

; The same value as sum, with the right to unfold it.
(function sum.unfold (Fuel Closure Int Int) Int)

(axiom sum.empty (forall ((f Closure) (low Int) (high Int))
  (! (=> (<= high low) (= (sum f low high) 0)) :pattern ((sum f low high)))))

; The sum up to n + 1 is the sum up to n, and the term n.
(axiom sum.next (forall ((f Closure) (low Int) (n Int) (high Int))
  (! (=> (and (<= low n) (= high (+ n 1))) (= (sum f low high) (+ (sum f low n) (closure.at f n))))
    :pattern ((sum f low n) (sum f low high)))))

; Two sums can be added when one starts where the other one stops.
(axiom sum.split (forall ((f Closure) (low Int) (n Int) (high Int))
  (! (=> (and (<= low n) (<= n high)) (= (+ (sum f low n) (sum f n high)) (sum f low high)))
    :pattern ((sum f low n) (sum f n high)))))

(axiom sum.unfold_value (forall ((u Fuel) (f Closure) (low Int) (high Int))
  (! (= (sum.unfold u f low high) (sum f low high)) :pattern ((sum.unfold u f low high)))))
(axiom sum.unfold_last (forall ((u Fuel) (f Closure) (low Int) (high Int))
  (! (=> (< low high) (= (sum f low high) (+ (sum.unfold u f low (- high 1)) (closure.at f (- high 1)))))
    :pattern ((sum.unfold (fuel.succ u) f low high)))))

; Two sums with the same terms are equal.
(axiom sum.same_terms (forall ((f Closure) (g Closure) (low Int) (high Int))
  (! (or (= (sum f low high) (sum g low high))
         (exists ((i Int)) (! (and (<= low i) (< i high) (not (= (closure.at f i) (closure.at g i)))) :pattern ((closure.at f i)))))
    :pattern ((sum f low high) (sum g low high)))))

; A sum of natural numbers is a natural number, and a number of occurrences is at most the length of the range.
(axiom sum.positive (forall ((f Closure) (low Int) (high Int))
  (! (or (<= 0 (sum f low high)) (exists ((i Int)) (! (and (<= low i) (< i high) (< (closure.at f i) 0)) :pattern ((closure.at f i)))))
    :pattern ((sum f low high)))))
(axiom sum.bounded (forall ((f Closure) (low Int) (high Int))
  (! (or (< high low) (<= (sum f low high) (- high low)) (exists ((i Int)) (! (and (<= low i) (< i high) (< 1 (closure.at f i))) :pattern ((closure.at f i)))))
    :pattern ((sum f low high)))))

; The minimum of a range that is not empty is below all the terms, and it is one of them.
(axiom min.below (forall ((f Closure) (low Int) (high Int) (i Int))
  (! (=> (and (<= low i) (< i high)) (<= (min f low high) (closure.at f i))) :pattern ((min f low high) (closure.at f i)))))
(axiom min.reached (forall ((f Closure) (low Int) (high Int))
  (! (=> (< low high) (exists ((i Int)) (! (and (<= low i) (< i high) (= (closure.at f i) (min f low high))) :pattern ((closure.at f i)))))
    :pattern ((min f low high)))))

; The consequence for the last term, which a loop has just read.
(axiom min.last (forall ((f Closure) (low Int) (high Int))
  (! (=> (< low high) (<= (min f low high) (closure.at f (- high 1)))) :pattern ((min f low high)))))

; The maximum is above all the terms, and it is one of them.
(axiom max.above (forall ((f Closure) (low Int) (high Int) (i Int))
  (! (=> (and (<= low i) (< i high)) (<= (closure.at f i) (max f low high))) :pattern ((max f low high) (closure.at f i)))))
(axiom max.reached (forall ((f Closure) (low Int) (high Int))
  (! (=> (< low high) (exists ((i Int)) (! (and (<= low i) (< i high) (= (closure.at f i) (max f low high))) :pattern ((closure.at f i)))))
    :pattern ((max f low high)))))
(axiom max.last (forall ((f Closure) (low Int) (high Int))
  (! (=> (< low high) (<= (closure.at f (- high 1)) (max f low high))) :pattern ((max f low high)))))

; ---------------------------------------------------------------------------------------------------------------------
; Finite sets

(template Set (T)
  (sort Set<T>)
  (function set.contains<T> (Set<T> T) Bool)
  (function set.empty<T> () Set<T>)
  (function set.add<T> (Set<T> T) Set<T>)
  (function set.union<T> (Set<T> Set<T>) Set<T>)
  (function set.intersection<T> (Set<T> Set<T>) Set<T>)
  (function set.difference<T> (Set<T> Set<T>) Set<T>)
  (function set.subset<T> (Set<T> Set<T>) Bool)
  (function set.equal<T> (Set<T> Set<T>) Bool)
  (function set.count<T> (Set<T>) Int)

  ; Definitions of the operations by their elements.
  (axiom set.contains_empty (forall ((x T)) (! (not (set.contains<T> set.empty<T> x)) :pattern ((set.contains<T> set.empty<T> x)))))
  (axiom set.contains_add (forall ((s Set<T>) (x T) (y T))
    (! (= (set.contains<T> (set.add<T> s x) y) (or (= x y) (set.contains<T> s y)))
      :pattern ((set.contains<T> (set.add<T> s x) y))
      :pattern ((set.add<T> s x) (set.contains<T> s y)))))
  (axiom set.contains_added (forall ((s Set<T>) (x T)) (! (set.contains<T> (set.add<T> s x) x) :pattern ((set.add<T> s x)))))
  (axiom set.contains_union (forall ((s Set<T>) (t Set<T>) (x T))
    (! (= (set.contains<T> (set.union<T> s t) x) (or (set.contains<T> s x) (set.contains<T> t x)))
      :pattern ((set.contains<T> (set.union<T> s t) x))
      :pattern ((set.union<T> s t) (set.contains<T> s x))
      :pattern ((set.union<T> s t) (set.contains<T> t x)))))
  (axiom set.contains_intersection (forall ((s Set<T>) (t Set<T>) (x T))
    (! (= (set.contains<T> (set.intersection<T> s t) x) (and (set.contains<T> s x) (set.contains<T> t x)))
      :pattern ((set.contains<T> (set.intersection<T> s t) x))
      :pattern ((set.intersection<T> s t) (set.contains<T> s x))
      :pattern ((set.intersection<T> s t) (set.contains<T> t x)))))
  (axiom set.contains_difference (forall ((s Set<T>) (t Set<T>) (x T))
    (! (= (set.contains<T> (set.difference<T> s t) x) (and (set.contains<T> s x) (not (set.contains<T> t x))))
      :pattern ((set.contains<T> (set.difference<T> s t) x))
      :pattern ((set.difference<T> s t) (set.contains<T> s x)))))
  (axiom set.subset_definition (forall ((s Set<T>) (t Set<T>))
    (! (= (set.subset<T> s t) (forall ((x T)) (! (=> (set.contains<T> s x) (set.contains<T> t x)) :pattern ((set.contains<T> s x)) :pattern ((set.contains<T> t x)))))
      :pattern ((set.subset<T> s t)))))

  ; Two sets with the same elements are equal. An equality of the source is translated to set.equal, which gives the
  ; solver the occasion to compare the elements.
  (axiom set.equal_definition (forall ((s Set<T>) (t Set<T>))
    (! (= (set.equal<T> s t) (forall ((x T)) (! (= (set.contains<T> s x) (set.contains<T> t x)) :pattern ((set.contains<T> s x)) :pattern ((set.contains<T> t x)))))
      :pattern ((set.equal<T> s t)))))
  (axiom set.equal_extensional (forall ((s Set<T>) (t Set<T>)) (! (=> (set.equal<T> s t) (= s t)) :pattern ((set.equal<T> s t)))))

  ; The number of elements of finite sets.
  (axiom set.count_positive (forall ((s Set<T>)) (! (<= 0 (set.count<T> s)) :pattern ((set.count<T> s)))))
  (axiom set.count_empty (forall ((s Set<T>))
    (! (= (= (set.count<T> s) 0) (= s set.empty<T>)) :pattern ((set.count<T> s)))))
  (axiom set.count_not_empty (forall ((s Set<T>))
    (! (=> (not (= (set.count<T> s) 0)) (exists ((x T)) (! (set.contains<T> s x) :pattern ((set.contains<T> s x))))) :pattern ((set.count<T> s)))))
  (axiom set.count_add (forall ((s Set<T>) (x T))
    (! (= (set.count<T> (set.add<T> s x)) (+ (set.count<T> s) (ite (set.contains<T> s x) 0 1))) :pattern ((set.count<T> (set.add<T> s x))))))
  (axiom set.count_union (forall ((s Set<T>) (t Set<T>))
    (! (= (+ (set.count<T> (set.union<T> s t)) (set.count<T> (set.intersection<T> s t))) (+ (set.count<T> s) (set.count<T> t)))
      :pattern ((set.count<T> (set.union<T> s t)))
      :pattern ((set.count<T> (set.intersection<T> s t))))))
  (axiom set.count_difference (forall ((s Set<T>) (t Set<T>))
    (! (= (+ (set.count<T> (set.difference<T> s t)) (set.count<T> (set.intersection<T> s t))) (set.count<T> s))
      :pattern ((set.count<T> (set.difference<T> s t)))))))

; ---------------------------------------------------------------------------------------------------------------------
; Finite multisets. They are defined by the number of occurrences of each value.

(template Multiset (T)
  (sort Multiset<T>)
  (function multiset.at<T> (Multiset<T> T) Int)
  (function multiset.empty<T> () Multiset<T>)
  (function multiset.add<T> (Multiset<T> T) Multiset<T>)
  (function multiset.union<T> (Multiset<T> Multiset<T>) Multiset<T>)
  (function multiset.intersection<T> (Multiset<T> Multiset<T>) Multiset<T>)
  (function multiset.difference<T> (Multiset<T> Multiset<T>) Multiset<T>)
  (function multiset.subset<T> (Multiset<T> Multiset<T>) Bool)
  (function multiset.equal<T> (Multiset<T> Multiset<T>) Bool)
  (function multiset.count<T> (Multiset<T>) Int)

  (axiom multiset.at_positive (forall ((m Multiset<T>) (x T)) (! (<= 0 (multiset.at<T> m x)) :pattern ((multiset.at<T> m x)))))

  ; Definitions of the operations by the occurrences.
  (axiom multiset.at_empty (forall ((x T)) (! (= (multiset.at<T> multiset.empty<T> x) 0) :pattern ((multiset.at<T> multiset.empty<T> x)))))
  (axiom multiset.at_add (forall ((m Multiset<T>) (x T) (y T))
    (! (= (multiset.at<T> (multiset.add<T> m x) y) (+ (multiset.at<T> m y) (ite (= x y) 1 0)))
      :pattern ((multiset.at<T> (multiset.add<T> m x) y))
      :pattern ((multiset.add<T> m x) (multiset.at<T> m y)))))
  (axiom multiset.at_union (forall ((m Multiset<T>) (n Multiset<T>) (x T))
    (! (= (multiset.at<T> (multiset.union<T> m n) x) (+ (multiset.at<T> m x) (multiset.at<T> n x)))
      :pattern ((multiset.at<T> (multiset.union<T> m n) x))
      :pattern ((multiset.union<T> m n) (multiset.at<T> m x))
      :pattern ((multiset.union<T> m n) (multiset.at<T> n x)))))
  (axiom multiset.at_intersection (forall ((m Multiset<T>) (n Multiset<T>) (x T))
    (! (= (multiset.at<T> (multiset.intersection<T> m n) x) (ite (<= (multiset.at<T> m x) (multiset.at<T> n x)) (multiset.at<T> m x) (multiset.at<T> n x)))
      :pattern ((multiset.at<T> (multiset.intersection<T> m n) x)))))
  (axiom multiset.at_difference (forall ((m Multiset<T>) (n Multiset<T>) (x T))
    (! (= (multiset.at<T> (multiset.difference<T> m n) x) (ite (<= (multiset.at<T> n x) (multiset.at<T> m x)) (- (multiset.at<T> m x) (multiset.at<T> n x)) 0))
      :pattern ((multiset.at<T> (multiset.difference<T> m n) x))
      :pattern ((multiset.difference<T> m n) (multiset.at<T> m x)))))
  (axiom multiset.subset_definition (forall ((m Multiset<T>) (n Multiset<T>))
    (! (= (multiset.subset<T> m n) (forall ((x T)) (! (<= (multiset.at<T> m x) (multiset.at<T> n x)) :pattern ((multiset.at<T> m x)) :pattern ((multiset.at<T> n x)))))
      :pattern ((multiset.subset<T> m n)))))

  ; Two multisets with the same occurrences are equal (see set.equal_extensional).
  (axiom multiset.equal_definition (forall ((m Multiset<T>) (n Multiset<T>))
    (! (= (multiset.equal<T> m n) (forall ((x T)) (! (= (multiset.at<T> m x) (multiset.at<T> n x)) :pattern ((multiset.at<T> m x)) :pattern ((multiset.at<T> n x)))))
      :pattern ((multiset.equal<T> m n)))))
  (axiom multiset.equal_extensional (forall ((m Multiset<T>) (n Multiset<T>)) (! (=> (multiset.equal<T> m n) (= m n)) :pattern ((multiset.equal<T> m n)))))

  ; The total number of occurrences.
  (axiom multiset.count_positive (forall ((m Multiset<T>)) (! (<= 0 (multiset.count<T> m)) :pattern ((multiset.count<T> m)))))
  (axiom multiset.count_empty (forall ((m Multiset<T>))
    (! (= (= (multiset.count<T> m) 0) (= m multiset.empty<T>)) :pattern ((multiset.count<T> m)))))
  (axiom multiset.count_add (forall ((m Multiset<T>) (x T))
    (! (= (multiset.count<T> (multiset.add<T> m x)) (+ (multiset.count<T> m) 1)) :pattern ((multiset.count<T> (multiset.add<T> m x))))))
  (axiom multiset.count_union (forall ((m Multiset<T>) (n Multiset<T>))
    (! (= (multiset.count<T> (multiset.union<T> m n)) (+ (multiset.count<T> m) (multiset.count<T> n))) :pattern ((multiset.count<T> (multiset.union<T> m n))))))
  (axiom multiset.count_difference (forall ((m Multiset<T>) (n Multiset<T>))
    (! (= (+ (multiset.count<T> (multiset.difference<T> m n)) (multiset.count<T> (multiset.intersection<T> m n))) (multiset.count<T> m))
      :pattern ((multiset.count<T> (multiset.difference<T> m n)))))))

; ---------------------------------------------------------------------------------------------------------------------
; Sequences

(template Seq (T)
  (sort Seq<T>)
  (function seq.length<T> (Seq<T>) Int)
  (function seq.at<T> (Seq<T> Int) T)
  (function seq.empty<T> () Seq<T>)
  (function seq.unit<T> (T) Seq<T>)
  (function seq.concat<T> (Seq<T> Seq<T>) Seq<T>)
  (function seq.update<T> (Seq<T> Int T) Seq<T>)
  (function seq.take<T> (Seq<T> Int) Seq<T>)
  (function seq.drop<T> (Seq<T> Int) Seq<T>)
  (function seq.contains<T> (Seq<T> T) Bool)
  (function seq.equal<T> (Seq<T> Seq<T>) Bool)

  ; Lengths of the operations.
  (axiom seq.length_positive (forall ((s Seq<T>)) (! (<= 0 (seq.length<T> s)) :pattern ((seq.length<T> s)))))
  (axiom seq.length_empty (= (seq.length<T> seq.empty<T>) 0))
  (axiom seq.length_unit (forall ((x T)) (! (= (seq.length<T> (seq.unit<T> x)) 1) :pattern ((seq.unit<T> x)))))
  (axiom seq.length_concat (forall ((s Seq<T>) (t Seq<T>))
    (! (= (seq.length<T> (seq.concat<T> s t)) (+ (seq.length<T> s) (seq.length<T> t))) :pattern ((seq.concat<T> s t)))))
  (axiom seq.length_update (forall ((s Seq<T>) (i Int) (x T))
    (! (= (seq.length<T> (seq.update<T> s i x)) (seq.length<T> s)) :pattern ((seq.update<T> s i x)))))
  (axiom seq.length_take (forall ((s Seq<T>) (n Int))
    (! (=> (and (<= 0 n) (<= n (seq.length<T> s))) (= (seq.length<T> (seq.take<T> s n)) n)) :pattern ((seq.take<T> s n)))))
  (axiom seq.length_drop (forall ((s Seq<T>) (n Int))
    (! (=> (and (<= 0 n) (<= n (seq.length<T> s))) (= (seq.length<T> (seq.drop<T> s n)) (- (seq.length<T> s) n))) :pattern ((seq.drop<T> s n)))))

  ; Elements of the operations. The second triggers start from an operand, so that a fact about s is known of s + t.
  (axiom seq.at_unit (forall ((x T)) (! (= (seq.at<T> (seq.unit<T> x) 0) x) :pattern ((seq.unit<T> x)))))
  (axiom seq.at_concat (forall ((s Seq<T>) (t Seq<T>) (i Int))
    (! (=> (and (<= 0 i) (< i (+ (seq.length<T> s) (seq.length<T> t))))
           (= (seq.at<T> (seq.concat<T> s t) i) (ite (< i (seq.length<T> s)) (seq.at<T> s i) (seq.at<T> t (- i (seq.length<T> s))))))
      :pattern ((seq.at<T> (seq.concat<T> s t) i))
      :pattern ((seq.concat<T> s t) (seq.at<T> s i)))))
  (axiom seq.at_concat_right (forall ((s Seq<T>) (t Seq<T>) (i Int))
    (! (=> (and (<= 0 i) (< i (seq.length<T> t))) (= (seq.at<T> (seq.concat<T> s t) (+ (seq.length<T> s) i)) (seq.at<T> t i)))
      :pattern ((seq.concat<T> s t) (seq.at<T> t i)))))
  (axiom seq.at_update (forall ((s Seq<T>) (i Int) (x T) (j Int))
    (! (=> (and (<= 0 j) (< j (seq.length<T> s))) (= (seq.at<T> (seq.update<T> s i x) j) (ite (= i j) x (seq.at<T> s j))))
      :pattern ((seq.at<T> (seq.update<T> s i x) j))
      :pattern ((seq.update<T> s i x) (seq.at<T> s j)))))
  (axiom seq.at_take (forall ((s Seq<T>) (n Int) (i Int))
    (! (=> (and (<= 0 i) (< i n) (<= n (seq.length<T> s))) (= (seq.at<T> (seq.take<T> s n) i) (seq.at<T> s i)))
      :pattern ((seq.at<T> (seq.take<T> s n) i))
      :pattern ((seq.take<T> s n) (seq.at<T> s i)))))
  (axiom seq.at_drop (forall ((s Seq<T>) (n Int) (i Int))
    (! (=> (and (<= 0 n) (<= 0 i) (< i (- (seq.length<T> s) n))) (= (seq.at<T> (seq.drop<T> s n) i) (seq.at<T> s (+ i n))))
      :pattern ((seq.at<T> (seq.drop<T> s n) i)))))
  (axiom seq.at_drop_left (forall ((s Seq<T>) (n Int) (i Int))
    (! (=> (and (<= 0 n) (<= n i) (< i (seq.length<T> s))) (= (seq.at<T> (seq.drop<T> s n) (- i n)) (seq.at<T> s i)))
      :pattern ((seq.drop<T> s n) (seq.at<T> s i)))))

  ; x is in s when it is one of its elements.
  (axiom seq.contains_definition (forall ((s Seq<T>) (x T))
    (! (= (seq.contains<T> s x) (exists ((i Int)) (! (and (<= 0 i) (< i (seq.length<T> s)) (= (seq.at<T> s i) x)) :pattern ((seq.at<T> s i)))))
      :pattern ((seq.contains<T> s x)))))

  ; Two sequences with the same elements at the same places are equal (see set.equal_extensional).
  (axiom seq.equal_definition (forall ((s Seq<T>) (t Seq<T>))
    (! (= (seq.equal<T> s t)
          (and (= (seq.length<T> s) (seq.length<T> t))
               (forall ((i Int)) (! (=> (and (<= 0 i) (< i (seq.length<T> s))) (= (seq.at<T> s i) (seq.at<T> t i))) :pattern ((seq.at<T> s i)) :pattern ((seq.at<T> t i))))))
      :pattern ((seq.equal<T> s t)))))
  (axiom seq.equal_extensional (forall ((s Seq<T>) (t Seq<T>)) (! (=> (seq.equal<T> s t) (= s t)) :pattern ((seq.equal<T> s t)))))

  ; Equalities that follow from the extensionality, for the terms that are not under an equality of the source.
  (axiom seq.empty_length (forall ((s Seq<T>)) (! (=> (= (seq.length<T> s) 0) (= s seq.empty<T>)) :pattern ((seq.length<T> s)))))
  (axiom seq.take_all (forall ((s Seq<T>) (n Int)) (! (=> (= n (seq.length<T> s)) (= (seq.take<T> s n) s)) :pattern ((seq.take<T> s n)))))
  (axiom seq.drop_none (forall ((s Seq<T>) (n Int)) (! (=> (= n 0) (= (seq.drop<T> s n) s)) :pattern ((seq.drop<T> s n)))))
  (axiom seq.take_update (forall ((s Seq<T>) (i Int) (x T) (n Int))
    (! (=> (and (<= 0 n) (<= n i) (< i (seq.length<T> s))) (= (seq.take<T> (seq.update<T> s i x) n) (seq.take<T> s n)))
      :pattern ((seq.take<T> (seq.update<T> s i x) n)))))

  ; An update of a part is a part of the update: a write in a span changes one occurrence of its multiset (see multiset.of_update).
  (axiom seq.take_update_inside (forall ((s Seq<T>) (i Int) (x T) (n Int))
    (! (=> (and (<= 0 i) (< i n) (<= n (seq.length<T> s))) (= (seq.take<T> (seq.update<T> s i x) n) (seq.update<T> (seq.take<T> s n) i x)))
      :pattern ((seq.take<T> (seq.update<T> s i x) n)))))
  (axiom seq.drop_update_inside (forall ((s Seq<T>) (i Int) (x T) (n Int))
    (! (=> (and (<= 0 n) (<= n i) (< i (seq.length<T> s))) (= (seq.drop<T> (seq.update<T> s i x) n) (seq.update<T> (seq.drop<T> s n) (- i n) x)))
      :pattern ((seq.drop<T> (seq.update<T> s i x) n))))))

(template SeqMultiset (T)
  (function multiset.of<T> (Seq<T>) Multiset<T>)

  ; The multiset of the elements of a sequence, by the way the sequence is built.
  (axiom multiset.of_unit (forall ((x T)) (! (= (multiset.of<T> (seq.unit<T> x)) (multiset.add<T> multiset.empty<T> x)) :pattern ((multiset.of<T> (seq.unit<T> x))))))
  (axiom multiset.of_concat (forall ((s Seq<T>) (t Seq<T>))
    (! (= (multiset.of<T> (seq.concat<T> s t)) (multiset.union<T> (multiset.of<T> s) (multiset.of<T> t))) :pattern ((multiset.of<T> (seq.concat<T> s t))))))

  ; A sequence is the concatenation of its two parts.
  (axiom multiset.of_split (forall ((s Seq<T>) (n Int))
    (! (=> (and (<= 0 n) (<= n (seq.length<T> s))) (= (multiset.of<T> s) (multiset.union<T> (multiset.of<T> (seq.take<T> s n)) (multiset.of<T> (seq.drop<T> s n)))))
      :pattern ((multiset.of<T> (seq.take<T> s n)) (multiset.of<T> (seq.drop<T> s n))))))

  ; An update removes an occurrence of the old element, and adds one of the new element.
  (axiom multiset.of_update (forall ((s Seq<T>) (i Int) (x T))
    (! (=> (and (<= 0 i) (< i (seq.length<T> s)))
           (= (multiset.add<T> (multiset.of<T> (seq.update<T> s i x)) (seq.at<T> s i)) (multiset.add<T> (multiset.of<T> s) x)))
      :pattern ((multiset.of<T> (seq.update<T> s i x))))))

  ; A value occurs in the multiset when it is in the sequence.
  (axiom multiset.of_contains (forall ((s Seq<T>) (x T))
    (! (= (< 0 (multiset.at<T> (multiset.of<T> s) x)) (seq.contains<T> s x)) :pattern ((multiset.at<T> (multiset.of<T> s) x)))))
  (axiom multiset.of_count (forall ((s Seq<T>))
    (! (= (multiset.count<T> (multiset.of<T> s)) (seq.length<T> s)) :pattern ((multiset.of<T> s))))))

(template ArraySeq (T)
  (function array.elements<T> (Heap Ref) Seq<T>)

  ; The sequence of the elements of an array in a heap.
  (axiom array.elements_length (forall ((h Heap) (a Ref))
    (! (= (seq.length<T> (array.elements<T> h a)) (array.length a)) :pattern ((array.elements<T> h a)))))
  (axiom array.elements_at (forall ((h Heap) (a Ref) (i Int))
    (! (=> (and (<= 0 i) (< i (array.length a))) (= (seq.at<T> (array.elements<T> h a) i) (unbox<T> (heap.read h a (element i)))))
      :pattern ((seq.at<T> (array.elements<T> h a) i))
      :pattern ((array.elements<T> h a) (heap.read h a (element i))))))

  ; A write in the array updates its sequence. A write elsewhere does not change it, by array.elements_frame.
  (axiom array.elements_written (forall ((h Heap) (a Ref) (i Int) (x T))
    (! (=> (and (<= 0 i) (< i (array.length a)))
           (= (array.elements<T> (heap.write h a (element i) (box<T> x)) a) (seq.update<T> (array.elements<T> h a) i x)))
      :pattern ((array.elements<T> (heap.write h a (element i) (box<T> x)) a)))))

  ; The sequence only depends on the elements of the array.
  (axiom array.elements_frame (forall ((h Heap) (k Heap) (a Ref))
    (! (or (= (array.elements<T> h a) (array.elements<T> k a))
           (exists ((i Int)) (! (and (<= 0 i) (< i (array.length a)) (not (= (heap.read h a (element i)) (heap.read k a (element i))))) :pattern ((heap.read h a (element i))))))
      :pattern ((array.elements<T> h a) (array.elements<T> k a))))))

; ---------------------------------------------------------------------------------------------------------------------
; Finite maps

(template Map (K V)
  (sort Map<K,V>)
  (function map.keys<K,V> (Map<K,V>) Set<K>)
  (function map.at<K,V> (Map<K,V> K) V)
  (function map.empty<K,V> () Map<K,V>)
  (function map.update<K,V> (Map<K,V> K V) Map<K,V>)
  (function map.equal<K,V> (Map<K,V> Map<K,V>) Bool)

  (axiom map.keys_empty (= (map.keys<K,V> map.empty<K,V>) set.empty<K>))
  (axiom map.keys_update (forall ((m Map<K,V>) (k K) (v V))
    (! (= (map.keys<K,V> (map.update<K,V> m k v)) (set.add<K> (map.keys<K,V> m) k)) :pattern ((map.update<K,V> m k v)))))
  (axiom map.at_update (forall ((m Map<K,V>) (k K) (v V) (l K))
    (! (= (map.at<K,V> (map.update<K,V> m k v) l) (ite (= k l) v (map.at<K,V> m l)))
      :pattern ((map.at<K,V> (map.update<K,V> m k v) l))
      :pattern ((map.update<K,V> m k v) (map.at<K,V> m l)))))

  ; Two maps with the same keys and the same values for these keys are equal (see set.equal_extensional).
  (axiom map.equal_definition (forall ((m Map<K,V>) (n Map<K,V>))
    (! (= (map.equal<K,V> m n)
          (and (set.equal<K> (map.keys<K,V> m) (map.keys<K,V> n))
               (forall ((k K)) (! (=> (set.contains<K> (map.keys<K,V> m) k) (= (map.at<K,V> m k) (map.at<K,V> n k))) :pattern ((map.at<K,V> m k)) :pattern ((map.at<K,V> n k))))))
      :pattern ((map.equal<K,V> m n)))))
  (axiom map.equal_extensional (forall ((m Map<K,V>) (n Map<K,V>)) (! (=> (map.equal<K,V> m n) (= m n)) :pattern ((map.equal<K,V> m n))))))
