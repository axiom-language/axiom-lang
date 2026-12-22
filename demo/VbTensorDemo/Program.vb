Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Globalization
Imports Axiom.Demo.Tensor

Module Program
    Private _checks As Integer
    Private _failures As Integer

    Sub Main(args As String())
        Console.WriteLine("AXIOM Tensor BCL demo (TensorFlow-like FP64/FP32 tensors via TensorDemo API)")

        ' 1. AXIOM-side self check over the Tensor BCL.
        Check("BCL tensor selfcheck", TensorDemoInterop.tensor_demo_selfcheck())

        ' 2. Creation: eye / arange.
        Dim eye(8) As Double
        Check("eye(3) count", TensorDemoInterop.tensor_demo_eye(3L, eye) = 9L)
        CheckArray("eye(3)", eye, 0, {1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0}, 0.0)

        Dim ar(9) As Double
        Check("arange(1,5,1) count", TensorDemoInterop.tensor_demo_arange(1.0, 5.0, 1.0, ar, 10L) = 4L)
        CheckArray("arange(1,5,1)", ar, 0, {1.0, 2.0, 3.0, 4.0}, 0.0)
        Check("arange(0,1,0.25) count", TensorDemoInterop.tensor_demo_arange(0.0, 1.0, 0.25, ar, 10L) = 4L)
        CheckArray("arange(0,1,0.25)", ar, 0, {0.0, 0.25, 0.5, 0.75}, 0.0)
        Check("arange(5,0,-2) count", TensorDemoInterop.tensor_demo_arange(5.0, 0.0, -2.0, ar, 10L) = 3L)
        CheckArray("arange(5,0,-2)", ar, 0, {5.0, 3.0, 1.0}, 0.0)
        Check("arange empty", TensorDemoInterop.tensor_demo_arange(5.0, 5.0, 1.0, ar, 10L) = 0L)

        ' 3. Elementwise binary ops with TensorFlow-style broadcasting.
        Dim a As Double() = {1.0, 2.0, 3.0, 4.0}
        Dim b As Double() = {5.0, 6.0, 7.0, 8.0}
        Dim buf(63) As Double
        Dim n As Long

        n = TensorDemoInterop.tensor_demo_binary(a, 2L, 2L, New Double() {10.0}, 1L, 1L, 0L, buf, 64L)
        Check("add scalar count", n = 4L)
        CheckArray("add scalar broadcast", buf, 0, {11.0, 12.0, 13.0, 14.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_binary(a, 2L, 2L, New Double() {10.0, 20.0}, 1L, 2L, 0L, buf, 64L)
        Check("add row broadcast count", n = 4L)
        CheckArray("add row broadcast", buf, 0, {11.0, 22.0, 13.0, 24.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_binary(New Double() {10.0, 20.0}, 2L, 1L, New Double() {1.0, 2.0, 3.0}, 1L, 3L, 0L, buf, 64L)
        Check("add col+row broadcast count", n = 6L)
        CheckArray("add col+row broadcast", buf, 0, {11.0, 12.0, 13.0, 21.0, 22.0, 23.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_binary(a, 2L, 2L, b, 2L, 2L, 1L, buf, 64L)
        Check("sub count", n = 4L)
        CheckArray("sub", buf, 0, {-4.0, -4.0, -4.0, -4.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_binary(a, 2L, 2L, b, 2L, 2L, 2L, buf, 64L)
        Check("mul count", n = 4L)
        CheckArray("mul", buf, 0, {5.0, 12.0, 21.0, 32.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_binary(a, 2L, 2L, b, 2L, 2L, 3L, buf, 64L)
        Check("div count", n = 4L)
        CheckArray("div", buf, 0, {0.2, 2.0 / 6.0, 3.0 / 7.0, 0.5}, 1.0E-15)

        n = TensorDemoInterop.tensor_demo_binary(a, 2L, 2L, b, 2L, 2L, 4L, buf, 64L)
        CheckListRel("maximum", buf, {5.0, 6.0, 7.0, 8.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_binary(a, 2L, 2L, b, 2L, 2L, 5L, buf, 64L)
        CheckListRel("minimum", buf, {1.0, 2.0, 3.0, 4.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_binary(New Double() {2.0, 3.0, 4.0}, 1L, 3L,
                                                New Double() {3.0, 2.0, 0.5}, 1L, 3L, 6L, buf, 64L)
        Check("pow count", n = 3L)
        CheckArray("pow", buf, 0, {8.0, 9.0, 2.0}, 1.0E-12)

        ' 4. Unary ops / activations.
        Dim u As Double() = {-2.0, -0.5, 0.0, 0.5, 2.0}
        Dim ubuf(15) As Double
        n = TensorDemoInterop.tensor_demo_unary(u, 5L, 0L, ubuf, 16L)
        Check("relu count", n = 5L)
        CheckArray("relu", ubuf, 0, {0.0, 0.0, 0.0, 0.5, 2.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_unary(u, 5L, 1L, ubuf, 16L)
        Check("sigmoid count", n = 5L)
        CheckArray("sigmoid", ubuf, 0, {0.11920292202211755, 0.3775406687981454, 0.5, 0.6224593312018546, 0.8807970779778823}, 1.0E-14)

        n = TensorDemoInterop.tensor_demo_unary(u, 5L, 2L, ubuf, 16L)
        Check("tanh count", n = 5L)
        CheckArray("tanh", ubuf, 0, {-0.9640275800758169, -0.46211715726000974, 0.0, 0.46211715726000974, 0.9640275800758169}, 1.0E-14)

        n = TensorDemoInterop.tensor_demo_unary(u, 5L, 3L, ubuf, 16L)
        CheckListRel("neg", ubuf, {2.0, 0.5, 0.0, -0.5, -2.0}, 0.0)
        n = TensorDemoInterop.tensor_demo_unary(u, 5L, 4L, ubuf, 16L)
        CheckListRel("square", ubuf, {4.0, 0.25, 0.0, 0.25, 4.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_unary(New Double() {1.0, 4.0, 9.0}, 3L, 5L, ubuf, 16L)
        CheckListRel("sqrt", ubuf, {1.0, 2.0, 3.0}, 1.0E-15)

        n = TensorDemoInterop.tensor_demo_unary(New Double() {0.0, 1.0}, 2L, 6L, ubuf, 16L)
        CheckListRel("exp", ubuf, {1.0, 2.718281828459045}, 1.0E-15)

        n = TensorDemoInterop.tensor_demo_unary(New Double() {1.0, 2.718281828459045}, 2L, 7L, ubuf, 16L)
        CheckListRel("log", ubuf, {0.0, 1.0}, 1.0E-15)

        n = TensorDemoInterop.tensor_demo_unary(New Double() {-3.0, 2.0}, 2L, 8L, ubuf, 16L)
        CheckListRel("abs", ubuf, {3.0, 2.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_unary(New Double() {0.0, Math.PI / 2.0}, 2L, 9L, ubuf, 16L)
        CheckListRel("sin", ubuf, {0.0, 1.0}, 1.0E-15)
        n = TensorDemoInterop.tensor_demo_unary(New Double() {0.0, Math.PI}, 2L, 10L, ubuf, 16L)
        CheckListRel("cos", ubuf, {1.0, -1.0}, 1.0E-15)
        n = TensorDemoInterop.tensor_demo_unary(New Double() {4.0, 2.0}, 2L, 11L, ubuf, 16L)
        CheckListRel("reciprocal", ubuf, {0.25, 0.5}, 1.0E-15)

        ' 5. Linear algebra: matmul, transpose, reshape.
        Dim ma As Double() = {1.0, 2.0, 3.0, 4.0, 5.0, 6.0}
        Dim mb As Double() = {7.0, 8.0, 9.0, 10.0, 11.0, 12.0}
        Dim mbuf(63) As Double
        n = TensorDemoInterop.tensor_demo_matmul(ma, 2L, 3L, mb, 2L, mbuf, 64L)
        Check("matmul count", n = 4L)
        CheckArray("matmul 2x3 * 3x2", mbuf, 0, {58.0, 64.0, 139.0, 154.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_transpose(ma, 2L, 3L, mbuf, 64L)
        Check("transpose count", n = 6L)
        CheckArray("transpose 2x3", mbuf, 0, {1.0, 4.0, 2.0, 5.0, 3.0, 6.0}, 0.0)
        n = TensorDemoInterop.tensor_demo_transpose(New Double() {1.0, 4.0, 2.0, 5.0, 3.0, 6.0}, 3L, 2L, mbuf, 64L)
        Check("transpose back count", n = 6L)
        CheckArray("transpose 3x2", mbuf, 0, {1.0, 2.0, 3.0, 4.0, 5.0, 6.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_reshape(ma, 6L, 3L, 2L, mbuf, 64L)
        Check("reshape to 3x2 count", n = 6L)
        CheckArray("reshape to 3x2", mbuf, 0, {1.0, 2.0, 3.0, 4.0, 5.0, 6.0}, 0.0)
        n = TensorDemoInterop.tensor_demo_reshape(ma, 6L, 1L, 6L, mbuf, 64L)
        Check("reshape to 1x6 count", n = 6L)
        CheckArray("reshape to 1x6", mbuf, 0, {1.0, 2.0, 3.0, 4.0, 5.0, 6.0}, 0.0)

        ' 6. Reductions (all-element scalars + axis reductions).
        Dim red(31) As Double
        n = TensorDemoInterop.tensor_demo_reductions(ma, 2L, 3L, red, 32L)
        Check("reductions count", n = 15L)
        CheckClose("reduce_sum", red(0), 21.0, 1.0E-15)
        CheckClose("reduce_mean", red(1), 3.5, 1.0E-15)
        CheckClose("reduce_max", red(2), 6.0, 1.0E-15)
        CheckClose("reduce_min", red(3), 1.0, 1.0E-15)
        CheckClose("reduce_prod", red(4), 720.0, 1.0E-15)
        CheckArray("sum_axis 0", red, 5, {5.0, 7.0, 9.0}, 0.0)
        CheckArray("mean_axis 1", red, 8, {2.0, 5.0}, 0.0)
        CheckArray("max_axis -1", red, 10, {3.0, 6.0}, 0.0)
        CheckArray("min_axis 0", red, 12, {1.0, 2.0, 3.0}, 0.0)

        Dim m2 As Double() = {-1.0, 0.0, 2.0, 3.0, -2.0, 4.0}
        n = TensorDemoInterop.tensor_demo_reductions(m2, 2L, 3L, red, 32L)
        Check("reductions count 2", n = 15L)
        CheckClose("reduce_sum 2", red(0), 6.0, 1.0E-15)
        CheckClose("reduce_mean 2", red(1), 1.0, 1.0E-15)
        CheckClose("reduce_max 2", red(2), 4.0, 1.0E-15)
        CheckClose("reduce_min 2", red(3), -2.0, 1.0E-15)
        CheckClose("reduce_prod 2", red(4), 0.0, 1.0E-15)
        CheckArray("sum_axis 0 2", red, 5, {2.0, -2.0, 6.0}, 0.0)
        CheckArray("mean_axis 1 2", red, 8, {1.0 / 3.0, 5.0 / 3.0}, 1.0E-15)
        CheckArray("max_axis -1 2", red, 10, {2.0, 4.0}, 0.0)
        CheckArray("min_axis 0 2", red, 12, {-1.0, -2.0, 2.0}, 0.0)

        ' 7. Indexing: slice, row, at, concat.
        n = TensorDemoInterop.tensor_demo_slice(ma, 2L, 3L, 0L, 2L, 1L, 2L, mbuf, 64L)
        Check("slice (0,1)+(2,2) count", n = 4L)
        CheckArray("slice (0,1)+(2,2)", mbuf, 0, {2.0, 3.0, 5.0, 6.0}, 0.0)
        n = TensorDemoInterop.tensor_demo_slice(ma, 2L, 3L, 1L, 1L, 0L, 3L, mbuf, 64L)
        Check("slice row 1 count", n = 3L)
        CheckArray("slice row 1", mbuf, 0, {4.0, 5.0, 6.0}, 0.0)
        n = TensorDemoInterop.tensor_demo_slice(ma, 2L, 3L, 0L, 2L, 0L, 1L, mbuf, 64L)
        Check("slice col 0 count", n = 2L)
        CheckArray("slice col 0", mbuf, 0, {1.0, 4.0}, 0.0)

        n = TensorDemoInterop.tensor_demo_row(ma, 2L, 3L, 0L, mbuf, 64L)
        Check("row 0 count", n = 3L)
        CheckArray("row 0", mbuf, 0, {1.0, 2.0, 3.0}, 0.0)
        n = TensorDemoInterop.tensor_demo_row(ma, 2L, 3L, 1L, mbuf, 64L)
        Check("row 1 count", n = 3L)
        CheckArray("row 1", mbuf, 0, {4.0, 5.0, 6.0}, 0.0)

        Check("at(0,0)", TensorDemoInterop.tensor_demo_at(ma, 2L, 3L, 0L, 0L) = 1.0)
        Check("at(1,2)", TensorDemoInterop.tensor_demo_at(ma, 2L, 3L, 1L, 2L) = 6.0)

        n = TensorDemoInterop.tensor_demo_concat(ma, 2L, 3L, 9.0, 0L, mbuf, 64L)
        Check("concat axis0 count", n = 9L)
        CheckArray("concat axis0", mbuf, 0, {1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 9.0, 9.0, 9.0}, 0.0)
        n = TensorDemoInterop.tensor_demo_concat(ma, 2L, 3L, -1.0, 1L, mbuf, 64L)
        Check("concat axis1 count", n = 8L)
        CheckArray("concat axis1", mbuf, 0, {1.0, 2.0, 3.0, -1.0, 4.0, 5.0, 6.0, -1.0}, 0.0)

        ' 8. Softmax (last axis, numerically stable).
        Dim sx As Double() = {1.0, 2.0, 3.0, 4.0, 5.0, 6.0}
        Dim sbuf(31) As Double
        n = TensorDemoInterop.tensor_demo_softmax(sx, 2L, 3L, sbuf, 32L)
        Check("softmax count", n = 6L)
        Dim row1 As Double() = {0.09003057317038046, 0.24472847105479764, 0.6652409557748218}
        CheckArray("softmax row 0", sbuf, 0, row1, 1.0E-14)
        CheckArray("softmax row 1", sbuf, 3, row1, 1.0E-14)

        Dim stable As Double() = {1000.0, 1001.0, 1002.0, -1000.0, -1001.0, -1002.0}
        n = TensorDemoInterop.tensor_demo_softmax(stable, 2L, 3L, sbuf, 32L)
        Check("softmax stable count", n = 6L)
        CheckArray("softmax stable row 0", sbuf, 0, {0.09003057317038046, 0.24472847105479764, 0.6652409557748218}, 1.0E-14)
        CheckArray("softmax stable row 1", sbuf, 3, {0.6652409557748218, 0.24472847105479764, 0.09003057317038046}, 1.0E-14)

        ' 9. TensorFlow-style forward pass: logits = X @ W + b (broadcast), probs = softmax(logits).
        Dim mx As Double() = {1.0, 2.0, 3.0, 4.0}
        Dim mw As Double() = {0.5, -1.0, 0.0, 1.0, 0.5, -0.5}
        Dim mbias As Double() = {0.0, 0.5, -1.0}
        Dim probs(15) As Double
        n = TensorDemoInterop.tensor_demo_mlp_forward(mx, 2L, 2L, mw, 3L, mbias, probs, 16L)
        Check("mlp_forward count", n = 6L)
        Dim logits As Double() = {2.5, 0.5, -2.0, 5.5, -0.5, -3.0}
        For r As Integer = 0 To 1
            Dim baseIdx As Integer = r * 3
            Dim s As Double = Math.Exp(logits(baseIdx)) + Math.Exp(logits(baseIdx + 1)) + Math.Exp(logits(baseIdx + 2))
            CheckRel("mlp prob row " & r & " c0", probs(baseIdx + 0), Math.Exp(logits(baseIdx + 0)) / s, 1.0E-13)
            CheckRel("mlp prob row " & r & " c1", probs(baseIdx + 1), Math.Exp(logits(baseIdx + 1)) / s, 1.0E-13)
            CheckRel("mlp prob row " & r & " c2", probs(baseIdx + 2), Math.Exp(logits(baseIdx + 2)) / s, 1.0E-13)
            CheckClose("mlp prob row " & r & " sum", probs(baseIdx + 0) + probs(baseIdx + 1) + probs(baseIdx + 2), 1.0, 1.0E-12)
        Next

        ' 10. FP32 tensor precision and arithmetic.
        Dim fx As Double() = {0.1, 0.2, 0.3}
        Dim fbuf(15) As Double
        n = TensorDemoInterop.tensor_demo_f32_math(fx, 3L, fbuf, 16L)
        Check("f32 math count", n = 3L)
        CheckClose("f32 (0.1+1.5)*2", fbuf(0), 3.2, 1.0E-6)
        CheckClose("f32 (0.2+1.5)*2", fbuf(1), 3.4, 1.0E-6)
        CheckClose("f32 (0.3+1.5)*2", fbuf(2), 3.6, 1.0E-6)
        Check("f32 rounding visible (0.1)", Math.Abs(fbuf(0) - 3.2) > 1.0E-9 AndAlso Math.Abs(fbuf(0) - 3.2) < 1.0E-6)

        Dim fa As Double() = {0.5, 1.5, 2.5, 3.5, 4.5, 5.5}
        Dim fb As Double() = {1.0, 0.0, 0.0, 1.0, 1.0, 0.0}
        n = TensorDemoInterop.tensor_demo_f32_matmul(fa, 2L, 3L, fb, 2L, fbuf, 16L)
        Check("f32 matmul count", n = 4L)
        CheckArray("f32 matmul exact halves", fbuf, 0, {3.0, 1.5, 9.0, 4.5}, 1.0E-6)
        n = TensorDemoInterop.tensor_demo_f32_matmul(New Double() {0.1, 0.2}, 1L, 2L, New Double() {1.0, 1.0}, 1L, fbuf, 16L)
        Check("f32 matmul 0.1+0.2 count", n = 1L)
        CheckClose("f32 matmul 0.1+0.2", fbuf(0), 0.30000001192092896, 1.0E-7)
        Check("f32 matmul rounding visible", Math.Abs(fbuf(0) - 0.3) > 1.0E-9 AndAlso Math.Abs(fbuf(0) - 0.3) < 1.0E-7)

        Console.WriteLine()
        Console.WriteLine("Tensor BCL demo checks: " & _checks & ", failures: " & _failures)
        If _failures > 0 Then Environment.Exit(1)
    End Sub

    Private Sub Check(name As String, cond As Boolean)
        _checks += 1
        If Not cond Then
            _failures += 1
            Console.WriteLine("FAIL: " & name)
        End If
    End Sub

    Private Sub CheckClose(name As String, actual As Double, expected As Double, tol As Double)
        _checks += 1
        If Double.IsNaN(actual) OrElse Math.Abs(actual - expected) > tol Then
            _failures += 1
            Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "FAIL: {0} actual={1:R} expected={2:R}", name, actual, expected))
        End If
    End Sub

    Private Sub CheckRel(name As String, actual As Double, expected As Double, relTol As Double)
        _checks += 1
        Dim scale = Math.Max(Math.Abs(expected), 1.0E-300)
        If Double.IsNaN(actual) OrElse Math.Abs(actual - expected) > relTol * scale Then
            _failures += 1
            Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "FAIL: {0} actual={1:R} expected={2:R}", name, actual, expected))
        End If
    End Sub

    Private Sub CheckArray(name As String, actual As Double(), offset As Integer, expected As Double(), relTol As Double)
        For i As Integer = 0 To expected.Length - 1
            CheckRel(name & "[" & i & "]", actual(offset + i), expected(i), relTol)
        Next
    End Sub

    Private Sub CheckListRel(name As String, actual As Double(), expected As Double(), relTol As Double)
        For i As Integer = 0 To expected.Length - 1
            CheckRel(name & "[" & i & "]", actual(i), expected(i), relTol)
        Next
    End Sub
End Module
