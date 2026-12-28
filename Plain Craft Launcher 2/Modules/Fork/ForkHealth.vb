Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Text
Imports System.Text.RegularExpressions

''' <summary>
''' Fork 实验室：实例健康检查报告。
''' </summary>
Public Class ForkInstanceHealthReport
    Public Property InstanceName As String = ""
    Public Property InstanceDirectory As String = ""
    Public Property GameDirectory As String = ""
    Public Property Score As Integer = 100
    Public Property Issues As New List(Of ForkCheckItem)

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
        Builder.AppendLine($"实例：{If(String.IsNullOrWhiteSpace(InstanceName), "（未知）", InstanceName)}")
        Builder.AppendLine($"健康评分：{Score}/100（错误 {ErrorCount}，警告 {WarningCount}）")
        Builder.AppendLine($"版本目录：{InstanceDirectory}")
        Builder.AppendLine($"游戏目录：{GameDirectory}")
        Builder.AppendLine()
        If Issues.Count = 0 Then
            Builder.AppendLine("未发现异常。")
        Else
            Builder.Append(ForkFormatChecks(Issues))
        End If
        Return Builder.ToString()
    End Function
End Class

''' <summary>
''' Fork 实验室：崩溃急救执行结果。
''' </summary>
Public Class ForkRescueResult
    Public Property InstanceDirectory As String = ""
    Public Property BackupDirectory As String = ""
    Public Property SafeMode As Boolean = False
    Public Property DryRun As Boolean = False
    Public Property Success As Boolean = True
    Public Property Actions As New List(Of String)
    Public Property Warnings As New List(Of String)

    Public Function ToSummary() As String
        Dim Builder As New StringBuilder()
        Builder.AppendLine($"实例：{If(String.IsNullOrWhiteSpace(InstanceDirectory), "（未知）", Path.GetFileName(InstanceDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))}")
        Builder.AppendLine($"模式：{If(SafeMode, "安全模式（隔离全部 Mod）", "智能修复")}{If(DryRun, "（演练，不修改任何文件）", "")}")
        Builder.AppendLine($"备份目录：{BackupDirectory}")
        Builder.AppendLine()
        If Actions.Count = 0 AndAlso Warnings.Count = 0 Then
            Builder.AppendLine("没有需要处理的异常。")
        End If
        For Each ActionText In Actions
            Builder.AppendLine("· " & ActionText)
        Next
        For Each WarningText In Warnings
            Builder.AppendLine("！" & WarningText)
        Next
        Return Builder.ToString()
    End Function
End Class

