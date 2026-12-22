Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports Axiom.Test.Simd

Module Program
    Private _checks As Integer
    Private _failures As Integer

    Sub Main()
        ' 7 elements = one V4 SIMD block + 3 scalar tail iterations.
        Dim a As Double() = {1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0}
        Dim b As Double() = {2.0, 0.5, 4.0, 1.5, 2.5, 3.0, 0.25}

        CheckClose("dot_f64 7", SimdLibInterop.dot_f64(a, b, 7), 53.25)
        CheckClose("dot_f64 0", SimdLibInterop.dot_f64(a, b, 0), 0.0)
        CheckClose("dot_f64 4", SimdLibInterop.dot_f64(a, b, 4), 21.0)
        CheckClose("sum_f64 7", SimdLibInterop.sum_f64(a, 7), 28.0)
        CheckClose("norm_f64 7", SimdLibInterop.norm_f64(a, 7), Math.Sqrt(140.0))

        Dim dst(6) As Double
        SimdLibInterop.saxpy_f64(2.0, a, b, dst, 7)
        For i As Integer = 0 To 6
            CheckClose("saxpy " & i, dst(i), 2.0 * a(i) + b(i))
        Next

        ' 8 elements = two V4 SIMD blocks.
        Dim c As Double() = {1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0}
        CheckClose("dot_f64 8", SimdLibInterop.dot_f64(c, c, 8), 204.0)
        CheckClose("norm_f64 8", SimdLibInterop.norm_f64(c, c.Length), Math.Sqrt(204.0))

        Console.WriteLine("simd checks: " & _checks & ", failures: " & _failures)
        If _failures > 0 Then Environment.Exit(1)
    End Sub

    Private Sub CheckClose(name As String, actual As Double, expected As Double)
        _checks += 1
        If Double.IsNaN(actual) OrElse Math.Abs(actual - expected) > 1.0E-12 Then
            _failures += 1
            Console.WriteLine("FAIL: " & name & " actual=" & actual & " expected=" & expected)
        End If
    End Sub
End Module
