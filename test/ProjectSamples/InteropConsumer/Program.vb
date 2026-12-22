Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports Axiom.Test.Interop

Module Program
    Private _checks As Integer
    Private _failures As Integer

    Sub Main()
        ' Integer ABI + cross-file calls + library initialization (def offset = 100).
        Check("add", MathLibInterop.add(20, 22) = 42L)
        Check("add_offset after library init", MathLibInterop.add_offset(5) = 105L)
        Check("fib", MathLibInterop.fib(10) = 55L)
        Check("sum_to loop/recur", MathLibInterop.sum_to(10) = 45L)
        Check("double_add cross-file", MathLibInterop.double_add(3, 4) = 14L)

        ' Euclidean div/mod round-trips through C ABI.
        Check("div_euclid -7 2", MathLibInterop.div_euclid(-7, 2) = -4L)
        Check("mod_euclid -7 2", MathLibInterop.mod_euclid(-7, 2) = 1L)
        Check("div_euclid 7 -2", MathLibInterop.div_euclid(7, -2) = -3L)
        Check("mod_euclid 7 -2", MathLibInterop.mod_euclid(7, -2) = 1L)

        ' F64 parameter + Int return.
        Check("scaled 1.5", MathLibInterop.scaled(1.5) = 3L)

        ' String return and String parameter marshaling.
        Check("describe neg", MathLibInterop.describe(-5) = "neg")
        Check("describe zero", MathLibInterop.describe(0) = "zero")
        Check("describe pos", MathLibInterop.describe(8) = "pos")
        Check("ignore_str text", MathLibInterop.ignore_str("hello UTF8 π") = 7L)
        Check("ignore_str Nothing", MathLibInterop.ignore_str(Nothing) = 7L)

        ' Boolean parameter + Boolean return.
        Check("toggle false", MathLibInterop.toggle(False) = True)
        Check("toggle true", MathLibInterop.toggle(True) = False)

        Console.WriteLine("interop checks: " & _checks & ", failures: " & _failures)
        If _failures > 0 Then Environment.Exit(1)
    End Sub

    Private Sub Check(name As String, condition As Boolean)
        _checks += 1
        If Not condition Then
            _failures += 1
            Console.WriteLine("FAIL: " & name)
        End If
    End Sub
End Module
