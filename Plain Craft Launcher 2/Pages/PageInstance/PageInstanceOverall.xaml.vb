Public Class PageInstanceOverall

    Private IsLoad As Boolean = False
    Private Sub PageSetupLaunch_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded

        PanBack.ScrollToHome()

        Reload()

        If IsLoad Then Return
        IsLoad = True
        PanDisplay.TriggerForceResize()

    End Sub

    Public InstanceHeaderItem As MyListItem

    Private Sub Reload()
        AniControlEnabled += 1

        ComboDisplayType.SelectedIndex = ReadIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "DisplayType", McInstanceCardType.Auto)
        BtnDisplayStar.Text = If(PageInstanceLeft.Instance.IsStar, "从收藏夹中移除", "加入收藏夹")
        BtnFolderMods.Visibility = If(PageInstanceLeft.Instance.Modable, Visibility.Visible, Visibility.Collapsed)

        PanDisplayItem.Children.Clear()
        InstanceHeaderItem = PageInstanceLeft.Instance.ToListItem().Init()
        InstanceHeaderItem.IsHitTestVisible = False
        PanDisplayItem.Children.Add(InstanceHeaderItem)
        FrmMain.PageNameRefresh()

        ComboDisplayLogo.SelectedIndex = 0
        Dim Logo As String = ReadIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "Logo", "")
        Dim LogoCustom As Boolean = ReadIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "LogoCustom", "False")
        If LogoCustom Then
            For Each Selection As MyComboBoxItem In ComboDisplayLogo.Items
                If Selection.Tag = Logo OrElse (Selection.Tag = "PCL\Logo.png" AndAlso Logo.EndsWithF("PCL\Logo.png")) Then
                    ComboDisplayLogo.SelectedItem = Selection
                    Exit For
                End If
            Next
        End If

        AniControlEnabled -= 1
    End Sub

