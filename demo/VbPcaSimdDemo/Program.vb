Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Globalization
Imports System.IO
Imports Axiom.Demo.PcaSimd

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

        Console.WriteLine("AXIOM SIMD PCA demo")
        Console.WriteLine("Dataset: " & Path.GetFullPath(csvPath))
        Console.WriteLine("SIMD kernels: V4 F64 mean/covariance/scores (pca_fit)")

        ' ---------------------------------------------------------------
        ' 1. Read bezdekIris.csv: sample, D1..D4, class (150 x 4 features)
        ' ---------------------------------------------------------------
        Dim lines = File.ReadAllLines(csvPath)
        Dim featureRows As New System.Collections.Generic.List(Of Double())()
        Dim classLabels As New System.Collections.Generic.List(Of String)()
        For r As Integer = 1 To lines.Length - 1
            Dim line = lines(r).Trim()
            If line.Length = 0 Then Continue For
            Dim parts = line.Split(","c)
            If parts.Length < 6 Then
                Console.Error.WriteLine("Unexpected CSV row " & (r + 1) & ": " & line)
                Environment.Exit(2)
            End If
            Dim row(3) As Double
            For c As Integer = 0 To 3
                row(c) = Double.Parse(parts(c + 1).Trim(), CultureInfo.InvariantCulture)
            Next
            featureRows.Add(row)
            classLabels.Add(parts(5).Trim())
        Next

        Const d As Integer = 4
        Dim n As Integer = featureRows.Count
        Dim k As Integer = d ' compute all 4 components; first 2 form the 2D projection

        Dim data(n * d - 1) As Double
        For i As Integer = 0 To n - 1
            For c As Integer = 0 To d - 1
                data(i * d + c) = featureRows(i)(c)
            Next
        Next

        ' Outputs and scratch workspace passed to the AXIOM SIMD native library.
        Dim scores(n * k - 1) As Double
        Dim loadings(k * d - 1) As Double
        Dim means(d - 1) As Double
        Dim explained(k - 1) As Double
        Dim eigenvalues(k - 1) As Double
        Dim workspace(2 * d * d + 2 * d + 16) As Double

        ' ---------------------------------------------------------------
        ' 2. Call the compiled AXIOM SIMD PCA API (PcaSimdDemo.dll via P/Invoke)
        ' ---------------------------------------------------------------
        PcaSimdDemoInterop.pca_fit(data, n, d, k, scores, loadings, means, explained, eigenvalues, workspace)

        ' ---------------------------------------------------------------
        ' 3. Report means, eigenvalues, explained-variance contributions
        ' ---------------------------------------------------------------
        Console.WriteLine()
        Console.WriteLine("Rows: " & n & ", Features (d): " & d & ", Components (k): " & k)
        Console.WriteLine("Feature means:")
        For c As Integer = 0 To d - 1
            Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "  D{0}: {1,14:F8}", c + 1, means(c)))
        Next

        Console.WriteLine()
        Console.WriteLine("Principal components / eigenvalues / explained variance contribution:")
        Console.WriteLine("  Comp   Eigenvalue     Contribution   Cumulative")
        Dim cumulative As Double = 0.0
        For j As Integer = 0 To k - 1
            cumulative += explained(j)
            Console.WriteLine(String.Format(CultureInfo.InvariantCulture,
                                            "  PC{0}   {1,12:F8}   {2,12:F8}   {3,12:F8}",
                                            j + 1, eigenvalues(j), explained(j), cumulative))
        Next

        Console.WriteLine()
        Console.WriteLine("Loadings (principal component directions, PC rows x D features):")
        For j As Integer = 0 To k - 1
            Dim parts As New System.Text.StringBuilder()
            For c As Integer = 0 To d - 1
                If c > 0 Then parts.Append("  ")
                parts.Append(String.Format(CultureInfo.InvariantCulture, "{0,10:F8}", loadings(j * d + c)))
            Next
            Console.WriteLine("  PC" & (j + 1) & ": " & parts.ToString())
        Next

        ' ---------------------------------------------------------------
        ' 4. Report PCA scores (2D reduction using PC1, PC2) and full scores
        ' ---------------------------------------------------------------
        Console.WriteLine()
        Console.WriteLine("First 8 PCA scores (2D projection: PC1, PC2) and class:")
        Console.WriteLine("  #   PC1 (score1)   PC2 (score2)   Class")
        For i As Integer = 0 To Math.Min(7, n - 1)
            Console.WriteLine(String.Format(CultureInfo.InvariantCulture,
                                            "  {0,-2} {1,12:F8} {2,12:F8}   {3}",
                                            i + 1, scores(i * k), scores(i * k + 1), classLabels(i)))
        Next

        ' ---------------------------------------------------------------
        ' 5. Self-checks: known Iris PCA ratios, variance identities, orthogonality
        ' ---------------------------------------------------------------
        Dim expectedRatios As Double() = {0.92461872, 0.05306648, 0.01710261, 0.00521218}
        For j As Integer = 0 To k - 1
            Check("explained ratio PC" & (j + 1) & " ~= " & expectedRatios(j).ToString("F8", CultureInfo.InvariantCulture),
                  Math.Abs(explained(j) - expectedRatios(j)) < 0.0005)
        Next
        Check("explained ratios sum to 1", Math.Abs(cumulative - 1.0) < 1E-10)

        ' Known Iris loading vector for PC1 (matches the scalar AXIOM PCA demo).
        Dim expectedPc1 As Double() = {0.36138659, -0.08452251, 0.85667061, 0.3582892}
        For c As Integer = 0 To d - 1
            Check("PC1 loading D" & (c + 1) & " ~= " & expectedPc1(c).ToString("F8", CultureInfo.InvariantCulture),
                  Math.Abs(loadings(c) - expectedPc1(c)) < 0.0005)
        Next

        ' Total variance = sum eigenvalues = sum of feature variances.
        Dim totalEigen As Double = 0.0
        Dim totalFeatureVar As Double = 0.0
        For j As Integer = 0 To k - 1
            totalEigen += eigenvalues(j)
        Next
        For c As Integer = 0 To d - 1
            Dim varSum As Double = 0.0
            For i As Integer = 0 To n - 1
                Dim dx = data(i * d + c) - means(c)
                varSum += dx * dx
            Next
            totalFeatureVar += varSum / CDbl(n)
        Next
        Check("sum(eigenvalues) == total feature variance", Math.Abs(totalEigen - totalFeatureVar) < 1E-8)

        ' Eigendecomposition sanity: loadings are orthonormal (L * L^T = I).
        For a As Integer = 0 To k - 1
            For b As Integer = 0 To k - 1
                Dim dot As Double = 0.0
                For c As Integer = 0 To d - 1
                    dot += loadings(a * d + c) * loadings(b * d + c)
                Next
                Dim expected = If(a = b, 1.0, 0.0)
                Check("loadings orthonormal (" & a & "," & b & ")", Math.Abs(dot - expected) < 1E-8)
            Next
        Next

        ' Scores are centered and each component's variance equals its eigenvalue.
        For j As Integer = 0 To k - 1
            Dim scoreMean As Double = 0.0
            Dim scoreVar As Double = 0.0
            For i As Integer = 0 To n - 1
                scoreMean += scores(i * k + j)
            Next
            scoreMean /= CDbl(n)
            For i As Integer = 0 To n - 1
                Dim ds = scores(i * k + j) - scoreMean
                scoreVar += ds * ds
            Next
            scoreVar /= CDbl(n)
            Check("score mean ~= 0 for PC" & (j + 1), Math.Abs(scoreMean) < 1E-8)
            Check("score variance == eigenvalue for PC" & (j + 1), Math.Abs(scoreVar - eigenvalues(j)) < 1E-7)
        Next

        Console.WriteLine()
        Console.WriteLine("PCA SIMD demo checks: " & _checks & ", failures: " & _failures)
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
