Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Net.Http
Imports System.Net.Http.Headers
Imports System.Text
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

Public Class ForkCrashCareStep
    Public Property Kind As String = "manual"
    Public Property Target As String = ""
    Public Property Title As String = ""
    Public Property Detail As String = ""

    Public Function ToJson() As JObject
        Dim Obj As New JObject()
        Obj("kind") = If(Kind, "manual")
        Obj("target") = If(Target, "")
        Obj("title") = If(Title, "")
        Obj("detail") = If(Detail, "")
        Return Obj
    End Function

    Public Function IsExecutable() As Boolean
        Select Case If(Kind, "").Trim().ToLowerInvariant()
            Case "disable-mod", "safe-mode", "restore-config", "archive-crash-reports"
                Return True
            Case Else
                Return False
        End Select
    End Function

    Public Function KindLabel() As String
        Select Case If(Kind, "").Trim().ToLowerInvariant()
            Case "disable-mod" : Return "备份并隔离 Mod"
            Case "safe-mode" : Return "安全模式隔离全部 Mod"
            Case "restore-config" : Return "从备份恢复 options.txt"
            Case "archive-crash-reports" : Return "归档崩溃报告"
            Case Else : Return "手动处理"
        End Select
    End Function
End Class

Public Class ForkCrashCarePlan
    Public Property Source As String = "local"
    Public Property Title As String = "崩溃自助修复方案"
    Public Property Explanation As String = ""
    Public Property Confidence As Integer = 80
    Public Property Steps As New List(Of ForkCrashCareStep)
    Public Property SafetyNotes As New List(Of String)

    Public Function ExecutableSteps() As List(Of ForkCrashCareStep)
        Dim List As New List(Of ForkCrashCareStep)
        If Steps IsNot Nothing Then
            For Each Item In Steps
                If Item IsNot Nothing AndAlso Item.IsExecutable() Then List.Add(Item)
            Next
        End If
        Return List
    End Function

    Public Function ToJson() As JObject
        Dim Obj As New JObject()
        Obj("source") = If(Source, "local")
        Obj("title") = If(Title, "")
        Obj("explanation") = If(Explanation, "")
        Obj("confidence") = Math.Max(0, Math.Min(100, Confidence))
        Dim StepArray As New JArray()
        If Steps IsNot Nothing Then
            For Each Item In Steps
                If Item IsNot Nothing Then StepArray.Add(Item.ToJson())
            Next
        End If
        Obj("steps") = StepArray
        Obj("executableCount") = ExecutableSteps().Count
        Obj("safetyNotes") = New JArray(If(SafetyNotes, New List(Of String)()))
        Return Obj
    End Function

    Public Function ToSummary() As String
        Dim Builder As New StringBuilder()
        Builder.AppendLine(If(String.IsNullOrWhiteSpace(Title), "崩溃自助修复方案", Title))
        Builder.AppendLine($"来源：{If(String.Equals(Source, "api", StringComparison.OrdinalIgnoreCase), "AI 辅助（已脱敏并经过本地安全校验）", "本地离线规则")}，置信度 {Math.Max(0, Math.Min(100, Confidence))}%")
        If Not String.IsNullOrWhiteSpace(Explanation) Then
            Builder.AppendLine()
            Builder.AppendLine(Explanation.Trim())
        End If
        If Steps IsNot Nothing AndAlso Steps.Count > 0 Then
            Builder.AppendLine()
            Builder.AppendLine("建议步骤：")
            Dim Index = 0
            For Each Item In Steps
                If Item Is Nothing Then Continue For
                Index += 1
                Dim Tag = If(Item.IsExecutable(), "【可一键执行】", "【需手动】")
                Builder.AppendLine($"{Index}. {Tag}{If(Item.Title, Item.KindLabel())}")
                If Not String.IsNullOrWhiteSpace(Item.Detail) Then Builder.AppendLine("   " & Item.Detail)
                If Item.IsExecutable() AndAlso Not String.IsNullOrWhiteSpace(Item.Target) Then Builder.AppendLine("   目标：" & Item.Target)
            Next
        Else
            Builder.AppendLine()
            Builder.AppendLine("当前没有可执行的步骤。")
        End If
        If SafetyNotes IsNot Nothing AndAlso SafetyNotes.Count > 0 Then
            Builder.AppendLine()
            Builder.AppendLine("安全说明：")
            For Each NoteText In SafetyNotes
                If Not String.IsNullOrWhiteSpace(NoteText) Then Builder.AppendLine("· " & NoteText)
            Next
        End If
        Return Builder.ToString().TrimEnd()
    End Function
End Class

Public Class ForkCrashCareReport
    Public Property InstanceName As String = ""
    Public Property Status As String = "healthy"
    Public Property Headline As String = "未发现明显的崩溃问题"
    Public Property FriendlySummary As String = ""
    Public Property HealthScore As Integer = 100
    Public Property ErrorCount As Integer = 0
    Public Property WarningCount As Integer = 0
    Public Property CrashReportFound As Boolean = False
    Public Property CrashReportName As String = ""
    Public Property CrashTitle As String = ""
    Public Property CrashCategory As String = "healthy"
    Public Property SuspectMods As New List(Of String)
    Public Property Facts As New List(Of String)
    Public Property LocalPlan As New ForkCrashCarePlan
    Public Property PrivacyMode As String = "local-only"
    Public Property NetworkUsed As Boolean = False
    Public Property GeneratedAtUtc As String = ""
    Public Property RedactionCount As Integer = 0

    Public Function ToJson() As JObject
        Dim Obj As New JObject()
        Obj("schema") = 1
        Obj("tool") = "pcl-fork-crash-care"
        Obj("instance") = InstanceName
        Obj("status") = Status
        Obj("headline") = Headline
        Obj("friendlySummary") = FriendlySummary
        Obj("healthScore") = HealthScore
        Obj("errorCount") = ErrorCount
        Obj("warningCount") = WarningCount
        Obj("crashReportFound") = CrashReportFound
        Obj("crashReportName") = CrashReportName
        Obj("crashTitle") = CrashTitle
        Obj("crashCategory") = CrashCategory
        Obj("suspectMods") = New JArray(SuspectMods)
        Obj("facts") = New JArray(Facts)
        Obj("privacyMode") = PrivacyMode
        Obj("networkUsed") = NetworkUsed
        Obj("generatedAtUtc") = GeneratedAtUtc
        Obj("redactionCount") = RedactionCount
        Obj("localPlan") = LocalPlan.ToJson()
        Obj("summary") = ToSummary()
        Return Obj
    End Function

    Public Function ToSummary() As String
        Dim Builder As New StringBuilder()
        Builder.AppendLine($"【{Headline}】")
        Builder.AppendLine($"实例：{InstanceName}　健康评分：{HealthScore}/100")
        If Not String.IsNullOrWhiteSpace(FriendlySummary) Then
            Builder.AppendLine()
            Builder.AppendLine(FriendlySummary.Trim())
        End If
        If SuspectMods IsNot Nothing AndAlso SuspectMods.Count > 0 Then
            Builder.AppendLine()
            Builder.AppendLine("最可疑的 Mod：" & String.Join("、", SuspectMods))
        End If
        If LocalPlan IsNot Nothing Then
            Builder.AppendLine()
            Builder.Append(LocalPlan.ToSummary())
        End If
        Return Builder.ToString().TrimEnd()
    End Function
End Class

Public Class ForkCrashCareApiConfig
    Public Property Enabled As Boolean = False
    Public Property Endpoint As String = "https://api.openai.com/v1/chat/completions"
    Public Property Model As String = ""
    Public Property ApiKey As String = ""
    Public Property TimeoutSeconds As Integer = 30

    Public Function ToJson(Optional IncludeSecret As Boolean = True) As JObject
        Dim Obj As New JObject()
        Obj("enabled") = Enabled
        Obj("endpoint") = If(Endpoint, "")
        Obj("model") = If(Model, "")
        If IncludeSecret Then Obj("apiKey") = If(ApiKey, "")
        Obj("timeoutSeconds") = Math.Max(5, Math.Min(120, TimeoutSeconds))
        Return Obj
    End Function

    Public Shared Function FromJson(Text As String) As ForkCrashCareApiConfig
        Dim Config As New ForkCrashCareApiConfig()
        If String.IsNullOrWhiteSpace(Text) Then Return Config
        Try
            Dim Root = JObject.Parse(Text)
            Config.Enabled = Root.Value(Of Boolean?)("enabled").GetValueOrDefault(False)
            Config.Endpoint = If(Root("endpoint")?.ToString(), Config.Endpoint).Trim()
            Config.Model = If(Root("model")?.ToString(), "").Trim()
            Config.ApiKey = If(Root("apiKey")?.ToString(), "")
            Dim TimeoutValue As Integer = Config.TimeoutSeconds
            If Integer.TryParse(If(Root("timeoutSeconds")?.ToString(), ""), TimeoutValue) Then
                Config.TimeoutSeconds = Math.Max(5, Math.Min(120, TimeoutValue))
            End If
        Catch
        End Try
        Return Config
    End Function
