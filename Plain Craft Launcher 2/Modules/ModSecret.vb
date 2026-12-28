
Friend Module ModSecret

    Public Const VersionBranchMain As String = "OpenSource"

    Public Const RegFolder As String = "PCLDebug"

    Public OAuthClientId As String = If(Environment.GetEnvironmentVariable("PCL_MS_CLIENT_ID"), "2e83bd78-5f84-43da-ad36-2eac4a04f1c9")

    Public CurseForgeAPIKey As String = If(Environment.GetEnvironmentVariable("PCL_CURSEFORGE_API_KEY"), "")

    Public Const ClsBaseUrl As String = ""

#Region "网络鉴权"

    Public Const HasDeveloperKey As Boolean = False

    Friend Function SecretCdnSign(UrlWithMark As String) As String
        If Not UrlWithMark.EndsWithF("{CDN}") Then Return UrlWithMark
        Return UrlWithMark.Replace("{CDN}", "").Replace(" ", "%20")
    End Function

    Friend Sub SecretHeadersSign(Url As String, ByRef Req As HttpRequestMessage, Optional SimulateBrowserHeaders As Boolean = False)
        If Not Req.Headers.UserAgent.Any Then
            If Url.Contains("baidupcs.com") OrElse Url.Contains("baidu.com") Then
                Req.Headers.Add("User-Agent", "LogStatistic")
            ElseIf SimulateBrowserHeaders Then
                Req.Headers.Add("User-Agent", $"PCL2/{VersionBaseName}.{CInt(BuildType)} Mozilla/5.0 AppleWebKit/537.36 Chrome/63.0.3239.132 Safari/537.36")
            Else
                Req.Headers.Add("User-Agent", $"PCL2/{VersionBaseName}.{CInt(BuildType)}")
            End If
        End If
        If Not SimulateBrowserHeaders Then Req.Headers.Add("Referer", $"http://{VersionCode}.open.pcl2.server/")
        If Url.Contains("api.curseforge.com") OrElse Url.Contains("forgecdn.net") Then Req.Headers.Add("x-api-key", CurseForgeAPIKey)
    End Sub

#End Region