Public Module ForkHealth

    Private ReadOnly HealthTextExtensions As String() = {".jar", ".zip", ".mrpack", ".litemod"}
    Private Const MaxLogReadBytes As Long = 512 * 1024
    Private Const MaxVersionJsonBytes As Long = 4L * 1024 * 1024
    Private Const MaxOptionsTextBytes As Long = 4L * 1024 * 1024

    ''' <summary>推断实例对应的游戏根目录（versions 的上一级）；存在实例本地 mods/saves 时视为版本隔离目录（与 PCL 的 PathIndie 自动隔离判定一致）。</summary>
    Public Function ForkHealthInferGameDirectory(InstanceDirectory As String) As String
        Dim Root = ForkHealthTrimDirectory(InstanceDirectory)
        If Root.Length = 0 Then Return ""
        ' 仅凭 options.txt 不足以判定隔离目录（版本目录里可能有历史残留的 options.txt），否则会把版本目录误当游戏根
        If Directory.Exists(Path.Combine(Root, "mods")) OrElse Directory.Exists(Path.Combine(Root, "saves")) Then Return Root
        Dim Parent = Directory.GetParent(Root)
        If Parent IsNot Nothing Then
            Dim ParentOfParent = Parent.Parent
            If String.Equals(Parent.Name, "versions", StringComparison.OrdinalIgnoreCase) AndAlso ParentOfParent IsNot Nothing Then
                Return ParentOfParent.FullName
            End If
        End If
        Return Root
    End Function

    Private Function ForkHealthTrimDirectory(DirectoryPath As String) As String
        If String.IsNullOrWhiteSpace(DirectoryPath) Then Return ""
        Return DirectoryPath.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
    End Function

    Private Function ForkHealthExistsDirectory(DirectoryPath As String) As Boolean
        Return Not String.IsNullOrWhiteSpace(DirectoryPath) AndAlso Directory.Exists(DirectoryPath)
    End Function

    Private Function ForkHealthSafeFileSize(FilePath As String) As Long
        Try
            If File.Exists(FilePath) Then Return New FileInfo(FilePath).Length
        Catch
        End Try
        Return -1
    End Function

    Private Function ForkHealthSafeFileTimeUtc(FilePath As String) As DateTime
        Try
            If File.Exists(FilePath) Then Return File.GetLastWriteTimeUtc(FilePath)
        Catch
        End Try
        Return DateTime.MinValue
    End Function

    ''' <summary>检查一个 Jar/Zip 文件是否可读且包含有效条目（不校验签名）。</summary>
    Public Function ForkHealthIsReadableArchive(FilePath As String) As Boolean
        Try
            If Not File.Exists(FilePath) Then Return False
            If ForkHealthSafeFileSize(FilePath) <= 0 Then Return False
            Using Archive As ZipArchive = ZipFile.OpenRead(FilePath)
                Return Archive.Entries.Count >= 0
            End Using
        Catch
            Return False
        End Try
    End Function

    ''' <summary>检查 Mod jar 是否同时满足可读与非空。</summary>
    Public Function ForkHealthIsValidModJar(FilePath As String) As Boolean
        Try
            If Not File.Exists(FilePath) Then Return False
            If ForkHealthSafeFileSize(FilePath) <= 0 Then Return False
            Using Archive As ZipArchive = ZipFile.OpenRead(FilePath)
                Return Archive.Entries.Count > 0
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Function ForkHealthValidateVersionJson(VersionJsonPath As String, ByRef InheritsFrom As String, ByRef VersionId As String) As ForkCheckItem
        InheritsFrom = ""
        VersionId = ""
        If Not File.Exists(VersionJsonPath) Then
            Return New ForkCheckItem("error", $"缺少版本 JSON：{Path.GetFileName(VersionJsonPath)}")
        End If
        Dim Size = ForkHealthSafeFileSize(VersionJsonPath)
        If Size <= 0 Then
            Return New ForkCheckItem("error", $"版本 JSON 为空文件：{Path.GetFileName(VersionJsonPath)}")
        End If
        If Size > MaxVersionJsonBytes Then
            Return New ForkCheckItem("warn", $"版本 JSON 过大（{Size} 字节，上限 {MaxVersionJsonBytes} 字节），已跳过内容解析")
        End If
        Dim Raw As String
        Try
            Raw = File.ReadAllText(VersionJsonPath, Encoding.UTF8)
        Catch ex As Exception
            Return New ForkCheckItem("error", $"无法读取版本 JSON：{ex.Message}")
        End Try
        Dim Trimmed = Raw.Trim()
        If Not Trimmed.StartsWith("{", StringComparison.Ordinal) OrElse Not Trimmed.EndsWith("}", StringComparison.Ordinal) Then
            Return New ForkCheckItem("error", "版本 JSON 结构损坏（缺少完整对象括号）")
        End If
        Dim IdMatch = Regex.Match(Raw, """id""\s*:\s*""([^""]*)""")
        If IdMatch.Success Then VersionId = IdMatch.Groups(1).Value
        Dim InheritMatch = Regex.Match(Raw, """inheritsFrom""\s*:\s*""([^""]*)""")
        If InheritMatch.Success Then InheritsFrom = InheritMatch.Groups(1).Value
        If Not Raw.Contains("""id""") Then
            Return New ForkCheckItem("warn", "版本 JSON 未找到 id 字段")
        End If
        Return Nothing
    End Function

    Private Function ForkHealthScanModsDirectory(ModsDirectory As String, Issues As List(Of ForkCheckItem)) As Integer
        Dim Count = 0
        If Not ForkHealthExistsDirectory(ModsDirectory) Then Return 0
        Dim Files As String()
        Try
            Files = Directory.GetFiles(ModsDirectory, "*.jar", SearchOption.TopDirectoryOnly)
        Catch ex As Exception
            Issues.Add(New ForkCheckItem("warn", "无法枚举 Mod 文件夹：" & ex.Message))
            Return 0
        End Try
        For Each ModFile In Files
            Count += 1
            Dim Name = Path.GetFileName(ModFile)
            Dim Size = ForkHealthSafeFileSize(ModFile)
            If Size = 0 Then
                Issues.Add(New ForkCheckItem("error", $"Mod 文件为空（0 字节）：{Name}"))
            ElseIf Size < 0 Then
                Issues.Add(New ForkCheckItem("error", $"Mod 文件无法访问：{Name}"))
            ElseIf Not ForkHealthIsValidModJar(ModFile) Then
                Issues.Add(New ForkCheckItem("error", $"Mod 文件损坏或不是有效 Jar：{Name}"))
            End If
        Next
        If Count > 300 Then
            Issues.Add(New ForkCheckItem("warn", $"Mod 数量过多（{Count} 个），可能影响启动速度与内存占用"))
        End If
        Return Count
    End Function

    Private Function ForkHealthReadLogErrors(LogFilePath As String) As Integer
        Try
            If Not File.Exists(LogFilePath) Then Return 0
            Using Stream As New FileStream(LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                Dim Start = Math.Max(0L, Stream.Length - MaxLogReadBytes)
                Stream.Seek(Start, SeekOrigin.Begin)
                Dim Buffer(CInt(Math.Min(Stream.Length - Start, MaxLogReadBytes)) - 1) As Byte
                Dim Read = Stream.Read(Buffer, 0, Buffer.Length)
                Dim Text = Encoding.UTF8.GetString(Buffer, 0, Read)
                Dim Errors = 0
                For Each Line In Text.Split(New String() {vbCrLf, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                    If Line.Contains("---- Minecraft Crash Report ----") OrElse
                       Line.Contains("FATAL") OrElse Line.Contains("ERROR") OrElse
                       Line.Contains("Exception") OrElse Line.Contains("Caused by:") Then
                        Errors += 1
                    End If
                Next
                Return Errors
            End Using
        Catch
            Return 0
        End Try
    End Function

    Private Function ForkHealthFindLatestBackup(GameDirectory As String) As String
        If Not ForkHealthExistsDirectory(GameDirectory) Then Return ""
        Dim Candidates As New List(Of String)
        Try
            For Each Pattern In {"options.txt.bak", "options.txt.old", "options.txt_old.txt", "options.txt.backup"}
                Dim PathFound = Path.Combine(GameDirectory, Pattern)
                If File.Exists(PathFound) Then Candidates.Add(PathFound)
            Next
            For Each OptionBackup In Directory.GetFiles(GameDirectory, "options*.bak", SearchOption.TopDirectoryOnly)
                If Not Candidates.Contains(OptionBackup, StringComparer.OrdinalIgnoreCase) Then Candidates.Add(OptionBackup)
            Next
        Catch
        End Try
        Return If(Candidates.OrderByDescending(Function(P) ForkHealthSafeFileTimeUtc(P)).ThenByDescending(Function(P) ForkHealthSafeFileSize(P)).FirstOrDefault(), "")
    End Function

    ''' <summary>检查单个实例（版本目录）与共享游戏目录的健康状况。</summary>
    Public Function ForkHealthInspectInstance(InstanceDirectory As String, Optional GameDirectory As String = Nothing) As ForkInstanceHealthReport
        Dim Report As New ForkInstanceHealthReport()
        Dim VersionRoot = ForkHealthTrimDirectory(InstanceDirectory)
        Report.InstanceDirectory = VersionRoot
        If VersionRoot.Length = 0 Then
            Report.Score = 0
            Report.Issues.Add(New ForkCheckItem("error", "实例目录为空"))
            Return Report
        End If
        Report.InstanceName = Path.GetFileName(VersionRoot)
        Dim GameRoot = If(String.IsNullOrWhiteSpace(GameDirectory), ForkHealthInferGameDirectory(VersionRoot), ForkHealthTrimDirectory(GameDirectory))
        Report.GameDirectory = GameRoot
        If Not Directory.Exists(VersionRoot) Then
            Report.Score = 0
            Report.Issues.Add(New ForkCheckItem("error", "实例目录不存在：" & VersionRoot))
            Return Report
        End If
        If Not ForkHealthExistsDirectory(GameRoot) Then
            Report.Issues.Add(New ForkCheckItem("error", "游戏目录不存在：" & GameRoot))
        End If

        Dim JsonPath = Path.Combine(VersionRoot, Report.InstanceName & ".json")
        Dim JarPath = Path.Combine(VersionRoot, Report.InstanceName & ".jar")
        Dim InheritsFrom As String = ""
        Dim VersionId As String = ""
        Dim JsonIssue = ForkHealthValidateVersionJson(JsonPath, InheritsFrom, VersionId)
        If JsonIssue IsNot Nothing Then Report.Issues.Add(JsonIssue)

        Dim HasOwnJar = File.Exists(JarPath)
        If HasOwnJar Then
            Dim JarSize = ForkHealthSafeFileSize(JarPath)
            If JarSize = 0 Then
                Report.Issues.Add(New ForkCheckItem("error", $"版本核心 Jar 为空文件：{Report.InstanceName}.jar"))
            ElseIf JarSize < 0 OrElse Not ForkHealthIsReadableArchive(JarPath) Then
                Report.Issues.Add(New ForkCheckItem("error", $"版本核心 Jar 损坏或无法读取：{Report.InstanceName}.jar"))
            End If
        ElseIf File.Exists(JsonPath) AndAlso String.IsNullOrWhiteSpace(InheritsFrom) Then
            Report.Issues.Add(New ForkCheckItem("error", $"缺少版本核心 Jar：{Report.InstanceName}.jar"))
        ElseIf File.Exists(JsonPath) AndAlso Not String.IsNullOrWhiteSpace(InheritsFrom) Then
            Report.Issues.Add(New ForkCheckItem("info", $"该实例继承自 {InheritsFrom}，未独立提供核心 Jar"))
        End If

        If Report.InstanceName.StartsWith(".", StringComparison.Ordinal) Then
            Report.Issues.Add(New ForkCheckItem("warn", "实例目录名以点开头，可能被部分工具忽略"))
        End If
        If Report.InstanceName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 Then
            Report.Issues.Add(New ForkCheckItem("warn", "实例名称包含异常字符"))
        End If

        If ForkHealthExistsDirectory(GameRoot) Then
            ForkHealthScanModsDirectory(Path.Combine(GameRoot, "mods"), Report.Issues)

            Dim OptionsPath = Path.Combine(GameRoot, "options.txt")
            If File.Exists(OptionsPath) Then
                Dim OptionSize = ForkHealthSafeFileSize(OptionsPath)
                If OptionSize = 0 Then
                    Report.Issues.Add(New ForkCheckItem("warn", "options.txt 为空文件，游戏设置可能损坏"))
                ElseIf OptionSize > MaxOptionsTextBytes Then
                    Report.Issues.Add(New ForkCheckItem("warn", $"options.txt 过大（{OptionSize} 字节，上限 {MaxOptionsTextBytes} 字节），已跳过内容检查"))
                ElseIf OptionSize > 0 Then
                    Try
                        Dim OptionText = File.ReadAllText(OptionsPath, Encoding.UTF8)
                        If OptionText.IndexOf(ChrW(0)) >= 0 Then
                            Report.Issues.Add(New ForkCheckItem("warn", "options.txt 含非法空字符"))
                        End If
                    Catch ex As Exception
                        Report.Issues.Add(New ForkCheckItem("warn", "options.txt 无法读取：" & ex.Message))
                    End Try
                End If
                Dim BackupPath = ForkHealthFindLatestBackup(GameRoot)
                If BackupPath.Length > 0 AndAlso OptionSize = 0 Then
                    Report.Issues.Add(New ForkCheckItem("info", $"检测到可恢复的配置备份：{Path.GetFileName(BackupPath)}"))
                End If
            ElseIf ForkHealthFindLatestBackup(GameRoot).Length > 0 Then
                Report.Issues.Add(New ForkCheckItem("info", "options.txt 缺失，但存在可恢复的配置备份"))
            End If

            Dim CrashDirectory = Path.Combine(GameRoot, "crash-reports")
            If ForkHealthExistsDirectory(CrashDirectory) Then
                Try
                    Dim Crashes = Directory.GetFiles(CrashDirectory, "crash-*.txt", SearchOption.TopDirectoryOnly)
                    If Crashes.Length > 0 Then
                        Dim CrashesSorted = Crashes.OrderByDescending(Function(P) File.GetLastWriteTimeUtc(P)).ToArray()
                        Dim Recent = CrashesSorted.Where(Function(P) (DateTime.UtcNow - File.GetLastWriteTimeUtc(P)).TotalDays <= 7).ToArray()
                        If Recent.Length > 0 Then
                            Report.Issues.Add(New ForkCheckItem("error", $"最近 7 天有 {Recent.Length} 份崩溃报告，最新：{Path.GetFileName(Recent(0))}"))
                        Else
                            Report.Issues.Add(New ForkCheckItem("warn", $"发现 {Crashes.Length} 份历史崩溃报告，最新：{Path.GetFileName(CrashesSorted(0))}"))
                        End If
                    End If
                Catch ex As Exception
                    Report.Issues.Add(New ForkCheckItem("warn", "无法检查崩溃报告：" & ex.Message))
                End Try
            End If

            Dim LatestLog = Path.Combine(GameRoot, "logs", "latest.log")
            If File.Exists(LatestLog) Then
                Dim LatestSize = ForkHealthSafeFileSize(LatestLog)
                If LatestSize = 0 Then
                    Report.Issues.Add(New ForkCheckItem("info", "logs/latest.log 为空，可能尚未进入游戏"))
                Else
                    Dim LogErrors = ForkHealthReadLogErrors(LatestLog)
                    If LogErrors >= 20 Then
                        Report.Issues.Add(New ForkCheckItem("error", $"最新游戏日志含 {LogErrors} 条错误/异常记录"))
                    ElseIf LogErrors >= 5 Then
                        Report.Issues.Add(New ForkCheckItem("warn", $"最新游戏日志含 {LogErrors} 条错误/异常记录"))
                    End If
                End If
            End If

            Dim SavesDir = Path.Combine(GameRoot, "saves")
            If Not Directory.Exists(SavesDir) Then
                Report.Issues.Add(New ForkCheckItem("info", "尚未创建存档目录（新实例可忽略）"))
            End If
        End If

        Dim Errors = Report.Issues.Where(Function(Item) Item.Level = "error").Count()
        Dim Warnings = Report.Issues.Where(Function(Item) Item.Level = "warn").Count()
        Dim Infos = Report.Issues.Where(Function(Item) Item.Level = "info").Count()
        Report.Score = Math.Max(0, 100 - Errors * 25 - Warnings * 8 - Infos * 1)
        Return Report
    End Function

    ''' <summary>扫描 versions 目录下全部实例，返回按健康评分升序排列的报告。</summary>
    Public Function ForkHealthScanVersions(VersionsDirectory As String, Optional GameDirectory As String = Nothing) As List(Of ForkInstanceHealthReport)
        Dim Reports As New List(Of ForkInstanceHealthReport)
        If Not ForkHealthExistsDirectory(VersionsDirectory) Then Return Reports
        Dim VersionsRoot = ForkHealthTrimDirectory(VersionsDirectory)
        Dim GameRoot = If(String.IsNullOrWhiteSpace(GameDirectory), Directory.GetParent(VersionsRoot)?.FullName, ForkHealthTrimDirectory(GameDirectory))
        Dim Dirs As String()
        Try
            Dirs = Directory.GetDirectories(VersionsRoot, "*", SearchOption.TopDirectoryOnly)
        Catch
            Return Reports
        End Try
        For Each VersionDirItem In Dirs
            If Not File.Exists(Path.Combine(VersionDirItem, Path.GetFileName(VersionDirItem) & ".json")) AndAlso
               Not Directory.Exists(Path.Combine(VersionDirItem, "mods")) Then
                Continue For
            End If
            Reports.Add(ForkHealthInspectInstance(VersionDirItem, GameRoot))
        Next
        Return Reports.OrderBy(Function(R) R.Score).ThenBy(Function(R) R.InstanceName, StringComparer.OrdinalIgnoreCase).ToList()
    End Function

    Private Function ForkHealthCopyFileToBackup(SourcePath As String, TargetDirectory As String, Actions As List(Of String), Warnings As List(Of String), Optional DryRun As Boolean = False) As Boolean
        If Not File.Exists(SourcePath) Then Return False
        Try
            If DryRun Then
                Actions.Add($"（演练）将备份 {Path.GetFileName(SourcePath)} → {Path.Combine(TargetDirectory, Path.GetFileName(SourcePath))}")
                Return True
            End If
            Directory.CreateDirectory(TargetDirectory)
            Dim Target = Path.Combine(TargetDirectory, Path.GetFileName(SourcePath))
            Dim Index = 2
            While File.Exists(Target)
                Target = Path.Combine(TargetDirectory, Path.GetFileNameWithoutExtension(SourcePath) & "_" & Index & Path.GetExtension(SourcePath))
                Index += 1
            End While
            File.Copy(SourcePath, Target, False)
            Actions.Add($"已备份 {Path.GetFileName(SourcePath)} → {Target}")
            Return True
        Catch ex As Exception
            Warnings.Add($"备份 {Path.GetFileName(SourcePath)} 失败：{ex.Message}")
            Return False
        End Try
    End Function

    Private Function ForkHealthMoveFileToBackup(SourcePath As String, TargetDirectory As String, ActionLabel As String,
                                               Actions As List(Of String), Warnings As List(Of String), Optional DryRun As Boolean = False) As Boolean
        If Not File.Exists(SourcePath) Then Return False
        Try
            If DryRun Then
                Actions.Add($"（演练）将{ActionLabel}：{Path.GetFileName(SourcePath)} → {Path.Combine(TargetDirectory, Path.GetFileName(SourcePath))}")
                Return True
            End If
            Directory.CreateDirectory(TargetDirectory)
            Dim Target = Path.Combine(TargetDirectory, Path.GetFileName(SourcePath))
            Dim Index = 2
            While File.Exists(Target)
                Target = Path.Combine(TargetDirectory, Path.GetFileNameWithoutExtension(SourcePath) & "_" & Index & Path.GetExtension(SourcePath))
                Index += 1
            End While
            Try
                File.Move(SourcePath, Target)
            Catch
                File.Copy(SourcePath, Target, False)
                File.Delete(SourcePath)
            End Try
            Actions.Add($"{ActionLabel}：{Path.GetFileName(SourcePath)} → {Target}")
            Return True
        Catch ex As Exception
            Warnings.Add($"{ActionLabel}失败（{Path.GetFileName(SourcePath)}）：{ex.Message}")
            Return False
        End Try
    End Function

    Private Function ForkHealthPlanBackupDirectory(InstanceDirectory As String) As String
        Dim RescueRoot = Path.Combine(InstanceDirectory, ".pcl-fork-rescue")
        Dim BaseName = DateTime.Now.ToString("yyyyMMdd-HHmmss")
        Dim Candidate = Path.Combine(RescueRoot, BaseName)
        Dim Index = 2
        While Directory.Exists(Candidate)
            Candidate = Path.Combine(RescueRoot, BaseName & "-" & Index)
            Index += 1
        End While
        Return Candidate
    End Function

    Private Function ForkHealthCreateBackupDirectory(InstanceDirectory As String) As String
        Dim Candidate = ForkHealthPlanBackupDirectory(InstanceDirectory)
        Directory.CreateDirectory(Candidate)
        Return Candidate
    End Function

    ''' <summary>
    ''' 实例崩溃急救：先完整备份诊断证据，再隔离损坏 Mod、恢复可用的配置备份；
    ''' SafeMode=True 时额外隔离全部 Mod（安全模式）；共享游戏目录默认只做只读备份，避免影响其他实例；
    ''' DryRun=True 时仅输出计划动作，不修改任何文件。
    ''' </summary>
    Public Function ForkHealthRescue(InstanceDirectory As String, Optional GameDirectory As String = Nothing, Optional SafeMode As Boolean = False, Optional DryRun As Boolean = False) As ForkRescueResult
        Dim Result As New ForkRescueResult With {.SafeMode = SafeMode, .DryRun = DryRun}
        Dim VersionRoot = ForkHealthTrimDirectory(InstanceDirectory)
        Result.InstanceDirectory = VersionRoot
        If VersionRoot.Length = 0 OrElse Not Directory.Exists(VersionRoot) Then
            Result.Success = False
            Result.Warnings.Add("实例目录不存在，无法执行急救")
            Return Result
        End If
        Dim GameRoot = If(String.IsNullOrWhiteSpace(GameDirectory), ForkHealthInferGameDirectory(VersionRoot), ForkHealthTrimDirectory(GameDirectory))
        Dim Before = ForkHealthInspectInstance(VersionRoot, GameRoot)
        Dim BackupDir As String
        Try
            If DryRun Then
                BackupDir = ForkHealthPlanBackupDirectory(VersionRoot)
            Else
                BackupDir = ForkHealthCreateBackupDirectory(VersionRoot)
            End If
        Catch ex As Exception
            Result.Success = False
            Result.Warnings.Add("无法创建急救备份目录：" & ex.Message)
            Return Result
        End Try
        Result.BackupDirectory = BackupDir
        If Not DryRun Then
            Try
                File.WriteAllText(Path.Combine(BackupDir, "health-before.txt"), Before.ToSummary(), Encoding.UTF8)
            Catch
            End Try
        End If

        If Not Directory.Exists(GameRoot) Then
            Result.Success = False
            Result.Warnings.Add("游戏目录不存在，无法继续修复：" & GameRoot)
            Return Result
        End If

        Dim SameRoot As Boolean
        Try
            SameRoot = String.Equals(Path.GetFullPath(GameRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                                      Path.GetFullPath(VersionRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                                      StringComparison.OrdinalIgnoreCase)
        Catch
            SameRoot = String.Equals(GameRoot, VersionRoot, StringComparison.OrdinalIgnoreCase)
        End Try
        Dim SharedGameRoot As Boolean = Not SameRoot
        If SharedGameRoot Then
            Result.Warnings.Add($"检测到共享游戏目录（{GameRoot}）：为避免影响其他实例，本次仅备份日志/崩溃报告/配置副本，不移动或修改共享目录中的文件；如需完整急救，请启用版本隔离或为实例指定独立游戏目录。")
        End If
        ' 共享根提示属于说明而非失败；此后新增的 Warning 都代表某项实际动作失败
        Dim WarningsBeforeActions = Result.Warnings.Count

        ' 1) 备份配置、日志与崩溃证据
        Dim OptionsPath = Path.Combine(GameRoot, "options.txt")
        ForkHealthCopyFileToBackup(OptionsPath, Path.Combine(BackupDir, "config"), Result.Actions, Result.Warnings, DryRun)
        Dim LatestLog = Path.Combine(GameRoot, "logs", "latest.log")
        If File.Exists(LatestLog) Then
            ForkHealthCopyFileToBackup(LatestLog, Path.Combine(BackupDir, "logs"), Result.Actions, Result.Warnings, DryRun)
            If Not SharedGameRoot Then
                ForkHealthMoveFileToBackup(LatestLog, Path.Combine(BackupDir, "logs-archived"), "归档最新日志", Result.Actions, Result.Warnings, DryRun)
            End If
        End If
        Dim CrashDir = Path.Combine(GameRoot, "crash-reports")
        If Directory.Exists(CrashDir) Then
            Try
                For Each CrashFile In Directory.GetFiles(CrashDir, "crash-*.txt", SearchOption.TopDirectoryOnly)
                    If SharedGameRoot Then
                        ForkHealthCopyFileToBackup(CrashFile, Path.Combine(BackupDir, "crash-reports"), Result.Actions, Result.Warnings, DryRun)
                    Else
                        ForkHealthMoveFileToBackup(CrashFile, Path.Combine(BackupDir, "crash-reports"), "归档崩溃报告", Result.Actions, Result.Warnings, DryRun)
                    End If
                Next
            Catch ex As Exception
                Result.Warnings.Add("处理崩溃报告失败：" & ex.Message)
            End Try
        End If

        ' 2) 隔离损坏/空 Mod（仅独立游戏目录）
        Dim ModsDir = Path.Combine(GameRoot, "mods")
        Dim QuarantineDir = Path.Combine(BackupDir, "quarantined-mods")
        If Not SharedGameRoot AndAlso Directory.Exists(ModsDir) Then
            Try
                For Each ModFile In Directory.GetFiles(ModsDir, "*.jar", SearchOption.TopDirectoryOnly)
                    If Not ForkHealthIsValidModJar(ModFile) Then
                        ForkHealthMoveFileToBackup(ModFile, QuarantineDir, "隔离损坏 Mod", Result.Actions, Result.Warnings, DryRun)
                    End If
                Next
            Catch ex As Exception
                Result.Warnings.Add("扫描 Mod 文件夹失败：" & ex.Message)
            End Try
        End If

        ' 3) 恢复 options.txt（仅独立游戏目录）
        If Not SharedGameRoot Then
            Dim NeedOptionsRestore = File.Exists(OptionsPath) AndAlso ForkHealthSafeFileSize(OptionsPath) = 0
            If Not File.Exists(OptionsPath) Then
                Dim Backup = ForkHealthFindLatestBackup(GameRoot)
                If Backup.Length > 0 Then NeedOptionsRestore = True
            End If
            If NeedOptionsRestore Then
                Dim BackupOption = ForkHealthFindLatestBackup(GameRoot)
                If BackupOption.Length > 0 Then
                    Try
                        If DryRun Then
                            If File.Exists(OptionsPath) Then
                                Result.Actions.Add("（演练）将隔离损坏配置：options.txt → " & Path.Combine(BackupDir, "config-broken", "options.txt"))
                            End If
                            Result.Actions.Add($"（演练）将从 {Path.GetFileName(BackupOption)} 恢复 options.txt")
                        Else
                            If File.Exists(OptionsPath) Then
                                ForkHealthMoveFileToBackup(OptionsPath, Path.Combine(BackupDir, "config-broken"), "隔离损坏配置", Result.Actions, Result.Warnings)
                            End If
                            File.Copy(BackupOption, OptionsPath, True)
                            Result.Actions.Add($"已从 {Path.GetFileName(BackupOption)} 恢复 options.txt")
                        End If
                    Catch ex As Exception
                        Result.Warnings.Add("恢复 options.txt 失败：" & ex.Message)
                    End Try
                End If
            End If
        End If

        ' 4) 安全模式：隔离全部 Mod（仅独立游戏目录）
        If SafeMode AndAlso Not SharedGameRoot AndAlso Directory.Exists(ModsDir) Then
            Dim SafeModeDir = Path.Combine(BackupDir, "safe-mode-mods")
            Try
                For Each ModFile In Directory.GetFiles(ModsDir, "*.jar", SearchOption.TopDirectoryOnly)
                    ForkHealthMoveFileToBackup(ModFile, SafeModeDir, "安全模式隔离 Mod", Result.Actions, Result.Warnings, DryRun)
                Next
            Catch ex As Exception
                Result.Warnings.Add("安全模式隔离 Mod 失败：" & ex.Message)
            End Try
        End If

        ' 5) 写出修复报告
        If Not DryRun Then
            Dim After = ForkHealthInspectInstance(VersionRoot, GameRoot)
            Dim Summary As New StringBuilder()
            Summary.AppendLine("PCL-Fork 实例崩溃急救报告")
            Summary.AppendLine("时间：" & DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
            Summary.AppendLine(Result.ToSummary())
            Summary.AppendLine()
            Summary.AppendLine("修复前：")
            Summary.AppendLine(Before.ToSummary())
            Summary.AppendLine()
            Summary.AppendLine("修复后：")
            Summary.AppendLine(After.ToSummary())
            Try
                File.WriteAllText(Path.Combine(BackupDir, "rescue-report.txt"), Summary.ToString(), Encoding.UTF8)
            Catch
            End Try
        End If
        ' 任何实际动作失败（备份/归档/隔离/恢复/扫描异常）都必须让 success=false，避免自动化误判已修复
        If Result.Warnings.Count > WarningsBeforeActions Then Result.Success = False
        Return Result
    End Function

End Module