#Region "卡片：个性化"

    Private Sub ComboDisplayType_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboDisplayType.SelectionChanged
        If Not (IsLoad AndAlso AniControlEnabled = 0) Then Return
        If ComboDisplayType.SelectedIndex <> 1 Then

            Try

                WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "DisplayType", ComboDisplayType.SelectedIndex)
                PageInstanceLeft.Instance.DisplayType = ReadIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "DisplayType", McInstanceCardType.Auto)
                FrmInstanceLeft.RefreshModDisabled()

                WriteIni(McFolderSelected & "PCL.ini", "InstanceCache", "")
                LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
            Catch ex As Exception
                Logger.Error(ex, $"修改版本分类失败（{PageInstanceLeft.Instance.Name}）")
            End Try
            Reload()
        Else

            Try
                If Not Settings.Get(Of Boolean)("HintHide") Then
                    If MyMsgBox("确认要从版本列表中隐藏该版本吗？隐藏该版本后，它将不再出现于 PCL 显示的版本列表中。" & vbCrLf & "此后，在版本列表页面按下 F11 才可以查看被隐藏的版本。", "隐藏版本提示",, "取消") <> 1 Then
                        ComboDisplayType.SelectedIndex = 0
                        Return
                    End If
                    Settings.Set("HintHide", True)
                End If
                WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "DisplayType", McInstanceCardType.Hidden)
                WriteIni(McFolderSelected & "PCL.ini", "InstanceCache", "")
                LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
            Catch ex As Exception
                Logger.Error(ex, $"隐藏版本 {PageInstanceLeft.Instance.Name} 失败")
            End Try
        End If
    End Sub

    Private Sub BtnDisplayDesc_Click(sender As Object, e As EventArgs) Handles BtnDisplayDesc.Click
        Try
            Dim OldInfo As String = ReadIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "CustomInfo")
            Dim NewInfo As String = MyMsgBoxInput("更改描述", "修改版本的描述文本，留空则使用 PCL 的默认描述。", OldInfo, New ObjectModel.Collection(Of Validate), "默认描述")
            If NewInfo IsNot Nothing AndAlso OldInfo <> NewInfo Then WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "CustomInfo", NewInfo)
            PageInstanceLeft.Instance = New McInstance(PageInstanceLeft.Instance.Name).Load()
            Reload()
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
        Catch ex As Exception
            Logger.Error(ex, $"版本 {PageInstanceLeft.Instance.Name} 描述更改失败", LogBehavior.Alert)
        End Try
    End Sub

    Private Sub BtnDisplayRename_Click(sender As Object, e As EventArgs) Handles BtnDisplayRename.Click
        Try
            If McInstanceLock.IsLocked(PageInstanceLeft.Instance) Then
                Hint("该版本正在被修改，请稍后再重命名！", HintType.Red)
                Return
            End If

            Dim OldName As String = PageInstanceLeft.Instance.Name

            Dim NewName As String = MyMsgBoxInput("重命名版本", "", OldName, New ObjectModel.Collection(Of Validate) From {
                New ValidateFolderName(McFolderSelected & "versions", IgnoreList:=New List(Of String) From {OldName})
            })
            If String.IsNullOrWhiteSpace(NewName) Then Return
            Dim NewInstance = PageInstanceLeft.Instance.Rename(NewName)

            Hint("重命名成功！", HintType.Green)
            PageInstanceLeft.Instance = NewInstance
            If Not IsNothing(McInstanceSelected) AndAlso McInstanceSelected.Equals(PageInstanceLeft.Instance) Then WriteIni(McFolderSelected & "PCL.ini", "Version", NewName)
            Reload()
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
        Catch ex As Exception
            Logger.Error(ex, "重命名版本失败", LogBehavior.Alert)
        End Try
    End Sub

    Private Sub ComboDisplayLogo_SelectionChanged() Handles ItemDisplayLogoCustom.PreviewMouseLeftButtonUp, ComboDisplayLogo.SelectionChanged
        If Not (IsLoad AndAlso AniControlEnabled = 0) Then Return

        Try
            If ComboDisplayLogo.SelectedItem Is ItemDisplayLogoCustom Then
                Dim FileName As String = Dialogs.SelectFile("选择图片", False, filter:={({"png", "jpeg", "jpg", "gif", "webp"}, "常用图片文件")}).FirstOrDefault()
                If String.IsNullOrEmpty(FileName) Then
                    Reload()
                    Return
                End If
                FileUtils.Copy(FileName, PageInstanceLeft.Instance.PathVersion & "PCL\Logo.png")
            Else
                FileUtils.Delete(PageInstanceLeft.Instance.PathVersion & "PCL\Logo.png")
            End If
        Catch ex As Exception
            Logger.Error(ex, $"更改自定义版本图标失败（{PageInstanceLeft.Instance.Name}）")
        End Try

        Try
            Dim NewLogo As String = ComboDisplayLogo.SelectedItem.Tag
            WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "Logo", NewLogo)
            WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "LogoCustom", Not NewLogo = "")

            WriteIni(McFolderSelected & "PCL.ini", "InstanceCache", "")
            PageInstanceLeft.Instance = New McInstance(PageInstanceLeft.Instance.Name).Load()
            Reload()
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
        Catch ex As Exception
            Logger.Error(ex, $"更改版本图标失败（{PageInstanceLeft.Instance.Name}）")
        End Try
    End Sub

    Private Sub BtnDisplayStar_Click(sender As Object, e As EventArgs) Handles BtnDisplayStar.Click
        Try
            WriteIni(PageInstanceLeft.Instance.PathVersion & "PCL\Setup.ini", "IsStar", Not PageInstanceLeft.Instance.IsStar)
            PageInstanceLeft.Instance = New McInstance(PageInstanceLeft.Instance.Name).Load()
            Reload()
            McInstanceListForceRefresh = True
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
        Catch ex As Exception
            Logger.Error(ex, $"版本 {PageInstanceLeft.Instance.Name} 收藏状态更改失败", LogBehavior.Alert)
        End Try
    End Sub

#End Region

#Region "卡片：快捷方式"

    Private Sub BtnFolderVersion_Click() Handles BtnFolderVersion.Click
        OpenInstanceFolder(PageInstanceLeft.Instance)
    End Sub
    Public Shared Sub OpenInstanceFolder(Instance As McInstance)
        OpenExplorer(Instance.PathVersion)
    End Sub

    Private Sub BtnFolderSaves_Click() Handles BtnFolderSaves.Click
        Dim Folder As String = PageInstanceLeft.Instance.PathIndie & "saves\"
        DirectoryUtils.Create(Folder)
        OpenExplorer(Folder)
    End Sub

    Private Sub BtnFolderMods_Click() Handles BtnFolderMods.Click
        Dim Folder As String = PageInstanceLeft.Instance.PathIndie & "mods\"
        DirectoryUtils.Create(Folder)
        OpenExplorer(Folder)
    End Sub

    Private Sub BtnFolderScreen_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnFolderScreen.Click
        Dim Folder As String = PageInstanceLeft.Instance.PathIndie & "screenshots\"
        DirectoryUtils.Create(Folder)
        OpenExplorer(Folder)
    End Sub