End Class

Public Class ForkCrashRepairResult
    Public Property Success As Boolean = True
    Public Property DryRun As Boolean = False
    Public Property BackupDirectory As String = ""
    Public Property AppliedCount As Integer = 0
    Public Property SkippedCount As Integer = 0
    Public Property Actions As New List(Of String)
    Public Property Warnings As New List(Of String)

    Public Function ToJson() As JObject
        Dim Obj As New JObject()
        Obj("success") = Success
        Obj("dryRun") = DryRun
        Obj("backupDirectory") = BackupDirectory
        Obj("appliedCount") = AppliedCount
        Obj("skippedCount") = SkippedCount
        Obj("actions") = New JArray(Actions)
        Obj("warnings") = New JArray(Warnings)
        Obj("summary") = ToSummary()
        Return Obj
    End Function

    Public Function ToSummary() As String
        Dim Builder As New StringBuilder()
        Builder.AppendLine($"崩溃自助修复{If(DryRun, "（演练，不修改任何文件）", "")}：{If(Success, "已完成", "完成但有警告")}")
        Builder.AppendLine($"已执行 {AppliedCount} 项，跳过 {SkippedCount} 项（手动步骤）")
        If Not String.IsNullOrWhiteSpace(BackupDirectory) Then Builder.AppendLine($"备份目录：{BackupDirectory}")
        If Actions.Count > 0 Then
            Builder.AppendLine()
            For Each ActionText In Actions
                Builder.AppendLine("· " & ActionText)
            Next
        End If
        If Warnings.Count > 0 Then
            Builder.AppendLine()
            Builder.AppendLine("注意事项：")
            For Each WarnText In Warnings
                Builder.AppendLine("！" & WarnText)
            Next
        End If
        Return Builder.ToString().TrimEnd()
    End Function
End Class

