Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Globalization
Imports System.IO
Imports Axiom.Test.Csv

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

        Console.WriteLine("AXIOM CSV BCL demo (via AXIOM test project API)")
        Console.WriteLine("Dataset: " & Path.GetFullPath(csvPath))

        ' 1. AXIOM project API uses Axiom.BCL.Csv static library functions to parse the CSV file.
        Dim rowCount = CsvTestInterop.csv_test_row_count(csvPath)
        Dim colCount = CsvTestInterop.csv_test_col_count(csvPath)
        Check("rows = 151 (header + 150 iris samples)", rowCount = 151L)
        Check("columns = 6 (sample + D1..D4 + class)", colCount = 6L)
        Check("header line", CsvTestInterop.csv_test_header_line(csvPath) = "|D1|D2|D3|D4|class")
        Check("header D1 column index = 1", CsvTestInterop.csv_test_column_index(csvPath, "D1") = 1L)
        Check("header class column index = 5", CsvTestInterop.csv_test_column_index(csvPath, "class") = 5L)
        Check("missing column index = -1", CsvTestInterop.csv_test_column_index(csvPath, "missing") = -1L)

        ' 2. Cell-level checks.
        Check("cell(0,0) is empty sample name", CsvTestInterop.csv_test_cell(csvPath, 0L, 0L) = "")
        Check("cell(0,4) is D4", CsvTestInterop.csv_test_cell(csvPath, 0L, 4L) = "D4")
        Check("cell(1,0) row name", CsvTestInterop.csv_test_cell(csvPath, 1L, 0L) = "Iris-setosa")
        Check("cell(1,1) sepal length", CsvTestInterop.csv_test_cell(csvPath, 1L, 1L) = "5.1")
        Check("cell(2,1) integer-like float kept as text", CsvTestInterop.csv_test_cell(csvPath, 2L, 1L) = "4.9")
        Check("cell(2,2) text '3' preserved", CsvTestInterop.csv_test_cell(csvPath, 2L, 2L) = "3")
        Check("cell(150,2) last row sepal width", CsvTestInterop.csv_test_cell(csvPath, 150L, 2L) = "3")
        Check("cell(150,5) last class", CsvTestInterop.csv_test_cell(csvPath, 150L, 5L) = "Iris-virginica")

        ' 3. Numeric conversion via AXIOM BCL rows: read the 4 feature columns into a flat Double array.
        Dim features(150 * 4 - 1) As Double
        Dim written = CsvTestInterop.csv_test_iris_features(csvPath, features, 150L)
        Check("iris features rows written = 150", written = 150L)
        CheckClose("row 1 D1 = 5.1", features(0), 5.1)
        CheckClose("row 1 D2 = 3.5", features(1), 3.5)
        CheckClose("row 1 D3 = 1.4", features(2), 1.4)
        CheckClose("row 1 D4 = 0.2", features(3), 0.2)
        CheckClose("row 2 D1 = 4.9", features(4), 4.9)
        CheckClose("row 2 D2 = 3.0", features(5), 3.0)
        CheckClose("row 150 D1 = 5.9", features(149 * 4 + 0), 5.9)
        CheckClose("row 150 D2 = 3.0", features(149 * 4 + 1), 3.0)
        CheckClose("row 150 D3 = 5.1", features(149 * 4 + 2), 5.1)
        CheckClose("row 150 D4 = 1.8", features(149 * 4 + 3), 1.8)

        ' Feature means (same values as the PCA demo dataset description).
        Dim means(3) As Double
        For i As Integer = 0 To 149
            For c As Integer = 0 To 3
                means(c) += features(i * 4 + c)
            Next
        Next
        For c As Integer = 0 To 3
            means(c) /= 150.0
        Next
        CheckClose("mean D1 = 5.84333333", means(0), 5.843333333333333)
        CheckClose("mean D2 = 3.05733333", means(1), 3.057333333333333)
        CheckClose("mean D3 = 3.758", means(2), 3.758)
        CheckClose("mean D4 = 1.19933333", means(3), 1.1993333333333336)

        ' 4. Class distribution computed by AXIOM group_by on BCL-parsed rows.
        Dim classCounts = CsvTestInterop.csv_test_iris_class_counts(csvPath)
        Check("class counts", classCounts = "Iris-setosa=50;Iris-versicolor=50;Iris-virginica=50")

        ' 5. File write + re-read roundtrip through the BCL csv_write_file/csv_read_file API.
        Dim tmpFile As String = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(csvPath)), "axiom_bcl_csv_roundtrip_" & Guid.NewGuid().ToString("N") & ".csv")
        Try
            Dim rt = CsvTestInterop.csv_test_roundtrip(csvPath, tmpFile)
            Check("csv_read_file/csv_write_file roundtrip equals parsed table", rt = True)
            Check("roundtrip file exists", File.Exists(tmpFile))
            If File.Exists(tmpFile) Then
                Dim lines = File.ReadAllLines(tmpFile)
                Check("roundtrip rows = 151", lines.Length = 151)
                Check("roundtrip header", lines(0) = ",D1,D2,D3,D4,class")
                Check("roundtrip last row", lines(150) = "Iris-virginica,5.9,3,5.1,1.8,Iris-virginica")
            End If
        Finally
            If File.Exists(tmpFile) Then File.Delete(tmpFile)
        End Try

        ' 6. BCL parser/encoder self-checks (quoted fields, escaped quotes, embedded newlines, custom delimiter).
        Check("csv BCL self-check", CsvTestInterop.csv_test_bcl_selfcheck() = True)

        Console.WriteLine()
        Console.WriteLine("CSV BCL test checks: " & _checks & ", failures: " & _failures)
        If _failures > 0 Then Environment.Exit(1)
    End Sub

    Private Sub Check(name As String, condition As Boolean)
        _checks += 1
        If Not condition Then
            _failures += 1
            Console.WriteLine("FAIL: " & name)
        End If
    End Sub

    Private Sub CheckClose(name As String, actual As Double, expected As Double)
        _checks += 1
        If Double.IsNaN(actual) OrElse Math.Abs(actual - expected) > 1.0E-9 Then
            _failures += 1
            Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "FAIL: {0} actual={1:R} expected={2:R}", name, actual, expected))
        End If
    End Sub
End Module
