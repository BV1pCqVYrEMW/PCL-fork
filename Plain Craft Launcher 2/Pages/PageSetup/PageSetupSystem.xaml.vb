Public Class PageSetupSystem


    Private Sub PageSetupSystem_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded

        '重复加载部分
        PanBack.ScrollToHome()

        If BuildType = BuildTypes.Release Then
            PanDonate.Visibility = Visibility.Collapsed
        Else
            PanDonate.Visibility = Visibility.Visible
        End If

        '非重复加载部分
        Static IsLoaded As Boolean = False
        If IsLoaded Then Return
        IsLoaded = True

        AniControlEnabled += 1
        Reload()
        SliderLoad()
        AniControlEnabled -= 1

    End Sub
    Public Sub Reload()
        SettingService.RefreshSettings(Me)
    End Sub
    Public Sub Reset()
        Try
            SettingService.ResetSettings(Me)
            Logger.Info("已初始化启动器页设置")
            Hint("已初始化启动器页设置！", HintType.Green, False)
        Catch ex As Exception
            Logger.Error(ex, "初始化启动器页设置失败", LogBehavior.Alert)
        End Try
        Reload()
    End Sub

    '滑动条
    Private Sub SliderLoad()
        SliderDownloadThread.GetHintText = Function(v) v + 1
        SliderDownloadSpeed.GetHintText =
        Function(v)
            Select Case v
                Case Is <= 14
                    Return (v + 1) * 0.1 & " M/s"
                Case Is <= 31
                    Return (v - 11) * 0.5 & " M/s"
                Case Is <= 41
                    Return (v - 21) & " M/s"
                Case Else
                    Return "无限制"
            End Select
        End Function
        SliderDebugAnim.GetHintText = Function(v) If(v > 29, "关闭", (v / 10 + 0.1) & "x")
    End Sub
    Private Sub SliderDownloadThread_PreviewChange(sender As Object, e As RouteEventArgs) Handles SliderDownloadThread.PreviewChange
        If SliderDownloadThread.Value < 100 Then Return
        If Not Settings.Get(Of Boolean)("HintDownloadThread") Then
            Settings.Set("HintDownloadThread", True)
            MyMsgBox("如果设置过多的下载线程，可能会导致下载时出现非常严重的卡顿。" & vbCrLf &
                     "一般设置 64 线程即可满足大多数下载需求，除非你知道你在干什么，否则不建议设置更多的线程数！", "警告", "我知道了", IsWarn:=True)
        End If
    End Sub

    '识别码入口
    Private Sub BtnSystemIdentify_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSystemIdentify.Click
        PageOtherAbout.CopyIdentify()
    End Sub

    '检查启动器更新
    Private Sub BtnSystemUpdate_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSystemUpdate.Click
        UpdateCheckByButton()
    End Sub

    'Fork 实验室：共享下载缓存管理
    Private Sub BtnSystemForkCache_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSystemForkCache.Click
        Try
            Dim CacheRoot = ForkDownloadSharedCacheRoot(PathTemp)
            Dim Stats = ForkDownloadGetCacheStats(CacheRoot)
            Dim SizeText As String
            If Stats.TotalBytes >= 1024 * 1024 * 1024 Then
                SizeText = (Stats.TotalBytes / 1024 / 1024 / 1024).ToString("0.00") & " GB"
            ElseIf Stats.TotalBytes >= 1024 * 1024 Then
                SizeText = (Stats.TotalBytes / 1024 / 1024).ToString("0.00") & " MB"
            ElseIf Stats.TotalBytes >= 1024 Then
                SizeText = (Stats.TotalBytes / 1024).ToString("0.00") & " KB"
            Else
                SizeText = Stats.TotalBytes & " B"
            End If
            Dim MessageText = $"缓存目录：{CacheRoot}{vbCrLf}缓存文件：{Stats.BlobCount} 个，索引：{Stats.IndexCount} 个，占用：{SizeText}{vbCrLf}{vbCrLf}命中共享缓存的下载会直接复用，不再重复联网。是否清理全部共享缓存？"
            If MyMsgBox(MessageText, "共享下载缓存", "清理缓存", "关闭") = 1 Then
                Dim Removed = ForkDownloadCacheClear(CacheRoot)
                Hint($"已清理共享下载缓存，释放 {Removed} 字节", HintType.Green, False)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "管理共享下载缓存失败")
            Hint("管理共享下载缓存失败：" & ex.Message, HintType.Red, False)
        End Try
    End Sub


    'Fork 实验室：主题包 / 声明式扩展 / 工作流目录
    Private Sub BtnSystemForkExt_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSystemForkExt.Click
        Try
            Dim Root = ForkExtRoot()
            Directory.CreateDirectory(ForkExtThemesDir(Root))
            Directory.CreateDirectory(ForkExtExtensionsDir(Root))
            Directory.CreateDirectory(ForkExtWorkflowsDir(Root))
            Dim Packs = ForkThemePackList(Root)
            Dim Exts = ForkExtensionsList(Root)
            Dim ActiveName = ForkThemeGetActiveName(Root)
            Dim MessageText = $"扩展目录：{Root}{vbCrLf}主题包：{Packs.Count} 个（当前激活：{If(ActiveName = "", "内置主题", ActiveName)}）{vbCrLf}本地扩展：{Exts.Count} 个（启用 {Exts.Where(Function(X) X.Valid AndAlso X.Enabled).Count()} 个）{vbCrLf}{vbCrLf}主题包、扩展与工作流的 JSON 配置均保存在此目录。是否打开该目录？"
            If MyMsgBox(MessageText, "主题与扩展", "打开目录", "关闭") = 1 Then
                Process.Start(Root)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "打开主题与扩展目录失败")
            Hint("打开主题与扩展目录失败：" & ex.Message, HintType.Red, False)
        End Try
    End Sub

    '调试模式
    Private Sub CheckDebugMode_Change() Handles CheckDebugMode.Change
        If AniControlEnabled = 0 Then Hint("部分调试信息将在刷新或启动器重启后切换显示！",, False)
    End Sub

    '自动更新
    Private Sub ComboSystemActivity_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboSystemActivity.SelectionChanged
        If AniControlEnabled <> 0 Then Return
        If ComboSystemActivity.SelectedIndex <> 2 Then Return
        If MyMsgBox("若选择此项，即使在将来出现严重问题时，你也无法获取相关通知。" & vbCrLf &
                    "例如，如果发现某个版本游戏存在严重 Bug，你可能就会因为无法得到通知而导致无法预知的后果。" & vbCrLf & vbCrLf &
                    "一般选择 仅在有重要通知时显示公告 就可以让你尽量不受打扰了。" & vbCrLf &
                    "除非你在制作服务器整合包，或时常手动更新启动器，否则极度不推荐选择此项！", "警告", "我知道我在做什么", "取消", IsWarn:=True) = 2 Then
            If e.RemovedItems.Count > 0 Then ComboSystemActivity.SelectedItem = e.RemovedItems(0)
        End If
    End Sub

#Region "导出 / 导入设置"

    Private Sub BtnSystemSettingExp_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSystemSettingExp.Click
        Hint("该功能尚在开发中！")
    End Sub
    Private Sub BtnSystemSettingImp_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSystemSettingImp.Click
        Hint("该功能尚在开发中！")
    End Sub

#End Region

End Class
