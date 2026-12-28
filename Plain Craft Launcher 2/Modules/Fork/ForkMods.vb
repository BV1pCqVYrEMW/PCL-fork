Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Text
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json.Linq

''' <summary>Mod 依赖声明。</summary>
Public Class ForkModDependency
    Public Property ModId As String = ""
    Public Property VersionRange As String = ""
    Public Property Mandatory As Boolean = True
    Public Property Kind As String = "required"
End Class

''' <summary>单个 Mod 的元数据。</summary>
Public Class ForkModInfo
    Public Property FileName As String = ""
    Public Property ModId As String = ""
    Public Property Name As String = ""
    Public Property Version As String = ""
    Public Property Loader As String = "unknown"
    Public Property Dependencies As New List(Of ForkModDependency)
    Public Property Conflicts As New List(Of String)
    Public Property Breaks As New List(Of String)
End Class

''' <summary>Mod 依赖图与冲突预检结果。</summary>
Public Class ForkModGraphResult
    Public Property Mods As New List(Of ForkModInfo)
    Public Property Issues As New List(Of ForkCheckItem)
    Public Property LoadOrder As New List(Of String)
    Public Property MissingDependencies As New List(Of String)
    Public Property ConflictsFound As New List(Of String)
    Public Property DuplicateIds As New List(Of String)

    Public ReadOnly Property ErrorCount As Integer
        Get
            Return Issues.Where(Function(Item) Item.Level = "error").Count()
        End Get
    End Property

    Public ReadOnly Property WarningCount As Integer
        Get
            Return Issues.Where(Function(Item) Item.Level = "warn").Count()
        End Get
    End Property

    Public ReadOnly Property IsHealthy As Boolean
        Get
            Return ErrorCount = 0
        End Get
    End Property

    Public Function ToSummary() As String
        Dim Builder As New StringBuilder()
        Builder.AppendLine($"已解析 Mod：{Mods.Count} 个；错误 {ErrorCount}，警告 {WarningCount}")
        If Mods.Count > 0 Then
            Builder.AppendLine("Mod 列表：" & String.Join("、", Mods.Select(Function(M) $"{If(String.IsNullOrWhiteSpace(M.ModId), M.FileName, M.ModId)}({M.Version})").Take(12)) & If(Mods.Count > 12, " 等", ""))
        End If
        If LoadOrder.Count > 0 Then
            Builder.AppendLine("建议加载顺序：" & String.Join(" → ", LoadOrder))
        End If
        If Issues.Count > 0 Then
            Builder.AppendLine()
            Builder.Append(ForkFormatChecks(Issues))
        Else
            Builder.AppendLine("未发现缺失依赖、重复 Mod 或已知冲突。")
        End If
        Return Builder.ToString()
    End Function
End Class

Public Module ForkMods

    Private ReadOnly ForkModsPlatformIds As String() = {"minecraft", "fabricloader", "fabric-loader", "quilt_loader", "quilt-loader", "forge", "neoforge", "java"}
    Private Const ForkModsPlatformKind As String = "platform"
    Private Const ForkModsMaxMetaBytes As Long = 4L * 1024 * 1024

    Private Function ForkModsIsPlatform(ModId As String) As Boolean
        If String.IsNullOrWhiteSpace(ModId) Then Return True
        Return ForkModsPlatformIds.Any(Function(Item) String.Equals(Item, ModId.Trim(), StringComparison.OrdinalIgnoreCase))
    End Function

    Private Function ForkModsReadEntryText(Archive As ZipArchive, EntryName As String) As String
        Try
            Dim Entry = Archive.Entries.FirstOrDefault(Function(Item) String.Equals(Item.FullName.Replace("\", "/"), EntryName, StringComparison.OrdinalIgnoreCase))
            If Entry Is Nothing Then Return Nothing
            If Entry.Length <= 0 OrElse Entry.Length > ForkModsMaxMetaBytes Then Return Nothing
            Using Stream = Entry.Open()
                Using Buffer As New MemoryStream()
                    Dim Chunk(8191) As Byte
                    Dim Total As Long = 0
                    While True
                        Dim ReadCount = Stream.Read(Chunk, 0, Chunk.Length)
                        If ReadCount <= 0 Then Exit While
                        Total += ReadCount
                        If Total > ForkModsMaxMetaBytes Then Return Nothing
                        Buffer.Write(Chunk, 0, ReadCount)
                    End While
                    Buffer.Position = 0
                    Using Reader As New StreamReader(Buffer, Encoding.UTF8, True)
                        Return Reader.ReadToEnd()
                    End Using
                End Using
            End Using
        Catch
            Return Nothing
        End Try
    End Function

    Private Function ForkModsReadFirstEntryText(Archive As ZipArchive, EntryNames As String()) As String
        For Each EntryName In EntryNames
            Dim Text = ForkModsReadEntryText(Archive, EntryName)
            If Not String.IsNullOrWhiteSpace(Text) Then Return Text
        Next
        Return Nothing
    End Function

    Private Function ForkModsParseFabric(Info As ForkModInfo, JsonText As String) As Boolean
        Try
            Dim Root = JObject.Parse(JsonText)
            Info.Loader = "fabric"
            Info.ModId = If(Root("id")?.ToString, "").Trim()
            Info.Name = If(Root("name")?.ToString, Info.ModId)
            Info.Version = If(Root("version")?.ToString, "").Trim()
            Dim Depends = TryCast(Root("depends"), JObject)
            If Depends IsNot Nothing Then
                For Each Prop In Depends.Properties()
                    If ForkModsIsPlatform(Prop.Name) Then Continue For
                    Info.Dependencies.Add(New ForkModDependency With {
                        .ModId = Prop.Name,
                        .VersionRange = Prop.Value?.ToString,
                        .Mandatory = True,
                        .Kind = "required"
                    })
                Next
            End If
            For Each OptionalSection In {"recommends", "suggests"}
                Dim OptionalNode = TryCast(Root(OptionalSection), JObject)
                If OptionalNode IsNot Nothing Then
                    For Each Prop In OptionalNode.Properties()
                        If ForkModsIsPlatform(Prop.Name) Then Continue For
                        Info.Dependencies.Add(New ForkModDependency With {
                            .ModId = Prop.Name,
                            .VersionRange = Prop.Value?.ToString,
                            .Mandatory = False,
                            .Kind = OptionalSection
                        })
                    Next
                End If
            Next
            Dim Conflicts = TryCast(Root("conflicts"), JObject)
            If Conflicts IsNot Nothing Then
                For Each Prop In Conflicts.Properties()
                    If Not ForkModsIsPlatform(Prop.Name) Then Info.Conflicts.Add(Prop.Name)
                Next
            End If
            Dim Breaks = TryCast(Root("breaks"), JObject)
            If Breaks IsNot Nothing Then
                For Each Prop In Breaks.Properties()
                    If Not ForkModsIsPlatform(Prop.Name) Then Info.Breaks.Add(Prop.Name)
                Next
            End If
            Return Info.ModId.Length > 0
        Catch
            Return False
        End Try
    End Function

    Private Function ForkModsParseForgeToml(Info As ForkModInfo, TomlText As String) As Boolean
        Info.Loader = "forge"
        Dim FirstDependencyIndex = TomlText.IndexOf("[[dependencies", StringComparison.OrdinalIgnoreCase)
        Dim MainPart = If(FirstDependencyIndex >= 0, TomlText.Substring(0, FirstDependencyIndex), TomlText)
        Dim IdMatch = Regex.Match(MainPart, "modId\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase)
        If Not IdMatch.Success Then Return False
        Info.ModId = IdMatch.Groups(1).Value.Trim()
        Dim NameMatch = Regex.Match(MainPart, "displayName\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase)
        Info.Name = If(NameMatch.Success, NameMatch.Groups(1).Value, Info.ModId)
        Dim VersionMatch = Regex.Match(MainPart, "(?:^|\n)\s*version\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase)
        Info.Version = If(VersionMatch.Success, VersionMatch.Groups(1).Value.Trim(), "")

        If FirstDependencyIndex >= 0 Then
            Dim DependencyPart = TomlText.Substring(FirstDependencyIndex)
            Dim Blocks = Regex.Split(DependencyPart, "(?=\[\[dependencies\.)")
            For Each Block In Blocks
                If Not Block.TrimStart().StartsWith("[[dependencies.", StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim DepId = Regex.Match(Block, "modId\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase)
                If Not DepId.Success Then Continue For
                Dim DepModId = DepId.Groups(1).Value.Trim()
                If ForkModsIsPlatform(DepModId) Then Continue For
                Dim MandatoryMatch = Regex.Match(Block, "mandatory\s*=\s*(true|false)", RegexOptions.IgnoreCase)
                Dim TypeMatch = Regex.Match(Block, "type\s*=\s*""(required|optional|incompatible|discouraged)""", RegexOptions.IgnoreCase)
                Dim Mandatory As Boolean = True
                If MandatoryMatch.Success Then Mandatory = String.Equals(MandatoryMatch.Groups(1).Value, "true", StringComparison.OrdinalIgnoreCase)
                If TypeMatch.Success Then
                    Dim DepType = TypeMatch.Groups(1).Value.ToLowerInvariant()
                    Mandatory = DepType = "required"
                    If DepType = "incompatible" Then Info.Conflicts.Add(DepModId)
                End If
                Dim RangeMatch = Regex.Match(Block, "versionRange\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase)
                Dim Range = If(RangeMatch.Success, RangeMatch.Groups(1).Value.Trim(), "")
                Info.Dependencies.Add(New ForkModDependency With {
                    .ModId = DepModId,
                    .VersionRange = Range,
                    .Mandatory = Mandatory,
                    .Kind = If(Mandatory, "required", "optional")
                })
            Next
        End If
        Return Info.ModId.Length > 0
    End Function

    Private Function ForkModsParseMcmodInfo(Info As ForkModInfo, JsonText As String) As Boolean
        Try
            Dim Token = JToken.Parse(JsonText)
            Dim Obj = TryCast(Token, JObject)
            If Obj Is Nothing Then
                Dim Array = TryCast(Token, JArray)
                If Array IsNot Nothing AndAlso Array.Count > 0 Then Obj = TryCast(Array(0), JObject)
            End If
            If Obj Is Nothing Then Return False
            Info.Loader = "forge-legacy"
            Info.ModId = If(Obj("modid")?.ToString, "").Trim()
            Info.Name = If(Obj("name")?.ToString, Info.ModId)
            Info.Version = If(Obj("version")?.ToString, "").Trim()
            Dim RequiredMods = TryCast(Obj("requiredMods"), JArray)
            If RequiredMods IsNot Nothing Then
                For Each TokenItem In RequiredMods
                    Dim Raw = If(TokenItem?.ToString, "").Trim()
                    If Raw.Length = 0 Then Continue For
                    Dim Parts = Raw.Split(New Char() {"@"c}, 2)
                    Dim DepId = Parts(0).Trim()
                    If ForkModsIsPlatform(DepId) Then Continue For
                    Info.Dependencies.Add(New ForkModDependency With {
                        .ModId = DepId,
                        .VersionRange = If(Parts.Length > 1, Parts(1).Trim(), ""),
                        .Mandatory = True,
                        .Kind = "required"
                    })
                Next
            End If
            Return Info.ModId.Length > 0
        Catch
            Return False
        End Try
    End Function

    ''' <summary>解析单个 Mod Jar 的元数据。</summary>
    Public Function ForkModsReadJar(JarPath As String) As ForkModInfo
        Dim Info As New ForkModInfo With {.FileName = Path.GetFileName(JarPath)}
        Try
            Using Archive As ZipArchive = ZipFile.OpenRead(JarPath)
                Dim FabricText = ForkModsReadEntryText(Archive, "fabric.mod.json")
                If Not String.IsNullOrWhiteSpace(FabricText) AndAlso ForkModsParseFabric(Info, FabricText) Then Return Info
                Dim ModsToml = ForkModsReadFirstEntryText(Archive, {"META-INF/mods.toml", "META-INF/neoforge.mods.toml"})
                If Not String.IsNullOrWhiteSpace(ModsToml) AndAlso ForkModsParseForgeToml(Info, ModsToml) Then Return Info
                Dim McmodInfo = ForkModsReadEntryText(Archive, "mcmod.info")
                If Not String.IsNullOrWhiteSpace(McmodInfo) AndAlso ForkModsParseMcmodInfo(Info, McmodInfo) Then Return Info
            End Using
        Catch
        End Try
        If String.IsNullOrWhiteSpace(Info.ModId) Then Info.ModId = ""
        Info.Name = If(String.IsNullOrWhiteSpace(Info.Name), Path.GetFileNameWithoutExtension(JarPath), Info.Name)
        Return Info
    End Function

    Private Function ForkModsVersionParts(VersionText As String) As List(Of Integer)
        Dim Parts As New List(Of Integer)
        If String.IsNullOrWhiteSpace(VersionText) Then Return Parts
        For Each Match In Regex.Matches(VersionText, "\d+")
            Dim Value = 0
            If Integer.TryParse(Match.Value, Value) Then Parts.Add(Value)
            If Parts.Count >= 8 Then Exit For
        Next
        Return Parts
    End Function

    ''' <summary>比较两个版本号：A 大于 B 返回正数，小于返回负数。</summary>
    Public Function ForkModsCompareVersion(A As String, B As String) As Integer
        Dim Left = ForkModsVersionParts(A)
        Dim Right = ForkModsVersionParts(B)
        Dim Count = Math.Max(Left.Count, Right.Count)
        For Index = 0 To Count - 1
            Dim L = If(Index < Left.Count, Left(Index), 0)
            Dim R = If(Index < Right.Count, Right(Index), 0)
            If L <> R Then Return L.CompareTo(R)
        Next
        Return 0
    End Function

    Private Function ForkModsSatisfiesSingle(Actual As String, Spec As String) As Boolean
        Dim Token = If(Spec, "").Trim()
        If Token.Length = 0 OrElse Token = "*" OrElse Token = "x" OrElse Token = "X" OrElse Token = "any" Then Return True
        Dim RangeMatch = Regex.Match(Token, "^([\[\(])\s*([^,\)]*)\s*,\s*([^\)\]]*)\s*([\)\]])$")
        If RangeMatch.Success Then
            Dim LowerInclusive = RangeMatch.Groups(1).Value = "["
            Dim UpperInclusive = RangeMatch.Groups(4).Value = "]"
            Dim Lower = RangeMatch.Groups(2).Value.Trim()
            Dim Upper = RangeMatch.Groups(3).Value.Trim()
            If Lower.Length > 0 Then
                Dim Cmp = ForkModsCompareVersion(Actual, Lower)
                If If(LowerInclusive, Cmp < 0, Cmp <= 0) Then Return False
            End If
            If Upper.Length > 0 Then
                Dim Cmp = ForkModsCompareVersion(Actual, Upper)
                If If(UpperInclusive, Cmp > 0, Cmp >= 0) Then Return False
            End If
            Return True
        End If
        Dim ExactBracket = Regex.Match(Token, "^[\[\(]\s*([^,\[\]\(\)]+)\s*[\]\)]$")
        If ExactBracket.Success Then Return ForkModsCompareVersion(Actual, ExactBracket.Groups(1).Value) = 0

        Dim Wildcard = Regex.Match(Token, "^(\d+(?:\.\d+)*)\.[xX\*]$")
        If Wildcard.Success Then
            Dim Prefix = Wildcard.Groups(1).Value & "."
            Return (Actual & ".").StartsWith(Prefix, StringComparison.Ordinal) OrElse Actual = Wildcard.Groups(1).Value
        End If

        If Token.StartsWith(">=", StringComparison.Ordinal) Then Return ForkModsCompareVersion(Actual, Token.Substring(2)) >= 0
        If Token.StartsWith("<=", StringComparison.Ordinal) Then Return ForkModsCompareVersion(Actual, Token.Substring(2)) <= 0
        If Token.StartsWith(">", StringComparison.Ordinal) Then Return ForkModsCompareVersion(Actual, Token.Substring(1)) > 0
        If Token.StartsWith("<", StringComparison.Ordinal) Then Return ForkModsCompareVersion(Actual, Token.Substring(1)) < 0
        If Token.StartsWith("=", StringComparison.Ordinal) Then Return ForkModsCompareVersion(Actual, Token.Substring(1)) = 0
        If Token.StartsWith("^", StringComparison.Ordinal) Then
            Dim BaseText = Token.Substring(1).Trim()
            Dim BaseParts = ForkModsVersionParts(BaseText)
            If BaseParts.Count = 0 Then Return True
            If ForkModsCompareVersion(Actual, BaseText) < 0 Then Return False
            Dim UpperParts As New List(Of Integer) From {BaseParts(0) + 1, 0, 0}
            Dim Upper = String.Join(".", UpperParts)
            Return ForkModsCompareVersion(Actual, Upper) < 0
        End If
        If Token.StartsWith("~", StringComparison.Ordinal) Then
            Dim BaseText = Token.Substring(1).Trim()
            Dim BaseParts = ForkModsVersionParts(BaseText)
            If BaseParts.Count = 0 Then Return True
            If ForkModsCompareVersion(Actual, BaseText) < 0 Then Return False
            Dim Major = BaseParts(0)
            Dim Minor = If(BaseParts.Count > 1, BaseParts(1) + 1, 1)
            Dim Upper = $"{Major}.{Minor}.0"
            Return ForkModsCompareVersion(Actual, Upper) < 0
        End If
        Return ForkModsCompareVersion(Actual, Token) = 0
    End Function

    ''' <summary>判断版本是否满足常见依赖范围表达式（Maven / Fabric / SemVer 简写）。</summary>
    Public Function ForkModsVersionSatisfies(Actual As String, Spec As String) As Boolean
        If String.IsNullOrWhiteSpace(Spec) Then Return True
        For Each OrPart In Spec.Split(New String() {"||"}, StringSplitOptions.RemoveEmptyEntries)
            Dim Segment = OrPart.Trim()
            If Segment.Length = 0 Then Continue For
            Dim Tokens = Segment.Split(New Char() {" "c, ChrW(9)}, StringSplitOptions.RemoveEmptyEntries)
            Dim AllOk = True
            For Each TokenText In Tokens
                If Not ForkModsSatisfiesSingle(Actual, TokenText) Then
                    AllOk = False
                    Exit For
                End If
            Next
            If AllOk Then Return True
        Next
        Return False
    End Function

    ''' <summary>分析 Mods 目录：解析依赖、检测重复 ID、缺失依赖、版本不满足、已知冲突与循环依赖。</summary>
    Public Function ForkModsAnalyze(ModsDirectory As String) As ForkModGraphResult
        Dim Result As New ForkModGraphResult()
        If String.IsNullOrWhiteSpace(ModsDirectory) OrElse Not Directory.Exists(ModsDirectory) Then
            Result.Issues.Add(New ForkCheckItem("info", "Mods 文件夹不存在，按无 Mod 实例处理"))
            Return Result
        End If
        Dim Jars As String()
        Try
            Jars = Directory.GetFiles(ModsDirectory, "*.jar", SearchOption.TopDirectoryOnly).OrderBy(Function(P) P, StringComparer.OrdinalIgnoreCase).ToArray()
        Catch ex As Exception
            Result.Issues.Add(New ForkCheckItem("error", "无法枚举 Mods 文件夹：" & ex.Message))
            Return Result
        End Try
        If Jars.Length = 0 Then
            Result.Issues.Add(New ForkCheckItem("info", "Mods 文件夹为空"))
            Return Result
        End If
        For Each JarPath In Jars
            Try
                If Not ForkHealthIsValidModJar(JarPath) Then
                    Result.Issues.Add(New ForkCheckItem("error", $"跳过损坏或空 Mod：{Path.GetFileName(JarPath)}"))
                    Continue For
                End If
            Catch
            End Try
            Dim Info = ForkModsReadJar(JarPath)
            Result.Mods.Add(Info)
            If String.IsNullOrWhiteSpace(Info.ModId) Then
                Result.Issues.Add(New ForkCheckItem("info", $"未找到可识别的 Mod 元数据（按普通库/模组文件保留）：{Info.FileName}"))
            End If
        Next

        Dim ById As New Dictionary(Of String, List(Of ForkModInfo))(StringComparer.OrdinalIgnoreCase)
        For Each Info In Result.Mods
            If String.IsNullOrWhiteSpace(Info.ModId) Then Continue For
            If Not ById.ContainsKey(Info.ModId) Then ById(Info.ModId) = New List(Of ForkModInfo)
            ById(Info.ModId).Add(Info)
        Next
        For Each Pair In ById
            If Pair.Value.Count > 1 Then
                Dim Files = String.Join("、", Pair.Value.Select(Function(M) M.FileName))
                Result.DuplicateIds.Add(Pair.Key)
                Result.Issues.Add(New ForkCheckItem("error", $"发现重复 Mod ID「{Pair.Key}」：{Files}"))
            End If
        Next

        Dim ConflictKeys As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each Info In Result.Mods
            If String.IsNullOrWhiteSpace(Info.ModId) Then Continue For
            For Each Dep In Info.Dependencies
                If String.IsNullOrWhiteSpace(Dep.ModId) OrElse ForkModsIsPlatform(Dep.ModId) OrElse String.Equals(Dep.ModId, Info.ModId, StringComparison.OrdinalIgnoreCase) Then Continue For
                If Not ById.ContainsKey(Dep.ModId) Then
                    If Dep.Mandatory Then
                        Result.MissingDependencies.Add($"{Info.ModId} -> {Dep.ModId}")
                        Result.Issues.Add(New ForkCheckItem("error", $"Mod「{Info.ModId}」缺少必需依赖「{Dep.ModId}」{If(String.IsNullOrWhiteSpace(Dep.VersionRange), "", "（" & Dep.VersionRange & "）")}"))
                    Else
                        Result.Issues.Add(New ForkCheckItem("info", $"Mod「{Info.ModId}」的可选依赖「{Dep.ModId}」未安装"))
                    End If
                ElseIf Not String.IsNullOrWhiteSpace(Dep.VersionRange) Then
                    Dim Target = ById(Dep.ModId)(0)
                    If Not ForkModsVersionSatisfies(Target.Version, Dep.VersionRange) Then
                        Dim Text = $"Mod「{Info.ModId}」要求「{Dep.ModId}」版本 {Dep.VersionRange}，但已安装 {If(String.IsNullOrWhiteSpace(Target.Version), "未知", Target.Version)}"
                        If Dep.Mandatory Then
                            Result.Issues.Add(New ForkCheckItem("error", Text))
                        Else
                            Result.Issues.Add(New ForkCheckItem("warn", Text))
                        End If
                    End If
                End If
            Next
            For Each ConflictId In Info.Conflicts.Concat(Info.Breaks)
                If String.IsNullOrWhiteSpace(ConflictId) OrElse ForkModsIsPlatform(ConflictId) Then Continue For
                If String.Equals(ConflictId, Info.ModId, StringComparison.OrdinalIgnoreCase) Then Continue For
                If ById.ContainsKey(ConflictId) Then
                    Dim Left = Info.ModId, Right = ConflictId
                    If String.CompareOrdinal(Left, Right) > 0 Then Left = ConflictId : Right = Info.ModId
                    Dim Key = Left & " <-> " & Right
                    If ConflictKeys.Add(Key) Then
                        Result.ConflictsFound.Add(Key)
                        Result.Issues.Add(New ForkCheckItem("error", $"Mod 冲突：「{Info.ModId}」声明与已安装的「{ConflictId}」不兼容"))
                    End If
                End If
            Next
        Next

        ' 拓扑排序：依赖在前
        Dim Nodes = ById.Keys.OrderBy(Function(Key) Key, StringComparer.OrdinalIgnoreCase).ToList()
        Dim Indegree As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        Dim Edges As New Dictionary(Of String, List(Of String))(StringComparer.OrdinalIgnoreCase)
        For Each Node In Nodes
            Indegree(Node) = 0
            Edges(Node) = New List(Of String)
        Next
        For Each Node In Nodes
            Dim Info = ById(Node)(0)
            Dim DependenciesOfNode = Info.Dependencies.Select(Function(Dep) Dep.ModId).Where(Function(DepId) Not String.IsNullOrWhiteSpace(DepId) AndAlso ById.ContainsKey(DepId) AndAlso Not String.Equals(DepId, Node, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase)
            For Each DepId In DependenciesOfNode
                If Not Edges(DepId).Contains(Node, StringComparer.OrdinalIgnoreCase) Then
                    Edges(DepId).Add(Node)
                    Indegree(Node) += 1
                End If
            Next
        Next
        Dim Queue As New List(Of String)
        For Each Node In Nodes
            If Indegree(Node) = 0 Then Queue.Add(Node)
        Next
        While Queue.Count > 0
            Queue.Sort(StringComparer.OrdinalIgnoreCase)
            Dim Current = Queue(0)
            Queue.RemoveAt(0)
            Result.LoadOrder.Add(Current)
            For Each NextNode In Edges(Current)
                Indegree(NextNode) -= 1
                If Indegree(NextNode) = 0 Then Queue.Add(NextNode)
            Next
        End While
        If Result.LoadOrder.Count < Nodes.Count Then
            Dim Remaining = Nodes.Where(Function(Node) Not Result.LoadOrder.Contains(Node, StringComparer.OrdinalIgnoreCase)).ToList()
            Result.Issues.Add(New ForkCheckItem("warn", "Mod 依赖存在循环，无法确定加载顺序：" & String.Join("、", Remaining)))
            Result.LoadOrder.AddRange(Remaining)
        End If
        Return Result
    End Function

End Module