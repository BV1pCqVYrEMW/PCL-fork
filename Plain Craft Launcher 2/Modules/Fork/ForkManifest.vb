Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>
''' Fork 实验室：可复现实例清单校验结果。
''' </summary>
Public Class ForkManifestVerifyResult
    Public Property ManifestName As String = ""
    Public Property TotalExpected As Integer = 0
    Public Property Missing As New List(Of String)
    Public Property Modified As New List(Of String)
    Public Property Extra As New List(Of String)
    Public Property Errors As New List(Of String)

    Public ReadOnly Property IsConsistent As Boolean
        Get
            Return Errors.Count = 0 AndAlso Missing.Count = 0 AndAlso Modified.Count = 0 AndAlso Extra.Count = 0
        End Get
    End Property

    Public Function ToSummary() As String
        Dim Builder As New StringBuilder()
        Builder.AppendLine($"实例清单：{If(String.IsNullOrWhiteSpace(ManifestName), "（未知）", ManifestName)}")
        Builder.AppendLine($"预期文件：{TotalExpected} 个，缺失：{Missing.Count}，变更：{Modified.Count}，额外：{Extra.Count}，错误：{Errors.Count}")
        If Missing.Count > 0 Then
            Builder.AppendLine("缺失文件：" & String.Join("、", Missing.Take(8)) & If(Missing.Count > 8, " 等", ""))
        End If
        If Modified.Count > 0 Then
            Builder.AppendLine("内容变更：" & String.Join("、", Modified.Take(8)) & If(Modified.Count > 8, " 等", ""))
        End If
        If Extra.Count > 0 Then
            Builder.AppendLine("额外文件：" & String.Join("、", Extra.Take(8)) & If(Extra.Count > 8, " 等", ""))
        End If
        For Each ErrorText In Errors
            Builder.AppendLine("错误：" & ErrorText)
        Next
        Builder.AppendLine(If(IsConsistent, "校验结果：一致，可复现", "校验结果：不一致，需要补齐或重新导出"))
        Return Builder.ToString()
    End Function
End Class

