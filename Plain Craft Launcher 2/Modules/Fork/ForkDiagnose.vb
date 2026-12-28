Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>Fork 实验室：单条本地诊断结论（所有文本均已脱敏）。</summary>
Public Class ForkDiagnosisFinding
    Public Property Code As String = ""
    Public Property Severity As String = "info"
    Public Property Title As String = ""
    Public Property Evidence As String = ""
    Public Property Suggestion As String = ""
    Public Property Confidence As Integer = 80
    Public Property Source As String = "diagnose"

    Public Function ToJson() As JObject
        Dim Obj As New JObject()
        Obj("code") = Code
        Obj("severity") = Severity
        Obj("title") = Title
        Obj("evidence") = Evidence
        Obj("suggestion") = Suggestion
        Obj("confidence") = Confidence
        Obj("source") = Source
        Return Obj
    End Function
End Class

''' <summary>Fork 实验室：隐私优先的本地智能诊断报告。</summary>
Public Class ForkDiagnosisReport
    Public Property InstanceName As String = ""
    Public Property Status As String = "healthy"
    Public Property HealthScore As Integer = 100
    Public Property PrivacyMode As String = "local-only"
    Public Property NetworkUsed As Boolean = False
    Public Property GeneratedAtUtc As String = ""
    Public Property LogAnalyzed As Boolean = False
    Public Property LogLinesRead As Integer = 0
    Public Property LogFindings As Integer = 0
    Public Property ModCount As Integer = 0
    Public Property Findings As New List(Of ForkDiagnosisFinding)
    Public Property RedactionCount As Integer = 0

    Public ReadOnly Property ErrorCount As Integer
        Get
            Return Findings.Where(Function(F) F.Severity = "error").Count()
        End Get
    End Property

    Public ReadOnly Property WarningCount As Integer
        Get
            Return Findings.Where(Function(F) F.Severity = "warn").Count()
        End Get
    End Property

    Public Function ToJson() As JObject
        Dim Root As New JObject()
        Root("schema") = 1
        Root("tool") = "pcl-fork-diagnose"
        Root("instance") = InstanceName
        Root("status") = Status
        Root("healthScore") = HealthScore
        Root("privacyMode") = PrivacyMode
        Root("networkUsed") = NetworkUsed
        Root("generatedAtUtc") = GeneratedAtUtc
        Root("redactionCount") = RedactionCount
        Root("logAnalyzed") = LogAnalyzed
        Root("logLinesRead") = LogLinesRead
        Root("logFindings") = LogFindings
        Root("modCount") = ModCount
        Root("errorCount") = ErrorCount
        Root("warningCount") = WarningCount
        Dim Arr As New JArray()
        For Each Item In Findings
            Arr.Add(Item.ToJson())
        Next
        Root("findings") = Arr
        Root("summary") = ToSummary()
        Return Root
    End Function

    Public Function ToSummary() As String
        Dim Builder As New StringBuilder()
        Builder.AppendLine($"实例：{InstanceName}")
        Builder.AppendLine($"诊断结论：{If(Status = "healthy", "健康", If(Status = "warning", "存在警告", "存在错误"))}（错误 {ErrorCount}，警告 {WarningCount}，健康评分 {HealthScore}/100）")
        Builder.AppendLine($"隐私模式：{PrivacyMode}（全程离线，未发起任何网络请求；所有输出已脱敏）")
        If LogAnalyzed Then Builder.AppendLine($"日志分析：读取 {LogLinesRead} 行，命中 {LogFindings} 类问题")
        Builder.AppendLine($"Mod 数量：{ModCount}")
        Builder.AppendLine()
        If Findings.Count = 0 Then
            Builder.AppendLine("未发现明确问题。")
            Return Builder.ToString().TrimEnd()
        End If
        Dim Index = 0
        For Each Item In Findings
            Index += 1
            Builder.AppendLine($"{Index}. [{Item.Severity.ToUpperInvariant()}] {Item.Title}（置信度 {Item.Confidence}%）")
            If Not String.IsNullOrWhiteSpace(Item.Evidence) Then Builder.AppendLine("   证据：" & Item.Evidence)
            If Not String.IsNullOrWhiteSpace(Item.Suggestion) Then Builder.AppendLine("   建议：" & Item.Suggestion)
        Next
        Return Builder.ToString().TrimEnd()
    End Function
End Class

''' <summary>
''' Fork 实验室：隐私优先本地智能诊断。
''' 只读取本机实例文件与日志，不联网、不上传；输出的全部字段、证据与摘要都会强制脱敏。
''' </summary>
Public Module ForkDiagnose

    Private Const ForkDiagMaxLogBytes As Long = 512 * 1024
    Private Const ForkDiagMaxEvidenceSanitizeChars As Integer = 4096

    Private NotInheritable Class ForkDiagRule
        Public Property Pattern As Regex
        Public Property Code As String
        Public Property Severity As String
        Public Property Title As String
        Public Property Suggestion As String
        Public Property Confidence As Integer
    End Class

    Private ReadOnly ForkDiagRules As ForkDiagRule() = {
        New ForkDiagRule With {.Pattern = New Regex("OutOfMemoryError|Java heap space|Could not reserve enough space|GC overhead limit exceeded", RegexOptions.IgnoreCase Or RegexOptions.Compiled),
            .Code = "LOG_MEMORY", .Severity = "error", .Title = "内存不足（OutOfMemory）", .Confidence = 92,
            .Suggestion = "在启动设置中适当提高最大内存（建议 4~8 GB），关闭占用较高的 Mod，或改用 64 位 Java；不要超过物理内存的 70%。"},
        New ForkDiagRule With {.Pattern = New Regex("UnsupportedClassVersionError|class file version \d+", RegexOptions.IgnoreCase Or RegexOptions.Compiled),
            .Code = "LOG_JAVA_VERSION", .Severity = "error", .Title = "Java 版本与游戏/Mod 不匹配", .Confidence = 90,
            .Suggestion = "按实例版本要求切换 Java：1.16.5 及以下常用 Java 8，1.17 常用 Java 16/17，1.20+ 常用 Java 17/21。"},
        New ForkDiagRule With {.Pattern = New Regex("NoClassDefFoundError|ClassNotFoundException|java\.lang\.LinkageError", RegexOptions.IgnoreCase Or RegexOptions.Compiled),
            .Code = "LOG_MISSING_CLASS", .Severity = "error", .Title = "缺少类或依赖库", .Confidence = 82,
            .Suggestion = "检查是否缺少前置 Mod 或依赖库，确认 Java 版本与 Loader 版本，并尝试重新下载该 Mod。"},
        New ForkDiagRule With {.Pattern = New Regex("Missing or unsupported mandatory dependencies|Missing dependencies|requires [^\r\n]{1,200}? which is missing|depends on [^\r\n]{1,200}? which is missing|Incompatible mod set", RegexOptions.IgnoreCase Or RegexOptions.Compiled),
            .Code = "LOG_MISSING_DEPENDENCY", .Severity = "error", .Title = "Mod 缺少前置或版本不兼容", .Confidence = 90,
            .Suggestion = "使用「Mod 依赖预检」查看缺失依赖与版本范围，补齐对应前置 Mod 或调整版本。"},
        New ForkDiagRule With {.Pattern = New Regex("DuplicateModsFoundException|Duplicate mods|duplicat(e|ed) mod", RegexOptions.IgnoreCase Or RegexOptions.Compiled),
            .Code = "LOG_DUPLICATE_MOD", .Severity = "error", .Title = "存在重复安装的 Mod", .Confidence = 94,
            .Suggestion = "删除 mods 目录中重复 ID 的旧版本文件，只保留一个版本。"},
        New ForkDiagRule With {.Pattern = New Regex("Mixin apply failed|MixinTransformerError|MixinApplyError|mixin[^\r\n]{0,100}?failed", RegexOptions.IgnoreCase Or RegexOptions.Compiled),
            .Code = "LOG_MIXIN", .Severity = "error", .Title = "Mixin 注入失败（Mod 冲突或版本不适配）", .Confidence = 84,
            .Suggestion = "更新或移除近期新增的 Mod，确认所有 Mod 均适配当前游戏版本与 Loader；可先用二分法定位冲突 Mod。"},
        New ForkDiagRule With {.Pattern = New Regex("GLFW error|OpenGL[^\r\n]{0,100}?(?:error|not supported)|Pixel format not accelerated|WGL:[^\r\n]{0,100}?failed", RegexOptions.IgnoreCase Or RegexOptions.Compiled),
            .Code = "LOG_GRAPHICS", .Severity = "warn", .Title = "图形驱动或 OpenGL 异常", .Confidence = 78,
            .Suggestion = "更新显卡驱动，确认未强制使用核显；远程桌面/虚拟机环境可尝试软件渲染或更换启动参数。"},
        New ForkDiagRule With {.Pattern = New Regex("UnknownHostException|ConnectException|Connection timed out|SocketTimeoutException|Failed to download|Failed to connect|Could not connect to", RegexOptions.IgnoreCase Or RegexOptions.Compiled),
            .Code = "LOG_NETWORK", .Severity = "warn", .Title = "下载或网络连接失败", .Confidence = 80,
            .Suggestion = "检查网络与代理设置，切换下载源后重试；已下载文件会复用共享下载缓存。"},
        New ForkDiagRule With {.Pattern = New Regex("AccessDeniedException|Permission denied|Access is denied|另一个程序正在使用此文件", RegexOptions.IgnoreCase Or RegexOptions.Compiled),
            .Code = "LOG_PERMISSION", .Severity = "warn", .Title = "文件被占用或权限不足", .Confidence = 85,
            .Suggestion = "关闭占用该目录的程序（游戏进程、杀毒软件、同步盘），将游戏目录移到普通用户可写位置后重试。"},
        New ForkDiagRule With {.Pattern = New Regex("Failed to load mod|Mod loading failed|ModLoadingException|Error loading mod", RegexOptions.IgnoreCase Or RegexOptions.Compiled),
            .Code = "LOG_MOD_LOAD", .Severity = "error", .Title = "Mod 加载阶段失败", .Confidence = 86,
            .Suggestion = "查看崩溃报告中的具体 Mod 名称，先更新或移除异常 Mod；可执行智能急救隔离损坏文件。"}
    }

    ''' <summary>脱敏文本：移除本机路径、用户名、主机名、邮箱、IP、UUID、令牌等敏感信息。</summary>
    Public Function ForkDiagnoseRedact(Text As String, Optional ByRef RedactionCount As Integer = 0) As String
        Dim Count = 0
        If String.IsNullOrEmpty(Text) Then
            RedactionCount = 0
            Return Text
        End If
        Dim Result = Text
        Try
            ' 1) 凭据与令牌：先处理整行 Cookie / Authorization 头，再处理键值、命令行参数与认证方案
            Result = Regex.Replace(Result, "(?im)^([ \t]*(?:set-cookie|cookie|proxy-authorization|authorization)[ \t]*:[ \t]*)(.+)$", Function(M)
                If M.Groups(2).Value.Trim().StartsWith("<已脱敏>", StringComparison.Ordinal) Then Return M.Value
                Count += 1
                Return M.Groups(1).Value & "<已脱敏>"
            End Function)
            Result = Regex.Replace(Result, "(?i)(--(?:access[_-]?token|session[_-]?token|refresh[_-]?token|id[_-]?token|auth[_-]?token|client[_-]?token|password|passwd|token|secret|api[_-]?key|session|username|user|account|player)(?:=|\s+))(?!<已脱敏>)(?:""[^""]*""|'[^']*'|\S+)", Function(M)
                Count += 1
                Return M.Groups(1).Value & "<已脱敏>"
            End Function)
            Result = Regex.Replace(Result, "(?i)(\bauthorization\b[""']?\s*[:=]\s*[""']?)(?:(?:basic|bearer|digest|token)\s+)?(?!<已脱敏>)([^\s,;""'\r\n]+)", Function(M)
                Count += 1
                Return M.Groups(1).Value & "<已脱敏>"
            End Function)
            Result = Regex.Replace(Result, "(?i)(\bcookie\s*[:=]\s*)(?!<已脱敏>)[^\r\n]+", Function(M)
                Count += 1
                Return M.Groups(1).Value & "<已脱敏>"
            End Function)
            Result = Regex.Replace(Result, "(?i)\b(bearer)\s+(?!<已脱敏>)[A-Za-z0-9._~+/=\-]{6,}", Function(M)
                Count += 1
                Return M.Groups(1).Value & " <已脱敏>"
            End Function)
            Result = Regex.Replace(Result, "(?i)([""']?)(access[_-]?token|session[_-]?token|refresh[_-]?token|id[_-]?token|auth[_-]?token|client[_-]?token|token|password|passwd|pwd|secret|client[_-]?secret|api[_-]?key|authorization|cookie|set-cookie|sessionid|session|sessdata|bili_jct|csrf|dedeuserid(?:__ckmd5)?|uuid|username|user|account|playername|player)([""']?\s*[:=]\s*)(""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*'|[^\s,;，；}\]]+)", Function(M)
                Dim ValueText = M.Groups(4).Value.Trim().Trim(ChrW(34)).Trim("'"c)
                If ValueText.StartsWith("<已脱敏>", StringComparison.Ordinal) Then Return M.Value
                Count += 1
                Return M.Groups(1).Value & M.Groups(2).Value & M.Groups(3).Value & "<已脱敏>"
            End Function)
            ' 1b) 常见的无键名裸令牌（JWT / GitHub 令牌）
            Result = Regex.Replace(Result, "\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}", Function(M)
                Count += 1
                Return "<令牌>"
            End Function)
            Result = Regex.Replace(Result, "\b(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})", Function(M)
                Count += 1
                Return "<令牌>"
            End Function)
            ' 2) 邮箱
            ' 使用有界量词与负向后顾，避免在无 @ 的超长字符串上发生 O(n²) 回溯
            Result = Regex.Replace(Result, "(?<![A-Za-z0-9._%+\-])[A-Za-z0-9._%+\-]{1,64}@[A-Za-z0-9.\-]{1,253}\.[A-Za-z]{2,24}", Function(M)
                Count += 1
                Return "<邮箱>"
            End Function)
            ' 3) UUID
            Result = Regex.Replace(Result, "(?i)\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b", Function(M)
                Count += 1
                Return "<UUID>"
            End Function)
            ' 4) 本机路径（Windows / UNC / 类 Unix 用户目录）
            Result = Regex.Replace(Result, "(?i)\b[A-Z]:\\(?:[^\\/:*?""<>|\r\n]+\\)*[^\\/:*?""<>|\r\n]*", Function(M)
                Count += 1
                Return "<本机路径>"
            End Function)
            Result = Regex.Replace(Result, "\\\\[A-Za-z0-9._\-]+\\[^\s""']+", Function(M)
                Count += 1
                Return "<本机路径>"
            End Function)
            Result = Regex.Replace(Result, "(?i)(?:/Users/|/home/)[^/\s""']+[^\s""']*", Function(M)
                Count += 1
                Return "<本机路径>"
            End Function)
            ' 5) 用户名、主机名（在路径脱敏后执行，避免误伤的剩余字面量）
            Dim UserName = Environment.UserName
            If Not String.IsNullOrWhiteSpace(UserName) AndAlso UserName.Length >= 3 Then
                Result = Regex.Replace(Result, Regex.Escape(UserName), Function(M)
                    Count += 1
                    Return "<用户名>"
                End Function, RegexOptions.IgnoreCase)
            End If
            Dim MachineName = Environment.MachineName
            If Not String.IsNullOrWhiteSpace(MachineName) AndAlso MachineName.Length >= 4 Then
                Result = Regex.Replace(Result, "\b" & Regex.Escape(MachineName) & "\b", Function(M)
                    Count += 1
                    Return "<主机名>"
                End Function, RegexOptions.IgnoreCase)
            End If
            ' 6) IPv4（校验每段 0~255，避免误伤普通版本号以外的内容）
            Result = Regex.Replace(Result, "\b(?:\d{1,3}\.){3}\d{1,3}\b", Function(M)
                Dim Parts = M.Value.Split("."c)
                For Each Part In Parts
                    Dim V As Integer
                    If Not Integer.TryParse(Part, V) OrElse V < 0 OrElse V > 255 Then Return M.Value
                Next
                Count += 1
                Return "<IP>"
            End Function)
        ' 7) IPv6（要求完整 8 段或含 :: 压缩形式，避免误伤 12:34:56 时间戳）
            Result = Regex.Replace(Result, "(?i)(?<![0-9a-f:])\[?[0-9a-f]{0,4}(?::[0-9a-f]{0,4}){2,7}(?:%[0-9a-z_.\-]+)?\]?(?![0-9a-f:])", Function(M)
                Dim TokenText = M.Value.Trim("["c, "]"c)
                Dim ZoneIndex = TokenText.IndexOf("%"c)
                If ZoneIndex >= 0 Then TokenText = TokenText.Substring(0, ZoneIndex)
                If TokenText.IndexOf("::", StringComparison.Ordinal) >= 0 Then
                    If TokenText.Length < 3 OrElse Not TokenText.Any(Function(C) "0123456789abcdefABCDEF".IndexOf(C) >= 0) Then Return M.Value
                Else
                    Dim Segments = TokenText.Split(":"c)
                    If Segments.Length <> 8 OrElse Segments.Any(Function(S) S.Length = 0) Then Return M.Value
                End If
                Count += 1
                Return "<IPv6>"
            End Function)
        Catch
        End Try
        RedactionCount = Count
        Return Result
    End Function

    Private Function ForkDiagSanitize(Text As String, ByRef TotalRedactions As Integer) As String
        Dim LocalCount = 0
        Dim Redacted = ForkDiagnoseRedact(If(Text, ""), LocalCount)
        TotalRedactions += LocalCount
        Return Redacted
    End Function

    Private Function ForkDiagTruncate(Text As String, MaxLength As Integer) As String
        If String.IsNullOrEmpty(Text) Then Return ""
        Dim SingleLine = Text.Replace(vbCrLf, " ").Replace(vbLf, " ").Replace(vbCr, " ").Trim()
        If SingleLine.Length <= MaxLength Then Return SingleLine
        Return SingleLine.Substring(0, MaxLength) & "…"
    End Function

    Private Function ForkDiagReadTail(FilePath As String, ByRef LinesRead As Integer) As String
        LinesRead = 0
        If Not File.Exists(FilePath) Then Return ""
        Try
            Using Stream As New FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                Dim Length As Long = Stream.Length
                Dim Start As Long = Math.Max(0, Length - ForkDiagMaxLogBytes)
                Stream.Seek(Start, SeekOrigin.Begin)
                Using Reader As New StreamReader(Stream, Encoding.UTF8, True)
                    Dim Text = Reader.ReadToEnd()
                    If Start > 0 Then
                        Dim FirstBreak = Text.IndexOf(vbLf)
                        If FirstBreak >= 0 AndAlso FirstBreak + 1 < Text.Length Then Text = Text.Substring(FirstBreak + 1)
                    End If
                    LinesRead = Text.Split(New String() {vbCrLf, vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries).Length
                    Return Text
                End Using
            End Using
        Catch
            Return ""
        End Try
    End Function

    Private Function ForkDiagFindLogFile(InstanceDirectory As String, GameDirectory As String, ByRef SourceName As String) As String
        Dim Candidates As New List(Of String)
        If Not String.IsNullOrWhiteSpace(GameDirectory) Then
            Candidates.Add(Path.Combine(GameDirectory, "logs", "latest.log"))
            Candidates.Add(Path.Combine(GameDirectory, "logs", "debug.log"))
        End If
        If Not String.IsNullOrWhiteSpace(InstanceDirectory) Then
            Candidates.Add(Path.Combine(InstanceDirectory, "logs", "latest.log"))
        End If
        For Each CandidatePath In Candidates
            If File.Exists(CandidatePath) Then
                SourceName = Path.GetFileName(CandidatePath)
                Return CandidatePath
            End If
        Next
        SourceName = ""
        Return ""
    End Function

    Private Function ForkDiagFindLatestCrashReport(InstanceDirectory As String, GameDirectory As String) As String
        Dim Dirs As New List(Of String)
        If Not String.IsNullOrWhiteSpace(GameDirectory) Then Dirs.Add(Path.Combine(GameDirectory, "crash-reports"))
        If Not String.IsNullOrWhiteSpace(InstanceDirectory) Then Dirs.Add(Path.Combine(InstanceDirectory, "crash-reports"))
        Dim Latest As String = ""
        Dim LatestTime As DateTime = DateTime.MinValue
        For Each Folder In Dirs
            If Not Directory.Exists(Folder) Then Continue For
            Try
                For Each FilePath In Directory.GetFiles(Folder, "*.txt")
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

    Private Sub ForkDiagAdd(Findings As List(Of ForkDiagnosisFinding), SeenCodes As HashSet(Of String), Finding As ForkDiagnosisFinding)
        If Finding Is Nothing OrElse String.IsNullOrWhiteSpace(Finding.Code) Then Return
        Dim Key = Finding.Code & "|" & Finding.Title
        If SeenCodes.Contains(Key) Then Return
        SeenCodes.Add(Key)
        Findings.Add(Finding)
    End Sub

    ''' <summary>执行隐私优先的本地智能诊断：只读文件、零联网、全字段脱敏。</summary>
    Public Function ForkDiagnoseInstance(InstanceDirectory As String, Optional GameDirectory As String = Nothing) As ForkDiagnosisReport
        Dim Report As New ForkDiagnosisReport With {
            .GeneratedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            .PrivacyMode = "local-only",
            .NetworkUsed = False
        }
        Dim TotalRedactions = 0
        Dim Findings As New List(Of ForkDiagnosisFinding)
        Dim SeenCodes As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Try
            Dim TrimmedInstance = If(InstanceDirectory, "").Trim()
            Dim ActualGame = If(String.IsNullOrWhiteSpace(GameDirectory), ForkHealthInferGameDirectory(TrimmedInstance), GameDirectory.Trim())
            Report.InstanceName = ForkDiagSanitize(Path.GetFileName(TrimmedInstance.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), TotalRedactions)
            If String.IsNullOrWhiteSpace(Report.InstanceName) Then Report.InstanceName = "（未知实例）"

            ' 1) 健康检查结论
            Dim Health = ForkHealthInspectInstance(TrimmedInstance, ActualGame)
            Report.HealthScore = Health.Score
            For Each Issue In Health.Issues
                Dim Code = "HEALTH_" & If(Issue.Level = "error", "ERROR", If(Issue.Level = "warn", "WARN", "INFO"))
                Dim Message = ForkDiagTruncate(Issue.Message, 240)
                Dim Suggestion As String
                If Message.IndexOf("损坏", StringComparison.OrdinalIgnoreCase) >= 0 OrElse Message.IndexOf("0 字节", StringComparison.OrdinalIgnoreCase) >= 0 OrElse Message.IndexOf("空", StringComparison.OrdinalIgnoreCase) >= 0 AndAlso Message.IndexOf("Mod", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    Suggestion = "在实例页执行「健康检查与急救」，或运行 fork-cli rescue 隔离损坏 Mod 后重新下载。"
                ElseIf Message.IndexOf("崩溃报告", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    Suggestion = "查看诊断报告中的崩溃日志结论，确认是否为偶发崩溃或 Mod 冲突；崩溃报告与日志会在智能急救中归档。"
                ElseIf Message.IndexOf("配置备份", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    Suggestion = "执行智能急救可从备份恢复 options.txt；恢复前会保留当前文件副本。"
                ElseIf Message.IndexOf("结构损坏", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    Suggestion = "版本 JSON 结构损坏：在启动器中重新下载/补全该版本，或从备份恢复版本 JSON。"
                ElseIf Message.IndexOf("日志", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    Suggestion = "结合日志分析结论定位错误；若为偶发错误可先执行智能急救清理日志与损坏文件。"
                Else
                    Suggestion = "运行「健康检查与急救」查看完整问题详情，并按报告建议处理。"
                End If
                ForkDiagAdd(Findings, SeenCodes, New ForkDiagnosisFinding With {
                    .Code = Code, .Severity = If(Issue.Level = "error", "error", If(Issue.Level = "warn", "warn", "info")),
                    .Title = "实例健康检查：" & Message, .Evidence = "健康评分 " & Health.Score & "/100",
                    .Suggestion = Suggestion, .Confidence = 95, .Source = "health"
                })
            Next

            ' 2) 日志与崩溃报告规则诊断
            Dim LogSource As String = ""
            Dim LogPath = ForkDiagFindLogFile(TrimmedInstance, ActualGame, LogSource)
            Dim LogText As String = ""
            Dim LinesRead As Integer = 0
            If LogPath.Length > 0 Then
                LogText = ForkDiagReadTail(LogPath, LinesRead)
                Report.LogAnalyzed = True
                Report.LogLinesRead = LinesRead
            End If
            Dim CrashPath = ForkDiagFindLatestCrashReport(TrimmedInstance, ActualGame)
            Dim CrashText As String = ""
            If CrashPath.Length > 0 Then
                Dim CrashLines As Integer = 0
                CrashText = ForkDiagReadTail(CrashPath, CrashLines)
            End If
            Dim CombinedLog = LogText & vbLf & CrashText
            If LogText.Length > 0 OrElse CrashText.Length > 0 Then
                Dim CombinedLines = CombinedLog.Split(New String() {vbCrLf, vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries)
                For Each Rule In ForkDiagRules
                    Dim MatchCount As Integer = 0
                    Dim EvidenceLine = ""
                    For Each Line In CombinedLines
                        Dim Matches = Rule.Pattern.Matches(Line)
                        If Matches.Count = 0 Then Continue For
                        MatchCount += Matches.Count
                        If EvidenceLine.Length = 0 Then
                            ' 证据最终只截取 260 字符；先截取有界前缀再脱敏，避免超长单行触发脱敏正则的性能放大
                            Dim BoundedLine = If(Line.Length > ForkDiagMaxEvidenceSanitizeChars, Line.Substring(0, ForkDiagMaxEvidenceSanitizeChars), Line)
                            EvidenceLine = ForkDiagTruncate(ForkDiagSanitize(BoundedLine, TotalRedactions), 260)
                        End If
                    Next
                    If MatchCount = 0 Then Continue For
                    Report.LogFindings += 1
                    ForkDiagAdd(Findings, SeenCodes, New ForkDiagnosisFinding With {
                        .Code = Rule.Code, .Severity = Rule.Severity, .Title = Rule.Title,
                        .Evidence = $"命中 {MatchCount} 次（{LogSource}&崩溃报告）：{EvidenceLine}",
                        .Suggestion = Rule.Suggestion, .Confidence = Rule.Confidence, .Source = "log"
                    })
                Next
            End If

            ' 3) Mod 依赖图结论
            Try
                Dim ModsDir = Path.Combine(If(String.IsNullOrWhiteSpace(ActualGame), TrimmedInstance, ActualGame), "mods")
                If Directory.Exists(ModsDir) Then
                    Dim Graph = ForkModsAnalyze(ModsDir)
                    Report.ModCount = Graph.Mods.Count
                    For Each Issue In Graph.Issues
                        Dim Sev = If(Issue.Level = "error", "error", If(Issue.Level = "warn", "warn", "info"))
                        For Each Tagged In ForkModsDiagnoseIssue(Issue, Sev, TotalRedactions)
                            ForkDiagAdd(Findings, SeenCodes, Tagged)
                        Next
                    Next
                    If Graph.Mods.Count > 150 Then
                        ForkDiagAdd(Findings, SeenCodes, New ForkDiagnosisFinding With {
                            .Code = "MOD_COUNT_HIGH", .Severity = "warn", .Title = "Mod 数量较多（150+）",
                            .Evidence = $"已解析 {Graph.Mods.Count} 个 Mod", .Suggestion = "Mod 越多启动越慢且越容易冲突，建议精简不常用 Mod 并适当提高内存。",
                            .Confidence = 75, .Source = "mods"
                        })
                    End If
                End If
            Catch ex As Exception
                ForkDiagAdd(Findings, SeenCodes, New ForkDiagnosisFinding With {
                    .Code = "MOD_ANALYZE_FAILED", .Severity = "warn", .Title = "Mod 依赖图分析未完成",
                    .Evidence = ForkDiagTruncate(ForkDiagSanitize(ex.Message, TotalRedactions), 200),
                    .Suggestion = "检查 mods 目录是否可读，或重新执行「Mod 依赖预检」。", .Confidence = 60, .Source = "mods"
                })
            End Try

            ' 4) 额外本地检查：配置文件可解析性、日志体积、最近崩溃报告
            Dim OptionsPath = Path.Combine(If(String.IsNullOrWhiteSpace(ActualGame), TrimmedInstance, ActualGame), "options.txt")
            If File.Exists(OptionsPath) Then
                Try
                    Dim OptionsSize = New FileInfo(OptionsPath).Length
                    If OptionsSize <= 4L * 1024 * 1024 Then
                        Dim OptionsText = File.ReadAllText(OptionsPath, Encoding.UTF8)
                        If OptionsText.IndexOf(vbNullChar) >= 0 Then
                            ForkDiagAdd(Findings, SeenCodes, New ForkDiagnosisFinding With {
                                .Code = "OPTIONS_BINARY", .Severity = "warn", .Title = "options.txt 含异常控制字符",
                                .Evidence = "检测到 NUL 字符，配置可能损坏", .Suggestion = "执行智能急救可从 options.txt.bak 恢复；或删除后让游戏重新生成。",
                                .Confidence = 80, .Source = "config"
                            })
                        End If
                    Else
                        ForkDiagAdd(Findings, SeenCodes, New ForkDiagnosisFinding With {
                            .Code = "OPTIONS_TOO_LARGE", .Severity = "warn", .Title = "options.txt 体积异常",
                            .Evidence = $"文件大小 {OptionsSize} 字节，已跳过内容检查", .Suggestion = "确认 options.txt 是否被异常写入；可从备份恢复或删除后让游戏重新生成。",
                            .Confidence = 70, .Source = "config"
                        })
                    End If
                Catch
                End Try
            End If
            If CrashPath.Length > 0 Then
                ForkDiagAdd(Findings, SeenCodes, New ForkDiagnosisFinding With {
                    .Code = "CRASH_REPORT_PRESENT", .Severity = "warn", .Title = "存在崩溃报告",
                    .Evidence = "检测到最近一次崩溃报告（已脱敏，不包含本机路径）",
                    .Suggestion = "查看报告中的崩溃原因；若由 Mod 引起，请更新/移除对应 Mod，或执行崩溃急救归档问题文件。",
                    .Confidence = 88, .Source = "log"
                })
            End If

            ' 5) 汇总状态
            Dim Errors = Findings.Where(Function(F) F.Severity = "error").Count()
            Dim Warnings = Findings.Where(Function(F) F.Severity = "warn").Count()
            If Errors > 0 Then
                Report.Status = "critical"
            ElseIf Warnings > 0 Then
                Report.Status = "warning"
            Else
                Report.Status = "healthy"
            End If
            If Report.HealthScore < 0 Then Report.HealthScore = 0
            If Report.HealthScore > 100 Then Report.HealthScore = 100
        Catch ex As Exception
            Dim Msg = ForkDiagSanitize(ex.Message, TotalRedactions)
            ForkDiagAdd(Findings, SeenCodes, New ForkDiagnosisFinding With {
                .Code = "DIAGNOSE_FAILED", .Severity = "error", .Title = "本地诊断执行异常",
                .Evidence = ForkDiagTruncate(Msg, 220), .Suggestion = "确认实例目录存在且可读取后重试。", .Confidence = 70, .Source = "diagnose"
            })
            Report.Status = "critical"
        End Try

        ' 统一二次脱敏，确保任何路径/变量拼入结论后也不会泄露
        For Each Item In Findings
            Item.Title = ForkDiagSanitize(Item.Title, TotalRedactions)
            Item.Evidence = ForkDiagSanitize(Item.Evidence, TotalRedactions)
            Item.Suggestion = ForkDiagSanitize(Item.Suggestion, TotalRedactions)
        Next
        Report.Findings = Findings
        Report.RedactionCount = TotalRedactions
        Return Report
    End Function

    Private Function ForkModsDiagnoseIssue(Issue As ForkCheckItem, Severity As String, ByRef TotalRedactions As Integer) As List(Of ForkDiagnosisFinding)
        Dim List As New List(Of ForkDiagnosisFinding)
        Dim Message = ForkDiagSanitize(Issue.Message, TotalRedactions)
        Dim Code = "MOD_GRAPH"
        Dim Suggestion = "打开「Mod 依赖预检」查看完整依赖图，按提示补齐前置、删除重复或移除冲突 Mod。"
        Dim Title = "Mod 依赖/冲突：" & ForkDiagTruncate(Message, 180)
        If Message.IndexOf("依赖", StringComparison.OrdinalIgnoreCase) >= 0 Then
            Code = "MOD_MISSING_DEPENDENCY"
            Suggestion = "补齐缺失的前置 Mod，并确认版本满足依赖范围。"
        ElseIf Message.IndexOf("重复", StringComparison.OrdinalIgnoreCase) >= 0 Then
            Code = "MOD_DUPLICATE"
            Suggestion = "删除 mods 目录中重复 ID 的旧版本，仅保留一个。"
        ElseIf Message.IndexOf("冲突", StringComparison.OrdinalIgnoreCase) >= 0 OrElse Message.IndexOf("breaks", StringComparison.OrdinalIgnoreCase) >= 0 Then
            Code = "MOD_CONFLICT"
            Suggestion = "移除冲突 Mod 之一，或寻找兼容替代版本。"
        ElseIf Message.IndexOf("循环", StringComparison.OrdinalIgnoreCase) >= 0 Then
            Code = "MOD_CYCLE"
            Suggestion = "存在循环依赖，检查并升级/降级相关 Mod 版本。"
        End If
        List.Add(New ForkDiagnosisFinding With {
            .Code = Code, .Severity = Severity, .Title = Title, .Evidence = "来源：Mod 依赖图",
            .Suggestion = Suggestion, .Confidence = 88, .Source = "mods"
        })
        Return List
    End Function

    ''' <summary>批量诊断多个版本目录（每个子目录视为一个实例），全程离线。</summary>
    Public Function ForkDiagnoseScanVersions(VersionsDirectory As String, Optional GameDirectory As String = Nothing) As List(Of ForkDiagnosisReport)
        Dim Reports As New List(Of ForkDiagnosisReport)
        If String.IsNullOrWhiteSpace(VersionsDirectory) OrElse Not Directory.Exists(VersionsDirectory) Then Return Reports
        Try
            For Each SubDir In Directory.GetDirectories(VersionsDirectory).OrderBy(Function(P) P, StringComparer.OrdinalIgnoreCase)
                If Not File.Exists(Path.Combine(SubDir, "config.json")) AndAlso Directory.GetFiles(SubDir, "*.json").Length = 0 Then Continue For
                Reports.Add(ForkDiagnoseInstance(SubDir, GameDirectory))
            Next
        Catch
        End Try
        Return Reports
    End Function

    ''' <summary>导出脱敏后的诊断 JSON 到文件；调用方负责保证目录存在。</summary>
    Public Function ForkDiagnoseExportJson(Report As ForkDiagnosisReport, DestinationPath As String) As Boolean
        If Report Is Nothing OrElse String.IsNullOrWhiteSpace(DestinationPath) Then Return False
        Try
            Dim Dir = Path.GetDirectoryName(DestinationPath)
            If Not String.IsNullOrWhiteSpace(Dir) AndAlso Not Directory.Exists(Dir) Then Directory.CreateDirectory(Dir)
            File.WriteAllText(DestinationPath, Report.ToJson().ToString(Formatting.Indented), New UTF8Encoding(False))
            Return True
        Catch
            Return False
        End Try
    End Function

End Module