#Region "主题"

    Public Color1 As New MyColor(52, 61, 74)
    Public Color2 As New MyColor(11, 91, 203)
    Public Color3 As New MyColor(19, 112, 243)
    Public Color4 As New MyColor(72, 144, 245)
    Public Color5 As New MyColor(150, 192, 249)
    Public Color6 As New MyColor(213, 230, 253)
    Public Color7 As New MyColor(222, 236, 253)
    Public Color8 As New MyColor(234, 242, 254)
    Public ColorBg0 As New MyColor(150, 192, 249)
    Public ColorBg1 As New MyColor(190, Color7)
    Public ColorGray1 As New MyColor(64, 64, 64)
    Public ColorGray2 As New MyColor(115, 115, 115)
    Public ColorGray3 As New MyColor(140, 140, 140)
    Public ColorGray4 As New MyColor(166, 166, 166)
    Public ColorGray5 As New MyColor(204, 204, 204)
    Public ColorGray6 As New MyColor(235, 235, 235)
    Public ColorGray7 As New MyColor(240, 240, 240)
    Public ColorGray8 As New MyColor(245, 245, 245)
    Public ColorSemiTransparent As New MyColor(1, Color8)

    Public ThemeNow As Integer = -1
    Public ColorHue As Integer = 210, ColorSat As Integer = 85, ColorLightAdjust As Integer = 0, ColorHueTopbarDelta As OneOf(Of Integer, Integer()) = 0
    Public ThemeDontClick As Integer = 0

    Public Sub ThemeRefresh(Optional NewTheme As Integer = -1)
        Try
            If ThemeNow = NewTheme AndAlso NewTheme >= 0 Then Return
            If NewTheme >= 0 Then ThemeNow = NewTheme

            Dim ActiveThemePack = ForkThemeGetActivePack()
            If ActiveThemePack IsNot Nothing Then

                ColorHue = ActiveThemePack.Hue
                ColorSat = ActiveThemePack.Sat
                ColorLightAdjust = ActiveThemePack.LightAdjust
                ColorHueTopbarDelta = ActiveThemePack.TopbarDelta
            Else
            Select Case ThemeNow
                Case 1
                    ColorHue = 175 : ColorSat = 80 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                Case 2
                    ColorHue = 120 : ColorSat = 70 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                Case 3
                    ColorHue = 45 : ColorSat = 85 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                Case 4
                    ColorHue = 28 : ColorSat = 55 : ColorLightAdjust = -5 : ColorHueTopbarDelta = 0
                Case 5
                    ColorHue = 210 : ColorSat = 0 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                Case 6
                    ColorHue = 340 : ColorSat = 80 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                Case 7
                    ColorHue = 270 : ColorSat = 75 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                Case 8
                    ColorHue = 40 : ColorSat = 75 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                Case 9
                    ColorHue = 25 : ColorSat = 90 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                Case 10
                    ColorHue = 0 : ColorSat = 80 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                Case 11
                    ColorHue = 210 : ColorSat = 85 : ColorLightAdjust = -10 : ColorHueTopbarDelta = 0
                Case 12
                    ColorHue = 300 : ColorSat = 85 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 12
                Case 13
                    ColorHue = 160 : ColorSat = 80 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 15
                Case 14

                    ColorHue = Math.Max(0, Math.Min(360, Settings.Get(Of Integer)("UiLauncherHue")))
                    ColorSat = Math.Max(0, Math.Min(100, Settings.Get(Of Integer)("UiLauncherSat")))

                    ColorLightAdjust = Math.Max(0, Math.Min(40, Settings.Get(Of Integer)("UiLauncherLight"))) - 20

                    ColorHueTopbarDelta = CInt((Math.Max(0, Math.Min(180, Settings.Get(Of Integer)("UiLauncherDelta"))) - 90) / 6.0)
                Case Else
                    ColorHue = 210 : ColorSat = 85 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
            End Select
            End If

            Color1 = New MyColor().FromHSL2(ColorHue, ColorSat * 0.2, 25 + ColorLightAdjust * 0.3)
            Color2 = New MyColor().FromHSL2(ColorHue, ColorSat, 45 + ColorLightAdjust)
            Color3 = New MyColor().FromHSL2(ColorHue, ColorSat, 55 + ColorLightAdjust)
            Color4 = New MyColor().FromHSL2(ColorHue, ColorSat, 65 + ColorLightAdjust)
            Color5 = New MyColor().FromHSL2(ColorHue, ColorSat, 80 + ColorLightAdjust * 0.4)
            Color6 = New MyColor().FromHSL2(ColorHue, ColorSat, 91 + ColorLightAdjust * 0.1)
            Color7 = New MyColor().FromHSL2(ColorHue, ColorSat, 95)
            Color8 = New MyColor().FromHSL2(ColorHue, ColorSat, 97)
            ColorBg0 = Color4 * 0.4 + Color5 * 0.4 + ColorGray4 * 0.2
            ColorBg1 = New MyColor(190, Color7)

            ColorSemiTransparent = New MyColor(1, Color8)
            Application.Current.Resources("ColorBrush1") = New SolidColorBrush(Color1)
            Application.Current.Resources("ColorBrush2") = New SolidColorBrush(Color2)
            Application.Current.Resources("ColorBrush3") = New SolidColorBrush(Color3)
            Application.Current.Resources("ColorBrush4") = New SolidColorBrush(Color4)
            Application.Current.Resources("ColorBrush5") = New SolidColorBrush(Color5)
            Application.Current.Resources("ColorBrush6") = New SolidColorBrush(Color6)
            Application.Current.Resources("ColorBrush7") = New SolidColorBrush(Color7)
            Application.Current.Resources("ColorBrush8") = New SolidColorBrush(Color8)
            Application.Current.Resources("ColorBrushBg0") = New SolidColorBrush(ColorBg0)
            Application.Current.Resources("ColorBrushBg1") = New SolidColorBrush(ColorBg1)
            Application.Current.Resources("ColorObject1") = CType(Color1, Color)
            Application.Current.Resources("ColorObject2") = CType(Color2, Color)
            Application.Current.Resources("ColorObject3") = CType(Color3, Color)
            Application.Current.Resources("ColorObject4") = CType(Color4, Color)
            Application.Current.Resources("ColorObject5") = CType(Color5, Color)
            Application.Current.Resources("ColorObject6") = CType(Color6, Color)
            Application.Current.Resources("ColorObject7") = CType(Color7, Color)
            Application.Current.Resources("ColorObject8") = CType(Color8, Color)
            Application.Current.Resources("ColorObjectBg0") = CType(ColorBg0, Color)
            Application.Current.Resources("ColorObjectBg1") = CType(ColorBg1, Color)
            ThemeRefreshMain()
        Catch ex As Exception
            Logger.Error(ex, "刷新主题颜色失败", LogBehavior.Toast)
        End Try
    End Sub
    Public Sub ThemeRefreshMain()
        RunInUi(
        Sub()
            If Not FrmMain.IsLoaded Then Return

            Dim Brush = New LinearGradientBrush With {.EndPoint = New Point(1, 0), .StartPoint = New Point(0, 0)}
            Dim Deltas = ColorHueTopbarDelta.Switch(Function(d) New Integer() {-d, 0, d}, Function(d) d)
            Brush.GradientStops.Add(New GradientStop With {.Offset = 0, .Color = New MyColor().FromHSL2(ColorHue + Deltas(0), ColorSat, 48 + ColorLightAdjust)})
            Brush.GradientStops.Add(New GradientStop With {.Offset = 0.5, .Color = New MyColor().FromHSL2(ColorHue + Deltas(1), ColorSat, 54 + ColorLightAdjust)})
            Brush.GradientStops.Add(New GradientStop With {.Offset = 1, .Color = New MyColor().FromHSL2(ColorHue + Deltas(2), ColorSat, 48 + ColorLightAdjust)})
            FrmMain.PanTitle.Background = Brush
            FrmMain.PanTitle.Background.Freeze()

            If Settings.Get(Of Boolean)("UiBackgroundColorful") Then
                Brush = New LinearGradientBrush With {.EndPoint = New Point(0.1, 1), .StartPoint = New Point(0.9, 0)}
                Brush.GradientStops.Add(New GradientStop With {.Offset = -0.1, .Color = New MyColor().FromHSL2(ColorHue - 15, ColorSat * 0.8, 91)})
                Brush.GradientStops.Add(New GradientStop With {.Offset = 0.4, .Color = New MyColor().FromHSL2(ColorHue, ColorSat * 0.8, 91)})
                Brush.GradientStops.Add(New GradientStop With {.Offset = 1.1, .Color = New MyColor().FromHSL2(ColorHue + 15, ColorSat * 0.8, 91)})
                FrmMain.PanForm.Background = Brush
            Else
                FrmMain.PanForm.Background = New MyColor(245, 245, 245)
            End If
            FrmMain.PanForm.Background.Freeze()
        End Sub)
    End Sub
    Friend Sub ThemeCheckAll(EffectSetup As Boolean)
    End Sub
    Friend Function ThemeCheckOne(Id As Integer) As Boolean
        Return True
    End Function
    Friend Function ThemeUnlock(Id As Integer, Optional ShowDoubleHint As Boolean = True, Optional UnlockHint As String = Nothing) As Boolean
        Return False
    End Function