Public Module ForkManifest

    Public Const ForkManifestFormat As String = "pcl-fork-instance-manifest"
    Public Const ForkManifestFormatVersion As Integer = 1
    Private Const MaxManifestMetadataBytes As Long = 4L * 1024 * 1024

    Private Function ForkManifestTrim(DirectoryPath As String) As String
        If String.IsNullOrWhiteSpace(DirectoryPath) Then Return ""
        Return DirectoryPath.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
    End Function

    Private Function ForkManifestEnumerateGameFiles(GameDirectory As String) As List(Of KeyValuePair(Of String, String))
        ' 返回 相对路径（统一用 /）→ 绝对路径
        Dim Result As New List(Of KeyValuePair(Of String, String))
        If Not Directory.Exists(GameDirectory) Then Return Result
        Dim Root = ForkManifestTrim(GameDirectory)
        Dim ModsDir = Path.Combine(Root, "mods")
        If Directory.Exists(ModsDir) Then
            Try
                For Each FilePath In Directory.GetFiles(ModsDir, "*.jar", SearchOption.TopDirectoryOnly)
                    Result.Add(New KeyValuePair(Of String, String)("mods/" & Path.GetFileName(FilePath), FilePath))
                Next
            Catch
            End Try
        End If
        Dim ConfigDir = Path.Combine(Root, "config")
        If Directory.Exists(ConfigDir) Then
            Try
                For Each FilePath In Directory.GetFiles(ConfigDir, "*", SearchOption.AllDirectories)
                    Dim Relative = "config/" & FilePath.Substring(ConfigDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace("\", "/")
                    Result.Add(New KeyValuePair(Of String, String)(Relative, FilePath))
                Next
            Catch
            End Try
        End If
        For Each SettingName In {"options.txt", "servers.dat"}
            Dim SettingPath = Path.Combine(Root, SettingName)
            If File.Exists(SettingPath) Then Result.Add(New KeyValuePair(Of String, String)(SettingName, SettingPath))
        Next
        Return Result.OrderBy(Function(Pair) Pair.Key, StringComparer.OrdinalIgnoreCase).ToList()
    End Function

    Private Function ForkManifestEnumerateVersionFiles(VersionDirectory As String) As List(Of KeyValuePair(Of String, String))
        Dim Result As New List(Of KeyValuePair(Of String, String))
        If Not Directory.Exists(VersionDirectory) Then Return Result
        Try
            For Each FilePath In Directory.GetFiles(VersionDirectory, "*", SearchOption.TopDirectoryOnly)
                Dim Name = Path.GetFileName(FilePath)
                If Name.StartsWith(".", StringComparison.Ordinal) Then Continue For
                Result.Add(New KeyValuePair(Of String, String)(Name, FilePath))
            Next
        Catch
        End Try
        Return Result.OrderBy(Function(Pair) Pair.Key, StringComparer.OrdinalIgnoreCase).ToList()
    End Function

    Private Function ForkManifestFileEntry(RelativePath As String, FilePath As String, Role As String) As JObject
        Dim Entry As New JObject()
        Entry("path") = RelativePath.Replace("\", "/")
        Dim Size = -1L
        Try
            If File.Exists(FilePath) Then Size = New FileInfo(FilePath).Length
        Catch
        End Try
        Entry("size") = Size
        Dim Hash = If(Size >= 0, ForkComputeSha256(FilePath), "")
        Entry("sha256") = Hash
        If Not String.IsNullOrWhiteSpace(Role) Then Entry("role") = Role
        Return Entry
    End Function

    Private Function ForkManifestMinecraftInfo(VersionDirectory As String, Name As String, ByRef InheritsFrom As String) As String
        InheritsFrom = ""
        Dim JsonPath = Path.Combine(VersionDirectory, Name & ".json")
        If Not File.Exists(JsonPath) Then Return ""
        Try
            If New FileInfo(JsonPath).Length > MaxManifestMetadataBytes Then Return Name
            Dim Text = File.ReadAllText(JsonPath, Encoding.UTF8)
            Dim IdMatch = Regex.Match(Text, """id""\s*:\s*""([^""]*)""")
            Dim InheritMatch = Regex.Match(Text, """inheritsFrom""\s*:\s*""([^""]*)""")
            If InheritMatch.Success Then InheritsFrom = InheritMatch.Groups(1).Value
            If IdMatch.Success Then Return IdMatch.Groups(1).Value
        Catch
        End Try
        Return Name
    End Function

    ''' <summary>为实例生成可复现实例清单（JSON 字符串）。</summary>
    Public Function ForkManifestExport(InstanceDirectory As String, GameDirectory As String, Optional OutputPath As String = Nothing) As String
        Dim VersionRoot = ForkManifestTrim(InstanceDirectory)
        Dim GameRoot = ForkManifestTrim(GameDirectory)
        If VersionRoot.Length = 0 OrElse Not Directory.Exists(VersionRoot) Then
            Throw New DirectoryNotFoundException("实例目录不存在：" & VersionRoot)
        End If
        If GameRoot.Length = 0 Then GameRoot = ForkHealthInferGameDirectory(VersionRoot)
        Dim Name = Path.GetFileName(VersionRoot)
        Dim InheritsFrom As String = ""
        Dim MinecraftVersion = ForkManifestMinecraftInfo(VersionRoot, Name, InheritsFrom)

        Dim Root As New JObject()
        Root("format") = ForkManifestFormat
        Root("formatVersion") = ForkManifestFormatVersion
        Root("name") = Name
        Root("minecraftVersion") = MinecraftVersion
        If Not String.IsNullOrWhiteSpace(InheritsFrom) Then Root("inheritsFrom") = InheritsFrom
        Root("exportedAt") = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")

        Dim VersionArray As New JArray()
        For Each Pair In ForkManifestEnumerateVersionFiles(VersionRoot)
            Dim Role = If(Pair.Key.EndsWith(".json", StringComparison.OrdinalIgnoreCase), "version-json",
                      If(Pair.Key.EndsWith(".jar", StringComparison.OrdinalIgnoreCase), "version-jar", "version-file"))
            VersionArray.Add(ForkManifestFileEntry(Pair.Key, Pair.Value, Role))
        Next
        Root("versionFiles") = VersionArray

        Dim GameArray As New JArray()
        For Each Pair In ForkManifestEnumerateGameFiles(GameRoot)
            Dim Role = If(Pair.Key.StartsWith("mods/", StringComparison.OrdinalIgnoreCase), "mod",
                      If(Pair.Key.StartsWith("config/", StringComparison.OrdinalIgnoreCase), "config", "settings"))
            GameArray.Add(ForkManifestFileEntry(Pair.Key, Pair.Value, Role))
        Next
        Root("gameFiles") = GameArray
        Root("totalFiles") = VersionArray.Count + GameArray.Count

        Dim Json = Root.ToString(Formatting.Indented)
        If Not String.IsNullOrWhiteSpace(OutputPath) Then
            Dim Parent = Path.GetDirectoryName(OutputPath)
            If Not String.IsNullOrWhiteSpace(Parent) Then Directory.CreateDirectory(Parent)
            File.WriteAllText(OutputPath, Json, New UTF8Encoding(False))
        End If
        Return Json
    End Function

    Private Function ForkManifestSafeResolve(RootDirectory As String, RelativePath As String, ByRef FullPath As String) As Boolean
        FullPath = ""
        If String.IsNullOrWhiteSpace(RelativePath) Then Return False
        Dim Normalized = RelativePath.Replace("\", "/").Trim()
        If Normalized.StartsWith("/", StringComparison.Ordinal) OrElse Normalized.Contains(":") Then Return False
        If Normalized.Split("/"c).Any(Function(Part) Part = "..") Then Return False
        Try
            Dim RootFull = Path.GetFullPath(RootDirectory).TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar
            Dim Candidate = Path.GetFullPath(Path.Combine(RootDirectory, Normalized.Replace("/", Path.DirectorySeparatorChar.ToString())))
            If Not Candidate.StartsWith(RootFull, StringComparison.OrdinalIgnoreCase) Then Return False
            FullPath = Candidate
            Return True
        Catch
            Return False
        End Try
    End Function

    ''' <summary>校验目标实例是否符合清单描述，返回缺失/变更/额外文件清单。</summary>
    Public Function ForkManifestVerify(ManifestJson As String, InstanceDirectory As String, GameDirectory As String) As ForkManifestVerifyResult
        Dim Result As New ForkManifestVerifyResult()
        Dim VersionRoot = ForkManifestTrim(InstanceDirectory)
        Dim GameRoot = ForkManifestTrim(GameDirectory)
        If GameRoot.Length = 0 AndAlso VersionRoot.Length > 0 Then GameRoot = ForkHealthInferGameDirectory(VersionRoot)
        Dim Root As JObject
        Try
            Root = JObject.Parse(ManifestJson)
        Catch ex As Exception
            Result.Errors.Add("清单不是有效 JSON：" & ex.Message)
            Return Result
        End Try
        If If(Root("format")?.ToString, "") <> ForkManifestFormat Then
            Result.Errors.Add("清单 format 字段不匹配")
            Return Result
        End If
        Dim FormatVersion = 0
        Integer.TryParse(If(Root("formatVersion")?.ToString, ""), FormatVersion)
        If FormatVersion <> ForkManifestFormatVersion Then
            Result.Errors.Add($"不支持的清单版本：{If(Root("formatVersion")?.ToString, "")}")
            Return Result
        End If
        If Not Directory.Exists(VersionRoot) Then Result.Errors.Add("实例目录不存在")
        If Not Directory.Exists(GameRoot) Then Result.Errors.Add("游戏目录不存在")
        If Result.Errors.Count > 0 Then Return Result
        Result.ManifestName = If(Root("name")?.ToString, Path.GetFileName(VersionRoot))

        Dim ExpectedGame As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim VersionArray = TryCast(Root("versionFiles"), JArray)
        If VersionArray Is Nothing Then
            Result.Errors.Add("清单缺少 versionFiles 数组")
        Else
            For Each EntryToken In VersionArray
                Dim Entry = TryCast(EntryToken, JObject)
                If Entry Is Nothing Then
                    Result.Errors.Add("versionFiles 中存在非对象条目")
                    Continue For
                End If
                Dim Relative = If(Entry("path")?.ToString, "")
                Result.TotalExpected += 1
                Dim FullPath As String = ""
                If Not ForkManifestSafeResolve(VersionRoot, Relative, FullPath) Then
                    Result.Errors.Add("非法版本文件路径：" & Relative)
                    Continue For
                End If
                If Not File.Exists(FullPath) Then
                    Result.Missing.Add(Relative)
                    Continue For
                End If
                Dim ExpectedSize As Long = -1
                If Not Long.TryParse(If(Entry("size")?.ToString, ""), ExpectedSize) OrElse ExpectedSize < 0 Then
                    Result.Errors.Add("版本文件清单缺少有效 size 字段：" & Relative)
                    Continue For
                End If
                If New FileInfo(FullPath).Length <> ExpectedSize Then
                    Result.Modified.Add(Relative)
                    Continue For
                End If
                Dim ExpectedHash = ForkNormalizeSha256(If(Entry("sha256")?.ToString, ""))
                If ExpectedHash.Length <> 64 Then
                    Result.Errors.Add("版本文件清单缺少有效 sha256 字段：" & Relative)
                    Continue For
                End If
                If Not ForkVerifyFileSha256(FullPath, ExpectedHash) Then Result.Modified.Add(Relative)
            Next
        End If

        Dim GameArray = TryCast(Root("gameFiles"), JArray)
        If GameArray Is Nothing Then
            Result.Errors.Add("清单缺少 gameFiles 数组")
        Else
            For Each EntryToken In GameArray
                Dim Entry = TryCast(EntryToken, JObject)
                If Entry Is Nothing Then
                    Result.Errors.Add("gameFiles 中存在非对象条目")
                    Continue For
                End If
                Dim Relative = If(Entry("path")?.ToString, "").Replace("\", "/")
                Result.TotalExpected += 1
                If Not ExpectedGame.Add(Relative) Then
                    Result.Errors.Add("游戏文件清单包含重复路径：" & Relative)
                    Continue For
                End If
                Dim FullPath As String = ""
                If Not ForkManifestSafeResolve(GameRoot, Relative, FullPath) Then
                    Result.Errors.Add("非法游戏文件路径：" & Relative)
                    Continue For
                End If
                If Not File.Exists(FullPath) Then
                    Result.Missing.Add(Relative)
                    Continue For
                End If
                Dim ExpectedSize As Long = -1
                If Not Long.TryParse(If(Entry("size")?.ToString, ""), ExpectedSize) OrElse ExpectedSize < 0 Then
                    Result.Errors.Add("游戏文件清单缺少有效 size 字段：" & Relative)
                    Continue For
                End If
                If New FileInfo(FullPath).Length <> ExpectedSize Then
                    Result.Modified.Add(Relative)
                    Continue For
                End If
                Dim ExpectedHash = ForkNormalizeSha256(If(Entry("sha256")?.ToString, ""))
                If ExpectedHash.Length <> 64 Then
                    Result.Errors.Add("游戏文件清单缺少有效 sha256 字段：" & Relative)
                    Continue For
                End If
                If Not ForkVerifyFileSha256(FullPath, ExpectedHash) Then Result.Modified.Add(Relative)
            Next
        End If

        For Each Pair In ForkManifestEnumerateGameFiles(GameRoot)
            If Not ExpectedGame.Contains(Pair.Key) Then Result.Extra.Add(Pair.Key)
        Next
        Result.Extra = Result.Extra.OrderBy(Function(PathText) PathText, StringComparer.OrdinalIgnoreCase).ToList()
        Return Result
    End Function

    ''' <summary>将清单写入默认位置：实例目录\PCL\Fork\manifest.json。</summary>
    Public Function ForkManifestDefaultPath(InstanceDirectory As String) As String
        Return Path.Combine(ForkManifestTrim(InstanceDirectory), "PCL", "Fork", "manifest.json")
    End Function

End Module