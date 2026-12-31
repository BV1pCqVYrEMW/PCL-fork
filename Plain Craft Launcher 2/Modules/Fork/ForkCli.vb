Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Text
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

Public Class ForkCliOutcome
    Public Property Command As String = ""
    Public Property Ok As Boolean = True
    Public Property ExitCode As Integer = 0
    Public Property Result As JToken = New JObject()
End Class

Public Class ForkCliOptions
    Public Property Positionals As New List(Of String)
    Public Property Values As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    Public Property Flags As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

    Public Function Flag(Name As String) As Boolean
        Return Flags.Contains(Name)
    End Function

    Public Function Value(Name As String, Optional DefaultValue As String = Nothing) As String
        Dim Found As String = Nothing
        If Values.TryGetValue(Name, Found) Then Return Found
        Return DefaultValue
    End Function

    Public Function HasUnknownOption(ParamArray AllowedValues As String()) As Boolean
        Dim Allowed As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Allowed.Add("--out")
        For Each Item In AllowedValues
            Allowed.Add(Item)
        Next
        For Each Key In Values.Keys
            If Not Allowed.Contains(Key) Then Return True
        Next
        Return False
    End Function

    Public Function HasUnknownFlag(ParamArray AllowedFlags As String()) As Boolean
        Dim Allowed As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Allowed.Add("--json")
        Allowed.Add("--out")
        For Each Item In AllowedFlags
            Allowed.Add(Item)
        Next
        For Each Key In Flags
            If Not Allowed.Contains(Key) Then Return True
        Next
        Return False
    End Function
End Class

Public Module ForkCli

    Public Const ForkCliSchemaVersion As Integer = 1
    Public Const ForkCliToolName As String = "pcl-fork-cli"
    Private Const ForkCliMaxDepth As Integer = 8

    <ThreadStatic>
    Private _ForkCliDepth As Integer
    <ThreadStatic>
    Private _ForkCliActiveWorkflows As List(Of String)

    Private ReadOnly ForkCliFlagNames As String() = {"--json", "--safe", "--dry-run", "--apply", "--help", "--quiet"}

    Private Declare Function AttachConsole Lib "kernel32" (dwProcessId As Integer) As Boolean

    Public Function ForkCliRun(args As String(), AppVersion As String, AppVersionCode As Integer) As Integer
        ForkCliPrepareConsole()
        If args Is Nothing OrElse args.Length < 2 Then
            Return ForkCliEmit(New ForkCliOutcome With {.Command = "help", .Ok = False, .ExitCode = 2,
                .Result = ForkCliErrorToken("缺少子命令，使用 --fork-cli help 查看用法")}, Nothing, False)
        End If
        Dim Command = args(1).Trim().ToLowerInvariant()
        Dim Rest = args.Skip(2).ToArray()
        Dim OutPath As String = Nothing
        Dim WantJson As Boolean = False
        Try
            Dim GlobalOptions = ForkCliParse(Rest)
            OutPath = GlobalOptions.Value("--out")
            WantJson = GlobalOptions.Flag("--json")
        Catch
        End Try
        Dim Outcome As ForkCliOutcome
        Try
            Outcome = ForkCliExecute(Command, Rest, AppVersion, AppVersionCode)
        Catch ex As Exception
            Outcome = New ForkCliOutcome With {.Command = Command, .Ok = False, .ExitCode = 3,
                .Result = ForkCliErrorToken("内部错误：" & ex.Message, ex.GetType().Name)}
        End Try
        Return ForkCliEmit(Outcome, OutPath, WantJson)
    End Function

    Public Function ForkCliExecute(Command As String, args As String(), AppVersion As String, AppVersionCode As Integer) As ForkCliOutcome
        Dim Cmd = If(Command, "").Trim().ToLowerInvariant()
        If Cmd <> "help" AndAlso Cmd <> "--help" AndAlso Cmd <> "-h" AndAlso ForkCliWantsHelp(args) Then
            Return ForkCliCmdHelp(New String() {})
        End If
        If _ForkCliDepth >= ForkCliMaxDepth Then
            Return ForkCliBusinessError(Cmd, $"CLI 嵌套调用层级过深（上限 {ForkCliMaxDepth}），可能存在工作流或批处理循环调用")
        End If
        _ForkCliDepth += 1
        Try
            Select Case Cmd
                Case "", "help", "--help", "-h" : Return ForkCliCmdHelp(args)
                Case "version", "--version" : Return ForkCliCmdVersion(args, AppVersion, AppVersionCode)
                Case "capabilities" : Return ForkCliCmdCapabilities(args, AppVersion, AppVersionCode)
                Case "health" : Return ForkCliCmdHealth(args)
                Case "rescue" : Return ForkCliCmdRescue(args)
                Case "manifest-export" : Return ForkCliCmdManifestExport(args)
                Case "manifest-verify" : Return ForkCliCmdManifestVerify(args)
                Case "mods-check" : Return ForkCliCmdModsCheck(args)
                Case "update-validate" : Return ForkCliCmdUpdateValidate(args, AppVersion, AppVersionCode)
                Case "cache-stats" : Return ForkCliCmdCacheStats(args)
                Case "cache-clear" : Return ForkCliCmdCacheClear(args)
                Case "theme" : Return ForkCliCmdTheme(args)
                Case "extensions" : Return ForkCliCmdExtensions(args, AppVersion, AppVersionCode)
                Case "workflow-run" : Return ForkCliCmdWorkflowRun(args, AppVersion, AppVersionCode)
                Case "workflow-list" : Return ForkCliCmdWorkflowList(args)
                Case "diagnose" : Return ForkCliCmdDiagnose(args)
                Case "diagnose-scan" : Return ForkCliCmdDiagnoseScan(args)
                Case "crash-care" : Return ForkCliCmdCrashCare(args)
                Case "crash-care-ai" : Return ForkCliCmdCrashCareAi(args)
                Case "batch" : Return ForkCliCmdBatch(args, AppVersion, AppVersionCode)
                Case Else
                    Return ForkCliUsageError(Cmd, "未知子命令：" & Command & "，使用 --fork-cli help 查看用法")
            End Select
        Finally
            _ForkCliDepth -= 1
        End Try
    End Function

    Private Function ForkCliWantsHelp(args As String()) As Boolean
        If args Is Nothing Then Return False
        Dim Index = 0
        While Index < args.Length
            Dim Item = args(Index)
            If Item Is Nothing Then
                Index += 1
                Continue While
            End If
            If Item = "--" Then Exit While
            If Item.StartsWith("--", StringComparison.Ordinal) Then
                Dim Eq = Item.IndexOf("="c)
                If Eq <= 0 Then
                    Dim Name = Item.ToLowerInvariant()
                    Dim TakesNextAsValue = Not ForkCliFlagNames.Contains(Name) AndAlso
                                          Index + 1 < args.Length AndAlso args(Index + 1) IsNot Nothing AndAlso
                                          Not args(Index + 1).StartsWith("--", StringComparison.Ordinal)
                    If Name = "--help" AndAlso Not TakesNextAsValue Then Return True
                    If TakesNextAsValue Then Index += 1
                End If
            ElseIf Item = "-h" Then
                Return True
            End If
            Index += 1
        End While
        Return False
    End Function

