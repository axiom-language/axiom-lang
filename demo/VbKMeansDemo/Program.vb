Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Globalization
Imports System.IO
Imports Axiom.Demo.KMeans

Module Program
    Private _checks As Integer
    Private _failures As Integer

    Private Class IrisData
        Public Features As Double(,)
        Public Classes As String()
        Public N As Integer
    End Class

    Private Function LoadIris(path As String) As IrisData
        Dim lines = File.ReadAllLines(path)
        Dim features(149, 3) As Double
        Dim classes(149) As String
        Dim idx = 0
        For Each raw In lines
            Dim parts = raw.Split(","c)
            If parts.Length < 6 Then Continue For
            Dim v0 As Double
            If Not Double.TryParse(parts(1), NumberStyles.Float, CultureInfo.InvariantCulture, v0) Then Continue For
            features(idx, 0) = v0
            features(idx, 1) = Double.Parse(parts(2), CultureInfo.InvariantCulture)
            features(idx, 2) = Double.Parse(parts(3), CultureInfo.InvariantCulture)
            features(idx, 3) = Double.Parse(parts(4), CultureInfo.InvariantCulture)
            classes(idx) = parts(5)
            idx += 1
        Next
        If idx <> 150 Then Throw New InvalidOperationException("Expected 150 iris rows, found " & idx)
        Dim data As New IrisData()
        data.Features = features
        data.Classes = classes
        data.N = idx
        Return data
    End Function

    Private Function ClassIndex(name As String) As Integer
        If name = "Iris-setosa" Then Return 0
        If name = "Iris-versicolor" Then Return 1
        Return 2
    End Function

    Private Function CalcPurity(iris As IrisData, labels As Double(), k As Integer) As Double
        Dim counts(k - 1, 2) As Integer
        For i As Integer = 0 To iris.N - 1
            counts(CInt(labels(i)), ClassIndex(iris.Classes(i))) += 1
        Next
        Dim total As Integer = 0
        For j As Integer = 0 To k - 1
            total += Math.Max(counts(j, 0), Math.Max(counts(j, 1), counts(j, 2)))
        Next
        Return CDbl(total) / CDbl(iris.N)
    End Function

    Sub Main(args As String())
        Dim csvPath As String = Path.Combine(AppContext.BaseDirectory, "bezdekIris.csv")
        If args.Length > 0 AndAlso Not String.IsNullOrWhiteSpace(args(0)) Then
            csvPath = args(0)
        End If
        If Not File.Exists(csvPath) Then
            Console.Error.WriteLine("Dataset not found: " & csvPath)
            Environment.Exit(2)
        End If

        Console.WriteLine("AXIOM KMeans BCL demo (tensor-based K-Means on Iris via KMeansDemo API)")
        Console.WriteLine("Dataset: " & Path.GetFullPath(csvPath))

        ' 1. AXIOM-side self check on synthetic clusters.
        Check("KMeans BCL selfcheck", KMeansDemoInterop.kmeans_demo_selfcheck())

        Dim iris = LoadIris(csvPath)

        ' 2. Fit k=3 on all 150 Iris samples (features D1..D4 from bezdekIris.csv).
        Dim labels1(149) As Double
        Dim centroids1(11) As Double
        Dim stats1(4) As Double
        Dim n = KMeansDemoInterop.kmeans_demo_iris_fit(csvPath, 3L, 100L, 7L, labels1, centroids1, stats1)
        Check("iris fit returns 150", n = 150L)
        CheckClose("stats n = 150", stats1(2), 150.0, 0.0)
        CheckClose("stats d = 4", stats1(3), 4.0, 0.0)
        CheckClose("stats k = 3", stats1(4), 3.0, 0.0)
        Check("iterations in 1..100", stats1(1) >= 1.0 AndAlso stats1(1) <= 100.0)
        Check("inertia > 0", stats1(0) > 0.0)
        Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "KMeans(k=3, seed=7): inertia={0:R}, iterations={1}", stats1(0), stats1(1)))

        Dim counts(2) As Integer
        Dim labelsValid As Boolean = True
        For i As Integer = 0 To 149
            Dim c = CInt(labels1(i))
            If c < 0 OrElse c > 2 OrElse Math.Abs(labels1(i) - c) > 0.0 Then
                labelsValid = False
            Else
                counts(c) += 1
            End If
        Next
        Check("all labels are integers in 0..2", labelsValid)
        Check("cluster sizes sum to 150", counts(0) + counts(1) + counts(2) = 150)
        Check("all 3 clusters non-empty", counts(0) > 0 AndAlso counts(1) > 0 AndAlso counts(2) > 0)

        ' Recompute assignment and inertia independently in VB from the CSV data.
        Dim inertiaCalc As Double = 0.0
        Dim assignOk As Boolean = True
        For i As Integer = 0 To 149
            Dim lbl = CInt(labels1(i))
            Dim dAssign As Double = Double.MaxValue
            Dim dBest As Integer = Integer.MaxValue
            For j As Integer = 0 To 2
                Dim dd As Double = 0.0
                For k As Integer = 0 To 3
                    Dim diff = iris.Features(i, k) - centroids1(j * 4 + k)
                    dd += diff * diff
                Next
                If dd < dAssign Then
                    dAssign = dd
                    dBest = j
                End If
            Next
            inertiaCalc += dAssign
            If dBest <> lbl Then assignOk = False
        Next
        Check("labels equal nearest centroid assignment", assignOk)
        CheckRel("inertia matches recomputed WCSS", stats1(0), inertiaCalc, 1.0E-9)

        Dim purity = KMeansDemoInterop.kmeans_demo_iris_purity(csvPath, labels1, 150L, 3L)
        Dim purityCalc = CalcPurity(iris, labels1, 3)
        Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "clusters={0}/{1}/{2}, purity={3:R}", counts(0), counts(1), counts(2), purity))
        CheckRel("demo purity matches recomputed", purity, purityCalc, 1.0E-12)
        Check("purity >= 0.82", purity >= 0.82)

        ' 3. Prediction API reproduces fit labels.
        Dim predLabels(149) As Double
        Dim pn = KMeansDemoInterop.kmeans_demo_iris_predict(csvPath, centroids1, 3L, predLabels)
        Check("predict returns 150", pn = 150L)
        Dim predSame As Boolean = True
        For i As Integer = 0 To 149
            If predLabels(i) <> labels1(i) Then predSame = False
        Next
        Check("predict labels equal fit labels", predSame)

        ' 4. Deterministic fit: same seed gives identical centroids/inertia/iterations.
        Dim labels2(149) As Double
        Dim centroids2(11) As Double
        Dim stats2(4) As Double
        n = KMeansDemoInterop.kmeans_demo_iris_fit(csvPath, 3L, 100L, 7L, labels2, centroids2, stats2)
        Check("same seed same inertia", stats2(0) = stats1(0))
        Check("same seed same iterations", stats2(1) = stats1(1))
        Dim centroidsSame As Boolean = True
        For i As Integer = 0 To 11
            If centroids2(i) <> centroids1(i) Then centroidsSame = False
        Next
        Check("same seed same centroids", centroidsSame)

        ' 5. Different seed: still valid clustering with good purity.
        Dim labels3(149) As Double
        Dim centroids3(11) As Double
        Dim stats3(4) As Double
        n = KMeansDemoInterop.kmeans_demo_iris_fit(csvPath, 3L, 100L, 42L, labels3, centroids3, stats3)
        Check("seed 42 returns 150", n = 150L)
        Dim purity3 = KMeansDemoInterop.kmeans_demo_iris_purity(csvPath, labels3, 150L, 3L)
        Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "KMeans(k=3, seed=42): inertia={0:R}, purity={1:R}", stats3(0), purity3))
        Check("seed 42 inertia > 0", stats3(0) > 0.0)
        Check("seed 42 iterations in 1..100", stats3(1) >= 1.0 AndAlso stats3(1) <= 100.0)
        Check("seed 42 purity >= 0.82", purity3 >= 0.82)

        ' 6. k=2 sanity + inertia ordering.
        Dim labelsK2(149) As Double
        Dim centroidsK2(7) As Double
        Dim statsK2(4) As Double
        n = KMeansDemoInterop.kmeans_demo_iris_fit(csvPath, 2L, 100L, 7L, labelsK2, centroidsK2, statsK2)
        Check("k=2 returns 150", n = 150L)
        Dim k2ok As Boolean = True
        For i As Integer = 0 To 149
            If labelsK2(i) <> 0.0 AndAlso labelsK2(i) <> 1.0 Then k2ok = False
        Next
        Check("k=2 labels in 0..1", k2ok)
        CheckClose("k=2 stats k", statsK2(4), 2.0, 0.0)
        Check("k=2 inertia > 0", statsK2(0) > 0.0)
        Check("k=3 inertia < k=2 inertia", stats1(0) < statsK2(0))

        ' 7. Identify the pure setosa cluster and compare its centroid with the setosa feature means.
        Dim setosaCluster As Integer = -1
        For j As Integer = 0 To 2
            Dim sc As Integer = 0
            For i As Integer = 0 To 149
                If CInt(labels1(i)) = j AndAlso iris.Classes(i) = "Iris-setosa" Then sc += 1
            Next
            If sc >= 40 Then setosaCluster = j
        Next
        Check("a pure setosa cluster exists", setosaCluster >= 0)
        If setosaCluster >= 0 Then
            CheckClose("setosa centroid D1", centroids1(setosaCluster * 4 + 0), 5.006, 0.2)
            CheckClose("setosa centroid D2", centroids1(setosaCluster * 4 + 1), 3.428, 0.2)
            CheckClose("setosa centroid D3", centroids1(setosaCluster * 4 + 2), 1.462, 0.2)
            CheckClose("setosa centroid D4", centroids1(setosaCluster * 4 + 3), 0.246, 0.2)
        End If

        Console.WriteLine()
        Console.WriteLine("KMeans BCL demo checks: " & _checks & ", failures: " & _failures)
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
            Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "FAIL: {0} actual={1:R} expected={2:R} tol={3:R}", name, actual, expected, tol))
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
End Module
