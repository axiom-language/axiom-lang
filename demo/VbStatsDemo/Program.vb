Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Globalization
Imports System.IO
Imports Axiom.Demo.Stats

Module Program
    Private _checks As Integer
    Private _failures As Integer

    Sub Main(args As String())
        Dim csvPath As String = Path.Combine(AppContext.BaseDirectory, "bezdekIris.csv")
        If args.Length > 0 AndAlso Not String.IsNullOrWhiteSpace(args(0)) Then
            csvPath = args(0)
        End If
        If Not File.Exists(csvPath) Then
            Console.Error.WriteLine("Dataset not found: " & csvPath)
            Environment.Exit(2)
        End If

        Console.WriteLine("AXIOM Stats BCL demo (t-tests + BH FDR via StatsDemo API)")
        Console.WriteLine("Dataset: " & Path.GetFullPath(csvPath))

        ' 1. Direct t-distribution p-values (t=2, df=10; and t=-2 for one-sided symmetry).
        Dim pBuf(2) As Double
        StatsDemoInterop.stats_demo_pvalues(2.0, 10.0, pBuf)
        CheckRel("p_two(2,10)", pBuf(0), 0.07338803477074006, 1.0E-8)
        CheckRel("p_one_upper(2,10)", pBuf(1), 0.03669401738537003, 1.0E-8)
        StatsDemoInterop.stats_demo_pvalues(-2.0, 10.0, pBuf)
        CheckRel("p_two(-2,10)", pBuf(0), 0.07338803477074006, 1.0E-8)
        CheckRel("p_one_upper(-2,10)", pBuf(1), 0.96330598261463, 1.0E-8)

        ' 2. CSV/DataFrame group t-test helper: setosa vs versicolor, feature D1 (col 1) by class (col 5).
        Dim res(2) As Double
        Check("t_test_csv called (Student)", StatsDemoInterop.stats_demo_t_test_csv(csvPath, 1L, 5L, "Iris-setosa", "Iris-versicolor", True, res) = True)
        CheckRel("student t D1", res(0), -10.5209862675491, 1.0E-10)
        CheckRel("student p D1", res(1), 8.98523503748666E-18, 1.0E-6)
        CheckClose("student df D1", res(2), 98.0, 1.0E-12)

        Check("t_test_csv called (Welch)", StatsDemoInterop.stats_demo_t_test_csv(csvPath, 1L, 5L, "Iris-setosa", "Iris-versicolor", False, res) = True)
        CheckRel("welch t D1", res(0), -10.5209862675491, 1.0E-10)
        CheckRel("welch p D1", res(1), 3.74674261398369E-17, 1.0E-6)
        CheckClose("welch df D1", res(2), 86.5380017976549, 1.0E-9)

        ' 3. Explicit DataFrame API + Stats BCL: 4 feature Student t-tests setosa vs versicolor.
        Dim feat(11) As Double
        Dim featCount = StatsDemoInterop.stats_demo_feature_ttests(csvPath, "Iris-setosa", "Iris-versicolor", True, feat)
        Check("feature_ttests returns 12 values", featCount = 12L)
        Dim expStudentT As Double() = {-10.5209862675491, 9.45497584812861, -39.4927193915381, -34.0803415435772}
        Dim expStudentP As Double() = {8.98523503748666E-18, 1.8452599454768E-15, 5.40491051344173E-62, 3.83109538824813E-56}
        For c As Integer = 0 To 3
            CheckRel("feature D" & (c + 1) & " t", feat(c * 3 + 0), expStudentT(c), 1.0E-10)
            CheckRel("feature D" & (c + 1) & " p", feat(c * 3 + 1), expStudentP(c), 1.0E-6)
            CheckClose("feature D" & (c + 1) & " df", feat(c * 3 + 2), 98.0, 1.0E-12)
        Next

        ' 4. Welch variant of feature tests (check fractional df for all 4 features).
        Dim featW(11) As Double
        StatsDemoInterop.stats_demo_feature_ttests(csvPath, "Iris-setosa", "Iris-versicolor", False, featW)
        Dim expWelchDf As Double() = {86.5380017976549, 94.6977736612371, 62.1397678955388, 74.7546945494692}
        Dim expWelchP As Double() = {3.74674261398369E-17, 2.48422789574749E-15, 9.93443295758752E-46, 2.71700778263492E-47}
        For c As Integer = 0 To 3
            CheckRel("welch D" & (c + 1) & " t", featW(c * 3 + 0), expStudentT(c), 1.0E-10)
            CheckRel("welch D" & (c + 1) & " p", featW(c * 3 + 1), expWelchP(c), 1.0E-6)
            CheckClose("welch D" & (c + 1) & " df", featW(c * 3 + 2), expWelchDf(c), 1.0E-9)
        Next

        ' 5. One-sample t-tests (whole column D1 of all 150 samples).
        Dim one(2) As Double
        Check("one_sample all D1 vs 5.0", StatsDemoInterop.stats_demo_one_sample(csvPath, 1L, 5.0, one) = True)
        CheckRel("one_sample t all vs 5.0", one(0), 12.473257146694774, 1.0E-10)
        CheckRel("one_sample p all vs 5.0", one(1), 6.670742299801295E-25, 1.0E-6)
        CheckClose("one_sample df all vs 5.0", one(2), 149.0, 1.0E-12)
        Check("one_sample all D1 vs 5.5", StatsDemoInterop.stats_demo_one_sample(csvPath, 1L, 5.5, one) = True)
        CheckRel("one_sample t all vs 5.5", one(0), 5.078045399642548, 1.0E-10)
        CheckRel("one_sample p all vs 5.5", one(1), 1.123111950833998E-06, 1.0E-6)
        CheckClose("one_sample df all vs 5.5", one(2), 149.0, 1.0E-12)

        ' 6. Paired t-tests (whole columns, all 150 samples).
        Dim pairRes(2) As Double
        Check("paired all D1 vs D2", StatsDemoInterop.stats_demo_paired(csvPath, 1L, 2L, pairRes) = True)
        CheckRel("paired t all D1 vs D2", pairRes(0), 34.81519257082819, 1.0E-10)
        CheckRel("paired p all D1 vs D2", pairRes(1), 1.84955373479873E-73, 1.0E-6)
        CheckClose("paired df all D1 vs D2", pairRes(2), 149.0, 1.0E-12)

        Check("paired all D1 vs D3", StatsDemoInterop.stats_demo_paired(csvPath, 1L, 3L, pairRes) = True)
        CheckRel("paired t all", pairRes(0), 22.81321951765913, 1.0E-10)
        CheckRel("paired p all", pairRes(1), 1.7996292277334793E-50, 1.0E-6)
        CheckClose("paired df all", pairRes(2), 149.0, 1.0E-12)

        ' 7. 12 pairwise Student t-tests (3 class pairs x 4 features) + Benjamini-Hochberg FDR.
        Dim fdrBuf(23) As Double
        Dim testsCount = StatsDemoInterop.stats_demo_pairwise_fdr(csvPath, True, fdrBuf)
        Check("pairwise_fdr returns 12 tests", testsCount = 12L)
        Dim expP As Double() = {
            8.98523503748666E-18, 1.8452599454768E-15, 5.40491051344173E-62, 3.83109538824813E-56,
            6.89254606067363E-28, 4.24635538184453E-09, 1.50480069924279E-71, 3.23037481843187E-65,
            1.72485630245478E-07, 0.00181910042388952, 3.17881954780623E-22, 2.23040907102492E-26
        }
        Dim expQ As Double() = {
            1.347785255623E-17, 2.46034659396906E-15, 2.16196420537669E-61, 1.14932861647444E-55,
            1.65421105456167E-27, 5.09562645821344E-09, 1.80576083909135E-70, 1.93822489105912E-64,
            1.88166142085976E-07, 0.00181910042388952, 5.4494049390964E-22, 4.46081814204984E-26
        }
        For i As Integer = 0 To 11
            CheckRel("pairwise p[" & i & "]", fdrBuf(i), expP(i), 1.0E-6)
            CheckRel("BH q[" & i & "]", fdrBuf(12 + i), expQ(i), 1.0E-6)
        Next

        ' 8. BH FDR on explicit p-values (checks sorting, tie/monotonic correction, original order).
        Dim pInput As Double() = {0.01, 0.04, 0.03, 0.002, 0.5}
        Dim qOut(4) As Double
        Dim qCount = StatsDemoInterop.stats_demo_fdr(pInput, 5L, qOut)
        Check("custom fdr returns 5", qCount = 5L)
        Dim expCustom As Double() = {0.025, 0.05, 0.05, 0.01, 0.5}
        For i As Integer = 0 To 4
            CheckCloseRel("custom BH q[" & i & "]", qOut(i), expCustom(i), 1.0E-12)
        Next

        Console.WriteLine()
        Console.WriteLine("Stats BCL demo checks: " & _checks & ", failures: " & _failures)
        If _failures > 0 Then Environment.Exit(1)
    End Sub

    Private Sub Check(name As String, condition As Boolean)
        _checks += 1
        If Not condition Then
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

    Private Sub CheckCloseRel(name As String, actual As Double, expected As Double, tol As Double)
        CheckClose(name, actual, expected, tol)
    End Sub
End Module