#Region "命令实现"

    Private Function ForkCliCmdHelp(args As String()) As ForkCliOutcome
        Dim Text = String.Join(Environment.NewLine, New String() {
            "PCL-Fork 无头 CLI / 本地自动化接口",
            "",
            "用法：Plain Craft Launcher 2.exe --fork-cli <命令> [参数] [--json] [--out <文件>]",
            "      Plain Craft Launcher 2.exe --cli <命令> ...（等价别名）",
            "",
            "命令：",
            "  help                                             显示本帮助",
            "  version                                          输出版本与 CLI 协议信息",
            "  capabilities                                     输出机器可读的能力与命令列表",
            "  health <实例目录> [--game <游戏目录>]            实例健康检查",
            "  rescue <实例目录> [--game <游戏目录>] [--safe] [--dry-run]  实例崩溃急救（--safe 为安全模式，--dry-run 仅演练）",
            "  manifest-export <实例目录> [--game <目录>] [--dest <文件>]  导出可复现实例清单",
            "  manifest-verify <清单文件> <实例目录> [--game <目录>]       校验实例与清单是否一致",
            "  mods-check <Mod目录或实例目录>                   Mod 依赖图与冲突预检",
            "  update-validate <update.json> [--current <版本>] 校验可信更新清单",
            "  cache-stats [--cache <目录>]                    查看共享下载缓存统计",
            "  cache-clear [--cache <目录>]                    清理共享下载缓存",
            "  theme list|create|activate|deactivate|current [--root <目录>]  主题包扩展管理",
            "  extensions list|enable|disable|run-hook ... [--root <目录>]   本地声明式扩展管理",
            "  workflow-run <工作流.json> [--context <变量.json>]  执行声明式工作流",
            "  workflow-list [--root <目录>]                   列出本地工作流文件",
            "  diagnose <实例目录> [--game <目录>] [--export <文件>]  隐私优先本地智能诊断（离线、脱敏）",
            "  diagnose-scan <versions目录> [--game <目录>]    批量本地诊断多个实例",
            "  crash-care <实例目录> [--game <目录>] [--apply] [--dry-run]  小白友好的崩溃自助修复方案（--apply 执行本地方案）",
            "  crash-care-ai <实例目录> [--game <目录>] [--config <文件>] [--apply] [--dry-run]  使用已配置的 API 分析并生成修复方案（可选执行）",
            "  batch <请求文件|-> [--out <文件>]                批处理 JSON 自动化请求（- 表示标准输入）",
            "",
            "退出码：0 成功；1 检查未通过或业务失败；2 用法/参数错误；3 内部错误。",
            "全局选项：--json 输出单行 JSON；--out <文件> 同时将输出以 UTF-8 写入文件。"
        })
        Dim Root As New JObject()
        Root("text") = Text
        Root("commands") = ForkCliCommandCatalog()
        Return New ForkCliOutcome With {.Command = "help", .Ok = True, .ExitCode = 0, .Result = Root}
    End Function

    Private Function ForkCliCmdVersion(args As String(), AppVersion As String, AppVersionCode As Integer) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If ForkCliHasBadArgs(Options) OrElse Options.Positionals.Count > 0 Then Return ForkCliUsageError("version", "version 不接受位置参数或额外选项")
        Dim Root As New JObject()
        Root("version") = AppVersion
        Root("versionCode") = AppVersionCode
        Root("cliSchema") = ForkCliSchemaVersion
        Root("tool") = ForkCliToolName
        Root("runtime") = Environment.Version.ToString()
        Root("os") = Environment.OSVersion.VersionString
        Root("summary") = $"PCL-Fork {AppVersion}（{AppVersionCode}），CLI 协议 {ForkCliSchemaVersion}"
        Return New ForkCliOutcome With {.Command = "version", .Ok = True, .ExitCode = 0, .Result = Root}
    End Function

    Private Function ForkCliCmdCapabilities(args As String(), AppVersion As String, AppVersionCode As Integer) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If ForkCliHasBadArgs(Options) OrElse Options.Positionals.Count > 0 Then Return ForkCliUsageError("capabilities", "capabilities 不接受位置参数或额外选项")
        Dim Root As New JObject()
        Root("schema") = ForkCliSchemaVersion
        Root("tool") = ForkCliToolName
        Root("version") = AppVersion
        Root("versionCode") = AppVersionCode
        Root("commands") = ForkCliCommandCatalog()
        Root("features") = New JArray("trusted-update-chain", "instance-health-rescue", "reproducible-manifest",
                                      "mod-dependency-graph", "headless-cli", "batch-automation",
                                      "download-scheduler-shared-cache", "theme-plugin-workflow-extensions", "privacy-local-diagnosis",
                                      "crash-care-self-repair", "opt-in-ai-crash-repair")
        Dim ExitCodes As New JObject()
        ExitCodes("success") = 0
        ExitCodes("checkFailed") = 1
        ExitCodes("usageError") = 2
        ExitCodes("internalError") = 3
        Root("exitCodes") = ExitCodes
        Root("summary") = $"capabilities：{ForkCliCommandCatalog().Count} 个命令可用"
        Return New ForkCliOutcome With {.Command = "capabilities", .Ok = True, .ExitCode = 0, .Result = Root}
    End Function

    Private Function ForkCliCmdHealth(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If ForkCliHasBadArgs(Options, "--game") Then Return ForkCliUsageError("health", "health 仅支持 --game <游戏目录>")
        If Options.Positionals.Count <> 1 Then Return ForkCliUsageError("health", "用法：health <实例目录> [--game <游戏目录>]")
        Dim InstanceDir = Options.Positionals(0)
        Dim GameDir = Options.Value("--game")
        If Not Directory.Exists(InstanceDir) Then
            Return ForkCliBusinessError("health", "实例目录不存在：" & InstanceDir)
        End If
        Dim Report = ForkHealthInspectInstance(InstanceDir, GameDir)
        Dim Root As New JObject()
        Root("healthy") = Report.IsHealthy
        Root("score") = Report.Score
        Root("instanceName") = Report.InstanceName
        Root("instanceDirectory") = Report.InstanceDirectory
        Root("gameDirectory") = Report.GameDirectory
        Root("errorCount") = Report.ErrorCount
        Root("warningCount") = Report.WarningCount
        Root("issues") = ForkCliCheckArray(Report.Issues)
        Root("summary") = Report.ToSummary()
        Return New ForkCliOutcome With {.Command = "health", .Ok = Report.IsHealthy, .ExitCode = If(Report.IsHealthy, 0, 1), .Result = Root}
    End Function

    Private Function ForkCliCmdRescue(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--game") OrElse Options.HasUnknownFlag("--safe", "--dry-run") Then Return ForkCliUsageError("rescue", "rescue 仅支持 --game <游戏目录>、--safe 与 --dry-run")
        If Options.Positionals.Count <> 1 Then Return ForkCliUsageError("rescue", "用法：rescue <实例目录> [--game <游戏目录>] [--safe] [--dry-run]")
        Dim InstanceDir = Options.Positionals(0)
        If Not Directory.Exists(InstanceDir) Then
            Return ForkCliBusinessError("rescue", "实例目录不存在：" & InstanceDir)
        End If
        Dim Result = ForkHealthRescue(InstanceDir, Options.Value("--game"), Options.Flag("--safe"), Options.Flag("--dry-run"))
        Dim Root As New JObject()
        Root("success") = Result.Success
        Root("safeMode") = Result.SafeMode
        Root("dryRun") = Result.DryRun
        Root("instanceDirectory") = Result.InstanceDirectory
        Root("backupDirectory") = Result.BackupDirectory
        Root("actions") = New JArray(Result.Actions)
        Root("warnings") = New JArray(Result.Warnings)
        Root("summary") = Result.ToSummary()
        Return New ForkCliOutcome With {.Command = "rescue", .Ok = Result.Success, .ExitCode = If(Result.Success, 0, 1), .Result = Root}
    End Function

    Private Function ForkCliCmdManifestExport(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--game", "--dest") OrElse Options.HasUnknownFlag() Then Return ForkCliUsageError("manifest-export", "manifest-export 仅支持 --game <目录> 与 --dest <文件>")
        If Options.Positionals.Count <> 1 Then Return ForkCliUsageError("manifest-export", "用法：manifest-export <实例目录> [--game <目录>] [--dest <文件>]")
        Dim InstanceDir = Options.Positionals(0)
        If Not Directory.Exists(InstanceDir) Then
            Return ForkCliBusinessError("manifest-export", "实例目录不存在：" & InstanceDir)
        End If
        Dim GameDir = Options.Value("--game")
        Dim Dest = Options.Value("--dest")
        If String.IsNullOrWhiteSpace(GameDir) Then GameDir = ForkHealthInferGameDirectory(InstanceDir)
        Dim JsonText = ForkManifestExport(InstanceDir, GameDir, Dest)
        Dim ManifestNode As JToken
        Try
            ManifestNode = JToken.Parse(JsonText)
        Catch
            ManifestNode = New JValue(JsonText)
        End Try
        Dim OutputPath = If(String.IsNullOrWhiteSpace(Dest), ForkManifestDefaultPath(InstanceDir), Dest)
        Dim Root As New JObject()
        Root("written") = Not String.IsNullOrWhiteSpace(Dest)
        Root("outputPath") = OutputPath
        Root("manifest") = ManifestNode
        Root("summary") = If(String.IsNullOrWhiteSpace(Dest), $"已生成实例清单（未写入文件，默认路径：{OutputPath}）", $"已导出实例清单：{OutputPath}")
        Return New ForkCliOutcome With {.Command = "manifest-export", .Ok = True, .ExitCode = 0, .Result = Root}
    End Function

    Private Function ForkCliCmdManifestVerify(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--game") OrElse Options.HasUnknownFlag() Then Return ForkCliUsageError("manifest-verify", "manifest-verify 仅支持 --game <目录>")
        If Options.Positionals.Count <> 2 Then Return ForkCliUsageError("manifest-verify", "用法：manifest-verify <清单文件> <实例目录> [--game <目录>]")
        Dim ManifestFile = Options.Positionals(0)
        Dim InstanceDir = Options.Positionals(1)
        If Not File.Exists(ManifestFile) Then
            Return ForkCliBusinessError("manifest-verify", "清单文件不存在：" & ManifestFile)
        End If
        If Not Directory.Exists(InstanceDir) Then
            Return ForkCliBusinessError("manifest-verify", "实例目录不存在：" & InstanceDir)
        End If
        Dim ReadError As String = ""
        Dim ManifestText = ForkReadTextFileBounded(ManifestFile, 16L * 1024 * 1024, ReadError)
        If ManifestText Is Nothing Then
            Return ForkCliBusinessError("manifest-verify", ReadError)
        End If
        Dim GameDir = Options.Value("--game")
        Dim Result = ForkManifestVerify(ManifestText, InstanceDir, GameDir)
        Dim Root As New JObject()
        Root("consistent") = Result.IsConsistent
        Root("manifestName") = Result.ManifestName
        Root("totalExpected") = Result.TotalExpected
        Root("missing") = New JArray(Result.Missing)
        Root("modified") = New JArray(Result.Modified)
        Root("extra") = New JArray(Result.Extra)
        Root("errors") = New JArray(Result.Errors)
        Root("summary") = Result.ToSummary()
        Return New ForkCliOutcome With {.Command = "manifest-verify", .Ok = Result.IsConsistent, .ExitCode = If(Result.IsConsistent, 0, 1), .Result = Root}
    End Function

    Private Function ForkCliCmdModsCheck(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If ForkCliHasBadArgs(Options) Then Return ForkCliUsageError("mods-check", "mods-check 仅接受一个 Mod 目录或实例目录")
        If Options.Positionals.Count <> 1 Then Return ForkCliUsageError("mods-check", "用法：mods-check <Mod目录或实例目录>")
        Dim Target = Options.Positionals(0)
        If Not Directory.Exists(Target) Then
            Return ForkCliBusinessError("mods-check", "目录不存在：" & Target)
        End If
        Dim ModsDir = ForkCliResolveModsDirectory(Target)
        If ModsDir.Length = 0 Then
            Return ForkCliBusinessError("mods-check", "未找到 mods 目录：" & Target & "（可传入 Mod 目录、实例目录，或包含 mods 的游戏根目录）")
        End If
        Dim Graph = ForkModsAnalyze(ModsDir)
        Dim Root As New JObject()
        Root("healthy") = Graph.IsHealthy
        Root("modsDirectory") = ModsDir
        Root("modCount") = Graph.Mods.Count
        Root("errorCount") = Graph.ErrorCount
        Root("warningCount") = Graph.WarningCount
        Dim ModsArray As New JArray()
        For Each ModInfo In Graph.Mods
            Dim Item As New JObject()
            Item("fileName") = ModInfo.FileName
            Item("modId") = ModInfo.ModId
            Item("name") = ModInfo.Name
            Item("version") = ModInfo.Version
            Item("loader") = ModInfo.Loader
            Dim Deps As New JArray()
            For Each Dep In ModInfo.Dependencies
                Dim D As New JObject()
                D("modId") = Dep.ModId
                D("versionRange") = Dep.VersionRange
                D("mandatory") = Dep.Mandatory
                D("kind") = Dep.Kind
                Deps.Add(D)
            Next
            Item("dependencies") = Deps
            Item("conflicts") = New JArray(ModInfo.Conflicts)
            Item("breaks") = New JArray(ModInfo.Breaks)
            ModsArray.Add(Item)
        Next
        Root("mods") = ModsArray
        Root("loadOrder") = New JArray(Graph.LoadOrder)
        Root("missingDependencies") = New JArray(Graph.MissingDependencies)
        Root("conflictsFound") = New JArray(Graph.ConflictsFound)
        Root("duplicateIds") = New JArray(Graph.DuplicateIds)
        Root("issues") = ForkCliCheckArray(Graph.Issues)
        Root("summary") = Graph.ToSummary()
        Return New ForkCliOutcome With {.Command = "mods-check", .Ok = Graph.IsHealthy, .ExitCode = If(Graph.IsHealthy, 0, 1), .Result = Root}
    End Function

    Private Function ForkCliCmdUpdateValidate(args As String(), AppVersion As String, AppVersionCode As Integer) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--current") OrElse Options.HasUnknownFlag() Then Return ForkCliUsageError("update-validate", "update-validate 仅支持 --current <当前版本>")
        If Options.Positionals.Count <> 1 Then Return ForkCliUsageError("update-validate", "用法：update-validate <update.json> [--current <当前版本>]")
        Dim ManifestFile = Options.Positionals(0)
        If Not File.Exists(ManifestFile) Then
            Return ForkCliBusinessError("update-validate", "更新清单不存在：" & ManifestFile)
        End If
        Dim CurrentVersion = Options.Value("--current", AppVersion)
        Dim Root As New JObject()
        Dim LatestVersion As String = ""
        Dim LatestCode As Integer = 0
        Dim Checks As New List(Of ForkCheckItem)
        Try
            Dim ReadError As String = ""
            Dim ManifestText = ForkReadTextFileBounded(ManifestFile, 1L * 1024 * 1024, ReadError)
            If ManifestText Is Nothing Then Throw New Exception(ReadError)
            Dim Parsed = JToken.Parse(ManifestText)
            Dim Obj = TryCast(Parsed, JObject)
            If Obj Is Nothing Then Throw New Exception("更新清单不是 JSON 对象")
            LatestVersion = If(Obj("version")?.ToString, "")
            Integer.TryParse(If(Obj("versionCode")?.ToString, ""), LatestCode)
            Dim ZipUrl = If(Obj("zipUrl")?.ToString, "")
            Dim Channel = If(Obj("channel")?.ToString, "")
            Dim ShaNode = TryCast(Obj("sha256"), JObject)
            Dim ReleaseSha = If(ShaNode?("release")?.ToString, "")
            Dim DebugSha = If(ShaNode?("debug")?.ToString, "")
            Checks = ForkValidateUpdateManifest(CurrentVersion, LatestVersion, LatestCode, ZipUrl, Channel, ReleaseSha, DebugSha)
            Dim CurrentParsed As Version = ForkTryParseVersion(CurrentVersion)
            Dim LatestParsed As Version = ForkTryParseVersion(LatestVersion)
            Dim HasUpdate As Boolean = False
            If CurrentParsed IsNot Nothing AndAlso LatestParsed IsNot Nothing Then
                HasUpdate = LatestParsed.CompareTo(CurrentParsed) > 0 OrElse
                            (LatestParsed.CompareTo(CurrentParsed) = 0 AndAlso LatestCode > 0 AndAlso LatestCode > AppVersionCode)
            End If
            Root("valid") = Not Checks.Any(Function(Item) Item.Level = "error")
            Root("hasUpdate") = HasUpdate
            Root("currentVersion") = CurrentVersion
            Root("latestVersion") = LatestVersion
            Root("versionCode") = LatestCode
            Root("channel") = ForkUpdateChannelOrDefault(Channel)
            Root("checks") = ForkCliCheckArray(Checks)
            Dim Summary As New StringBuilder()
            Summary.AppendLine($"当前版本：{CurrentVersion}，清单版本：{LatestVersion}（{LatestCode}）")
            Summary.AppendLine($"是否可更新：{If(HasUpdate, "是", "否")}")
            Summary.AppendLine(ForkFormatChecks(Checks))
            Root("summary") = Summary.ToString().TrimEnd()
        Catch ex As Exception
            Return ForkCliBusinessError("update-validate", "读取或解析更新清单失败：" & ex.Message)
        End Try
        Dim ValidOk = CBool(Root("valid").Value(Of Boolean)())
        Return New ForkCliOutcome With {.Command = "update-validate", .Ok = ValidOk, .ExitCode = If(ValidOk, 0, 1), .Result = Root}
    End Function

    Private Function ForkCliCmdCacheStats(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--cache") OrElse Options.HasUnknownFlag() OrElse Options.Positionals.Count > 0 Then Return ForkCliUsageError("cache-stats", "用法：cache-stats [--cache <目录>]")
        Dim CacheRoot = Options.Value("--cache", ForkDownloadSharedCacheRoot())
        Dim Stats = ForkDownloadGetCacheStats(CacheRoot)
        Dim Root As New JObject()
        Root("root") = Stats.Root
        Root("blobCount") = Stats.BlobCount
        Root("indexCount") = Stats.IndexCount
        Root("totalBytes") = Stats.TotalBytes
        Root("summary") = $"共享下载缓存：{Stats.Root}（{Stats.BlobCount} 个文件，{Stats.TotalBytes} 字节）"
        Return New ForkCliOutcome With {.Command = "cache-stats", .Ok = True, .ExitCode = 0, .Result = Root}
    End Function

    Private Function ForkCliCmdCacheClear(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--cache") OrElse Options.HasUnknownFlag() OrElse Options.Positionals.Count > 0 Then Return ForkCliUsageError("cache-clear", "用法：cache-clear [--cache <目录>]")
        Dim CacheRoot = Options.Value("--cache", ForkDownloadSharedCacheRoot())
        Dim Removed = ForkDownloadCacheClear(CacheRoot)
        Dim Stats = ForkDownloadGetCacheStats(CacheRoot)
        Dim Root As New JObject()
        Root("root") = Stats.Root
        Root("removedBytes") = Removed
        Root("blobCount") = Stats.BlobCount
        Root("summary") = $"已清理共享下载缓存，释放 {Removed} 字节"
        Return New ForkCliOutcome With {.Command = "cache-clear", .Ok = True, .ExitCode = 0, .Result = Root}
    End Function

    Private Function ForkCliCmdDiagnose(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--game", "--export") OrElse Options.HasUnknownFlag() Then Return ForkCliUsageError("diagnose", "diagnose 仅支持 --game <目录> 与 --export <文件>")
        If Options.Positionals.Count <> 1 Then Return ForkCliUsageError("diagnose", "用法：diagnose <实例目录> [--game <目录>] [--export <文件>]")
        Dim InstanceDir = Options.Positionals(0)
        If Not Directory.Exists(InstanceDir) Then Return ForkCliBusinessError("diagnose", "实例目录不存在：" & InstanceDir)
        Dim Report = ForkDiagnoseInstance(InstanceDir, Options.Value("--game"))
        Dim ExportPath = Options.Value("--export")
        If Not String.IsNullOrWhiteSpace(ExportPath) Then
            Report.Findings.Add(New ForkDiagnosisFinding With {
                .Code = "REPORT_EXPORTED", .Severity = "info", .Title = "已导出脱敏诊断报告",
                .Evidence = "报告已写入指定文件（仅保存在本机）", .Suggestion = "可直接分享该脱敏 JSON 文件，不会泄露本机路径与账号信息。",
                .Confidence = 100, .Source = "diagnose"
            })
            If Not ForkDiagnoseExportJson(Report, ExportPath) Then Return ForkCliBusinessError("diagnose", "无法写出诊断报告：" & ExportPath)
        End If
        Dim Json = Report.ToJson()
        Dim OkAll = Report.Status <> "critical"
        Return New ForkCliOutcome With {.Command = "diagnose", .Ok = OkAll, .ExitCode = If(OkAll, 0, 1), .Result = Json}
    End Function

    Private Function ForkCliCmdDiagnoseScan(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--game") OrElse Options.HasUnknownFlag() Then Return ForkCliUsageError("diagnose-scan", "diagnose-scan 仅支持 --game <目录>")
        If Options.Positionals.Count <> 1 Then Return ForkCliUsageError("diagnose-scan", "用法：diagnose-scan <versions目录> [--game <目录>]")
        Dim VersionsDir = Options.Positionals(0)
        If Not Directory.Exists(VersionsDir) Then Return ForkCliBusinessError("diagnose-scan", "versions 目录不存在：" & VersionsDir)
        Dim Reports = ForkDiagnoseScanVersions(VersionsDir, Options.Value("--game"))
        Dim Arr As New JArray()
        Dim Critical = 0
        Dim Warnings = 0
        For Each Report In Reports
            Arr.Add(Report.ToJson())
            If Report.Status = "critical" Then Critical += 1
            If Report.WarningCount > 0 Then Warnings += 1
        Next
        Dim RootObj As New JObject()
        RootObj("count") = Reports.Count
        RootObj("critical") = Critical
        RootObj("withWarnings") = Warnings
        RootObj("reports") = Arr
        RootObj("privacyMode") = "local-only"
        RootObj("networkUsed") = False
        RootObj("summary") = $"批量本地诊断完成：{Reports.Count} 个实例，严重 {Critical} 个，含警告 {Warnings} 个（离线、无网络请求、已脱敏）"
        Dim OkAll = Critical = 0
        Return New ForkCliOutcome With {.Command = "diagnose-scan", .Ok = OkAll, .ExitCode = If(OkAll, 0, 1), .Result = RootObj}
    End Function

    Private Function ForkCliCmdCrashCare(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--game") OrElse Options.HasUnknownFlag("--apply", "--dry-run") Then Return ForkCliUsageError("crash-care", "crash-care 仅支持 --game <目录>、--apply 与 --dry-run")
        If Options.Positionals.Count <> 1 Then Return ForkCliUsageError("crash-care", "用法：crash-care <实例目录> [--game <目录>] [--apply] [--dry-run]")
        Dim InstanceDir = Options.Positionals(0)
        If Not Directory.Exists(InstanceDir) Then Return ForkCliBusinessError("crash-care", "实例目录不存在：" & InstanceDir)
        Dim GameDir = Options.Value("--game")
        Dim Report = ForkCrashCareAnalyzeInstance(InstanceDir, GameDir)
        Dim RootObj = Report.ToJson()
        Dim Repair As ForkCrashRepairResult = Nothing
        If Options.Flag("--apply") Then
            Repair = ForkCrashCareApplyPlan(InstanceDir, GameDir, Report.LocalPlan, Options.Flag("--dry-run"))
            RootObj("repair") = Repair.ToJson()
            RootObj("summary") = Report.ToSummary() & vbLf & vbLf & Repair.ToSummary()
        End If
        Dim OkAll = If(Repair Is Nothing, Report.Status <> "critical", Repair.Success)
        Return New ForkCliOutcome With {.Command = "crash-care", .Ok = OkAll, .ExitCode = If(OkAll, 0, 1), .Result = RootObj}
    End Function

    Private Function ForkCliCmdCrashCareAi(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--game", "--config") OrElse Options.HasUnknownFlag("--apply", "--dry-run") Then Return ForkCliUsageError("crash-care-ai", "crash-care-ai 仅支持 --game <目录>、--config <文件>、--apply 与 --dry-run")
        If Options.Positionals.Count <> 1 Then Return ForkCliUsageError("crash-care-ai", "用法：crash-care-ai <实例目录> [--game <目录>] [--config <文件>] [--apply] [--dry-run]")
        Dim InstanceDir = Options.Positionals(0)
        If Not Directory.Exists(InstanceDir) Then Return ForkCliBusinessError("crash-care-ai", "实例目录不存在：" & InstanceDir)
        Dim ConfigPath = Options.Value("--config")
        Dim Config = ForkCrashCareLoadConfig(ConfigPath)
        If Not Config.Enabled Then Return ForkCliBusinessError("crash-care-ai", "AI 修复尚未启用，请先在配置文件中启用并填写 API 地址与模型")
        If String.IsNullOrWhiteSpace(Config.Model) Then Return ForkCliBusinessError("crash-care-ai", "AI 修复配置缺少模型名称")
        Dim GameDir = Options.Value("--game")
        Dim Report = ForkCrashCareAnalyzeInstance(InstanceDir, GameDir)
        Dim ErrorText As String = ""
        Dim Plan = ForkCrashCareRequestApiPlan(Report, InstanceDir, GameDir, Config, ErrorText)
        If Plan Is Nothing Then Return ForkCliBusinessError("crash-care-ai", If(String.IsNullOrWhiteSpace(ErrorText), "AI 分析失败", ErrorText))
        Dim RootObj = Report.ToJson()
        RootObj("privacyMode") = "api-assisted"
        RootObj("networkUsed") = True
        RootObj("aiPlan") = Plan.ToJson()
        Dim Repair As ForkCrashRepairResult = Nothing
        If Options.Flag("--apply") Then
            Repair = ForkCrashCareApplyPlan(InstanceDir, GameDir, Plan, Options.Flag("--dry-run"))
            RootObj("repair") = Repair.ToJson()
            RootObj("summary") = Report.ToSummary() & vbLf & vbLf & Plan.ToSummary() & vbLf & vbLf & Repair.ToSummary()
        Else
            RootObj("summary") = Report.ToSummary() & vbLf & vbLf & Plan.ToSummary()
        End If
        Dim OkAll = If(Repair Is Nothing, True, Repair.Success)
        Return New ForkCliOutcome With {.Command = "crash-care-ai", .Ok = OkAll, .ExitCode = If(OkAll, 0, 1), .Result = RootObj}
    End Function

    Private Function ForkCliCmdTheme(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--root", "--hue", "--sat", "--light", "--topbar", "--desc", "--author") OrElse Options.HasUnknownFlag() Then Return ForkCliUsageError("theme", "theme 选项无效")
        If Options.Positionals.Count = 0 Then Return ForkCliUsageError("theme", "用法：theme list|create <名称>|activate <名称>|deactivate|current [--root <目录>]")
        Dim ActionName = Options.Positionals(0).Trim().ToLowerInvariant()
        Dim Root = Options.Value("--root")
        Select Case ActionName
            Case "list"
                Dim Packs = ForkThemePackList(Root)
                Dim RootObj As New JObject()
                RootObj("active") = ForkThemeGetActiveName(Root)
                Dim Arr As New JArray()
                For Each Pack In Packs
                    Dim Node As New JObject()
                    Node("name") = Pack.Name
                    Node("valid") = Pack.Valid
                    Node("hue") = Pack.Hue
                    Node("sat") = Pack.Sat
                    Node("lightAdjust") = Pack.LightAdjust
                    Node("topbarDelta") = Pack.TopbarDelta
                    Node("file") = Pack.FilePath
                    Node("errors") = New JArray(Pack.Errors)
                    Arr.Add(Node)
                Next
                RootObj("packs") = Arr
                RootObj("summary") = $"主题包：{Packs.Count} 个，当前激活：{If(ForkThemeGetActiveName(Root) = "", "（无，使用内置主题）", ForkThemeGetActiveName(Root))}"
                Return New ForkCliOutcome With {.Command = "theme", .Ok = True, .ExitCode = 0, .Result = RootObj}
            Case "create"
                If Options.Positionals.Count < 2 Then Return ForkCliUsageError("theme", "用法：theme create <名称> --hue <0-360> --sat <0-100> [--light -30..30] [--topbar -60..60]")
                Dim Hue, Sat, Light, Topbar As Integer
                If Not Integer.TryParse(Options.Value("--hue", "210"), Hue) OrElse Not Integer.TryParse(Options.Value("--sat", "85"), Sat) OrElse
                   Not Integer.TryParse(Options.Value("--light", "0"), Light) OrElse Not Integer.TryParse(Options.Value("--topbar", "0"), Topbar) Then
                    Return ForkCliBusinessError("theme", "hue/sat/light/topbar 必须为整数")
                End If
                Try
                    Dim FilePath = ForkThemePackCreate(Root, Options.Positionals(1), Hue, Sat, Light, Topbar, Options.Value("--desc", ""), Options.Value("--author", ""))
                    Dim RootObj As New JObject()
                    RootObj("path") = FilePath
                    RootObj("name") = Options.Positionals(1).Trim()
                    RootObj("summary") = $"已创建主题包：{Options.Positionals(1).Trim()} → {FilePath}"
                    Return New ForkCliOutcome With {.Command = "theme", .Ok = True, .ExitCode = 0, .Result = RootObj}
                Catch ex As Exception
                    Return ForkCliBusinessError("theme", ex.Message)
                End Try
            Case "activate"
                If Options.Positionals.Count < 2 Then Return ForkCliUsageError("theme", "用法：theme activate <名称>")
                Dim Name = Options.Positionals(1).Trim()
                If Not ForkThemeSetActive(Root, Name) Then Return ForkCliBusinessError("theme", "主题包不存在或校验失败：" & Name)
                Dim RootObj As New JObject()
                RootObj("active") = ForkThemeGetActiveName(Root)
                RootObj("summary") = $"已激活主题包：{Name}（重启主题刷新后生效）"
                Return New ForkCliOutcome With {.Command = "theme", .Ok = True, .ExitCode = 0, .Result = RootObj}
            Case "deactivate"
                ForkThemeSetActive(Root, "")
                Dim RootObj As New JObject()
                RootObj("active") = ""
                RootObj("summary") = "已取消激活主题包，恢复内置主题"
                Return New ForkCliOutcome With {.Command = "theme", .Ok = True, .ExitCode = 0, .Result = RootObj}
            Case "current"
                Dim Pack = ForkThemeGetActivePack(Root)
                Dim RootObj As New JObject()
                If Pack Is Nothing Then
                    RootObj("active") = ""
                    RootObj("summary") = "当前未激活主题包"
                Else
                    RootObj("active") = Pack.Name
                    RootObj("hue") = Pack.Hue
                    RootObj("sat") = Pack.Sat
                    RootObj("lightAdjust") = Pack.LightAdjust
                    RootObj("topbarDelta") = Pack.TopbarDelta
                    RootObj("summary") = $"当前主题包：{Pack.Name}（Hue {Pack.Hue} / Sat {Pack.Sat}）"
                End If
                Return New ForkCliOutcome With {.Command = "theme", .Ok = True, .ExitCode = 0, .Result = RootObj}
            Case Else
                Return ForkCliUsageError("theme", "未知主题操作：" & ActionName)
        End Select
    End Function

    Private Function ForkCliCmdExtensions(args As String(), AppVersion As String, AppVersionCode As Integer) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--root", "--context") OrElse Options.HasUnknownFlag() Then Return ForkCliUsageError("extensions", "extensions 选项无效")
        If Options.Positionals.Count = 0 Then Return ForkCliUsageError("extensions", "用法：extensions list|enable <id>|disable <id>|run-hook <hook> [--context <文件>] [--root <目录>]")
        Dim ActionName = Options.Positionals(0).Trim().ToLowerInvariant()
        Dim Root = Options.Value("--root")
        Select Case ActionName
            Case "list"
                Dim Items = ForkExtensionsList(Root)
                Dim Arr As New JArray()
                For Each Item In Items
                    Dim Node As New JObject()
                    Node("id") = Item.Id
                    Node("name") = Item.Name
                    Node("version") = Item.Version
                    Node("apiVersion") = Item.ApiVersion
                    Node("enabled") = Item.Enabled
                    Node("valid") = Item.Valid
                    Node("hooks") = New JArray(Item.Hooks)
                    Node("workflows") = New JArray(Item.WorkflowNames)
                    Node("errors") = New JArray(Item.Errors)
                    Node("directory") = Item.Directory
                    Arr.Add(Node)
                Next
                Dim RootObj As New JObject()
                RootObj("extensions") = Arr
                RootObj("summary") = $"本地扩展：{Items.Count} 个（有效 {Items.Where(Function(E) E.Valid).Count()}，启用 {Items.Where(Function(E) E.Valid AndAlso E.Enabled).Count()}）"
                Return New ForkCliOutcome With {.Command = "extensions", .Ok = True, .ExitCode = 0, .Result = RootObj}
            Case "enable", "disable"
                If Options.Positionals.Count < 2 Then Return ForkCliUsageError("extensions", "用法：extensions " & ActionName & " <id>")
                Dim Enabled = ActionName = "enable"
                If Not ForkExtensionSetEnabled(Root, Options.Positionals(1).Trim(), Enabled) Then Return ForkCliBusinessError("extensions", "未找到扩展：" & Options.Positionals(1))
                Dim RootObj As New JObject()
                RootObj("id") = Options.Positionals(1).Trim()
                RootObj("enabled") = Enabled
                RootObj("summary") = $"扩展 {Options.Positionals(1).Trim()} 已{(If(Enabled, "启用", "禁用"))}"
                Return New ForkCliOutcome With {.Command = "extensions", .Ok = True, .ExitCode = 0, .Result = RootObj}
            Case "run-hook"
                If Options.Positionals.Count < 2 Then Return ForkCliUsageError("extensions", "用法：extensions run-hook <hook> [--context <文件>]")
                Dim ContextObj As New JObject()
                Dim ContextPath = Options.Value("--context")
                If Not String.IsNullOrWhiteSpace(ContextPath) Then
                    If Not File.Exists(ContextPath) Then Return ForkCliBusinessError("extensions", "上下文文件不存在：" & ContextPath)
                    Try
                        Dim ContextError As String = ""
                        Dim ContextText = ForkReadTextFileBounded(ContextPath, 4L * 1024 * 1024, ContextError)
                        If ContextText Is Nothing Then Return ForkCliBusinessError("extensions", ContextError)
                        Dim Parsed = JToken.Parse(ContextText)
                        ContextObj = TryCast(Parsed, JObject)
                        If ContextObj Is Nothing Then Return ForkCliBusinessError("extensions", "上下文文件必须是 JSON 对象")
                    Catch ex As Exception
                        Return ForkCliBusinessError("extensions", "解析上下文文件失败：" & ex.Message)
                    End Try
                End If
                Dim RunResult = ForkExtensionRunHook(Root, Options.Positionals(1), ContextObj, AppVersion, AppVersionCode)
                Dim OkAll = RunResult("failed").Value(Of Integer)() = 0
                Return New ForkCliOutcome With {.Command = "extensions", .Ok = OkAll, .ExitCode = If(OkAll, 0, 1), .Result = RunResult}
            Case Else
                Return ForkCliUsageError("extensions", "未知扩展操作：" & ActionName)
        End Select
    End Function

    Private Function ForkCliCmdWorkflowRun(args As String(), AppVersion As String, AppVersionCode As Integer) As ForkCliOutcome

        Dim Options = ForkCliParse(args)
        Dim WorkflowPath As String = Nothing
        If Options.Positionals.Count = 1 AndAlso Not Options.HasUnknownOption("--context") AndAlso Not Options.HasUnknownFlag() Then
            Dim Candidate = Options.Positionals(0)
            If File.Exists(Candidate) Then
                Try
                    WorkflowPath = Path.GetFullPath(Candidate)
                Catch
                    WorkflowPath = Nothing
                End Try
            End If
        End If
        If WorkflowPath IsNot Nothing Then
            If _ForkCliActiveWorkflows Is Nothing Then _ForkCliActiveWorkflows = New List(Of String)()
            If _ForkCliActiveWorkflows.Any(Function(P) String.Equals(P, WorkflowPath, StringComparison.OrdinalIgnoreCase)) Then
                Return ForkCliBusinessError("workflow-run", "检测到工作流循环调用（同一工作流已在当前调用链中执行）：" & WorkflowPath)
            End If
            _ForkCliActiveWorkflows.Add(WorkflowPath)
            Try
                Return ForkCliCmdWorkflowRunCore(args, AppVersion, AppVersionCode)
            Finally
                _ForkCliActiveWorkflows.RemoveAt(_ForkCliActiveWorkflows.Count - 1)
            End Try
        End If
        Return ForkCliCmdWorkflowRunCore(args, AppVersion, AppVersionCode)
    End Function

    Private Function ForkCliCmdWorkflowRunCore(args As String(), AppVersion As String, AppVersionCode As Integer) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--context") OrElse Options.HasUnknownFlag() Then Return ForkCliUsageError("workflow-run", "workflow-run 仅支持 --context <变量.json>")
        If Options.Positionals.Count <> 1 Then Return ForkCliUsageError("workflow-run", "用法：workflow-run <工作流.json> [--context <变量.json>]")
        Dim FilePath = Options.Positionals(0)
        If Not File.Exists(FilePath) Then Return ForkCliBusinessError("workflow-run", "工作流文件不存在：" & FilePath)
        Dim WorkflowObj As JObject
        Try
            Dim WorkflowError As String = ""
            Dim WorkflowText = ForkReadTextFileBounded(FilePath, 4L * 1024 * 1024, WorkflowError)
            If WorkflowText Is Nothing Then Return ForkCliBusinessError("workflow-run", WorkflowError)
            WorkflowObj = TryCast(JToken.Parse(WorkflowText), JObject)
            If WorkflowObj Is Nothing Then Return ForkCliBusinessError("workflow-run", "工作流文件必须是 JSON 对象")
        Catch ex As Exception
            Return ForkCliBusinessError("workflow-run", "解析工作流失败：" & ex.Message)
        End Try
        Dim ContextObj As New JObject()
        Dim ContextPath = Options.Value("--context")
        If Not String.IsNullOrWhiteSpace(ContextPath) Then
            If Not File.Exists(ContextPath) Then Return ForkCliBusinessError("workflow-run", "上下文文件不存在：" & ContextPath)
            Try
                Dim ContextError As String = ""
                Dim ContextText = ForkReadTextFileBounded(ContextPath, 4L * 1024 * 1024, ContextError)
                If ContextText Is Nothing Then Return ForkCliBusinessError("workflow-run", ContextError)
                ContextObj = TryCast(JToken.Parse(ContextText), JObject)
                If ContextObj Is Nothing Then Return ForkCliBusinessError("workflow-run", "上下文文件必须是 JSON 对象")
            Catch ex As Exception
                Return ForkCliBusinessError("workflow-run", "解析上下文失败：" & ex.Message)
            End Try
        End If
        Dim RunResult = ForkWorkflowRun(WorkflowObj, ContextObj, AppVersion, AppVersionCode)
        Dim OkAll = RunResult("success") IsNot Nothing AndAlso RunResult("success").Value(Of Boolean)()
        Return New ForkCliOutcome With {.Command = "workflow-run", .Ok = OkAll, .ExitCode = If(OkAll, 0, 1), .Result = RunResult}
    End Function

    Private Function ForkCliCmdWorkflowList(args As String()) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--root") OrElse Options.HasUnknownFlag() OrElse Options.Positionals.Count > 0 Then Return ForkCliUsageError("workflow-list", "用法：workflow-list [--root <目录>]")
        Dim Files = ForkWorkflowScanFiles(Options.Value("--root"))
        Dim RootObj As New JObject()
        RootObj("workflows") = Files
        RootObj("summary") = $"本地工作流：{Files.Count} 个"
        Return New ForkCliOutcome With {.Command = "workflow-list", .Ok = True, .ExitCode = 0, .Result = RootObj}
    End Function

    Private Function ForkCliCmdBatch(args As String(), AppVersion As String, AppVersionCode As Integer) As ForkCliOutcome
        Dim Options = ForkCliParse(args)
        If Options.HasUnknownOption("--file") OrElse Options.HasUnknownFlag() Then Return ForkCliUsageError("batch", "batch 支持 batch <请求文件|-> ")
        Dim RequestPath = Options.Value("--file")
        If String.IsNullOrWhiteSpace(RequestPath) Then
            If Options.Positionals.Count = 1 Then
                RequestPath = Options.Positionals(0)
            Else
                Return ForkCliUsageError("batch", "用法：batch <请求文件|->")
            End If
        End If
        Dim RequestText As String
        Dim ReadError As String = ""
        Try
            If RequestPath = "-" Then
                Using Reader As New StreamReader(Console.OpenStandardInput(), New UTF8Encoding(False), True)
                    Dim Buffer As New System.Text.StringBuilder()
                    Dim Chunk(8191) As Char
                    While True
                        Dim ReadCount = Reader.Read(Chunk, 0, Chunk.Length)
                        If ReadCount <= 0 Then Exit While
                        Buffer.Append(Chunk, 0, ReadCount)
                        If Buffer.Length > 16 * 1024 * 1024 Then Throw New Exception("批处理请求过大（上限 16 MB）")
                    End While
                    RequestText = Buffer.ToString()
                End Using
            Else
                If Not File.Exists(RequestPath) Then
                    Return ForkCliBusinessError("batch", "请求文件不存在：" & RequestPath)
                End If
                RequestText = ForkReadTextFileBounded(RequestPath, 16L * 1024 * 1024, ReadError)
                If RequestText Is Nothing Then Throw New Exception(ReadError)
            End If
        Catch ex As Exception
            Return ForkCliBusinessError("batch", "读取批处理请求失败：" & ex.Message)
        End Try

        Dim Steps As New List(Of JToken)
        Try
            Dim Parsed = JToken.Parse(RequestText)
            Dim Arr = TryCast(Parsed, JArray)
            If Arr IsNot Nothing Then
                For Each Item In Arr
                    Steps.Add(Item)
                Next
            Else
                Dim Obj = TryCast(Parsed, JObject)
                If Obj Is Nothing Then Throw New Exception("请求必须是 JSON 对象或数组")
                Dim StepsNode = TryCast(Obj("steps"), JArray)
                If StepsNode IsNot Nothing Then
                    For Each Item In StepsNode
                        Steps.Add(Item)
                    Next
                ElseIf Obj("command") IsNot Nothing Then
                    Steps.Add(Obj)
                Else
                    Throw New Exception("请求对象缺少 command 或 steps 字段")
                End If
            End If
        Catch ex As Exception
            Return ForkCliBusinessError("batch", "解析批处理请求失败：" & ex.Message)
        End Try

        Dim Results As New JArray()
        Dim Failed As Integer = 0
        For Index = 0 To Steps.Count - 1
            Dim StepObj = TryCast(Steps(Index), JObject)
            If StepObj Is Nothing Then
                Failed += 1
                Dim Bad As New JObject()
                Bad("index") = Index
                Bad("command") = ""
                Bad("ok") = False
                Bad("exitCode") = 2
                Bad("result") = ForkCliErrorToken("步骤必须是 JSON 对象")
                Results.Add(Bad)
                Continue For
            End If
            Dim StepCommand = If(StepObj("command")?.ToString, "").Trim().ToLowerInvariant()
            Dim StepArgs = ForkCliBuildStepArgs(StepObj)
            If StepCommand.Length = 0 Then
                Failed += 1
                Dim Missing As New JObject()
                Missing("index") = Index
                Missing("command") = ""
                Missing("ok") = False
                Missing("exitCode") = 2
                Missing("result") = ForkCliErrorToken("步骤缺少 command 字段")
                Results.Add(Missing)
                Continue For
            End If
            Dim StepOutcome As ForkCliOutcome
            Try
                StepOutcome = ForkCliExecute(StepCommand, StepArgs.ToArray(), AppVersion, AppVersionCode)
            Catch ex As Exception
                StepOutcome = New ForkCliOutcome With {.Command = StepCommand, .Ok = False, .ExitCode = 3,
                    .Result = ForkCliErrorToken("步骤执行异常：" & ex.Message, ex.GetType().Name)}
            End Try
            If Not StepOutcome.Ok Then Failed += 1
            Dim StepEnvelope As New JObject()
            StepEnvelope("index") = Index
            StepEnvelope("command") = If(String.IsNullOrWhiteSpace(StepOutcome.Command), StepCommand, StepOutcome.Command)
            StepEnvelope("ok") = StepOutcome.Ok
            StepEnvelope("exitCode") = StepOutcome.ExitCode
            StepEnvelope("result") = StepOutcome.Result
            Results.Add(StepEnvelope)
        Next

        Dim Root As New JObject()
        Root("count") = Steps.Count
        Root("failed") = Failed
        Root("results") = Results
        Dim Summary As New StringBuilder()
        Summary.AppendLine($"批处理完成：共 {Steps.Count} 项，失败 {Failed} 项")
        For Each Item In Results
            Summary.AppendLine($"  [{Item("index")}] {Item("command")} → {(If(Item("ok").Value(Of Boolean)(), "成功", "失败"))}（退出码 {Item("exitCode")}）")
        Next
        Root("summary") = Summary.ToString().TrimEnd()
        Dim OkAll = Failed = 0
        Return New ForkCliOutcome With {.Command = "batch", .Ok = OkAll, .ExitCode = If(OkAll, 0, 1), .Result = Root}
    End Function

#End Region

#Region "辅助函数"

    Private Function ForkCliTrimPath(DirectoryPath As String) As String
        Return If(DirectoryPath, "").Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
    End Function

    Private Function ForkCliResolveModsDirectory(Target As String) As String
        Try
            Dim Full = Path.GetFullPath(Target)
            Dim DirectMods = Path.Combine(Full, "mods")
            If Directory.Exists(DirectMods) Then Return DirectMods
            Dim TargetName = Path.GetFileName(ForkCliTrimPath(Full))
            If String.Equals(TargetName, "mods", StringComparison.OrdinalIgnoreCase) Then Return Full
            Dim InferredGame = ForkCliTrimPath(ForkHealthInferGameDirectory(Full))
            If InferredGame.Length > 0 AndAlso Not String.Equals(InferredGame, ForkCliTrimPath(Full), StringComparison.OrdinalIgnoreCase) Then
                Dim InferredMods = Path.Combine(InferredGame, "mods")
                If Directory.Exists(InferredMods) Then Return InferredMods

                If String.Equals(Path.GetFileName(ForkCliTrimPath(Path.GetDirectoryName(ForkCliTrimPath(Full)))), "versions", StringComparison.OrdinalIgnoreCase) OrElse
                   File.Exists(Path.Combine(Full, TargetName & ".json")) Then
                    Return ""
                End If
            End If

            If InferredGame.Length > 0 AndAlso String.Equals(InferredGame, ForkCliTrimPath(Full), StringComparison.OrdinalIgnoreCase) Then
                If File.Exists(Path.Combine(Full, TargetName & ".json")) OrElse
                   Directory.Exists(Path.Combine(Full, "versions")) OrElse
                   Directory.Exists(Path.Combine(Full, "saves")) Then
                    Return ""
                End If
            End If
            Return Full
        Catch
            Return ""
        End Try
    End Function

    Friend Function ForkCliBuildStepArgs(StepObj As JObject) As List(Of String)
        Dim StepArgs As New List(Of String)
        If StepObj Is Nothing Then Return StepArgs
        Dim StepCommand = If(StepObj("command")?.ToString, "").Trim().ToLowerInvariant()
        Dim RawArgs = TryCast(StepObj("args"), JArray)
        If RawArgs IsNot Nothing Then
            For Each A In RawArgs
                If A IsNot Nothing Then StepArgs.Add(A.ToString())
            Next
            Return StepArgs
        End If
        Select Case StepCommand
            Case "health"
                If StepObj("instance") IsNot Nothing Then StepArgs.Add(StepObj("instance").ToString())
                If StepObj("game") IsNot Nothing Then StepArgs.Add("--game") : StepArgs.Add(StepObj("game").ToString())
            Case "rescue"
                If StepObj("instance") IsNot Nothing Then StepArgs.Add(StepObj("instance").ToString())
                If StepObj("game") IsNot Nothing Then StepArgs.Add("--game") : StepArgs.Add(StepObj("game").ToString())
                If StepObj("safe") IsNot Nothing AndAlso StepObj("safe").Type = JTokenType.Boolean AndAlso StepObj("safe").Value(Of Boolean)() Then StepArgs.Add("--safe")
            Case "manifest-export"
                If StepObj("instance") IsNot Nothing Then StepArgs.Add(StepObj("instance").ToString())
                If StepObj("game") IsNot Nothing Then StepArgs.Add("--game") : StepArgs.Add(StepObj("game").ToString())
                If StepObj("dest") IsNot Nothing Then StepArgs.Add("--dest") : StepArgs.Add(StepObj("dest").ToString())
            Case "manifest-verify"
                If StepObj("manifest") IsNot Nothing Then StepArgs.Add(StepObj("manifest").ToString())
                If StepObj("instance") IsNot Nothing Then StepArgs.Add(StepObj("instance").ToString())
                If StepObj("game") IsNot Nothing Then StepArgs.Add("--game") : StepArgs.Add(StepObj("game").ToString())
            Case "mods-check"
                If StepObj("path") IsNot Nothing Then StepArgs.Add(StepObj("path").ToString())
                If StepObj("modsDir") IsNot Nothing Then StepArgs.Add(StepObj("modsDir").ToString())
                If StepObj("instance") IsNot Nothing Then StepArgs.Add(StepObj("instance").ToString())
            Case "update-validate"
                If StepObj("manifest") IsNot Nothing Then StepArgs.Add(StepObj("manifest").ToString())
                If StepObj("current") IsNot Nothing Then StepArgs.Add("--current") : StepArgs.Add(StepObj("current").ToString())
            Case "diagnose"
                If StepObj("instance") IsNot Nothing Then StepArgs.Add(StepObj("instance").ToString())
                If StepObj("game") IsNot Nothing Then StepArgs.Add("--game") : StepArgs.Add(StepObj("game").ToString())
                If StepObj("export") IsNot Nothing Then StepArgs.Add("--export") : StepArgs.Add(StepObj("export").ToString())
            Case "diagnose-scan"
                If StepObj("versions") IsNot Nothing Then StepArgs.Add(StepObj("versions").ToString())
                If StepObj("game") IsNot Nothing Then StepArgs.Add("--game") : StepArgs.Add(StepObj("game").ToString())
            Case "crash-care", "crash-care-ai"
                If StepObj("instance") IsNot Nothing Then StepArgs.Add(StepObj("instance").ToString())
                If StepObj("game") IsNot Nothing Then StepArgs.Add("--game") : StepArgs.Add(StepObj("game").ToString())
                If StepObj("config") IsNot Nothing Then StepArgs.Add("--config") : StepArgs.Add(StepObj("config").ToString())
                If StepObj("apply") IsNot Nothing AndAlso StepObj("apply").Type = JTokenType.Boolean AndAlso StepObj("apply").Value(Of Boolean)() Then StepArgs.Add("--apply")
                If StepObj("dryRun") IsNot Nothing AndAlso StepObj("dryRun").Type = JTokenType.Boolean AndAlso StepObj("dryRun").Value(Of Boolean)() Then StepArgs.Add("--dry-run")
            Case "cache-stats", "cache-clear"
                If StepObj("cache") IsNot Nothing Then StepArgs.Add("--cache") : StepArgs.Add(StepObj("cache").ToString())
            Case "version", "capabilities", "help"
            Case Else

                For Each Prop In StepObj.Properties()
                    If String.Equals(Prop.Name, "command", StringComparison.OrdinalIgnoreCase) OrElse
                       String.Equals(Prop.Name, "index", StringComparison.OrdinalIgnoreCase) OrElse
                       String.Equals(Prop.Name, "id", StringComparison.OrdinalIgnoreCase) OrElse
                       String.Equals(Prop.Name, "when", StringComparison.OrdinalIgnoreCase) OrElse
                       String.Equals(Prop.Name, "saveAs", StringComparison.OrdinalIgnoreCase) OrElse
                       String.Equals(Prop.Name, "continueOnError", StringComparison.OrdinalIgnoreCase) Then Continue For
                    If Prop.Value.Type = JTokenType.Boolean Then
                        If Prop.Value.Value(Of Boolean)() Then StepArgs.Add("--" & Prop.Name)
                    ElseIf Prop.Value.Type <> JTokenType.Null Then
                        StepArgs.Add("--" & Prop.Name) : StepArgs.Add(Prop.Value.ToString())
                    End If
                Next
        End Select
        Return StepArgs
    End Function

    Private Function ForkCliParse(args As String()) As ForkCliOptions
        Dim Options As New ForkCliOptions()
        If args Is Nothing Then Return Options
        Dim Index = 0
        Dim Literal = False
        While Index < args.Length
            Dim Arg = args(Index)
            If Arg Is Nothing Then
                Index += 1
                Continue While
            End If
            If Literal Then
                Options.Positionals.Add(Arg)
            ElseIf Arg = "--" Then
                Literal = True
            ElseIf Arg.StartsWith("--", StringComparison.Ordinal) Then
                Dim Eq = Arg.IndexOf("="c)
                If Eq > 0 Then
                    Dim Name = Arg.Substring(0, Eq).ToLowerInvariant()
                    Options.Values(Name) = Arg.Substring(Eq + 1)
                Else
                    Dim Name = Arg.ToLowerInvariant()
                    If ForkCliFlagNames.Contains(Name) Then
                        Options.Flags.Add(Name)
                    ElseIf Index + 1 < args.Length AndAlso args(Index + 1) IsNot Nothing AndAlso Not args(Index + 1).StartsWith("--", StringComparison.Ordinal) Then
                        Options.Values(Name) = args(Index + 1)
                        Index += 1
                    Else
                        Options.Flags.Add(Name)
                    End If
                End If
            Else
                Options.Positionals.Add(Arg)
            End If
            Index += 1
        End While
        Return Options
    End Function

    Private Function ForkCliHasBadArgs(Options As ForkCliOptions, ParamArray AllowedValues As String()) As Boolean
        Return Options.HasUnknownOption(AllowedValues) OrElse Options.HasUnknownFlag()
    End Function

    Private Function ForkCliCheckArray(Items As IEnumerable(Of ForkCheckItem)) As JArray
        Dim ArrayNode As New JArray()
        If Items Is Nothing Then Return ArrayNode
        For Each Item In Items
            Dim Node As New JObject()
            Node("level") = If(Item.Level, "")
            Node("message") = If(Item.Message, "")
            ArrayNode.Add(Node)
        Next
        Return ArrayNode
    End Function

    Private Function ForkCliCommandCatalog() As JArray
        Dim Catalog As New JArray()
        Catalog.Add(ForkCliCatalogItem("help", "显示帮助", "无"))
        Catalog.Add(ForkCliCatalogItem("version", "版本与协议信息", "无"))
        Catalog.Add(ForkCliCatalogItem("capabilities", "机器可读能力列表", "无"))
        Catalog.Add(ForkCliCatalogItem("health", "实例健康检查", "<instance> [--game <dir>]"))
        Catalog.Add(ForkCliCatalogItem("rescue", "实例崩溃急救", "<instance> [--game <dir>] [--safe] [--dry-run]"))
        Catalog.Add(ForkCliCatalogItem("manifest-export", "导出可复现实例清单", "<instance> [--game <dir>] [--dest <file>]"))
        Catalog.Add(ForkCliCatalogItem("manifest-verify", "校验实例与清单一致性", "<manifestFile> <instance> [--game <dir>]"))
        Catalog.Add(ForkCliCatalogItem("mods-check", "Mod 依赖图与冲突预检", "<modsDir|instance>"))
        Catalog.Add(ForkCliCatalogItem("update-validate", "校验可信更新清单", "<update.json> [--current <version>]"))
        Catalog.Add(ForkCliCatalogItem("cache-stats", "共享下载缓存统计", "[--cache <dir>]"))
        Catalog.Add(ForkCliCatalogItem("cache-clear", "清理共享下载缓存", "[--cache <dir>]"))
        Catalog.Add(ForkCliCatalogItem("theme", "主题包扩展管理", "list|create|activate|deactivate|current [--root <dir>]"))
        Catalog.Add(ForkCliCatalogItem("extensions", "声明式本机扩展管理", "list|enable|disable|run-hook ... [--root <dir>]"))
        Catalog.Add(ForkCliCatalogItem("workflow-run", "执行声明式工作流", "<workflow.json> [--context <vars.json>]"))
        Catalog.Add(ForkCliCatalogItem("workflow-list", "列出本机工作流", "[--root <dir>]"))
        Catalog.Add(ForkCliCatalogItem("diagnose", "隐私优先本地智能诊断（离线+脱敏）", "<instance> [--game <dir>] [--export <file>]"))
        Catalog.Add(ForkCliCatalogItem("diagnose-scan", "批量本地诊断多个实例", "<versionsDir> [--game <dir>]"))
        Catalog.Add(ForkCliCatalogItem("crash-care", "小白友好的崩溃自助修复方案", "<instance> [--game <dir>] [--apply] [--dry-run]"))
        Catalog.Add(ForkCliCatalogItem("crash-care-ai", "可选 API 辅助崩溃修复方案", "<instance> [--game <dir>] [--config <file>] [--apply] [--dry-run]"))
        Catalog.Add(ForkCliCatalogItem("batch", "JSON 批处理自动化", "<requestFile|->"))
        Return Catalog
    End Function

    Private Function ForkCliCatalogItem(Name As String, Description As String, Usage As String) As JObject
        Dim Node As New JObject()
        Node("name") = Name
        Node("description") = Description
        Node("usage") = Usage
        Return Node
    End Function

    Private Function ForkCliErrorToken(Message As String, Optional ErrorType As String = Nothing) As JObject
        Dim Root As New JObject()
        Root("error") = If(Message, "")
        If Not String.IsNullOrWhiteSpace(ErrorType) Then Root("errorType") = ErrorType
        Root("summary") = If(Message, "")
        Return Root
    End Function

    Private Function ForkCliUsageError(Command As String, Message As String) As ForkCliOutcome
        Return New ForkCliOutcome With {.Command = Command, .Ok = False, .ExitCode = 2, .Result = ForkCliErrorToken(Message)}
    End Function

    Private Function ForkCliBusinessError(Command As String, Message As String) As ForkCliOutcome
        Return New ForkCliOutcome With {.Command = Command, .Ok = False, .ExitCode = 1, .Result = ForkCliErrorToken(Message)}
    End Function

    Private Function ForkCliEnvelope(Outcome As ForkCliOutcome) As JObject
        Dim Root As New JObject()
        Root("schema") = ForkCliSchemaVersion
        Root("tool") = ForkCliToolName
        Root("command") = If(Outcome.Command, "")
        Root("ok") = Outcome.Ok
        Root("exitCode") = Outcome.ExitCode
        Root("result") = Outcome.Result
        Return Root
    End Function

    Private Function ForkCliFormatHuman(Outcome As ForkCliOutcome, WantJson As Boolean) As String
        If WantJson Then Return ForkCliEnvelope(Outcome).ToString(Formatting.None)
        Dim ResultObj = TryCast(Outcome.Result, JObject)
        If ResultObj IsNot Nothing Then
            Dim TextValue = ResultObj("summary")?.ToString()
            If Not String.IsNullOrWhiteSpace(TextValue) Then Return TextValue
            Dim HelpText = ResultObj("text")?.ToString()
            If Not String.IsNullOrWhiteSpace(HelpText) Then Return HelpText
        End If
        Return Outcome.Result.ToString(Formatting.Indented)
    End Function

    Private Function ForkCliEmit(Outcome As ForkCliOutcome, OutPath As String, WantJson As Boolean) As Integer
        Dim EnvelopeText As String
        Try
            EnvelopeText = ForkCliFormatHuman(Outcome, WantJson)
        Catch
            EnvelopeText = Outcome.Result.ToString(Formatting.Indented)
        End Try
        Dim WriteFailed As Boolean = False
        Dim WriteError As String = ""
        If Not String.IsNullOrWhiteSpace(OutPath) Then
            Try
                Dim Parent = Path.GetDirectoryName(OutPath)
                If Not String.IsNullOrWhiteSpace(Parent) Then Directory.CreateDirectory(Parent)
                File.WriteAllText(OutPath, EnvelopeText & Environment.NewLine, New UTF8Encoding(False))
            Catch ex As Exception
                WriteFailed = True
                WriteError = ex.Message
            End Try
        End If
        If WriteFailed Then
            Try
                Console.Error.WriteLine($"无法写出输出文件 {OutPath}：{WriteError}")
            Catch
            End Try
            Try
                Console.WriteLine(ForkCliEnvelope(New ForkCliOutcome With {.Command = Outcome.Command, .Ok = False, .ExitCode = 3,
                    .Result = ForkCliErrorToken("无法写出输出文件：" & WriteError, "IOException")}).ToString(Formatting.None))
            Catch
            End Try
            Return 3
        End If
        Try
            Console.WriteLine(EnvelopeText)
        Catch
        End Try
        Return Outcome.ExitCode
    End Function

    Private Sub ForkCliPrepareConsole()
        Try
            Dim Redirected As Boolean = True
            Try
                Redirected = Console.IsOutputRedirected
            Catch
            End Try
            If Not Redirected Then
                Try
                    AttachConsole(-1)
                Catch
                End Try
            End If
            Dim Enc As New UTF8Encoding(False)
            Try
                Console.OutputEncoding = Enc
            Catch
            End Try
            Console.SetOut(New StreamWriter(Console.OpenStandardOutput(), Enc) With {.AutoFlush = True})
        Catch
        End Try
    End Sub

#End Region

End Module