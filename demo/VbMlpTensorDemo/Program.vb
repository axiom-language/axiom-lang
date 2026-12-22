Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Globalization
Imports System.IO
Imports Axiom.Demo.MlpTensor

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

    Sub Main(args As String())
        Dim csvPath As String = Path.Combine(AppContext.BaseDirectory, "bezdekIris.csv")
        If args.Length > 0 AndAlso Not String.IsNullOrWhiteSpace(args(0)) Then
            csvPath = args(0)
        End If
        If Not File.Exists(csvPath) Then
            Console.Error.WriteLine("Dataset not found: " & csvPath)
            Environment.Exit(2)
        End If

        Console.WriteLine("AXIOM Tensor MLP BCL demo (tensor-based MLP on Iris via MlpTensorDemo API)")
        Console.WriteLine("Dataset: " & Path.GetFullPath(csvPath))

        ' 1. AXIOM-side self check: XOR learned by tensor MLP.
        Check("MLP BCL selfcheck (XOR)", MlpTensorDemoInterop.mlp_demo_selfcheck())

        ' 2. Train/evaluate MLP on bezdekIris.csv: 120 train (i mod 5 != 0), 30 stratified test (i mod 5 == 0).
        Dim hidden As Long = 16
        Dim act As Long = 0
        Dim epochs As Long = 600
        Dim lr As Double = 0.5
        Dim seed As Long = 42
        Dim metrics(11) As Double
        Dim testLabels(29) As Double
        Dim testPreds(29) As Double
        Dim testProbs(89) As Double
        Dim nte = MlpTensorDemoInterop.mlp_demo_iris_run(csvPath, hidden, act, epochs, lr, seed, metrics, testLabels, testPreds, testProbs)
        Check("iris run returns 30 test samples", nte = 30L)
        CheckClose("train sample count = 120", metrics(6), 120.0, 0.0)
        CheckClose("test sample count = 30", metrics(7), 30.0, 0.0)
        CheckClose("epochs metric", metrics(8), CDbl(epochs), 0.0)
        CheckClose("hidden metric", metrics(9), CDbl(hidden), 0.0)
        CheckClose("act metric", metrics(10), CDbl(act), 0.0)
        CheckRel("lr metric", metrics(11), lr, 1.0E-15)
        Console.WriteLine(String.Format(CultureInfo.InvariantCulture,
            "MLP 4->{0} tanh->3 (epochs={1}, lr={2}): train_acc={3:R}, test_acc={4:R}",
            hidden, epochs, lr, metrics(0), metrics(1)))
        Console.WriteLine(String.Format(CultureInfo.InvariantCulture,
            "losses: train {0:R} -> {1:R}, test {2:R} -> {3:R}",
            metrics(4), metrics(2), metrics(5), metrics(3)))

        Check("train accuracy >= 0.95", metrics(0) >= 0.95)
        Check("test accuracy >= 0.9", metrics(1) >= 0.9)
        Check("train loss decreased", metrics(2) < metrics(4))
        Check("test loss decreased", metrics(3) < metrics(5))
        Check("final train loss < 0.5", metrics(2) < 0.5)
        Check("final test loss < 0.5", metrics(3) < 0.5)

        ' 3. Stratified test labels: 10 per class (sorted iris, every 5th row held out).
        Dim labelCounts(2) As Integer
        Dim labelsOk As Boolean = True
        For i As Integer = 0 To 29
            Dim lbl = CInt(testLabels(i))
            If lbl < 0 OrElse lbl > 2 OrElse Math.Abs(testLabels(i) - lbl) > 0.0 Then
                labelsOk = False
            Else
                labelCounts(lbl) += 1
            End If
        Next
        Check("test labels are 0/1/2", labelsOk)
        Check("test set balanced 10/10/10", labelCounts(0) = 10 AndAlso labelCounts(1) = 10 AndAlso labelCounts(2) = 10)

        ' 4. Recompute accuracy and confusion matrix from returned labels/predictions.
        Dim correct As Integer = 0
        Dim predOk As Boolean = True
        Dim confusion(2, 2) As Integer
        For i As Integer = 0 To 29
            Dim tl = CInt(testLabels(i))
            Dim pl = CInt(testPreds(i))
            If pl < 0 OrElse pl > 2 OrElse Math.Abs(testPreds(i) - pl) > 0.0 Then
                predOk = False
            Else
                confusion(tl, pl) += 1
            End If
            If tl = pl Then correct += 1
        Next
        Check("predicted labels are integers in 0..2", predOk)
        CheckRel("reported test accuracy matches recomputed", metrics(1), CDbl(correct) / 30.0, 1.0E-15)
        Check("test correct >= 27 of 30", correct >= 27)
        Console.WriteLine(String.Format(CultureInfo.InvariantCulture,
            "confusion matrix: [{0},{1},{2}; {3},{4},{5}; {6},{7},{8}]",
            confusion(0, 0), confusion(0, 1), confusion(0, 2),
            confusion(1, 0), confusion(1, 1), confusion(1, 2),
            confusion(2, 0), confusion(2, 1), confusion(2, 2)))
        Check("setosa test predictions correct >= 9", confusion(0, 0) >= 9)
        Check("versicolor test predictions correct >= 8", confusion(1, 1) >= 8)
        Check("virginica test predictions correct >= 9", confusion(2, 2) >= 9)

        ' 5. Probabilities: valid distribution, predicted class is argmax, all classes predicted.
        Dim probOk As Boolean = True
        Dim argOk As Boolean = True
        Dim predCounts(2) As Integer
        For i As Integer = 0 To 29
            Dim s As Double = 0.0
            Dim bestJ As Integer = 0
            Dim bestV As Double = -1.0
            For j As Integer = 0 To 2
                Dim pv = testProbs(i * 3 + j)
                If Double.IsNaN(pv) OrElse pv < 0.0 OrElse pv > 1.0 Then probOk = False
                s += pv
                If pv > bestV Then
                    bestV = pv
                    bestJ = j
                End If
            Next
            If Math.Abs(s - 1.0) > 1.0E-9 Then probOk = False
            If bestJ <> CInt(testPreds(i)) Then argOk = False
            If CInt(testPreds(i)) >= 0 AndAlso CInt(testPreds(i)) <= 2 Then predCounts(CInt(testPreds(i))) += 1
        Next
        Check("test probabilities are in [0,1] and sum to 1", probOk)
        Check("predictions equal argmax of probabilities", argOk)
        Check("all three classes predicted", predCounts(0) > 0 AndAlso predCounts(1) > 0 AndAlso predCounts(2) > 0)

        Console.WriteLine()
        ' 6. Determinism: same seed reproduces metrics, probabilities and predictions.
        Dim m2(11) As Double
        Dim tl2(29) As Double
        Dim tp2(29) As Double
        Dim pr2(89) As Double
        Dim nte2 = MlpTensorDemoInterop.mlp_demo_iris_run(csvPath, hidden, act, epochs, lr, seed, m2, tl2, tp2, pr2)
        Check("repeat run returns 30", nte2 = 30L)
        Dim deterministic As Boolean = True
        For i As Integer = 0 To 5
            If m2(i) <> metrics(i) Then deterministic = False
        Next
        Check("same seed reproduces losses/accuracies", deterministic)
        Dim predDet As Boolean = True
        For i As Integer = 0 To 29
            If tp2(i) <> testPreds(i) OrElse tl2(i) <> testLabels(i) Then predDet = False
        Next
        Check("same seed reproduces predictions", predDet)
        Dim probDet As Boolean = True
        For i As Integer = 0 To 89
            If Math.Abs(pr2(i) - testProbs(i)) > 1.0E-15 Then probDet = False
        Next
        Check("same seed reproduces probabilities", probDet)


        Console.WriteLine("MLP BCL demo checks: " & _checks & ", failures: " & _failures)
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
End Module
