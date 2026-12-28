Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.RegularExpressions

''' <summary>
''' Fork 实验室的通用检查结果条目。
''' </summary>
Public Class ForkCheckItem
    Public Property Level As String
    Public Property Message As String

    Public Sub New(Level As String, Message As String)
        Me.Level = Level
        Me.Message = Message
    End Sub

    Public Overrides Function ToString() As String
        Dim Tag As String
        Select Case If(Level, "").ToLowerInvariant()
            Case "error" : Tag = "[错误]"
            Case "warn" : Tag = "[警告]"
            Case "info" : Tag = "[信息]"
            Case Else : Tag = "[提示]"
        End Select
        Return Tag & " " & If(Message, "")
    End Function
End Class

Public Module ForkCore

    ''' <summary>转义 JSON 字符串内容，避免手写清单时注入非法字符。</summary>
    Public Function ForkJsonEscape(Value As String) As String
        If Value Is Nothing Then Return ""
        Dim Builder As New StringBuilder()
        For Each Ch As Char In Value
            Select Case Ch
                Case """"c
                    Builder.Append("\""")
                Case "\"c
                    Builder.Append("\\")
                Case ChrW(8)
                    Builder.Append("\b")
                Case ChrW(12)
                    Builder.Append("\f")
                Case ChrW(10)
                    Builder.Append("\n")
                Case ChrW(13)
                    Builder.Append("\r")
                Case ChrW(9)
                    Builder.Append("\t")
                Case Else
                    If AscW(Ch) < 32 Then
                        Builder.Append("\u").Append(AscW(Ch).ToString("x4"))
                    Else
                        Builder.Append(Ch)
                    End If
            End Select
        Next
        Return Builder.ToString()
    End Function

    ''' <summary>带大小上限的 UTF-8 文本读取，避免超大外部文件占满内存。</summary>
    Public Function ForkReadTextFileBounded(FilePath As String, MaxBytes As Long, ByRef ErrorText As String) As String
        ErrorText = ""
        Try
            If String.IsNullOrWhiteSpace(FilePath) OrElse Not File.Exists(FilePath) Then
                ErrorText = "文件不存在：" & If(FilePath, "")
                Return Nothing
            End If
            Dim Info As New FileInfo(FilePath)
            If Info.Length > MaxBytes Then
                ErrorText = $"文件过大（{Info.Length} 字节，上限 {MaxBytes} 字节）：{FilePath}"
                Return Nothing
            End If
            Return File.ReadAllText(FilePath, Encoding.UTF8)
        Catch ex As Exception
            ErrorText = "读取文件失败：" & ex.Message
            Return Nothing
        End Try
    End Function

    ''' <summary>从版本号文本中解析四段式版本号，失败返回 Nothing。</summary>
    Public Function ForkTryParseVersion(Text As String) As Version
        If String.IsNullOrWhiteSpace(Text) Then Return Nothing
        Dim Match = Regex.Match(Text, "\d+(?:\.\d+){1,3}")
        If Not Match.Success Then Return Nothing
        Try
            Dim Parsed = Version.Parse(Match.Value)
            Return New Version(Parsed.Major, Parsed.Minor, Math.Max(0, Parsed.Build), Math.Max(0, Parsed.Revision))
        Catch
            Return Nothing
        End Try
    End Function

    ''' <summary>将检查条目格式化为多行文本。</summary>
    Public Function ForkFormatChecks(Items As IEnumerable(Of ForkCheckItem)) As String
        If Items Is Nothing Then Return "（无检查结果）"
        Dim Lines As New List(Of String)
        For Each Item In Items
            If Item IsNot Nothing Then Lines.Add(Item.ToString())
        Next
        If Lines.Count = 0 Then Return "（无检查结果）"
        Return String.Join(Environment.NewLine, Lines)
    End Function

    '================ 1. 可信更新链 ================

    ''' <summary>计算文件的 SHA256（小写十六进制），文件不存在返回空字符串。</summary>
    Public Function ForkComputeSha256(FilePath As String) As String
        If String.IsNullOrWhiteSpace(FilePath) OrElse Not File.Exists(FilePath) Then Return ""
        Try
            Using Sha As SHA256 = SHA256.Create()
                Using Stream As FileStream = File.OpenRead(FilePath)
                    Dim Hash = Sha.ComputeHash(Stream)
                    Dim Builder As New StringBuilder(64)
                    For Each B As Byte In Hash
                        Builder.Append(B.ToString("x2"))
                    Next
                    Return Builder.ToString()
                End Using
            End Using
        Catch
            Return ""
        End Try
    End Function

    ''' <summary>规范化 SHA256 文本；格式非法返回空字符串。</summary>
    Public Function ForkNormalizeSha256(Value As String) As String
        If String.IsNullOrWhiteSpace(Value) Then Return ""
        Dim Normalized = Value.Trim().ToLowerInvariant()
        If Regex.IsMatch(Normalized, "^[0-9a-f]{64}$") Then Return Normalized
        Return ""
    End Function

    ''' <summary>校验文件 SHA256 是否与清单一致。</summary>
    Public Function ForkVerifyFileSha256(FilePath As String, Expected As String) As Boolean
        Dim Target = ForkNormalizeSha256(Expected)
        If Target.Length = 0 Then Return False
        Dim Actual = ForkComputeSha256(FilePath)
        If Actual.Length = 0 Then Return False
        Return String.Equals(Actual, Target, StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>校验 update.json 关键字段，兼容不含 sha256 的旧版清单。</summary>
    Public Function ForkValidateUpdateManifest(CurrentVersion As String, LatestVersion As String,
                                               VersionCode As Integer, ZipUrl As String, Channel As String,
                                               ReleaseSha256 As String, DebugSha256 As String) As List(Of ForkCheckItem)
        Dim Results As New List(Of ForkCheckItem)
        Dim Current As Version = ForkTryParseVersion(CurrentVersion)
        Dim Latest As Version = ForkTryParseVersion(LatestVersion)
        If Current Is Nothing Then Results.Add(New ForkCheckItem("error", "当前版本号格式无效：" & If(CurrentVersion, "")))
        If Latest Is Nothing Then Results.Add(New ForkCheckItem("error", "更新清单 version 字段格式无效：" & If(LatestVersion, "")))
        If Current IsNot Nothing AndAlso Latest IsNot Nothing AndAlso Latest.CompareTo(Current) < 0 Then
            Results.Add(New ForkCheckItem("warn", "更新清单版本低于当前版本，可能回滚或配置错误"))
        End If
        If VersionCode <= 0 Then Results.Add(New ForkCheckItem("error", "更新清单 versionCode 必须为正整数"))

        Dim Url = If(ZipUrl, "").Trim()
        Dim ParsedUrl As Uri = Nothing
        If Not Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) OrElse
           Not Uri.TryCreate(Url, UriKind.Absolute, ParsedUrl) OrElse
           Not String.Equals(ParsedUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) Then
            Results.Add(New ForkCheckItem("error", "更新清单 zipUrl 必须为合法 HTTPS 地址"))
        ElseIf Not String.Equals(ParsedUrl.Host, "github.com", StringComparison.OrdinalIgnoreCase) OrElse
               Not ParsedUrl.AbsolutePath.StartsWith("/BV1pCqVYrEMW/PCL-fork/releases", StringComparison.OrdinalIgnoreCase) Then
            Results.Add(New ForkCheckItem("error", "更新清单 zipUrl 必须指向本项目 GitHub Release 页面"))
        ElseIf Not String.IsNullOrEmpty(ParsedUrl.UserInfo) Then
            Results.Add(New ForkCheckItem("error", "更新清单 zipUrl 不允许包含用户凭据"))
        End If

        Dim NormalizedChannel = If(Channel, "").Trim().ToLowerInvariant()
        If NormalizedChannel.Length = 0 Then NormalizedChannel = "stable"
        If NormalizedChannel <> "stable" AndAlso NormalizedChannel <> "beta" AndAlso NormalizedChannel <> "dev" Then
            Results.Add(New ForkCheckItem("warn", "未知更新通道：" & Channel))
        End If

        Dim RawRelease = If(ReleaseSha256, "").Trim()
        If RawRelease.Length = 0 Then
            Results.Add(New ForkCheckItem("warn", "更新清单未提供 release SHA256（旧版清单兼容）"))
        ElseIf ForkNormalizeSha256(RawRelease).Length = 0 Then
            Results.Add(New ForkCheckItem("error", "更新清单 release SHA256 格式无效"))
        End If

        Dim RawDebug = If(DebugSha256, "").Trim()
        If RawDebug.Length = 0 Then
            Results.Add(New ForkCheckItem("warn", "更新清单未提供 debug SHA256（旧版清单兼容）"))
        ElseIf ForkNormalizeSha256(RawDebug).Length = 0 Then
            Results.Add(New ForkCheckItem("error", "更新清单 debug SHA256 格式无效"))
        End If

        If Results.Count = 0 Then Results.Add(New ForkCheckItem("info", "更新清单校验通过"))
        Return Results
    End Function

    Public Function ForkUpdateChannelOrDefault(Channel As String) As String
        Dim Normalized = If(Channel, "").Trim().ToLowerInvariant()
        If Normalized = "stable" OrElse Normalized = "beta" OrElse Normalized = "dev" Then Return Normalized
        Return "stable"
    End Function

End Module
