Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports Axiom.Demo.MlpSimd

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

        Console.WriteLine("AXIOM SIMD MLP demo")
        Console.WriteLine("Dataset: " & Path.GetFullPath(csvPath))
        Console.WriteLine("SIMD kernels: V4 F64 feature/hidden dot products and weight updates")

        ' ---------------------------------------------------------------
        ' 1. Read bezdekIris.csv and map classes to 0..2
        ' ---------------------------------------------------------------
        Const d As Integer = 4
        Const classes As Integer = 3
        Const h As Integer = 10
        Const epochs As Integer = 300
        Const learningRate As Double = 0.05

        Dim lines = File.ReadAllLines(csvPath)
        Dim allFeatures As New List(Of Double())()
        Dim allLabels As New List(Of Integer)()
        Dim classNameList As New List(Of String)()
        For r As Integer = 1 To lines.Length - 1
            Dim line = lines(r).Trim()
            If line.Length = 0 Then Continue For
            Dim parts = line.Split(","c)
            If parts.Length < 6 Then
                Console.Error.WriteLine("Unexpected CSV row " & (r + 1) & ": " & line)
                Environment.Exit(2)
            End If
            Dim row(d - 1) As Double
            For c As Integer = 0 To d - 1
                row(c) = Double.Parse(parts(c + 1).Trim(), CultureInfo.InvariantCulture)
            Next
            Dim className = parts(5).Trim()
            Dim cls = classNameList.IndexOf(className)
            If cls < 0 Then
                cls = classNameList.Count
                classNameList.Add(className)
            End If
            allFeatures.Add(row)
            allLabels.Add(cls)
        Next
        If classNameList.Count <> classes Then
            Console.Error.WriteLine("Expected 3 classes, found " & classNameList.Count)
            Environment.Exit(2)
        End If

        ' Stratified 80/20 split: every 5th sample of each class goes to test (30 test / 120 train).
        Dim perClassCount(classes - 1) As Integer
        Dim trainRows As New List(Of Double())()
        Dim trainLabels As New List(Of Integer)()
        Dim testRows As New List(Of Double())()
        Dim testLabels As New List(Of Integer)()
        For i As Integer = 0 To allFeatures.Count - 1
            Dim cls = allLabels(i)
            perClassCount(cls) += 1
            If perClassCount(cls) Mod 5 = 0 Then
                testRows.Add(allFeatures(i))
                testLabels.Add(cls)
            Else
                trainRows.Add(allFeatures(i))
                trainLabels.Add(cls)
            End If
        Next

        Dim trainN = trainRows.Count
        Dim testN = testRows.Count
        Dim trainData(trainN * d - 1) As Double
        Dim trainTargets(trainN * classes - 1) As Double
        Dim testData(testN * d - 1) As Double
        Dim testTargets(testN * classes - 1) As Double
        For i As Integer = 0 To trainN - 1
            For c As Integer = 0 To d - 1
                trainData(i * d + c) = trainRows(i)(c)
            Next
            For c As Integer = 0 To classes - 1
                trainTargets(i * classes + c) = If(trainLabels(i) = c, 1.0, 0.0)
            Next
        Next
        For i As Integer = 0 To testN - 1
            For c As Integer = 0 To d - 1
                testData(i * d + c) = testRows(i)(c)
            Next
            For c As Integer = 0 To classes - 1
                testTargets(i * classes + c) = If(testLabels(i) = c, 1.0, 0.0)
            Next
        Next

        ' ---------------------------------------------------------------
        ' 2. Initialize MLP weights via the AXIOM SIMD API
        ' ---------------------------------------------------------------
        Dim w1(h * d - 1) As Double
        Dim b1(h - 1) As Double
        Dim w2(classes * h - 1) As Double
        Dim b2(classes - 1) As Double
        Dim workspace(2 * h + 2 * classes + 16) As Double
        MlpSimdDemoInterop.mlp_init(w1, b1, w2, b2, d, h, classes, 12345)

        Console.WriteLine()
        Console.WriteLine("Model: 4 -> " & h & " (ReLU) -> 3 (softmax), online SGD lr=" & learningRate.ToString(CultureInfo.InvariantCulture) & ", epochs=" & epochs)
        Console.WriteLine("Split: train=" & trainN & ", test=" & testN & " (stratified 80/20)")

        ' ---------------------------------------------------------------
        ' 3. Training loop driven from VB.NET; each epoch runs in AXIOM
        ' ---------------------------------------------------------------
        Dim rng As New Random(20241223)
        Dim epochProbs(trainN * classes - 1) As Double
        Dim initialLoss As Double = Double.NaN
        Dim finalLoss As Double = Double.NaN
        Dim finalTrainAcc As Double = 0.0
        Dim sw As Stopwatch = Stopwatch.StartNew()

        For epoch As Integer = 1 To epochs
            ' Deterministic Fisher-Yates shuffle of the training rows each epoch.
            For i As Integer = trainN - 1 To 1 Step -1
                Dim j = rng.Next(i + 1)
                If j <> i Then
                    SwapRows(trainData, i, j, d)
                    SwapRows(trainTargets, i, j, classes)
                    Dim tmp = trainLabels(i)
                    trainLabels(i) = trainLabels(j)
                    trainLabels(j) = tmp
                End If
            Next

            Dim loss = MlpSimdDemoInterop.mlp_train_epoch(trainData, trainTargets, trainN, d, h, classes,
                                                          w1, b1, w2, b2, learningRate, workspace)
            If Double.IsNaN(initialLoss) Then initialLoss = loss
            finalLoss = loss

            If epoch = 1 OrElse epoch Mod 50 = 0 Then
                MlpSimdDemoInterop.mlp_predict_proba(trainData, trainN, d, h, classes, w1, b1, w2, b2, epochProbs, workspace)
                finalTrainAcc = Accuracy(epochProbs, trainLabels, trainN, classes)
                Console.WriteLine(String.Format(CultureInfo.InvariantCulture,
                                                "  epoch {0,3}: loss={1:F6}  train_acc={2:P2}",
                                                epoch, loss, finalTrainAcc))
            End If
        Next
        sw.Stop()
        Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "Training time: {0} ms", sw.ElapsedMilliseconds))

        ' ---------------------------------------------------------------
        ' 4. Inference on train and test sets through mlp_predict_proba
        ' ---------------------------------------------------------------
        Dim trainProbs(trainN * classes - 1) As Double
        Dim testProbs(testN * classes - 1) As Double
        MlpSimdDemoInterop.mlp_predict_proba(trainData, trainN, d, h, classes, w1, b1, w2, b2, trainProbs, workspace)
        MlpSimdDemoInterop.mlp_predict_proba(testData, testN, d, h, classes, w1, b1, w2, b2, testProbs, workspace)
        finalTrainAcc = Accuracy(trainProbs, trainLabels, trainN, classes)
        Dim testAcc = Accuracy(testProbs, testLabels, testN, classes)

        Console.WriteLine()
        Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "Final loss: {0:F6}", finalLoss))
        Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "Train accuracy: {0:P2} ({1}/{2})", finalTrainAcc, CountCorrect(trainProbs, trainLabels, trainN, classes), trainN))
        Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "Test accuracy:  {0:P2} ({1}/{2})", testAcc, CountCorrect(testProbs, testLabels, testN, classes), testN))

        ' Confusion matrix on the test set.
        Dim confusion(classes - 1, classes - 1) As Integer
        For i As Integer = 0 To testN - 1
            Dim predicted = ArgMax(testProbs, i, classes)
            confusion(testLabels(i), predicted) += 1
        Next
        Console.WriteLine()
        Console.WriteLine("Test confusion matrix (rows=true, cols=predicted):")
        Dim header As New System.Text.StringBuilder("  true \\ pred      ")
        For c As Integer = 0 To classes - 1
            header.Append(classNameList(c).PadLeft(18))
        Next
        Console.WriteLine(header.ToString())
        For r As Integer = 0 To classes - 1
            Dim rowText As New System.Text.StringBuilder(classNameList(r).PadRight(18))
            For c As Integer = 0 To classes - 1
                rowText.Append(String.Format(CultureInfo.InvariantCulture, "{0,18}", confusion(r, c)))
            Next
            Console.WriteLine(rowText.ToString())
        Next

        Console.WriteLine()
        Console.WriteLine("Test inference examples (softmax probabilities):")
        Console.WriteLine("  #   true class       pred class       P(setosa) P(versicolor) P(virginica)")
        For i As Integer = 0 To Math.Min(8, testN - 1)
            Dim p = testProbs(i * classes + 0)
            Dim q = testProbs(i * classes + 1)
            Dim r2 = testProbs(i * classes + 2)
            Console.WriteLine(String.Format(CultureInfo.InvariantCulture,
                                            "  {0,-2}  {1,-15}  {2,-15} {3,9:F6} {4,13:F6} {5,12:F6}",
                                            i + 1, classNameList(testLabels(i)), classNameList(ArgMax(testProbs, i, classes)), p, q, r2))
        Next

        ' ---------------------------------------------------------------
        ' 5. Self-checks
        ' ---------------------------------------------------------------
        Check("final loss is finite and lower than initial", Not Double.IsNaN(finalLoss) AndAlso Not Double.IsInfinity(finalLoss) AndAlso finalLoss < initialLoss)
        Check("train accuracy >= 90%", finalTrainAcc >= 0.90)
        Check("test accuracy >= 90%", testAcc >= 0.90)
        Check("training rows = 120", trainN = 120)
        Check("test rows = 30", testN = 30)

        Dim allProbsSumOne As Boolean = True
        For i As Integer = 0 To testN - 1
            Dim sumP As Double = 0.0
            For c As Integer = 0 To classes - 1
                sumP += testProbs(i * classes + c)
            Next
            If Math.Abs(sumP - 1.0) > 1E-8 Then allProbsSumOne = False
        Next
        Check("test softmax probabilities sum to 1", allProbsSumOne)

        Dim allProbsValid As Boolean = True
        For i As Integer = 0 To testProbs.Length - 1
            If Double.IsNaN(testProbs(i)) OrElse Double.IsInfinity(testProbs(i)) OrElse testProbs(i) < 0.0 OrElse testProbs(i) > 1.000001 Then allProbsValid = False
        Next
        Check("all test probabilities are finite in [0,1]", allProbsValid)

        Console.WriteLine()
        Console.WriteLine("MLP SIMD demo checks: " & _checks & ", failures: " & _failures)
        If _failures > 0 Then Environment.Exit(1)
    End Sub

    Private Sub SwapRows(data As Double(), rowA As Integer, rowB As Integer, cols As Integer)
        For c As Integer = 0 To cols - 1
            Dim tmp = data(rowA * cols + c)
            data(rowA * cols + c) = data(rowB * cols + c)
            data(rowB * cols + c) = tmp
        Next
    End Sub

    Private Function ArgMax(probs As Double(), row As Integer, classes As Integer) As Integer
        Dim best = 0
        Dim bestP = probs(row * classes)
        For c As Integer = 1 To classes - 1
            Dim v = probs(row * classes + c)
            If v > bestP Then
                bestP = v
                best = c
            End If
        Next
        Return best
    End Function

    Private Function CountCorrect(probs As Double(), labels As List(Of Integer), n As Integer, classes As Integer) As Integer
        Dim correct = 0
        For i As Integer = 0 To n - 1
            If ArgMax(probs, i, classes) = labels(i) Then correct += 1
        Next
        Return correct
    End Function

    Private Function Accuracy(probs As Double(), labels As List(Of Integer), n As Integer, classes As Integer) As Double
        Return CDbl(CountCorrect(probs, labels, n, classes)) / CDbl(n)
    End Function

    Private Sub Check(name As String, condition As Boolean)
        _checks += 1
        If Not condition Then
            _failures += 1
            Console.WriteLine("FAIL: " & name)
        End If
    End Sub
End Module