#End Region

#Region "卡片：管理"

    Private Sub BtnManageScript_Click() Handles BtnManageScript.Click
        Try

            Dim SavePath As String = Dialogs.SaveFile("选择脚本保存位置", "启动 " & PageInstanceLeft.Instance.Name & ".bat", filter:={("bat", "批处理文件")})
            If SavePath Is Nothing Then Return

            If McLaunchLoader.State = LoadState.Loading Then
                Hint("请在当前启动任务结束后再试！", HintType.Red)
                Return
            End If

            If McLaunchStart(New McLaunchOptions With {.SaveBatch = SavePath, .Instance = PageInstanceLeft.Instance}) Then
                If Settings.Get(Of McLoginType)("LoginType") = McLoginType.Legacy Then
                    Hint("正在导出启动脚本……")
                Else
                    Hint("正在导出启动脚本……（注意，使用脚本启动可能会导致登录失效！）")
                End If
            End If
        Catch ex As Exception
            Logger.Error(ex, $"导出启动脚本失败（{PageInstanceLeft.Instance.Name}）", LogBehavior.Alert)
        End Try
    End Sub

    Private Sub BtnManageCheck_Click(sender As Object, e As EventArgs) Handles BtnManageCheck.Click
        Try
            If McInstanceLock.IsLocked(PageInstanceLeft.Instance) Then
                Hint("该版本正在被修改，请稍后再补全文件！", HintType.Red)
                Return
            End If

            If ShouldIgnoreFileCheck(PageInstanceLeft.Instance) Then
                Hint("请先关闭 [版本设置 → 设置 → 高级启动选项 → 关闭文件校验]，然后再尝试补全文件！", HintType.Blue)
                Return
            End If

            For Each OngoingLoader In LoaderTaskbar
                If OngoingLoader.Name <> PageInstanceLeft.Instance.Name & " 文件补全" Then Continue For
                Hint("正在处理中，请稍候！", HintType.Red)
                Return
            Next

            Dim Loader As New LoaderCombo(Of String)(PageInstanceLeft.Instance.Name & " 文件补全", DlClientFix(PageInstanceLeft.Instance, True, False))
            Loader.OnStateChanged =
            Sub()
                Select Case Loader.State
                    Case LoadState.Finished
                        Hint(Loader.Name & "成功！", HintType.Green)
                    Case LoadState.Failed
                        Hint(Loader.Name & "失败：" & Loader.Error.GetDisplay(False), HintType.Red)
                    Case LoadState.Canceled
                        Hint(Loader.Name & "已取消！", HintType.Blue)
                End Select
            End Sub
            Loader.Start(PageInstanceLeft.Instance.Name)
            LoaderTaskbarAdd(Loader)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
        Catch ex As Exception
            Logger.Error(ex, $"尝试补全文件失败（{PageInstanceLeft.Instance.Name}）", LogBehavior.Alert)
        End Try
    End Sub

    Private Sub BtnManageHealth_Click(sender As Object, e As EventArgs) Handles BtnManageHealth.Click
        Dim Instance As McInstance = PageInstanceLeft.Instance
        If Instance Is Nothing Then Return
        If McInstanceLock.IsLocked(Instance) Then
            Hint("该版本正在被修改，请稍后再执行健康检查！", HintType.Red)
            Return
        End If
        Hint("正在扫描实例健康状态……", Log:=False)
        RunInThread(
        Sub()
            Try
                Dim Report = ForkHealthInspectInstance(Instance.PathVersion, Instance.PathIndie)
                Logger.Info("实例健康检查：" & vbCrLf & Report.ToSummary())
                If Report.Issues.All(Function(Item) Item.Level <> "error" AndAlso Item.Level <> "warn") Then
                    RunInUi(Sub() Hint($"实例 {Instance.Name} 健康评分 {Report.Score}/100，未发现异常", HintType.Green))
                    Return
                End If
                RunInUi(
                Sub()
                    Dim Choice = MyMsgBox(Report.ToSummary() & vbCrLf & "请选择处理方式：" & vbCrLf &
                        "· 智能修复：备份并隔离损坏 Mod，恢复可用配置" & vbCrLf &
                        "· 安全模式：在智能修复基础上隔离全部 Mod",
                        "实例健康检查", "智能修复", "安全模式", "暂不处理", IsWarn:=Report.ErrorCount > 0)
                    If Choice = 3 OrElse Choice = 0 Then Return
                    RunInThread(
                    Sub()
                        Try
                            Dim Rescue = ForkHealthRescue(Instance.PathVersion, Instance.PathIndie, Choice = 2)
                            Logger.Info("实例崩溃急救：" & vbCrLf & Rescue.ToSummary())
                            Dim After = ForkHealthInspectInstance(Instance.PathVersion, Instance.PathIndie)
                            RunInUi(
                            Sub()
                                MyMsgBox(Rescue.ToSummary() & vbCrLf & $"修复后健康评分：{After.Score}/100", "崩溃急救完成",
                                         If(Rescue.Warnings.Count > 0, "好的", "确定"), IsWarn:=Rescue.Warnings.Count > 0)
                            End Sub)
                        Catch ex As Exception
                            Logger.Error(ex, $"实例崩溃急救失败（{Instance.Name}）", LogBehavior.Alert)
                        End Try
                    End Sub)
                End Sub)
            Catch ex As Exception
                Logger.Error(ex, $"实例健康检查失败（{Instance.Name}）", LogBehavior.Alert)
            End Try
        End Sub)
    End Sub

    Private Sub BtnManageExportManifest_Click(sender As Object, e As EventArgs) Handles BtnManageExportManifest.Click
        Dim Instance As McInstance = PageInstanceLeft.Instance
        If Instance Is Nothing Then Return
        Try
            Dim SavePath As String = Dialogs.SaveFile("保存实例清单", Instance.Name & "-manifest.json", filter:={("json", "实例清单文件")})
            If String.IsNullOrWhiteSpace(SavePath) Then Return
            Dim Json = ForkManifestExport(Instance.PathVersion, Instance.PathIndie, SavePath)
            Dim Verify = ForkManifestVerify(Json, Instance.PathVersion, Instance.PathIndie)
            Logger.Info("实例清单导出：" & vbCrLf & Verify.ToSummary())
            RunInUi(Sub()
                        MyMsgBox($"实例清单已导出：{SavePath}{vbCrLf}{vbCrLf}{Verify.ToSummary()}", "导出可复现实例清单", "确定", IsWarn:=Not Verify.IsConsistent)
                    End Sub)
        Catch ex As Exception
            Logger.Error(ex, $"导出实例清单失败（{Instance.Name}）", LogBehavior.Alert)
        End Try
    End Sub

    Private Sub BtnManageModCheck_Click(sender As Object, e As EventArgs) Handles BtnManageModCheck.Click
        Dim Instance As McInstance = PageInstanceLeft.Instance
        If Instance Is Nothing Then Return
        Hint("正在分析 Mod 依赖与冲突……", Log:=False)
        RunInThread(
        Sub()
            Try
                Dim ModsDirectory = Path.Combine(Instance.PathIndie, "mods")
                Dim Graph = ForkModsAnalyze(ModsDirectory)
                Logger.Info("Mod 依赖预检：" & vbCrLf & Graph.ToSummary())
                RunInUi(
                Sub()
                    If Graph.IsHealthy AndAlso Graph.WarningCount = 0 Then
                        Hint($"Mod 预检通过：{Graph.Mods.Count} 个 Mod，未发现依赖/冲突问题", HintType.Green)
                    Else
                        MyMsgBox(Graph.ToSummary(), "Mod 依赖与冲突预检", "确定", IsWarn:=Not Graph.IsHealthy)
                    End If
                End Sub)
            Catch ex As Exception
                Logger.Error(ex, $"Mod 依赖预检失败（{Instance.Name}）", LogBehavior.Alert)
            End Try
        End Sub)
    End Sub

    Private Sub BtnManageDiagnose_Click(sender As Object, e As EventArgs) Handles BtnManageDiagnose.Click
        Dim Instance As McInstance = PageInstanceLeft.Instance
        If Instance Is Nothing Then Return
        Hint("正在进行本地智能诊断（离线、脱敏）……", Log:=False)
        RunInThread(
        Sub()
            Try
                Dim Report = ForkDiagnoseInstance(Instance.PathVersion, Instance.PathIndie)
                Logger.Info("本地智能诊断：" & vbCrLf & Report.ToSummary())
                RunInUi(
                Sub()
                    Dim Choice = MyMsgBox(Report.ToSummary(), "本地智能诊断", "导出脱敏报告", "关闭", IsWarn:=Report.ErrorCount > 0)
                    If Choice <> 1 Then Return
                    Try
                        Dim SavePath As String = Dialogs.SaveFile("保存脱敏诊断报告", Instance.Name & "-diagnosis.json", filter:={("json", "脱敏诊断报告")})
                        If String.IsNullOrWhiteSpace(SavePath) Then Return
                        If ForkDiagnoseExportJson(Report, SavePath) Then
                            Hint("已导出脱敏诊断报告：" & SavePath, HintType.Green)
                        Else
                            Hint("导出诊断报告失败", HintType.Red)
                        End If
                    Catch ex As Exception
                        Logger.Error(ex, "导出脱敏诊断报告失败", LogBehavior.Alert)
                    End Try
                End Sub)
            Catch ex As Exception
                Logger.Error(ex, $"本地智能诊断失败（{Instance.Name}）", LogBehavior.Alert)
            End Try
        End Sub)
    End Sub

    Private Sub BtnManageCrashCare_Click(sender As Object, e As EventArgs) Handles BtnManageCrashCare.Click
        Dim Instance As McInstance = PageInstanceLeft.Instance
        If Instance Is Nothing Then Return
        Hint("正在分析崩溃原因并生成自助修复方案……", Log:=False)
        RunInThread(
        Sub()
            Try
                Dim Report = ForkCrashCareAnalyzeInstance(Instance.PathVersion, Instance.PathIndie)
                Logger.Info("崩溃自助修复分析：" & vbCrLf & Report.ToSummary())
                RunInUi(
                Sub()
                    Dim HasAuto = Report.LocalPlan.ExecutableSteps().Count > 0
                    Dim Choice As Integer
                    If HasAuto Then
                        Choice = MyMsgBox(Report.ToSummary(), "崩溃自助修复", "一键修复（先备份）", "让 AI 帮我修", "关闭", IsWarn:=Report.Status = "critical")
                    Else
                        Choice = MyMsgBox(Report.ToSummary(), "崩溃自助修复", "让 AI 帮我修", "关闭", IsWarn:=Report.Status = "critical")
                    End If
                    If HasAuto Then
                        If Choice = 1 Then
                            ConfirmAndApplyCrashPlan(Instance, Report.LocalPlan, "本地自助修复")
                        ElseIf Choice = 2 Then
                            RunCrashAiAssist(Instance, Report)
                        End If
                    Else
                        If Choice = 1 Then RunCrashAiAssist(Instance, Report)
                    End If
                End Sub)
            Catch ex As Exception
                Logger.Error(ex, $"崩溃自助修复分析失败（{Instance.Name}）", LogBehavior.Alert)
            End Try
        End Sub)
    End Sub

    Private Sub BtnManageCrashAI_Click(sender As Object, e As EventArgs) Handles BtnManageCrashAI.Click
        ConfigureCrashAi()
    End Sub

    Private Sub ConfirmAndApplyCrashPlan(Instance As McInstance, Plan As ForkCrashCarePlan, Title As String)
        If Plan Is Nothing Then Return
        Dim ConfirmText = Plan.ToSummary() & vbCrLf & vbCrLf & "确认后会先把相关文件备份到实例目录的 .pcl-fork-rescue 下，不会自动删除存档。"
        If MyMsgBox(ConfirmText, Title, "确认修复", "取消") <> 1 Then Return
        Hint("正在备份并执行修复……", Log:=False)
        RunInThread(
        Sub()
            Try
                Dim Result = ForkCrashCareApplyPlan(Instance.PathVersion, Instance.PathIndie, Plan)
                Logger.Info(Title & "：" & vbCrLf & Result.ToSummary())
                Dim After = ForkHealthInspectInstance(Instance.PathVersion, Instance.PathIndie)
                RunInUi(
                Sub()
                    MyMsgBox(Result.ToSummary() & vbCrLf & vbCrLf & $"修复后健康评分：{After.Score}/100", Title & "完成",
                             If(Result.Warnings.Count > 0, "好的", "确定"), IsWarn:=Result.Warnings.Count > 0)
                End Sub)
            Catch ex As Exception
                Logger.Error(ex, $"{Title}执行失败（{Instance.Name}）", LogBehavior.Alert)
            End Try
        End Sub)
    End Sub

    Private Sub RunCrashAiAssist(Instance As McInstance, Report As ForkCrashCareReport)
        Dim Config = ForkCrashCareLoadConfig()
        If Not Config.Enabled OrElse String.IsNullOrWhiteSpace(Config.Model) Then
            If MyMsgBox("AI 修复还没有配置好。启用后，只会在你确认发送时把脱敏后的崩溃摘要发给你自己的 API 服务，客户端不会内置任何 API Key。", "让 AI 帮我修", "去配置", "关闭") <> 1 Then Return
            If Not ConfigureCrashAi() Then Return
            Config = ForkCrashCareLoadConfig()
        End If
        If Not Config.Enabled OrElse String.IsNullOrWhiteSpace(Config.Model) Then Return
        Dim ConfirmText = "将把脱敏后的崩溃摘要发送到你配置的 API：" & vbCrLf & ForkCrashCareConfigSummary(Config) & vbCrLf & vbCrLf &
                          "不会发送本机路径、用户名、邮箱或 API Key。确认发送并分析？"
        If MyMsgBox(ConfirmText, "让 AI 帮我修", "发送并分析", "取消") <> 1 Then Return
        Hint("正在请求 AI 分析崩溃原因……", Log:=False)
        RunInThread(
        Sub()
            Dim ErrorText As String = ""
            Dim Plan = ForkCrashCareRequestApiPlan(Report, Instance.PathVersion, Instance.PathIndie, Config, ErrorText)
            RunInUi(
            Sub()
                If Plan Is Nothing Then
                    MyMsgBox("AI 分析没有成功：" & ErrorText & vbCrLf & vbCrLf & "本地离线方案仍然可用，也可以检查「AI 修复设置」后重试。", "AI 帮我修", "确定", IsWarn:=True)
                    Return
                End If
                If Plan.ExecutableSteps().Count > 0 Then
                    If MyMsgBox(Plan.ToSummary(), "AI 修复方案", "确认执行 AI 方案", "关闭") = 1 Then
                        ConfirmAndApplyCrashPlan(Instance, Plan, "AI 修复")
                    End If
                Else
                    MyMsgBox(Plan.ToSummary(), "AI 修复方案", "确定")
                End If
            End Sub)
        End Sub)
    End Sub

    Private Function ConfigureCrashAi() As Boolean
        Dim Config = ForkCrashCareLoadConfig()
        Dim InfoText = "可选功能：配置 OpenAI 兼容的 Chat Completions 接口后，可以让 AI 用大白话分析崩溃并给出修复方案。" & vbCrLf &
                       "隐私说明：只在点击「让 AI 帮我修」并确认发送时联网；发送前会自动脱敏本机路径、用户名、邮箱、IP 和令牌。" & vbCrLf &
                       "自动修复只执行本地白名单动作（备份并隔离 Mod、安全模式、恢复配置备份、归档崩溃报告），不会执行 AI 给出的命令。" & vbCrLf & vbCrLf &
                       ForkCrashCareConfigSummary(Config)
        Dim Choice = MyMsgBox(InfoText, "AI 修复设置", "配置 / 修改", "停用 AI 修复", "关闭")
        If Choice = 2 Then
            Config.Enabled = False
            If ForkCrashCareSaveConfig(Config) Then
                Hint("已停用 AI 修复，本地离线崩溃自助修复仍可正常使用", HintType.Green)
            Else
                Hint("保存 AI 修复设置失败", HintType.Red)
            End If
            Return False
        End If
        If Choice <> 1 Then Return False
        Dim Endpoint = MyMsgBoxInput("API 地址", "填写 OpenAI 兼容的 Chat Completions 地址（例如 DeepSeek、Ollama 或自建网关）。非本机地址必须使用 HTTPS，本机 localhost 可以使用 HTTP。", Config.Endpoint, HintText:="https://api.example.com/v1/chat/completions", Button2:="下一步")
        If Endpoint Is Nothing Then Return False
        Endpoint = Endpoint.Trim()
        Dim EndpointError = ForkCrashCareValidateEndpoint(Endpoint)
        If EndpointError.Length > 0 Then
            MyMsgBox("接口地址无效：" & EndpointError, "AI 修复设置", "确定", IsWarn:=True)
            Return False
        End If
        Dim Model = MyMsgBoxInput("模型名称", "填写接口支持的模型名。", Config.Model, HintText:="例如 deepseek-chat / qwen-plus", Button2:="下一步")
        If Model Is Nothing Then Return False
        Model = Model.Trim()
        If Model.Length = 0 Then
            MyMsgBox("模型名称不能为空。", "AI 修复设置", "确定", IsWarn:=True)
            Return False
        End If
        Dim Key = MyMsgBoxInput("API Key", "只保存在本机配置文件中，不会写入日志和诊断报告。本机或无鉴权接口可以留空。", Config.ApiKey, HintText:="sk-...", Button2:="下一步")
        If Key Is Nothing Then Return False
        Dim TimeoutText = MyMsgBoxInput("超时时间（秒）", "范围 5~120 秒，默认 30 秒。", Config.TimeoutSeconds.ToString(), HintText:="30", Button2:="保存")
        If TimeoutText Is Nothing Then Return False
        Dim TimeoutValue As Integer = 30
        If Not Integer.TryParse(TimeoutText.Trim(), TimeoutValue) OrElse TimeoutValue < 5 OrElse TimeoutValue > 120 Then TimeoutValue = 30
        Config.Endpoint = Endpoint
        Config.Model = Model
        Config.ApiKey = Key.Trim()
        Config.TimeoutSeconds = TimeoutValue
        Config.Enabled = True
        If ForkCrashCareSaveConfig(Config) Then
            MyMsgBox("AI 修复已启用。它只会在你主动点击「让 AI 帮我修」并确认发送时联网；API Key 仅保存在本机配置文件中。", "AI 修复设置", "确定")
            Return True
        End If
        MyMsgBox("保存 AI 修复设置失败，请检查配置目录是否可写。", "AI 修复设置", "确定", IsWarn:=True)
        Return False
    End Function

    Private Sub BtnManageDelete_Click(sender As Object, e As EventArgs) Handles BtnManageDelete.Click
        Try
            If McInstanceLock.IsLocked(PageInstanceLeft.Instance) Then
                Hint("该版本正在被修改，请稍后再删除！", HintType.Red)
                Return
            End If
            Dim IsShiftPressed As Boolean = My.Computer.Keyboard.ShiftKeyDown
            Dim IsHintIndie As Boolean = PageInstanceLeft.Instance.State <> McInstance.McInstanceState.Error AndAlso PageInstanceLeft.Instance.PathIndie <> McFolderSelected
            Dim SavesFolder = DirectoryUtils.GetInfo(PageInstanceLeft.Instance.PathIndie & "saves\")
            Dim SaveEntries = If(IsHintIndie AndAlso SavesFolder.Exists, SavesFolder.EnumerateDirectories.OrderByDescending(Function(Save) Save.LastWriteTime).Select(Function(Save) $"{Save.Name}（上次修改：{StringUtils.FormatTimeSpan(Save.LastWriteTime - Date.Now, False)}）").ToList, New List(Of String))
            Select Case MyMsgBox($"你确定要{If(IsShiftPressed, "永久", "")}删除版本 {PageInstanceLeft.Instance.Name} 吗？" &
                        If(IsHintIndie, vbCrLf & "该版本对应的存档、资源包、Mod 等文件也将被一并删除！" &
                            If(SaveEntries.Any, vbCrLf & vbCrLf & "这会删除以下存档：" & vbCrLf & "· " & SaveEntries.Join(vbCrLf & "· "), ""), ""),
                        "版本删除确认", , "取消",, IsHintIndie OrElse IsShiftPressed)
                Case 1
                    PageInstanceLeft.Instance.ResetSettingsCache()
                    DirectoryUtils.Delete(PageInstanceLeft.Instance.PathVersion, Not IsShiftPressed)
                    Hint("已删除版本 " & PageInstanceLeft.Instance.Name & "！", HintType.Green)
                Case 2
                    Return
            End Select
            LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\")
            FrmMain.PageBack()
        Catch ex As OperationCanceledException
            Logger.Warn(ex, $"删除版本 {PageInstanceLeft.Instance.Name} 被主动取消")
        Catch ex As Exception
            Logger.Error(ex, $"删除版本 {PageInstanceLeft.Instance.Name} 失败", LogBehavior.Alert)
        End Try
    End Sub

#End Region

End Class
