Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Globalization
Imports System.IO
Imports Axiom.Demo.DataFrame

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

        Console.WriteLine("AXIOM DataFrame BCL demo (via AXIOM DataFrameDemo project API)")
        Console.WriteLine("Dataset: " & Path.GetFullPath(csvPath))

        ' 1. DataFrame metadata parsed from bezdekIris.csv via Axiom.BCL.Csv + Axiom.BCL.DataFrame.
        Check("nrow = 150", DataFrameDemoInterop.df_demo_nrow(csvPath) = 150L)
        Check("ncol = 6", DataFrameDemoInterop.df_demo_ncol(csvPath) = 6L)
        Check("colnames", DataFrameDemoInterop.df_demo_colnames(csvPath) = "|D1|D2|D3|D4|class")
        Check("column index D1 = 1", DataFrameDemoInterop.df_demo_col_index(csvPath, "D1") = 1L)
        Check("column index class = 5", DataFrameDemoInterop.df_demo_col_index(csvPath, "class") = 5L)
        Check("missing column index = -1", DataFrameDemoInterop.df_demo_col_index(csvPath, "missing") = -1L)

        ' 2. Cell access by index and by name.
        Check("cell(0,0) = Iris-setosa", DataFrameDemoInterop.df_demo_cell(csvPath, 0L, 0L) = "Iris-setosa")
        Check("cell(0,1) = 5.1", DataFrameDemoInterop.df_demo_cell(csvPath, 0L, 1L) = "5.1")
        Check("cell(1,0) = Iris-setosa", DataFrameDemoInterop.df_demo_cell(csvPath, 1L, 0L) = "Iris-setosa")
        Check("cell_by_name(1, D3) = 1.4", DataFrameDemoInterop.df_demo_cell_by_name(csvPath, 1L, "D3") = "1.4")
        Check("cell_by_name(149, class) = Iris-virginica", DataFrameDemoInterop.df_demo_cell_by_name(csvPath, 149L, "class") = "Iris-virginica")
        Check("cell(149,5) = Iris-virginica", DataFrameDemoInterop.df_demo_cell(csvPath, 149L, 5L) = "Iris-virginica")

        ' 3. Numeric summaries over DataFrame columns.
        CheckClose("mean D1", DataFrameDemoInterop.df_demo_col_mean(csvPath, 1L), 5.843333333333333)
        CheckClose("mean D2", DataFrameDemoInterop.df_demo_col_mean(csvPath, 2L), 3.057333333333333)
        CheckClose("mean D3", DataFrameDemoInterop.df_demo_col_mean(csvPath, 3L), 3.758)
        CheckClose("mean D4", DataFrameDemoInterop.df_demo_col_mean(csvPath, 4L), 1.1993333333333336)
        CheckClose("sum D1", DataFrameDemoInterop.df_demo_col_sum(csvPath, 1L), 876.5)

        ' 4. df_filter: select rows of one class and copy 4 feature columns to a double array.
        Dim expectedClassMeans As Double()() = {
            New Double() {5.006, 3.428, 1.462, 0.246},
            New Double() {5.936, 2.77, 4.26, 1.326},
            New Double() {6.588, 2.974, 5.552, 2.026}
        }
        Dim classNames As String() = {"Iris-setosa", "Iris-versicolor", "Iris-virginica"}
        For cls As Integer = 0 To 2
            Dim buf(50 * 4 - 1) As Double
            Dim count = DataFrameDemoInterop.df_demo_filter_class(csvPath, classNames(cls), buf, 50L)
            Check("filter " & classNames(cls) & " rows = 50", count = 50L)
            Dim means(3) As Double
            For i As Integer = 0 To 49
                For c As Integer = 0 To 3
                    means(c) += buf(i * 4 + c)
                Next
            Next
            For c As Integer = 0 To 3
                means(c) /= 50.0
                CheckClose("filter " & classNames(cls) & " mean D" & (c + 1), means(c), expectedClassMeans(cls)(c))
            Next
        Next
        Dim setosaBuf(50 * 4 - 1) As Double
        DataFrameDemoInterop.df_demo_filter_class(csvPath, "Iris-setosa", setosaBuf, 50L)
        CheckClose("setosa row 1 D1", setosaBuf(0), 5.1)
        CheckClose("setosa row 1 D4", setosaBuf(3), 0.2)
        CheckClose("setosa row 50 D1", setosaBuf(49 * 4), 5.0)

        ' 5. df_select: select columns by comma-separated names.
        Dim selBuf(150 * 2 - 1) As Double
        Dim selWritten = DataFrameDemoInterop.df_demo_select_features(csvPath, "D1,D4", selBuf, 150L)
        Check("select D1,D4 writes 300 values", selWritten = 300L)
        CheckClose("select row 1 D1", selBuf(0), 5.1)
        CheckClose("select row 1 D4", selBuf(1), 0.2)
        CheckClose("select row 2 D1", selBuf(2), 4.9)
        CheckClose("select row 2 D4", selBuf(3), 0.2)
        CheckClose("select row 150 D1", selBuf(149 * 2), 5.9)
        CheckClose("select row 150 D4", selBuf(149 * 2 + 1), 1.8)

        ' 6. df_arrange: numeric sorting (stable) descending/ascending.
        Dim sortedBuf(9) As Double
        Dim arranged = DataFrameDemoInterop.df_demo_arrange_col(csvPath, 1L, True, 1L, sortedBuf, 5L)
        Check("arrange returns 5 rows", arranged = 5L)
        CheckClose("arrange D1 desc [0] = 7.9", sortedBuf(0), 7.9)
        CheckClose("arrange D1 desc [1] = 7.7", sortedBuf(1), 7.7)
        CheckClose("arrange D1 desc [4] = 7.7", sortedBuf(4), 7.7)
        Dim ascBuf(4) As Double
        DataFrameDemoInterop.df_demo_arrange_col(csvPath, 1L, False, 4L, ascBuf, 5L)
        CheckClose("arrange D4 asc by D1 [0] = 0.1", ascBuf(0), 0.1)
        CheckClose("arrange D4 asc by D1 [4] = 0.3", ascBuf(4), 0.3)

        ' 7. df_group_count: grouping summary serialized as a derived DataFrame CSV text.
        Dim groupCountCsv = DataFrameDemoInterop.df_demo_group_count_csv(csvPath, 5L)
        Check("group_count csv", groupCountCsv.Replace(vbCrLf, vbLf) =
              "class,count" & vbLf & "Iris-setosa,50" & vbLf & "Iris-versicolor,50" & vbLf & "Iris-virginica,50" & vbLf)

        ' 8. df_group_mean_f64: per-class means over D1 and D4 as derived DataFrame CSV text.
        CheckGroupMeans("group_mean D1", DataFrameDemoInterop.df_demo_group_mean_csv(csvPath, 5L, 1L),
                        New Double() {5.006, 5.936, 6.588})
        CheckGroupMeans("group_mean D4", DataFrameDemoInterop.df_demo_group_mean_csv(csvPath, 5L, 4L),
                        New Double() {0.246, 1.326, 2.026})

        ' 9. DataFrame CSV write + re-read roundtrip (derived frame equality remains structural).
        Dim tmpFile As String = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(csvPath)), "dataframe_roundtrip_" & Guid.NewGuid().ToString("N") & ".csv")
        Try
            Dim rt = DataFrameDemoInterop.df_demo_roundtrip(csvPath, tmpFile)
            Check("df_to_csv/df_from_csv roundtrip", rt = True)
            Check("roundtrip file exists", File.Exists(tmpFile))
            If File.Exists(tmpFile) Then
                Dim lines = File.ReadAllLines(tmpFile)
                Check("roundtrip rows = 151", lines.Length = 151)
                Check("roundtrip header", lines(0) = ",D1,D2,D3,D4,class")
                Check("roundtrip row 1", lines(1) = "Iris-setosa,5.1,3.5,1.4,0.2,Iris-setosa")
                Check("roundtrip last row", lines(150) = "Iris-virginica,5.9,3,5.1,1.8,Iris-virginica")
            End If
        Finally
            If File.Exists(tmpFile) Then File.Delete(tmpFile)
        End Try

        ' 10. Constructor/manipulation self-check (mutate/rename/drop/sort/filter/select/head/slice/CSV text).
        Check("DataFrame operations self-check", DataFrameDemoInterop.df_demo_operations_selfcheck() = True)

        Console.WriteLine()
        Console.WriteLine("DataFrame demo checks: " & _checks & ", failures: " & _failures)
        If _failures > 0 Then Environment.Exit(1)
    End Sub

    Private Sub CheckGroupMeans(name As String, csvText As String, expected As Double())
        Dim lines = csvText.Replace(vbCrLf, vbLf).TrimEnd(ControlChars.Lf).Split(ControlChars.Lf)
        Check(name & " header", lines.Length >= 1 AndAlso lines(0) = "class,mean")
        Check(name & " group count = 3", lines.Length = 4)
        If lines.Length = 4 Then
            Dim expectedNames As String() = {"Iris-setosa", "Iris-versicolor", "Iris-virginica"}
            For i As Integer = 0 To 2
                Dim parts = lines(i + 1).Split(","c)
                Check(name & " group name " & (i + 1), parts.Length = 2 AndAlso parts(0) = expectedNames(i))
                Dim actual As Double = 0.0
                If parts.Length = 2 Then actual = Double.Parse(parts(1), CultureInfo.InvariantCulture)
                CheckClose(name & " " & expectedNames(i), actual, expected(i))
            Next
        End If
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