#End Region

#Region "更新"

    Private Const UpdateJsonUrl As String = "https://raw.githubusercontent.com/BV1pCqVYrEMW/PCL-fork/main/update.json"
    Private Const UpdateJsonBackupUrl As String = "https://cdn.jsdelivr.net/gh/BV1pCqVYrEMW/PCL-fork@main/update.json"
    Private Const UpdateReleasePageUrl As String = "https://github.com/BV1pCqVYrEMW/PCL-fork/releases"

    Private IsUpdateChecking As Boolean = False

    Private Function UpdateTryParseVersion(Text As String) As Version
        If String.IsNullOrWhiteSpace(Text) Then Return Nothing
        Dim Match = System.Text.RegularExpressions.Regex.Match(Text, "\d+(?:\.\d+){1,3}")
        If Not Match.Success Then Return Nothing
        Try
            Dim Parsed = Version.Parse(Match.Value)
            Return New Version(Parsed.Major, Parsed.Minor, Math.Max(0, Parsed.Build), Math.Max(0, Parsed.Revision))
        Catch
            Return Nothing
        End Try
    End Function

    Private Function UpdateGetBackupUrl(Url As String) As String
        Const RawPrefix As String = "https://raw.githubusercontent.com/"
        If Not Url.StartsWithF(RawPrefix, True) Then Return Nothing
        Dim RelativePath = Url.Substring(RawPrefix.Length)
        Dim Parts = RelativePath.Split("/"c)
        If Parts.Length < 4 Then Return Nothing
        Return $"https://cdn.jsdelivr.net/gh/{Parts(0)}/{Parts(1)}@{Parts(2)}/{String.Join("/", Parts.Skip(3))}"
    End Function

    Private Function UpdateGetChangelog(ChangelogUrl As String) As String
        If String.IsNullOrWhiteSpace(ChangelogUrl) Then Return ""
        ChangelogUrl = ChangelogUrl.Trim()
        Return NetRequestByClientRetry(ChangelogUrl, Method:=HttpMethod.Get,
            BackupUrl:=UpdateGetBackupUrl(ChangelogUrl), Accept:="text/plain, text/markdown, */*",
            Encoding:=Encoding.UTF8, MaxBytes:=2 * 1024 * 1024)
    End Function

    Private Function UpdateExtractChangelog(ChangelogText As String, CurrentVersion As Version, LatestVersion As Version) As String
        If String.IsNullOrWhiteSpace(ChangelogText) Then Return ""
        Dim NormalizedText = ChangelogText.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
        Dim Sections As New List(Of String)
        Dim SectionBuilder As New StringBuilder()
        Dim InRange As Boolean = False
        For Each Line In NormalizedText.Split(ChrW(10))
            Dim Heading = System.Text.RegularExpressions.Regex.Match(Line,
                "^\s{0,3}#{1,3}\s+(?:v)?(\d+(?:\.\d+){1,3})(?:\s|$|[\(（])")
            If Heading.Success Then
                Dim SectionVersion = UpdateTryParseVersion(Heading.Groups(1).Value)
                If SectionVersion IsNot Nothing Then
                    If InRange AndAlso SectionBuilder.ToString().Trim().Length > 0 Then
                        Sections.Add(SectionBuilder.ToString().Trim())
                    End If
                    SectionBuilder.Clear()
                    InRange = SectionVersion.CompareTo(CurrentVersion) > 0 AndAlso SectionVersion.CompareTo(LatestVersion) <= 0
                End If
            End If
            If InRange Then SectionBuilder.Append(Line).Append(vbCrLf)
        Next
        If InRange AndAlso SectionBuilder.ToString().Trim().Length > 0 Then
            Sections.Add(SectionBuilder.ToString().Trim())
        End If
        Return String.Join(vbCrLf & vbCrLf, Sections)
    End Function

    Friend Sub UpdateCheckByButton()
        If IsUpdateChecking Then
            Hint("正在检查更新，请稍候……", Log:=False)
            Return
        End If
        IsUpdateChecking = True
        Hint("正在检查更新……", Log:=False)
        RunInThread(
        Sub()
            Try
                Dim CurrentVersion As Version = UpdateTryParseVersion(VersionBaseName)
                If CurrentVersion Is Nothing Then Throw New Exception("无法识别当前版本号：" & VersionBaseName)
                Dim RawJson = NetRequestByClientRetry(UpdateJsonUrl, Method:=HttpMethod.Get,
                    BackupUrl:=UpdateJsonBackupUrl, Accept:="application/json",
                    RequireJson:=True, Encoding:=Encoding.UTF8, MaxBytes:=512 * 1024)
                Dim UpdateJson = TryCast(RawJson.DeserializeJson(), JObject)
                If UpdateJson Is Nothing Then Throw New Exception("更新清单 update.json 不是有效的 JSON 对象")
                Dim LatestVersion As Version = UpdateTryParseVersion(If(UpdateJson("version")?.ToString, ""))
                If LatestVersion Is Nothing Then Throw New Exception("update.json 缺少有效的 version 字段")
                Dim RemoteVersionCode As Integer = 0
                Integer.TryParse(If(UpdateJson("versionCode")?.ToString, ""), RemoteVersionCode)

                Dim HasUpdate As Boolean = LatestVersion.CompareTo(CurrentVersion) > 0
                If Not HasUpdate AndAlso LatestVersion.CompareTo(CurrentVersion) = 0 AndAlso RemoteVersionCode > 0 Then
                    HasUpdate = RemoteVersionCode > VersionCode
                End If
                If Not HasUpdate Then
                    Logger.Info($"检查更新：当前已是最新版本（{VersionBaseName}，update.json 最新为 {LatestVersion}）")
                    RunInUi(Sub() Hint("当前已是最新版本：" & VersionBaseName, HintType.Green))
                    Return
                End If

                Dim ReleaseUrl As String = If(UpdateJson("zipUrl")?.ToString, "").Trim()
                Dim UpdateChannel As String = ForkUpdateChannelOrDefault(If(UpdateJson("channel")?.ToString, ""))
                Dim ShaNode = TryCast(UpdateJson("sha256"), JObject)
                Dim ReleaseSha256 As String = If(ShaNode?("release")?.ToString, "").Trim()
                Dim DebugSha256 As String = If(ShaNode?("debug")?.ToString, "").Trim()
                Dim ManifestChecks = ForkValidateUpdateManifest(VersionBaseName, If(UpdateJson("version")?.ToString, ""), RemoteVersionCode, ReleaseUrl, UpdateChannel, ReleaseSha256, DebugSha256)
                Dim ManifestErrors As New List(Of String)
                For Each CheckItem In ManifestChecks
                    If CheckItem.Level = "error" Then
                        ManifestErrors.Add(CheckItem.Message)
                        Logger.Warn("检查更新：更新清单校验失败：" & CheckItem.Message)
                    End If
                Next
                If ManifestErrors.Count > 0 Then
                    Dim FailureText = "更新清单校验失败，已停止提示更新：" & vbCrLf & String.Join(vbCrLf, ManifestErrors.Select(Function(M) "· " & M))
                    RunInUi(Sub() MyMsgBox(FailureText, "检查更新", "确定", IsWarn:=True))
                    Return
                End If
                Logger.Info($"检查更新：清单校验完成，通道 {UpdateChannel}，Release SHA256={ReleaseSha256}，Debug SHA256={DebugSha256}")
                Dim ChangelogUrl As String = If(UpdateJson("changelog")?.ToString, "").Trim()
                Dim ChangelogText As String = ""
                If Not String.IsNullOrWhiteSpace(ChangelogUrl) Then
                    Try
                        ChangelogText = UpdateGetChangelog(ChangelogUrl)
                    Catch ex As Exception
                        Logger.Warn("检查更新：获取更新日志失败：" & ex.Message)
                    End Try
                End If
                Dim FilteredChangelog = UpdateExtractChangelog(ChangelogText, CurrentVersion, LatestVersion)
                If String.IsNullOrWhiteSpace(FilteredChangelog) Then
                    FilteredChangelog = $"（未找到 {VersionBaseName} → {LatestVersion} 的更新日志，请前往 Release 页面查看）"
                End If

                Dim Builder As New StringBuilder()
                Builder.AppendLine($"发现新版本：{LatestVersion}")
                Builder.AppendLine($"当前版本：{VersionBaseName}")
                Builder.AppendLine($"更新通道：{UpdateChannel}")
                Dim NormalizedReleaseSha = ForkNormalizeSha256(ReleaseSha256)
                If NormalizedReleaseSha.Length = 64 Then Builder.AppendLine($"Release SHA256：{NormalizedReleaseSha.Substring(0, 16)}…")
                Builder.AppendLine()
                Builder.AppendLine("更新日志（当前版本 → 最新版）：")
                Builder.AppendLine(FilteredChangelog)
                Dim MessageText As String = Builder.ToString()
                Logger.Info($"检查更新：发现新版本 {LatestVersion}（当前 {VersionBaseName}）")
                RunInUi(
                Sub()
                    If MyMsgBox(MessageText, "发现新版本", "前往 Release 下载更新", "暂不更新") = 1 Then
                        Logger.Info($"检查更新：打开 Release 页面 {ReleaseUrl}")
                        OpenWebsite(ReleaseUrl)
                    Else
                        Logger.Info("检查更新：用户选择暂不更新")
                    End If
                End Sub)
            Catch ex As Exception
                Logger.Warn(ex, "检查更新失败")
                Dim ErrorMessage As String = $"检查更新失败：{vbCrLf}{ex.Message}{vbCrLf}{vbCrLf}是否打开 Release 页面查看最新版本？"
                RunInUi(
                Sub()
                    If MyMsgBox(ErrorMessage, "检查更新失败", "打开 Release 页面", "取消", IsWarn:=True) = 1 Then
                        OpenWebsite(UpdateReleasePageUrl)
                    End If
                End Sub)
            Finally
                IsUpdateChecking = False
            End Try
        End Sub)
    End Sub

    Friend IsUpdateWaitingRestart As Boolean = False
    Public Sub UpdateRestart(TriggerRestartAndByEnd As Boolean)
    End Sub
    Public Sub UpdateReplace(ProcessId As Integer, OldFileName As String, NewFileName As String, TriggerRestart As Boolean)
    End Sub

    Friend Function DownloadLatestPCL(TargetBuildType As BuildTypes, LoaderToSyncProgress As LoaderBase) As String

        Return $"{Paths.AppDataThenName}UpdateBase.{TargetBuildType}.exe"
    End Function

#End Region

#Region "联网配置"

    Public ServerConfig As JObject

    Public ServerLoader As New LoaderTask(Of Integer, Integer)("PCL 配置更新", Sub() Logger.Info("该版本中不包含更新通知功能……"), Priority:=ThreadPriority.BelowNormal) With
        {.ReloadTimeout = 1000 * 60 * 60}

#End Region

#Region "赞助等级"

    Public ReadOnly Property CurrentRank As DonationRank
        Get
            Return DonationRank.None
        End Get
    End Property

    Friend Function GetIdentify() As String
        Return "0000-0000-0000-0000"
    End Function

#End Region

End Module