Public Module ForkCrashCare

    Private Const ForkCrashCareMaxLogBytes As Long = 512 * 1024
    Private Const ForkCrashCareMaxExcerptChars As Integer = 5000

    Private ReadOnly ForkCrashCarePlatformIds As String() = {"minecraft", "fabricloader", "fabric-loader", "quilt_loader", "quilt-loader", "forge", "neoforge", "java"}

    Public Function ForkCrashCareDefaultConfigPath() As String
        Dim Override = Environment.GetEnvironmentVariable("PCL_FORK_CRASH_AI_CONFIG")
        If Not String.IsNullOrWhiteSpace(Override) Then Return Override.Trim()
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCL-Fork", "crash-care-ai.json")
    End Function

    Public Function ForkCrashCareValidateEndpoint(Endpoint As String) As String
        If String.IsNullOrWhiteSpace(Endpoint) Then Return "API 地址不能为空。"
        Dim Parsed As Uri = Nothing
        If Not Uri.TryCreate(Endpoint.Trim(), UriKind.Absolute, Parsed) Then Return "API 地址不是有效的绝对 URL。"
        If Not String.IsNullOrEmpty(Parsed.UserInfo) Then Return "API 地址中不要包含用户名或密码。"
        If String.Equals(Parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) Then Return ""
        If String.Equals(Parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) Then
            Dim Host = Parsed.Host.Trim().ToLowerInvariant()
            If Host = "localhost" OrElse Host = "127.0.0.1" OrElse Host = "::1" OrElse Host = "[::1]" Then Return ""
            Return "非本机地址必须使用 HTTPS，避免 API Key 在传输中泄露。"
        End If
        Return "仅支持 HTTPS（本机 localhost 可使用 HTTP）。"
    End Function

    Public Function ForkCrashCareLoadConfig(Optional ConfigPath As String = Nothing) As ForkCrashCareApiConfig
        Dim PathValue = If(String.IsNullOrWhiteSpace(ConfigPath), ForkCrashCareDefaultConfigPath(), ConfigPath)
        Try
            If File.Exists(PathValue) Then Return ForkCrashCareApiConfig.FromJson(File.ReadAllText(PathValue, Encoding.UTF8))
        Catch
        End Try
        Return New ForkCrashCareApiConfig()
    End Function

    Public Function ForkCrashCareSaveConfig(Config As ForkCrashCareApiConfig, Optional ConfigPath As String = Nothing) As Boolean
        If Config Is Nothing Then Return False
        Try
            Dim PathValue = If(String.IsNullOrWhiteSpace(ConfigPath), ForkCrashCareDefaultConfigPath(), ConfigPath)
            Dim Dir = Path.GetDirectoryName(PathValue)
            If Not String.IsNullOrWhiteSpace(Dir) AndAlso Not Directory.Exists(Dir) Then Directory.CreateDirectory(Dir)
            Config.TimeoutSeconds = Math.Max(5, Math.Min(120, If(Config.TimeoutSeconds <= 0, 30, Config.TimeoutSeconds)))
            File.WriteAllText(PathValue, Config.ToJson(True).ToString(Formatting.Indented), New UTF8Encoding(False))
            Return True
        Catch
            Return False
        End Try
    End Function

    Public Function ForkCrashCareConfigSummary(Config As ForkCrashCareApiConfig) As String
        If Config Is Nothing Then Config = New ForkCrashCareApiConfig()
        Dim Builder As New StringBuilder()
        Builder.AppendLine($"状态：{If(Config.Enabled, "已启用", "未启用")}")
        Builder.AppendLine($"API 地址：{If(String.IsNullOrWhiteSpace(Config.Endpoint), "（未填写）", Config.Endpoint)}")
        Builder.AppendLine($"模型：{If(String.IsNullOrWhiteSpace(Config.Model), "（未填写）", Config.Model)}")
        Builder.AppendLine($"API Key：{If(String.IsNullOrWhiteSpace(Config.ApiKey), "未配置", "已配置（仅保存在本机，不显示）")}")
        Builder.AppendLine($"超时：{Math.Max(5, Math.Min(120, Config.TimeoutSeconds))} 秒")
        Return Builder.ToString().TrimEnd()
    End Function

    Private Function ForkCrashCareTrimDirectory(PathValue As String) As String
        If String.IsNullOrWhiteSpace(PathValue) Then Return ""
        Return PathValue.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
    End Function

    Private Function ForkCrashCareReadTail(FilePath As String, Optional MaxChars As Integer = ForkCrashCareMaxExcerptChars) As String
        If String.IsNullOrWhiteSpace(FilePath) OrElse Not File.Exists(FilePath) Then Return ""
        Try
            Using Stream As New FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                Dim Start = Math.Max(0L, Stream.Length - ForkCrashCareMaxLogBytes)
                Stream.Seek(Start, SeekOrigin.Begin)
                Using Reader As New StreamReader(Stream, Encoding.UTF8, True)
                    Dim Text = Reader.ReadToEnd()
                    If Start > 0 Then
                        Dim FirstBreak = Text.IndexOf(vbLf)
                        If FirstBreak >= 0 AndAlso FirstBreak + 1 < Text.Length Then Text = Text.Substring(FirstBreak + 1)
                    End If
                    If Text.Length > MaxChars Then Text = Text.Substring(0, MaxChars) & "…"
                    Return Text
                End Using
            End Using
        Catch
            Return ""
        End Try
    End Function

    Private Function ForkCrashCareFindLatestCrashReport(InstanceDirectory As String, GameDirectory As String) As String
        Dim Dirs As New List(Of String)
        If Not String.IsNullOrWhiteSpace(GameDirectory) Then Dirs.Add(Path.Combine(GameDirectory, "crash-reports"))
        If Not String.IsNullOrWhiteSpace(InstanceDirectory) Then Dirs.Add(Path.Combine(InstanceDirectory, "crash-reports"))
        Dim Latest As String = ""
        Dim LatestTime As DateTime = DateTime.MinValue
        For Each Folder In Dirs
            If Not Directory.Exists(Folder) Then Continue For
            Try
                For Each FilePath In Directory.GetFiles(Folder, "*.txt", SearchOption.TopDirectoryOnly)
                    Dim Time = File.GetLastWriteTimeUtc(FilePath)
                    If Time > LatestTime Then
                        LatestTime = Time
                        Latest = FilePath
                    End If
                Next
            Catch
            End Try
        Next
        Return Latest
    End Function

    Private Function ForkCrashCareFindLatestOptionsBackup(GameDirectory As String) As String
        If String.IsNullOrWhiteSpace(GameDirectory) OrElse Not Directory.Exists(GameDirectory) Then Return ""
        Dim Candidates As New List(Of String)
        Try
            For Each Pattern In {"options.txt.bak", "options.txt.old", "options.txt_old.txt", "options.txt.backup"}
                Dim Found = Path.Combine(GameDirectory, Pattern)
                If File.Exists(Found) Then Candidates.Add(Found)
            Next
            For Each Found In Directory.GetFiles(GameDirectory, "options*.bak", SearchOption.TopDirectoryOnly)
                If Not Candidates.Contains(Found, StringComparer.OrdinalIgnoreCase) Then Candidates.Add(Found)
            Next
        Catch
        End Try
        Return If(Candidates.OrderByDescending(Function(P) File.GetLastWriteTimeUtc(P)).ThenByDescending(Function(P) New FileInfo(P).Length).FirstOrDefault(), "")
    End Function

    Private Function ForkCrashCareGetModFiles(GameDirectory As String) As List(Of String)
        Dim List As New List(Of String)
        If String.IsNullOrWhiteSpace(GameDirectory) Then Return List
        Try
            Dim ModsDir = Path.Combine(GameDirectory, "mods")
            If Directory.Exists(ModsDir) Then
                For Each FilePath In Directory.GetFiles(ModsDir, "*.jar", SearchOption.TopDirectoryOnly).OrderBy(Function(P) Path.GetFileName(P), StringComparer.OrdinalIgnoreCase)
                    List.Add(Path.GetFileName(FilePath))
                Next
            End If
        Catch
        End Try
        Return List
    End Function

    Private Function ForkCrashCareExtractCrashTitle(CrashText As String, ByRef TotalRedactions As Integer) As String
        If String.IsNullOrWhiteSpace(CrashText) Then Return ""
        Dim Match = Regex.Match(CrashText, "(?im)^\s*Description:\s*(.+)$")
        Dim Raw = If(Match.Success, Match.Groups(1).Value.Trim(), "")
        If Raw.Length = 0 Then
            Dim FirstLine = CrashText.Split(New String() {vbCrLf, vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
            Raw = If(FirstLine, "").Trim()
        End If
        If Raw.Length = 0 Then Return ""
        Dim LocalCount = 0
        Dim Redacted = ForkDiagnoseRedact(Raw, LocalCount)
        TotalRedactions += LocalCount
        Redacted = Redacted.Replace(vbCrLf, " ").Replace(vbLf, " ").Replace(vbCr, " ").Trim()
        If Redacted.Length > 180 Then Redacted = Redacted.Substring(0, 180) & "…"
        Return Redacted
    End Function

    Private Function ForkCrashCareNormalizeKind(Value As String) As String
        Select Case If(Value, "").Trim().ToLowerInvariant()
            Case "disable-mod", "quarantine-mod", "disable_mod", "quarantine_mod", "remove-mod", "disablemod"
                Return "disable-mod"
            Case "safe-mode", "safemode", "safe_mode"
                Return "safe-mode"
            Case "restore-config", "restore_options", "restore-config-backup", "restoreconfig"
                Return "restore-config"
            Case "archive-crash-reports", "archive-crashes", "archive_crash_reports"
                Return "archive-crash-reports"
            Case Else
                Return "manual"
        End Select
    End Function

    Private Function ForkCrashCareExtractSuspects(CrashText As String, ModsDir As String, ModGraph As ForkModGraphResult, Health As ForkInstanceHealthReport, ByRef TotalRedactions As Integer) As List(Of String)
        Dim Suspects As New List(Of String)
        Dim ModFiles = ForkCrashCareGetModFiles(Path.GetDirectoryName(ModsDir))
        If ModFiles.Count = 0 AndAlso Directory.Exists(ModsDir) Then
            Try
                ModFiles = Directory.GetFiles(ModsDir, "*.jar", SearchOption.TopDirectoryOnly).Select(Function(P) Path.GetFileName(P)).OrderBy(Function(P) P, StringComparer.OrdinalIgnoreCase).ToList()
            Catch
            End Try
        End If
        If ModFiles.Count = 0 Then Return Suspects
        Dim ModsById As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        If ModGraph IsNot Nothing AndAlso ModGraph.Mods IsNot Nothing Then
            For Each ModInfo In ModGraph.Mods
                If ModInfo IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(ModInfo.ModId) AndAlso Not String.IsNullOrWhiteSpace(ModInfo.FileName) Then
                    If Not ModsById.ContainsKey(ModInfo.ModId) Then ModsById(ModInfo.ModId) = ModInfo.FileName
                End If
            Next
        End If
        Dim AddSuspect =
            Sub(FileName As String)
                If String.IsNullOrWhiteSpace(FileName) Then Return
                Dim Canonical = ModFiles.FirstOrDefault(Function(F) String.Equals(F, FileName, StringComparison.OrdinalIgnoreCase))
                If Canonical Is Nothing Then Return
                If Not Suspects.Contains(Canonical, StringComparer.OrdinalIgnoreCase) Then Suspects.Add(Canonical)
            End Sub
        Dim Core = If(CrashText, "")
        Dim ModListIndex = Core.IndexOf("Mod List:", StringComparison.OrdinalIgnoreCase)
        If ModListIndex > 0 Then Core = Core.Substring(0, ModListIndex)
        Dim SuspectedMatch = Regex.Match(If(CrashText, ""), "(?im)^\s*Suspected Mods:\s*(.+)$")
        If SuspectedMatch.Success Then
            Dim Raw = SuspectedMatch.Groups(1).Value
            For Each Piece In Regex.Split(Raw, "[,，;；/|]+")
                Dim Token = Regex.Replace(Piece, "\([^)]*\)", "").Trim()
                If Token.Length = 0 Then Continue For
                Dim MatchedFile = ModsById.Values.FirstOrDefault(Function(F) String.Equals(Path.GetFileNameWithoutExtension(F), Token, StringComparison.OrdinalIgnoreCase))
                If MatchedFile Is Nothing Then
                    MatchedFile = ModFiles.FirstOrDefault(Function(F) String.Equals(F, Token, StringComparison.OrdinalIgnoreCase) OrElse Path.GetFileNameWithoutExtension(F).IndexOf(Token, StringComparison.OrdinalIgnoreCase) >= 0)
                End If
                AddSuspect(MatchedFile)
            Next
        End If
        For Each Entry In ModsById
            If ForkCrashCarePlatformIds.Contains(Entry.Key, StringComparer.OrdinalIgnoreCase) Then Continue For
            Dim Pattern = "(?i)(?<![A-Za-z0-9_\-])" & Regex.Escape(Entry.Key) & "(?![A-Za-z0-9_\-])"
            If Regex.IsMatch(Core, Pattern) Then AddSuspect(Entry.Value)
        Next
        For Each ModFile In ModFiles
            Dim Stem = Path.GetFileNameWithoutExtension(ModFile)
            If String.IsNullOrWhiteSpace(Stem) Then Continue For
            Dim Tokens = Stem.Split("-"c, "_"c, "."c).Where(Function(T) T.Length >= 4).Take(2)
            For Each TokenText In Tokens
                If Regex.IsMatch(Core, "(?i)(?<![A-Za-z0-9_\-])" & Regex.Escape(TokenText) & "(?![A-Za-z0-9_\-])") Then
                    AddSuspect(ModFile)
                    Exit For
                End If
            Next
        Next
        If Health IsNot Nothing AndAlso Health.Issues IsNot Nothing Then
            For Each Issue In Health.Issues
                If Issue Is Nothing OrElse String.IsNullOrWhiteSpace(Issue.Message) Then Continue For
                Dim Match = Regex.Match(Issue.Message, "([^\\/:*?""<>|\s]+\.jar)", RegexOptions.IgnoreCase)
                If Match.Success Then AddSuspect(Match.Groups(1).Value)
            Next
        End If
        If Suspects.Count > 5 Then Suspects = Suspects.Take(5).ToList()
        Return Suspects
    End Function

    Private Function ForkCrashCareHasCode(Findings As List(Of ForkDiagnosisFinding), Code As String) As Boolean
        If Findings Is Nothing Then Return False
        Return Findings.Any(Function(F) F IsNot Nothing AndAlso String.Equals(F.Code, Code, StringComparison.OrdinalIgnoreCase))
    End Function

    Private Function ForkCrashCareFindFinding(Findings As List(Of ForkDiagnosisFinding), Code As String) As ForkDiagnosisFinding
        If Findings Is Nothing Then Return Nothing
        Return Findings.FirstOrDefault(Function(F) F IsNot Nothing AndAlso String.Equals(F.Code, Code, StringComparison.OrdinalIgnoreCase))
    End Function

    Private Function ForkCrashCareCategoryLabel(Category As String) As String
        Select Case If(Category, "").ToLowerInvariant()
            Case "memory" : Return "内存不足"
            Case "java-version" : Return "Java 版本不匹配"
            Case "missing-dependency" : Return "缺少前置 Mod 或版本不兼容"
            Case "duplicate-mod" : Return "重复安装 Mod"
            Case "mod-conflict" : Return "Mod 冲突或加载失败"
            Case "broken-mod" : Return "Mod 文件损坏"
            Case "graphics" : Return "显卡驱动或图形异常"
            Case "permission" : Return "文件被占用或权限不足"
            Case "config" : Return "游戏配置损坏"
            Case "unknown-crash" : Return "游戏崩溃（原因待定位）"
            Case "unknown" : Return "发现需要处理的问题"
            Case Else : Return "健康"
        End Select
    End Function

    Public Function ForkCrashCareAnalyzeInstance(InstanceDirectory As String, Optional GameDirectory As String = Nothing) As ForkCrashCareReport
        Dim Report As New ForkCrashCareReport With {
            .GeneratedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            .PrivacyMode = "local-only",
            .NetworkUsed = False
        }
        Dim VersionRoot = ForkCrashCareTrimDirectory(InstanceDirectory)
        Dim ActualGame = If(String.IsNullOrWhiteSpace(GameDirectory), ForkHealthInferGameDirectory(VersionRoot), ForkCrashCareTrimDirectory(GameDirectory))
        Dim Diagnosis = ForkDiagnoseInstance(VersionRoot, ActualGame)
        Report.RedactionCount = Diagnosis.RedactionCount
        Report.HealthScore = Diagnosis.HealthScore
        Report.ErrorCount = Diagnosis.ErrorCount
        Report.WarningCount = Diagnosis.WarningCount
        Report.Status = Diagnosis.Status
        Report.InstanceName = Diagnosis.InstanceName
        If String.IsNullOrWhiteSpace(Report.InstanceName) Then Report.InstanceName = "（未知实例）"

        Dim TotalRedactions = 0
        Report.Facts = Diagnosis.Findings.Take(8).Select(Function(F) $"[{F.Severity.ToUpperInvariant()}] {F.Title}").ToList()
        Dim CrashPath = ForkCrashCareFindLatestCrashReport(VersionRoot, ActualGame)
        Dim CrashText As String = ""
        If CrashPath.Length > 0 Then
            Report.CrashReportFound = True
            Report.CrashReportName = Path.GetFileName(CrashPath)
            CrashText = ForkCrashCareReadTail(CrashPath, ForkCrashCareMaxExcerptChars)
            Report.CrashTitle = ForkCrashCareExtractCrashTitle(CrashText, TotalRedactions)
        End If

        Dim ModsDir = Path.Combine(ActualGame, "mods")
        Dim ModGraph As ForkModGraphResult = Nothing
        If Directory.Exists(ModsDir) Then
            Try
                ModGraph = ForkModsAnalyze(ModsDir)
            Catch
            End Try
        End If
        Dim Health As ForkInstanceHealthReport = Nothing
        Try
            Health = ForkHealthInspectInstance(VersionRoot, ActualGame)
        Catch
        End Try
        Report.SuspectMods = ForkCrashCareExtractSuspects(CrashText, ModsDir, ModGraph, Health, TotalRedactions)

        Dim CodeSet As New HashSet(Of String)(Diagnosis.Findings.Where(Function(F) F IsNot Nothing).Select(Function(F) F.Code), StringComparer.OrdinalIgnoreCase)
        Dim HealthMessages = If(Health IsNot Nothing AndAlso Health.Issues IsNot Nothing, String.Join(vbLf, Health.Issues.Select(Function(I) I.Message)), "")
        Dim HasOptionsBackup = ForkCrashCareFindLatestOptionsBackup(ActualGame).Length > 0
        Dim OptionsBroken = CodeSet.Contains("OPTIONS_BINARY") OrElse CodeSet.Contains("OPTIONS_TOO_LARGE") OrElse
                            HealthMessages.IndexOf("options.txt 为空", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                            HealthMessages.IndexOf("options.txt 缺失", StringComparison.OrdinalIgnoreCase) >= 0
        Dim HasBrokenModMessage = HealthMessages.IndexOf("损坏", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                                  HealthMessages.IndexOf("0 字节", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                                  HealthMessages.IndexOf("空文件", StringComparison.OrdinalIgnoreCase) >= 0 AndAlso HealthMessages.IndexOf("Mod", StringComparison.OrdinalIgnoreCase) >= 0

        If CodeSet.Contains("LOG_MEMORY") Then
            Report.CrashCategory = "memory"
            Report.Headline = "游戏内存不够用了"
            Report.FriendlySummary = "游戏分配到的内存不足，或者后台程序占用了太多内存。先把启动内存调大一点（建议 4~8 GB，且不要超过电脑内存的 70%），再关闭占用高的程序和多余的 Mod。"
        ElseIf CodeSet.Contains("LOG_JAVA_VERSION") Then
            Report.CrashCategory = "java-version"
            Report.Headline = "Java 版本和这个游戏版本不匹配"
            Report.FriendlySummary = "游戏或 Mod 要求的 Java 版本与你当前使用的不一样。1.16.5 及以下常用 Java 8，1.17 常用 Java 16/17，1.20+ 常用 Java 17/21；在启动设置里切换 Java 后再试。"
        ElseIf CodeSet.Contains("LOG_DUPLICATE_MOD") OrElse CodeSet.Contains("MOD_DUPLICATE") Then
            Report.CrashCategory = "duplicate-mod"
            Report.Headline = "装了两个相同 ID 的 Mod"
            Report.FriendlySummary = "同一个 Mod 安装了多个版本，游戏不知道该加载哪一个。保留一个适合当前游戏版本的版本，把多余的隔离到备份目录即可。"
        ElseIf CodeSet.Contains("LOG_MISSING_DEPENDENCY") OrElse CodeSet.Contains("MOD_MISSING_DEPENDENCY") OrElse CodeSet.Contains("LOG_MISSING_CLASS") Then
            Report.CrashCategory = "missing-dependency"
            Report.Headline = "缺少前置 Mod，或者依赖版本不兼容"
            Report.FriendlySummary = "某个 Mod 需要的前置 Mod 没有安装，或者版本范围不匹配。先检查「Mod 依赖预检」，补齐前置；如果刚装了新 Mod 就崩溃，可以把它隔离后启动验证。"
        ElseIf CodeSet.Contains("LOG_MIXIN") OrElse CodeSet.Contains("LOG_MOD_LOAD") OrElse CodeSet.Contains("MOD_CONFLICT") OrElse CodeSet.Contains("MOD_CYCLE") Then
            Report.CrashCategory = "mod-conflict"
            Report.Headline = "有 Mod 冲突或者在加载时出错了"
            If Report.SuspectMods.Count > 0 Then
                Report.FriendlySummary = "崩溃日志指向这些 Mod：" & String.Join("、", Report.SuspectMods) & "。可以先一键备份并隔离它们，再启动游戏验证；如果游戏能启动，再逐个放回找出真正冲突的那个。"
            Else
                Report.FriendlySummary = "日志显示 Mod 在加载或注入阶段失败，但还不能锁定具体文件。可以先进入安全模式（暂时隔离全部 Mod），确认游戏本体能否启动，再逐个放回 Mod 定位。"
            End If
        ElseIf CodeSet.Contains("LOG_GRAPHICS") Then
            Report.CrashCategory = "graphics"
            Report.Headline = "显卡驱动或图形设置出了问题"
            Report.FriendlySummary = "游戏无法正常使用显卡渲染。先更新显卡驱动，并确认没有强制让游戏使用核显；远程桌面或虚拟机可以尝试更新驱动或调整图形设置。"
        ElseIf CodeSet.Contains("LOG_PERMISSION") Then
            Report.CrashCategory = "permission"
            Report.Headline = "游戏文件被占用或没有写入权限"
            Report.FriendlySummary = "另一个程序（游戏进程、杀毒软件、网盘同步）占用了文件，或者当前账户不能写入游戏目录。关闭占用程序，或把游戏目录移到普通可写位置再试。"
        ElseIf OptionsBroken AndAlso HasOptionsBackup Then
            Report.CrashCategory = "config"
            Report.Headline = "游戏设置文件损坏了，但还有备份"
            Report.FriendlySummary = "options.txt 可能被写坏或变空了。可以从最近的 options.txt 备份恢复，恢复前会先备份当前文件。"
        ElseIf HasBrokenModMessage Then
            Report.CrashCategory = "broken-mod"
            Report.Headline = "有 Mod 文件损坏了"
            Report.FriendlySummary = "健康检查发现损坏或空的 Mod 文件。先把损坏文件隔离到备份目录，之后重新下载替换即可。"
        ElseIf Report.CrashReportFound Then
            Report.CrashCategory = "unknown-crash"
            Report.Headline = "游戏崩溃了，但报告里没有明确原因"
            Report.FriendlySummary = "先试试安全模式：把所有 Mod 暂时移到备份里启动游戏。如果能启动，说明是 Mod 引起的；如果能启动后再逐个放回 Mod，就能找出元凶。"
        ElseIf Diagnosis.Status <> "healthy" Then
            Report.CrashCategory = "unknown"
            Report.Headline = "发现一些可能影响启动的问题"
            Report.FriendlySummary = "暂时没有找到明确的崩溃日志，但健康检查发现异常。可以先按下面的步骤处理，再重新检查。"
        Else
            Report.CrashCategory = "healthy"
            Report.Headline = "没有发现明显的崩溃问题"
            Report.FriendlySummary = "当前实例看起来是健康的。如果游戏仍然崩溃，请再次启动游戏生成最新日志，然后重新运行崩溃自助修复。"
        End If

        Dim Plan As New ForkCrashCarePlan With {
            .Source = "local",
            .Title = Report.Headline & " · 自助修复方案",
            .Confidence = If(Report.CrashCategory = "healthy", 95, If(Report.CrashCategory = "unknown-crash", 45, 82))
        }
        If Report.CrashCategory = "memory" Then
            Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = "调大启动内存", .Detail = "打开实例设置，把最大内存调到 4~8 GB（不要超过物理内存的 70%），并确认使用的是 64 位 Java。"})
            Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = "精简 Mod 和后台程序", .Detail = "关闭浏览器、录屏、游戏加速器等占内存的程序；如果装了很多大型 Mod，可以先进入安全模式验证。"})
            If Report.SuspectMods.Count > 0 OrElse Report.CrashReportFound Then
                Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "safe-mode", .Title = "安全模式隔离全部 Mod", .Detail = "暂时把 Mod 移到备份目录，成功启动后再逐个放回，判断是否是 Mod 导致内存不足。"})
            End If
        ElseIf Report.CrashCategory = "java-version" Then
            Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = "切换匹配的 Java 版本", .Detail = "在启动设置里选择与游戏版本匹配的 Java：1.16.5 及以下用 Java 8，1.17 用 Java 16/17，1.20+ 用 Java 17/21。"})
            Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = "确认 Mod 支持该 Java 版本", .Detail = "旧 Mod 可能不支持新 Java，先移除最近更新的 Mod 再试。"})
        ElseIf Report.CrashCategory = "config" Then
            Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "restore-config", .Title = "从备份恢复 options.txt", .Detail = "先备份当前损坏的 options.txt，再用最近的 options.txt 备份覆盖恢复。"})
        ElseIf Report.CrashCategory = "graphics" OrElse Report.CrashCategory = "permission" Then
            Dim DetailText = If(Report.CrashCategory = "graphics", "更新显卡驱动，确认没有强制使用核显；远程桌面或虚拟机可先更换驱动/图形设置再试。", "关闭占用游戏目录的杀毒软件、网盘同步或残留游戏进程，并确认当前账户可以写入游戏目录。")
            Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = If(Report.CrashCategory = "graphics", "更新显卡驱动", "关闭占用文件的程序"), .Detail = DetailText})
            If Report.CrashReportFound Then Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "archive-crash-reports", .Title = "归档旧崩溃报告", .Detail = "把旧崩溃报告移到备份目录，避免下次分析时被旧报告干扰。"})
        Else
            Dim AutoAdded = False
            If Report.SuspectMods.Count > 0 AndAlso (Report.CrashCategory = "mod-conflict" OrElse Report.CrashCategory = "missing-dependency" OrElse Report.CrashCategory = "duplicate-mod" OrElse Report.CrashCategory = "broken-mod") Then
                For Each Suspect In Report.SuspectMods.Take(3)
                    Plan.Steps.Add(New ForkCrashCareStep With {
                        .Kind = "disable-mod", .Target = Suspect,
                        .Title = "备份并隔离疑似 Mod：" & Suspect,
                        .Detail = "把该 Mod 移到备份目录（可随时恢复），不删除文件。启动游戏验证；如果恢复正常，再逐个排查其他 Mod。"
                    })
                Next
                AutoAdded = True
            End If
            If (Report.CrashCategory = "mod-conflict" OrElse Report.CrashCategory = "duplicate-mod" OrElse Report.CrashCategory = "unknown-crash") AndAlso Not AutoAdded Then
                Plan.Steps.Add(New ForkCrashCareStep With {
                    .Kind = "safe-mode", .Title = "进入安全模式（隔离全部 Mod）",
                    .Detail = "备份并移动 mods 目录里的全部 Mod，先验证游戏本体能否启动；能启动后逐个放回找出冲突 Mod。"
                })
                AutoAdded = True
            End If
            If OptionsBroken AndAlso HasOptionsBackup Then
                Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "restore-config", .Title = "从备份恢复 options.txt", .Detail = "先备份当前损坏的 options.txt，再用最近的 options.txt 备份恢复。"})
                AutoAdded = True
            End If
            If Report.CrashCategory = "missing-dependency" Then
                Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = "补齐前置 Mod", .Detail = "打开「Mod 依赖预检」查看缺失的前置 Mod，下载并放入 mods 目录；注意游戏版本和 Loader 一致。"})
            ElseIf Report.CrashCategory = "duplicate-mod" Then
                Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = "只保留一个版本", .Detail = "如果自动隔离后仍提示重复，请检查 mods 目录里同一 Mod 的其他版本文件。"})
            ElseIf Report.CrashCategory = "broken-mod" Then
                Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = "重新下载损坏的 Mod", .Detail = "隔离完成后，从可信来源重新下载对应的 Mod 版本并放入 mods 目录。"})
            ElseIf Report.CrashCategory = "unknown-crash" Then
                Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = "仍然崩溃怎么办", .Detail = "如果安全模式可以启动，把 Mod 分成两半放回，逐步缩小范围；也可以查看崩溃报告或在设置中配置 API 让 AI 分析脱敏摘要。"})
            ElseIf Report.CrashCategory = "healthy" Then
                Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = "重新生成日志后再检查", .Detail = "先正常启动一次游戏；如果仍然崩溃，再回到这里运行「崩溃自助修复」。"})
            ElseIf Not AutoAdded Then
                Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = "按上面建议逐项处理", .Detail = "处理完一个步骤后重新运行崩溃自助修复，确认问题是否解决。"})
            End If
        End If
        If OptionsBroken AndAlso HasOptionsBackup AndAlso Not Plan.Steps.Any(Function(S) S.Kind = "restore-config") Then
            Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "restore-config", .Title = "从备份恢复 options.txt", .Detail = "先备份当前损坏的 options.txt，再用最近的 options.txt 备份恢复。"})
        End If
        Plan.SafetyNotes.Add("所有自动修复都会先备份到实例目录的 .pcl-fork-rescue 下，不会自动删除存档；需要时可以从备份目录恢复。")
        If Plan.ExecutableSteps().Count > 0 Then Plan.SafetyNotes.Add("一次性执行会同时处理方案中所有标为【可一键执行】的步骤。")
        Report.LocalPlan = Plan
        Report.RedactionCount += TotalRedactions
        Return Report
    End Function

    Private Function ForkCrashCareBuildContext(Report As ForkCrashCareReport, InstanceDirectory As String, GameDirectory As String, ByRef TotalRedactions As Integer) As JObject
        Dim Obj As New JObject()
        Obj("instance") = Report.InstanceName
        Obj("status") = Report.Status
        Obj("healthScore") = Report.HealthScore
        Obj("crashCategory") = Report.CrashCategory
        Obj("crashTitle") = Report.CrashTitle
        Obj("headline") = Report.Headline
        Obj("suspectMods") = New JArray(Report.SuspectMods)
        Obj("facts") = New JArray(Report.Facts)
        Dim Mods = ForkCrashCareGetModFiles(GameDirectory)
        Obj("modFiles") = New JArray(Mods.Take(120))
        Obj("modFilesTruncated") = Mods.Count > 120
        Dim CrashPath = ForkCrashCareFindLatestCrashReport(InstanceDirectory, GameDirectory)
        Dim CrashExcerpt = ForkCrashCareReadTail(CrashPath, 3500)
        Dim LocalCount = 0
        CrashExcerpt = ForkDiagnoseRedact(CrashExcerpt, LocalCount)
        TotalRedactions += LocalCount
        Obj("crashExcerpt") = CrashExcerpt
        Dim LogPath = Path.Combine(GameDirectory, "logs", "latest.log")
        Dim LogText = ForkCrashCareReadTail(LogPath, 2500)
        LocalCount = 0
        LogText = ForkDiagnoseRedact(LogText, LocalCount)
        TotalRedactions += LocalCount
        Obj("latestLogExcerpt") = LogText
        Return Obj
    End Function

    Public Function ForkCrashCareBuildApiPayload(Report As ForkCrashCareReport, InstanceDirectory As String, GameDirectory As String, Config As ForkCrashCareApiConfig, Optional ByRef RedactionCount As Integer = 0) As String
        Dim TotalRedactions = 0
        Dim Context = ForkCrashCareBuildContext(Report, InstanceDirectory, GameDirectory, TotalRedactions)
        Dim SystemText = "你是 Minecraft 启动器 PCL-Fork 的崩溃自助修复助手。请用简单易懂的中文解释原因，并给出可以自动执行的修复方案。只输出一个 JSON 对象，不要 Markdown，不要代码块围栏。字段格式：{""title"":""简短标题"",""explanation"":""给小白看的通俗解释"",""confidence"":0到100的整数,""steps"":[{""title"":""步骤标题"",""detail"":""操作说明"",""kind"":""允许的动作"",""target"":""目标文件名或空""}],""safetyNotes"":[""安全说明""]}。允许的 kind 只有：disable-mod（target 必须是 modFiles 列表里真实存在的 .jar 文件名，不能包含路径）、safe-mode（target 留空）、restore-config（仅在存在配置备份时有意义，target 留空）、archive-crash-reports（target 留空）、manual（仅说明，target 留空）。不要建议执行命令、下载文件、修改注册表、删除存档或访问游戏目录以外的文件。最多给 5 个步骤。"
        Dim Messages As New JArray()
        Messages.Add(New JObject From {{"role", "system"}, {"content", SystemText}})
        Messages.Add(New JObject From {{"role", "user"}, {"content", Context.ToString(Formatting.None)}})
        Dim Payload As New JObject()
        Payload("model") = If(Config IsNot Nothing, If(Config.Model, "").Trim(), "")
        Payload("temperature") = 0.1
        Payload("stream") = False
        Payload("messages") = Messages
        RedactionCount = TotalRedactions
        Return Payload.ToString(Formatting.None)
    End Function

    Private Function ForkCrashCareSendChat(Config As ForkCrashCareApiConfig, PayloadJson As String, ByRef ErrorText As String) As String
        ErrorText = ""
        If Config Is Nothing Then
            ErrorText = "AI 修复配置为空。"
            Return Nothing
        End If
        Dim EndpointError = ForkCrashCareValidateEndpoint(Config.Endpoint)
        If EndpointError.Length > 0 Then
            ErrorText = EndpointError
            Return Nothing
        End If
        If String.IsNullOrWhiteSpace(Config.Model) Then
            ErrorText = "没有填写模型名称。"
            Return Nothing
        End If
        Try
            Using Client As New HttpClient()
                Client.Timeout = TimeSpan.FromSeconds(Math.Max(5, Math.Min(120, If(Config.TimeoutSeconds <= 0, 30, Config.TimeoutSeconds))))
                Using Request As New HttpRequestMessage(HttpMethod.Post, Config.Endpoint.Trim())
                    If Not String.IsNullOrWhiteSpace(Config.ApiKey) Then
                        Request.Headers.Authorization = New AuthenticationHeaderValue("Bearer", Config.ApiKey.Trim())
                    End If
                    Request.Headers.Accept.Add(New MediaTypeWithQualityHeaderValue("application/json"))
                    Request.Content = New StringContent(PayloadJson, Encoding.UTF8, "application/json")
                    Using Response = Client.SendAsync(Request).GetAwaiter().GetResult()
                        Dim Body = Response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                        If Not Response.IsSuccessStatusCode Then
                            Dim LocalCount = 0
                            Dim SafeBody = ForkDiagnoseRedact(If(Body, ""), LocalCount)
                            If SafeBody.Length > 300 Then SafeBody = SafeBody.Substring(0, 300) & "…"
                            ErrorText = $"API 返回 HTTP {CInt(Response.StatusCode)}：{SafeBody}"
                            Return Nothing
                        End If
                        Return Body
                    End Using
                End Using
            End Using
        Catch ex As Exception
            Dim LocalCount = 0
            Dim MessageText = ForkDiagnoseRedact(If(ex.Message, ex.GetType().Name), LocalCount)
            If MessageText.Length > 260 Then MessageText = MessageText.Substring(0, 260) & "…"
            ErrorText = "请求 API 失败：" & MessageText
            Return Nothing
        End Try
    End Function

    Private Function ForkCrashCareStripJsonFence(Content As String) As String
        If String.IsNullOrWhiteSpace(Content) Then Return ""
        Dim Text = Content.Trim()
        If Text.StartsWith("```", StringComparison.Ordinal) Then
            Dim FirstBreak = Text.IndexOf(vbLf)
            If FirstBreak >= 0 Then Text = Text.Substring(FirstBreak + 1)
            Dim LastFence = Text.LastIndexOf("```", StringComparison.Ordinal)
            If LastFence >= 0 Then Text = Text.Substring(0, LastFence)
        End If
        Dim Start = Text.IndexOf("{"c)
        Dim Finish = Text.LastIndexOf("}"c)
        If Start >= 0 AndAlso Finish > Start Then Text = Text.Substring(Start, Finish - Start + 1)
        Return Text.Trim()
    End Function

    Public Function ForkCrashCareParseApiResponse(ResponseJson As String, AllowedModFiles As List(Of String), Optional HasConfigBackup As Boolean = False, Optional ByRef ErrorText As String = Nothing) As ForkCrashCarePlan
        ErrorText = ""
        If String.IsNullOrWhiteSpace(ResponseJson) Then
            ErrorText = "API 返回内容为空。"
            Return Nothing
        End If
        Dim Content As String = ""
        Try
            Dim Root = JToken.Parse(ResponseJson)
            Dim RootObj = TryCast(Root, JObject)
            If RootObj Is Nothing Then
                ErrorText = "API 返回的不是 JSON 对象。"
                Return Nothing
            End If
            Dim Choices = TryCast(RootObj("choices"), JArray)
            If Choices IsNot Nothing AndAlso Choices.Count > 0 Then
                Dim First = TryCast(Choices(0), JObject)
                Dim MessageObj = TryCast(First?("message"), JObject)
                Dim ContentToken = MessageObj?("content")
                If ContentToken IsNot Nothing Then
                    If ContentToken.Type = JTokenType.Array Then
                        Content = String.Join("", ContentToken.Select(Function(T) T("text")?.ToString()))
                    Else
                        Content = ContentToken.ToString()
                    End If
                End If
            Else
                Content = RootObj.ToString(Formatting.None)
            End If
        Catch ex As Exception
            ErrorText = "解析 API 响应失败：" & ex.Message
            Return Nothing
        End Try
        Content = ForkCrashCareStripJsonFence(Content)
        If Content.Length = 0 Then
            ErrorText = "API 响应中没有可用的助手内容。"
            Return Nothing
        End If
        Dim PlanObj As JObject
        Try
            PlanObj = JObject.Parse(Content)
        Catch ex As Exception
            ErrorText = "AI 返回内容不是有效 JSON：" & ex.Message
            Return Nothing
        End Try
        If AllowedModFiles Is Nothing Then AllowedModFiles = New List(Of String)
        Dim AllowedSet As New HashSet(Of String)(AllowedModFiles, StringComparer.OrdinalIgnoreCase)
        Dim Plan As New ForkCrashCarePlan With {
            .Source = "api",
            .Title = If(PlanObj("title")?.ToString(), "AI 崩溃修复方案").Trim(),
            .Explanation = If(PlanObj("explanation")?.ToString(), "").Trim(),
            .Confidence = 70
        }
        If String.IsNullOrWhiteSpace(Plan.Title) Then Plan.Title = "AI 崩溃修复方案"
        Dim ConfidenceValue As Integer = 70
        If Integer.TryParse(If(PlanObj("confidence")?.ToString(), ""), ConfidenceValue) Then Plan.Confidence = Math.Max(0, Math.Min(100, ConfidenceValue))
        If Plan.Explanation.Length > 2000 Then Plan.Explanation = Plan.Explanation.Substring(0, 2000) & "…"
        Dim StepsArray = TryCast(PlanObj("steps"), JArray)
        If StepsArray Is Nothing Then StepsArray = TryCast(PlanObj("actions"), JArray)
        Dim ExecutableAdded = 0
        If StepsArray IsNot Nothing Then
            For Each StepToken In StepsArray.Take(10)
                Dim StepObj = TryCast(StepToken, JObject)
                If StepObj Is Nothing Then Continue For
                Dim RawKind = If(StepObj("kind")?.ToString(), If(StepObj("action")?.ToString(), "manual"))
                Dim Kind = ForkCrashCareNormalizeKind(RawKind)
                Dim Target = If(StepObj("target")?.ToString(), "").Trim()
                Dim Title = If(StepObj("title")?.ToString(), "").Trim()
                Dim Detail = If(StepObj("detail")?.ToString(), If(StepObj("description")?.ToString(), "")).Trim()
                If Title.Length > 160 Then Title = Title.Substring(0, 160) & "…"
                If Detail.Length > 600 Then Detail = Detail.Substring(0, 600) & "…"
                If Kind = "manual" AndAlso String.Equals(If(RawKind, "").Trim(), "", StringComparison.OrdinalIgnoreCase) AndAlso Title.Length = 0 AndAlso Detail.Length = 0 Then Continue For
                If Kind = "disable-mod" Then
                    Dim Candidate As String = Nothing
                    If Not String.IsNullOrWhiteSpace(Target) AndAlso Path.GetFileName(Target) = Target AndAlso Not Target.Contains("/") AndAlso Not Target.Contains("\") AndAlso Target.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) Then
                        Candidate = AllowedModFiles.FirstOrDefault(Function(F) String.Equals(F, Target, StringComparison.OrdinalIgnoreCase))
                    End If
                    If String.IsNullOrEmpty(Candidate) Then
                        Plan.SafetyNotes.Add("已忽略不在当前 Mod 列表中的隔离操作：" & If(Target.Length > 0, Target, "（空目标）"))
                        Continue For
                    End If
                    Target = Candidate
                ElseIf Kind = "restore-config" Then
                    If Not HasConfigBackup Then
                        Plan.SafetyNotes.Add("已忽略恢复配置操作：当前没有可用的 options.txt 备份。")
                        Continue For
                    End If
                    Target = ""
                ElseIf Kind = "safe-mode" OrElse Kind = "archive-crash-reports" Then
                    Target = ""
                Else
                    Dim ManualRaw = If(RawKind, "").Trim().ToLowerInvariant()
                    If ManualRaw = "" OrElse ManualRaw = "manual" OrElse ManualRaw = "guide" OrElse ManualRaw = "none" Then
                        Kind = "manual"
                        Target = ""
                    Else
                        Plan.SafetyNotes.Add("已忽略不支持的自动操作：" & If(RawKind, "").Trim())
                        Continue For
                    End If
                End If
                If Kind <> "manual" Then
                    If ExecutableAdded >= 5 Then
                        Kind = "manual"
                        Target = ""
                        Detail = If(Detail.Length > 0, "（自动步骤已达上限，改为手动参考）" & Detail, "（自动步骤已达上限，改为手动参考）")
                    Else
                        ExecutableAdded += 1
                    End If
                End If
                If Title.Length = 0 Then Title = If(Kind = "manual", "参考建议", "自动修复步骤")
                Plan.Steps.Add(New ForkCrashCareStep With {.Kind = Kind, .Target = Target, .Title = Title, .Detail = Detail})
            Next
        End If
        If Plan.Steps.Count = 0 Then
            If Plan.Explanation.Length > 0 Then
                Plan.Steps.Add(New ForkCrashCareStep With {.Kind = "manual", .Title = "按 AI 说明检查", .Detail = Plan.Explanation})
            Else
                ErrorText = "AI 返回内容没有给出可读的步骤或解释。"
                Return Nothing
            End If
        End If
        Plan.SafetyNotes.Add("所有自动修复都会先备份到实例目录的 .pcl-fork-rescue 下，不会自动删除存档；AI 给出的操作已通过本地白名单校验。")
        Dim ExtraNotes = TryCast(PlanObj("safetyNotes"), JArray)
        If ExtraNotes IsNot Nothing Then
            For Each NoteToken In ExtraNotes.Take(5)
                Dim NoteText = NoteToken?.ToString()
                If Not String.IsNullOrWhiteSpace(NoteText) Then
                    If NoteText.Length > 240 Then NoteText = NoteText.Substring(0, 240) & "…"
                    Plan.SafetyNotes.Add(NoteText)
                End If
            Next
        End If
        Return Plan
    End Function

    Public Function ForkCrashCareRequestApiPlan(Report As ForkCrashCareReport, InstanceDirectory As String, GameDirectory As String, Config As ForkCrashCareApiConfig, Optional ByRef ErrorText As String = Nothing) As ForkCrashCarePlan
        ErrorText = ""
        If Report Is Nothing Then
            ErrorText = "缺少崩溃分析报告。"
            Return Nothing
        End If
        Dim Redactions = 0
        Dim Payload = ForkCrashCareBuildApiPayload(Report, InstanceDirectory, GameDirectory, Config, Redactions)
        Dim ResponseBody = ForkCrashCareSendChat(Config, Payload, ErrorText)
        If ResponseBody Is Nothing Then Return Nothing
        Dim AllowedMods = ForkCrashCareGetModFiles(GameDirectory)
        Dim HasBackup = ForkCrashCareFindLatestOptionsBackup(GameDirectory).Length > 0
        Dim ParseError As String = ""
        Dim Plan = ForkCrashCareParseApiResponse(ResponseBody, AllowedMods, HasBackup, ParseError)
        If Plan Is Nothing Then
            ErrorText = ParseError
            Return Nothing
        End If
        Return Plan
    End Function

    Private Function ForkCrashCarePlanBackupDirectory(InstanceDirectory As String) As String
        Dim RescueRoot = Path.Combine(InstanceDirectory, ".pcl-fork-rescue")
        Dim BaseName = DateTime.Now.ToString("yyyyMMdd-HHmmss") & "-care"
        Dim Candidate = Path.Combine(RescueRoot, BaseName)
        Dim Index = 2
        While Directory.Exists(Candidate)
            Candidate = Path.Combine(RescueRoot, BaseName & "-" & Index)
            Index += 1
        End While
        Return Candidate
    End Function

    Private Function ForkCrashCareMoveUnique(SourcePath As String, TargetDirectory As String, ActionLabel As String, Result As ForkCrashRepairResult, DryRun As Boolean) As Boolean
        If Not File.Exists(SourcePath) Then
            Result.Warnings.Add("文件不存在，跳过" & ActionLabel & "：" & Path.GetFileName(SourcePath))
            Return False
        End If
        Try
            Dim FileName = Path.GetFileName(SourcePath)
            If DryRun Then
                Result.Actions.Add($"（演练）将{ActionLabel}：{FileName} → {Path.Combine(TargetDirectory, FileName)}")
                Result.AppliedCount += 1
                Return True
            End If
            Directory.CreateDirectory(TargetDirectory)
            Dim TargetPath = Path.Combine(TargetDirectory, FileName)
            Dim Index = 2
            While File.Exists(TargetPath)
                TargetPath = Path.Combine(TargetDirectory, Path.GetFileNameWithoutExtension(SourcePath) & "_" & Index & Path.GetExtension(SourcePath))
                Index += 1
            End While
            Try
                File.Move(SourcePath, TargetPath)
            Catch
                File.Copy(SourcePath, TargetPath, False)
                File.Delete(SourcePath)
            End Try
            Result.Actions.Add($"{ActionLabel}：{FileName} → {TargetPath}")
            Result.AppliedCount += 1
            Return True
        Catch ex As Exception
            Result.Warnings.Add($"{ActionLabel}失败（{Path.GetFileName(SourcePath)}）：{ex.Message}")
            Return False
        End Try
    End Function

    Public Function ForkCrashCareApplyPlan(InstanceDirectory As String, Optional GameDirectory As String = Nothing, Optional Plan As ForkCrashCarePlan = Nothing, Optional DryRun As Boolean = False) As ForkCrashRepairResult
        Dim Result As New ForkCrashRepairResult With {.DryRun = DryRun}
        Dim VersionRoot = ForkCrashCareTrimDirectory(InstanceDirectory)
        If VersionRoot.Length = 0 OrElse Not Directory.Exists(VersionRoot) Then
            Result.Success = False
            Result.Warnings.Add("实例目录不存在，无法执行修复。")
            Return Result
        End If
        Dim ActualGame = If(String.IsNullOrWhiteSpace(GameDirectory), ForkHealthInferGameDirectory(VersionRoot), ForkCrashCareTrimDirectory(GameDirectory))
        If Plan Is Nothing Then Plan = ForkCrashCareAnalyzeInstance(VersionRoot, ActualGame).LocalPlan
        If Plan Is Nothing OrElse Plan.Steps Is Nothing Then
            Result.Success = False
            Result.Warnings.Add("没有可用的修复方案。")
            Return Result
        End If
        Dim BackupDir = ForkCrashCarePlanBackupDirectory(VersionRoot)
        Result.BackupDirectory = BackupDir
        If Not Directory.Exists(ActualGame) Then
            Result.Success = False
            Result.Warnings.Add("游戏目录不存在：" & ActualGame)
            Return Result
        End If
        Dim SameRoot As Boolean
        Try
            SameRoot = String.Equals(Path.GetFullPath(ActualGame).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                                      Path.GetFullPath(VersionRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                                      StringComparison.OrdinalIgnoreCase)
        Catch
            SameRoot = String.Equals(ActualGame, VersionRoot, StringComparison.OrdinalIgnoreCase)
        End Try
        If Not SameRoot AndAlso Plan.ExecutableSteps().Count > 0 Then
            Result.Success = False
            Result.Warnings.Add($"检测到共享游戏目录（{ActualGame}）：为避免影响其他实例，本次不自动修改共享目录中的文件；请启用版本隔离后再执行，或按手动建议处理。")
            Return Result
        End If
        If Not DryRun Then
            Try
                Directory.CreateDirectory(BackupDir)
                File.WriteAllText(Path.Combine(BackupDir, "crash-care-plan.txt"), Plan.ToSummary(), Encoding.UTF8)
            Catch ex As Exception
                Result.Success = False
                Result.Warnings.Add("无法创建修复备份目录：" & ex.Message)
                Return Result
            End Try
        End If
        For Each StepItem In Plan.Steps
            If StepItem Is Nothing Then Continue For
            Select Case ForkCrashCareNormalizeKind(StepItem.Kind)
                Case "disable-mod"
                    Dim Target = If(StepItem.Target, "").Trim()
                    If String.IsNullOrWhiteSpace(Target) OrElse Path.GetFileName(Target) <> Target OrElse Target.Contains("/") OrElse Target.Contains("\") OrElse Not Target.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) Then
                        Result.Warnings.Add("忽略无效的 Mod 目标：" & If(Target.Length > 0, Target, "（空）"))
                        Continue For
                    End If
                    Dim SourcePath = Path.Combine(ActualGame, "mods", Target)
                    If Not File.Exists(SourcePath) Then
                        Result.Warnings.Add("Mod 文件不存在，可能已被处理：" & Target)
                        Continue For
                    End If
                    Dim IgnoredMod = ForkCrashCareMoveUnique(SourcePath, Path.Combine(BackupDir, "quarantined-mods"), "隔离 Mod", Result, DryRun)
                Case "safe-mode"
                    Dim ModsDir = Path.Combine(ActualGame, "mods")
                    If Directory.Exists(ModsDir) Then
                        Try
                            For Each ModFile In Directory.GetFiles(ModsDir, "*.jar", SearchOption.TopDirectoryOnly)
                                Dim IgnoredSafe = ForkCrashCareMoveUnique(ModFile, Path.Combine(BackupDir, "safe-mode-mods"), "安全模式隔离 Mod", Result, DryRun)
                            Next
                        Catch ex As Exception
                            Result.Warnings.Add("安全模式隔离 Mod 失败：" & ex.Message)
                        End Try
                    End If
                Case "restore-config"
                    Dim OptionsPath = Path.Combine(ActualGame, "options.txt")
                    Dim BackupOption = ForkCrashCareFindLatestOptionsBackup(ActualGame)
                    If BackupOption.Length = 0 Then
                        Result.Warnings.Add("没有找到可用的 options.txt 备份，未恢复配置。")
                        Continue For
                    End If
                    Try
                        If DryRun Then
                            Result.Actions.Add($"（演练）将备份当前 options.txt 并从 {Path.GetFileName(BackupOption)} 恢复")
                            Result.AppliedCount += 1
                        Else
                            If File.Exists(OptionsPath) Then
                                Try
                                    Dim IgnoredOptions = ForkCrashCareMoveUnique(OptionsPath, Path.Combine(BackupDir, "config-broken"), "隔离损坏配置", Result, False)
                                Catch
                                End Try
                            End If
                            File.Copy(BackupOption, OptionsPath, True)
                            Result.Actions.Add($"已从 {Path.GetFileName(BackupOption)} 恢复 options.txt")
                            Result.AppliedCount += 1
                        End If
                    Catch ex As Exception
                        Result.Warnings.Add("恢复 options.txt 失败：" & ex.Message)
                    End Try
                Case "archive-crash-reports"
                    Dim CrashDir = Path.Combine(ActualGame, "crash-reports")
                    If Directory.Exists(CrashDir) Then
                        Try
                            For Each CrashFile In Directory.GetFiles(CrashDir, "crash-*.txt", SearchOption.TopDirectoryOnly)
                                Dim IgnoredCrash = ForkCrashCareMoveUnique(CrashFile, Path.Combine(BackupDir, "crash-reports"), "归档崩溃报告", Result, DryRun)
                            Next
                        Catch ex As Exception
                            Result.Warnings.Add("归档崩溃报告失败：" & ex.Message)
                        End Try
                    End If
                Case Else
                    Result.SkippedCount += 1
            End Select
        Next
        If Result.AppliedCount = 0 AndAlso Result.Warnings.Count = 0 Then
            Result.Success = False
            Result.Warnings.Add("当前方案没有可自动执行的操作，请按手动建议处理。")
        End If
        If Not DryRun Then
            Try
                Dim ReportText As New StringBuilder()
                ReportText.AppendLine("PCL-Fork 崩溃自助修复报告")
                ReportText.AppendLine("时间：" & DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
                ReportText.AppendLine(Result.ToSummary())
                File.WriteAllText(Path.Combine(BackupDir, "crash-care-report.txt"), ReportText.ToString(), Encoding.UTF8)
            Catch
            End Try
        End If
        Return Result
    End Function

End Module
