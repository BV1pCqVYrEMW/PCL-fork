Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Text.RegularExpressions
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>Fork 实验室：主题包。</summary>
Public Class ForkThemePack
    Public Property Name As String = ""
    Public Property Description As String = ""
    Public Property Author As String = ""
    Public Property Version As String = "1.0.0"
    Public Property Hue As Integer = 210
    Public Property Sat As Integer = 85
    Public Property LightAdjust As Integer = 0
    Public Property TopbarDelta As Integer = 0
    Public Property FilePath As String = ""
    Public Property Valid As Boolean = True
    Public Property Errors As New List(Of String)
End Class

''' <summary>Fork 实验室：本地扩展（声明式插件）。</summary>
Public Class ForkExtensionInfo
    Public Property Id As String = ""
    Public Property Name As String = ""
    Public Property Version As String = "1.0.0"
    Public Property ApiVersion As Integer = 1
    Public Property Description As String = ""
    Public Property Enabled As Boolean = True
    Public Property Hooks As New List(Of String)
    Public Property WorkflowNames As New List(Of String)
    Public Property Directory As String = ""
    Public Property ManifestPath As String = ""
    Public Property Valid As Boolean = True
    Public Property Errors As New List(Of String)
End Class

''' <summary>
''' Fork 实验室：主题 / 插件 / 工作流扩展。
''' 主题包与扩展均为声明式 JSON，不执行任意代码；工作流复用无头 CLI 命令并支持变量与条件步骤。
''' </summary>
Public Module ForkExtensibility

    Public Const ForkExtApiVersion As Integer = 1
    Private ReadOnly ForkExtIdRegex As New Regex("^[a-z0-9][a-z0-9._-]{1,40}$", RegexOptions.Compiled)
    Private ReadOnly ForkExtHookRegex As New Regex("^[a-z0-9][a-z0-9._-]{0,40}$", RegexOptions.Compiled)
    Private ReadOnly ForkExtVarRegex As New Regex("\{\{\s*([A-Za-z0-9_.\-]+)\s*\}\}", RegexOptions.Compiled)
    Private ReadOnly ForkExtCondRegex As New Regex("^\s*([A-Za-z0-9_.\-]+)\s*(==|!=|>=|<=|>|<)\s*(.+?)\s*$", RegexOptions.Compiled)
    Private ReadOnly ForkExtReservedNames As String() = {"CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"}

    <ThreadStatic>
    Private _ForkExtActiveHooks As HashSet(Of String)

    Private Function ForkExtValidateThemeName(Name As String) As String
        Dim CleanName = If(Name, "").Trim()
        If CleanName.Length = 0 OrElse CleanName.Length > 40 Then Return "主题包名称长度必须为 1~40"
        If CleanName = "." OrElse CleanName = ".." Then Return "主题包名称非法"
        If CleanName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 Then Return "主题包名称包含非法字符"
        If CleanName.EndsWith(".", StringComparison.Ordinal) OrElse CleanName.EndsWith(" ", StringComparison.Ordinal) Then Return "主题包名称不能以点或空格结尾"
        Dim BaseName = CleanName.Split("."c)(0).Trim().ToUpperInvariant()
        If ForkExtReservedNames.Contains(BaseName) Then Return "主题包名称不能使用系统保留设备名：" & BaseName
        Return ""
    End Function

    ''' <summary>扩展根目录：默认本地应用数据下的 PCL\Fork。</summary>
    Public Function ForkExtRoot(Optional Root As String = Nothing) As String
        If Not String.IsNullOrWhiteSpace(Root) Then
            Return Root.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
        End If
        Dim Base = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        If String.IsNullOrWhiteSpace(Base) Then Base = Path.GetTempPath()
        Return Path.Combine(Base, "PCL", "Fork")
    End Function

    Public Function ForkExtThemesDir(Optional Root As String = Nothing) As String
        Return Path.Combine(ForkExtRoot(Root), "Themes")
    End Function

    Public Function ForkExtExtensionsDir(Optional Root As String = Nothing) As String
        Return Path.Combine(ForkExtRoot(Root), "Extensions")
    End Function

    Public Function ForkExtWorkflowsDir(Optional Root As String = Nothing) As String
        Return Path.Combine(ForkExtRoot(Root), "Workflows")
    End Function

#Region "主题包"

    Private Function ForkExtParseInt(Token As JToken, DefaultValue As Integer, ByRef Ok As Boolean) As Integer
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return DefaultValue
        Dim Parsed As Integer
        If Integer.TryParse(Token.ToString().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, Parsed) Then Return Parsed
        Ok = False
        Return DefaultValue
    End Function

    Private Function ForkExtParseThemePack(FilePath As String) As ForkThemePack
        Dim Pack As New ForkThemePack With {.FilePath = FilePath, .Name = Path.GetFileNameWithoutExtension(FilePath)}
        Try
            Dim ReadError As String = ""
            Dim Text = ForkReadTextFileBounded(FilePath, 1L * 1024 * 1024, ReadError)
            If Text Is Nothing Then
                Pack.Errors.Add(ReadError)
                Pack.Valid = False
                Return Pack
            End If
            Dim Obj = TryCast(JToken.Parse(Text), JObject)
            If Obj Is Nothing Then
                Pack.Errors.Add("主题包不是 JSON 对象")
                Pack.Valid = False
                Return Pack
            End If
            If Obj("name") IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Obj("name").ToString()) Then Pack.Name = Obj("name").ToString().Trim()
            If Obj("description") IsNot Nothing Then Pack.Description = Obj("description").ToString()
            If Obj("author") IsNot Nothing Then Pack.Author = Obj("author").ToString()
            If Obj("version") IsNot Nothing Then Pack.Version = Obj("version").ToString()
            Dim Ok As Boolean = True
            Pack.Hue = ForkExtParseInt(Obj("hue"), Pack.Hue, Ok)
            Pack.Sat = ForkExtParseInt(Obj("sat"), Pack.Sat, Ok)
            Pack.LightAdjust = ForkExtParseInt(Obj("lightAdjust"), Pack.LightAdjust, Ok)
            Pack.TopbarDelta = ForkExtParseInt(Obj("topbarDelta"), Pack.TopbarDelta, Ok)
            If Not Ok Then Pack.Errors.Add("hue/sat/lightAdjust/topbarDelta 必须为整数")
            If Pack.Hue < 0 OrElse Pack.Hue > 360 Then Pack.Errors.Add("hue 必须在 0~360 之间")
            If Pack.Sat < 0 OrElse Pack.Sat > 100 Then Pack.Errors.Add("sat 必须在 0~100 之间")
            If Pack.LightAdjust < -30 OrElse Pack.LightAdjust > 30 Then Pack.Errors.Add("lightAdjust 必须在 -30~30 之间")
            If Pack.TopbarDelta < -60 OrElse Pack.TopbarDelta > 60 Then Pack.Errors.Add("topbarDelta 必须在 -60~60 之间")
            If String.IsNullOrWhiteSpace(Pack.Name) Then Pack.Errors.Add("缺少主题包名称")
            Dim NameError = ForkExtValidateThemeName(Pack.Name)
            If NameError.Length > 0 Then Pack.Errors.Add(NameError)
        Catch ex As Exception
            Pack.Errors.Add("解析主题包失败：" & ex.Message)
        End Try
        Pack.Valid = Pack.Errors.Count = 0
        Return Pack
    End Function

    ''' <summary>列出主题包及其校验结果。</summary>
    Public Function ForkThemePackList(Optional Root As String = Nothing) As List(Of ForkThemePack)
        Dim Result As New List(Of ForkThemePack)
        Dim Dir = ForkExtThemesDir(Root)
        If Not Directory.Exists(Dir) Then Return Result
        Try
            For Each FilePath In Directory.GetFiles(Dir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(Function(P) P, StringComparer.OrdinalIgnoreCase)
                Result.Add(ForkExtParseThemePack(FilePath))
            Next
        Catch
        End Try
        Return Result
    End Function

    ''' <summary>创建或覆盖主题包（声明式配色参数）。</summary>
    Public Function ForkThemePackCreate(Root As String, Name As String, Hue As Integer, Sat As Integer,
                                        Optional LightAdjust As Integer = 0, Optional TopbarDelta As Integer = 0,
                                        Optional Description As String = "", Optional Author As String = "") As String
        Dim CleanName = If(Name, "").Trim()
        Dim NameError = ForkExtValidateThemeName(CleanName)
        If NameError.Length > 0 Then Throw New ArgumentException(NameError)
        If Hue < 0 OrElse Hue > 360 Then Throw New ArgumentException("hue 必须在 0~360 之间")
        If Sat < 0 OrElse Sat > 100 Then Throw New ArgumentException("sat 必须在 0~100 之间")
        If LightAdjust < -30 OrElse LightAdjust > 30 Then Throw New ArgumentException("lightAdjust 必须在 -30~30 之间")
        If TopbarDelta < -60 OrElse TopbarDelta > 60 Then Throw New ArgumentException("topbarDelta 必须在 -60~60 之间")
        Dim Dir = ForkExtThemesDir(Root)
        Directory.CreateDirectory(Dir)
        Dim FilePath = Path.Combine(Dir, CleanName & ".json")
        Dim Obj As New JObject()
        Obj("name") = CleanName
        Obj("description") = If(Description, "")
        Obj("author") = If(Author, "")
        Obj("version") = "1.0.0"
        Obj("hue") = Hue
        Obj("sat") = Sat
        Obj("lightAdjust") = LightAdjust
        Obj("topbarDelta") = TopbarDelta
        File.WriteAllText(FilePath, Obj.ToString(Formatting.Indented), New UTF8Encoding(False))
        Return FilePath
    End Function

    Public Function ForkThemeGetActiveName(Optional Root As String = Nothing) As String
        Try
            Dim ActivePath = Path.Combine(ForkExtThemesDir(Root), "active.txt")
            If Not File.Exists(ActivePath) Then Return ""
            Dim ReadError As String = ""
            Dim ActiveText = ForkReadTextFileBounded(ActivePath, 64L * 1024, ReadError)
            If ActiveText Is Nothing Then Return ""
            Return ActiveText.Trim()
        Catch
            Return ""
        End Try
    End Function

    ''' <summary>激活主题包；空名称表示取消激活。</summary>
    Public Function ForkThemeSetActive(Root As String, Name As String) As Boolean
        Dim CleanName = If(Name, "").Trim()
        Dim Dir = ForkExtThemesDir(Root)
        Dim ActivePath = Path.Combine(Dir, "active.txt")
        If CleanName.Length = 0 Then
            Try
                If File.Exists(ActivePath) Then File.Delete(ActivePath)
                Return True
            Catch
                Return False
            End Try
        End If
        Dim Pack = ForkThemePackList(Root).FirstOrDefault(Function(P) P.Valid AndAlso String.Equals(P.Name, CleanName, StringComparison.OrdinalIgnoreCase))
        If Pack Is Nothing Then Return False
        Try
            Directory.CreateDirectory(Dir)
            File.WriteAllText(ActivePath, Pack.Name, New UTF8Encoding(False))
            Return True
        Catch
            Return False
        End Try
    End Function

    Public Function ForkThemeGetActivePack(Optional Root As String = Nothing) As ForkThemePack
        Dim ActiveName = ForkThemeGetActiveName(Root)
        If ActiveName.Length = 0 Then Return Nothing
        Return ForkThemePackList(Root).FirstOrDefault(Function(P) P.Valid AndAlso String.Equals(P.Name, ActiveName, StringComparison.OrdinalIgnoreCase))
    End Function

#End Region

#Region "声明式扩展 / 插件"

    ''' <summary>扫描并校验本地扩展目录。</summary>
    Public Function ForkExtensionsList(Optional Root As String = Nothing) As List(Of ForkExtensionInfo)
        Dim Result As New List(Of ForkExtensionInfo)
        Dim Dir = ForkExtExtensionsDir(Root)
        If Not Directory.Exists(Dir) Then Return Result
        Try
            For Each SubDir In Directory.GetDirectories(Dir).OrderBy(Function(P) P, StringComparer.OrdinalIgnoreCase)
                Dim Info As New ForkExtensionInfo With {.Directory = SubDir, .ManifestPath = Path.Combine(SubDir, "extension.json")}
                If Not File.Exists(Info.ManifestPath) Then
                    Info.Id = Path.GetFileName(SubDir)
                    Info.Name = Info.Id
                    Info.Errors.Add("缺少 extension.json")
                    Info.Valid = False
                    Result.Add(Info)
                    Continue For
                End If
                Try
                    Dim ReadError As String = ""
                    Dim ManifestText = ForkReadTextFileBounded(Info.ManifestPath, 1L * 1024 * 1024, ReadError)
                    If ManifestText Is Nothing Then Throw New Exception(ReadError)
                    Dim Obj = TryCast(JToken.Parse(ManifestText), JObject)
                    If Obj Is Nothing Then
                        Info.Id = Path.GetFileName(SubDir)
                        Info.Name = Info.Id
                        Info.Errors.Add("extension.json 不是 JSON 对象")
                        Info.Valid = False
                        Result.Add(Info)
                        Continue For
                    End If
                    Info.Id = If(Obj("id") IsNot Nothing, Obj("id").ToString().Trim(), Path.GetFileName(SubDir))
                    Info.Name = If(Obj("name") IsNot Nothing AndAlso Obj("name").ToString().Trim().Length > 0, Obj("name").ToString().Trim(), Info.Id)
                    Info.Version = If(Obj("version") IsNot Nothing, Obj("version").ToString().Trim(), "1.0.0")
                    Info.Description = If(Obj("description") IsNot Nothing, Obj("description").ToString(), "")
                    Dim EnabledToken = Obj("enabled")
                    If EnabledToken IsNot Nothing AndAlso EnabledToken.Type = JTokenType.Boolean Then Info.Enabled = EnabledToken.Value(Of Boolean)()
                    Dim ApiOk As Boolean = True
                    Info.ApiVersion = ForkExtParseInt(Obj("apiVersion"), ForkExtApiVersion, ApiOk)
                    If Not ApiOk Then Info.Errors.Add("apiVersion 必须为整数")
                    If Info.ApiVersion <> ForkExtApiVersion Then Info.Errors.Add($"不支持的扩展 API 版本：{Info.ApiVersion}（当前仅支持 {ForkExtApiVersion}）")
                    If Not ForkExtIdRegex.IsMatch(Info.Id) Then Info.Errors.Add("扩展 id 必须为 2~41 位小写字母/数字/点/下划线/连字符")
                    Dim HooksArray = TryCast(Obj("hooks"), JArray)
                    If HooksArray IsNot Nothing Then
                        For Each HookToken In HooksArray
                            Dim HookName = If(HookToken, "").ToString().Trim().ToLowerInvariant()
                            If HookName.Length = 0 OrElse Not ForkExtHookRegex.IsMatch(HookName) Then
                                Info.Errors.Add("钩子名称非法：" & HookName)
                            ElseIf Not Info.Hooks.Contains(HookName) Then
                                Info.Hooks.Add(HookName)
                            End If
                        Next
                    End If
                    Dim WorkflowsArray = TryCast(Obj("workflows"), JArray)
                    If WorkflowsArray IsNot Nothing Then
                        Dim Wi = 0
                        For Each WfToken In WorkflowsArray
                            Wi += 1
                            Dim WfObj = TryCast(WfToken, JObject)
                            If WfObj Is Nothing OrElse WfObj("steps") IsNot Nothing AndAlso WfObj("steps").Type <> JTokenType.Array Then
                                Info.Errors.Add($"第 {Wi} 个工作流格式无效")
                                Continue For
                            End If
                            Dim WfName = If(WfObj("name") IsNot Nothing, WfObj("name").ToString().Trim(), "workflow-" & Wi)
                            If WfName.Length = 0 Then WfName = "workflow-" & Wi
                            Info.WorkflowNames.Add(WfName)
                        Next
                    End If
                Catch ex As Exception
                    Info.Errors.Add("解析 extension.json 失败：" & ex.Message)
                End Try
                Info.Valid = Info.Errors.Count = 0
                Result.Add(Info)
            Next
            For Each Duplicate In Result.Where(Function(E) E.Id.Length > 0).GroupBy(Function(E) E.Id, StringComparer.OrdinalIgnoreCase).Where(Function(G) G.Count() > 1)
                For Each Item In Duplicate
                    Item.Errors.Add("存在重复的扩展 ID：" & Item.Id)
                    Item.Valid = False
                Next
            Next
        Catch
        End Try
        Return Result
    End Function

    ''' <summary>启用或禁用扩展（原地修改 extension.json 的 enabled 字段）。</summary>
    Public Function ForkExtensionSetEnabled(Root As String, Id As String, Enabled As Boolean) As Boolean
        Dim Item = ForkExtensionsList(Root).FirstOrDefault(Function(E) String.Equals(E.Id, Id, StringComparison.OrdinalIgnoreCase))
        If Item Is Nothing OrElse Not File.Exists(Item.ManifestPath) Then Return False
        Try
            Dim ReadError As String = ""
            Dim ManifestText = ForkReadTextFileBounded(Item.ManifestPath, 1L * 1024 * 1024, ReadError)
            If ManifestText Is Nothing Then Return False
            Dim Obj = TryCast(JToken.Parse(ManifestText), JObject)
            If Obj Is Nothing Then Return False
            Obj("enabled") = Enabled
            File.WriteAllText(Item.ManifestPath, Obj.ToString(Formatting.Indented), New UTF8Encoding(False))
            Return True
        Catch
            Return False
        End Try
    End Function

    ''' <summary>运行匹配某钩子的全部启用扩展工作流。</summary>
    Public Function ForkExtensionRunHook(Root As String, HookName As String, Context As JObject, AppVersion As String, AppVersionCode As Integer) As JObject
        ' 同一线程调用链中禁止同一钩子重入，避免扩展工作流通过 extensions run-hook 循环/分支自引用导致结果指数放大
        Dim CleanHook = If(HookName, "").Trim().ToLowerInvariant()
        Dim HookKey = ForkExtRoot(Root).ToLowerInvariant() & "|" & CleanHook
        If _ForkExtActiveHooks Is Nothing Then _ForkExtActiveHooks = New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        If Not _ForkExtActiveHooks.Add(HookKey) Then
            Dim Looping As New JObject()
            Looping("hook") = CleanHook
            Looping("matchedExtensions") = 0
            Looping("succeeded") = 0
            Looping("failed") = 1
            Looping("results") = New JArray()
            Looping("error") = "扩展钩子循环调用：" & CleanHook
            Looping("summary") = $"检测到扩展钩子循环调用（同一钩子已在当前调用链中执行）：{CleanHook}"
            Return Looping
        End If
        Try
            Return ForkExtensionRunHookCore(Root, HookName, Context, AppVersion, AppVersionCode)
        Finally
            _ForkExtActiveHooks.Remove(HookKey)
        End Try
    End Function

    Private Function ForkExtensionRunHookCore(Root As String, HookName As String, Context As JObject, AppVersion As String, AppVersionCode As Integer) As JObject
        Dim CleanHook = If(HookName, "").Trim().ToLowerInvariant()
        Dim Results As New JArray()
        Dim Matched As Integer = 0
        Dim Succeeded As Integer = 0
        Dim Failed As Integer = 0
        For Each Ext In ForkExtensionsList(Root).Where(Function(E) E.Valid AndAlso E.Enabled AndAlso E.Hooks.Contains(CleanHook))
            Matched += 1
            Try
                Dim ReadError As String = ""
                Dim ManifestText = ForkReadTextFileBounded(Ext.ManifestPath, 1L * 1024 * 1024, ReadError)
                If ManifestText Is Nothing Then Throw New Exception(ReadError)
                Dim Obj = TryCast(JToken.Parse(ManifestText), JObject)
                Dim WorkflowsArray = TryCast(Obj?("workflows"), JArray)
                If WorkflowsArray Is Nothing Then Continue For
                For Each WfToken In WorkflowsArray
                    Dim WfObj = TryCast(WfToken, JObject)
                    If WfObj Is Nothing Then Continue For
                    Dim WfResult = ForkWorkflowRun(WfObj, Context, AppVersion, AppVersionCode)
                    Dim Entry As New JObject()
                    Entry("extension") = Ext.Id
                    Entry("workflow") = If(WfResult("name")?.ToString, "")
                    Entry("success") = WfResult("success")
                    Entry("result") = WfResult
                    Results.Add(Entry)
                    If WfResult("success") IsNot Nothing AndAlso WfResult("success").Value(Of Boolean)() Then
                        Succeeded += 1
                    Else
                        Failed += 1
                    End If
                Next
            Catch ex As Exception
                Failed += 1
                Dim Entry As New JObject()
                Entry("extension") = Ext.Id
                Entry("workflow") = ""
                Entry("success") = False
                Entry("result") = New JObject() From {{"error", ex.Message}}
                Results.Add(Entry)
            End Try
        Next
        Dim RootObj As New JObject()
        RootObj("hook") = CleanHook
        RootObj("matchedExtensions") = Matched
        RootObj("succeeded") = Succeeded
        RootObj("failed") = Failed
        RootObj("results") = Results
        RootObj("summary") = $"钩子 {CleanHook}：匹配 {Matched} 个扩展，成功 {Succeeded}，失败 {Failed}"
        Return RootObj
    End Function

#End Region

#Region "工作流扩展"

    Private Function ForkExtResolveVariable(Vars As JObject, Token As String) As JToken
        If Vars Is Nothing OrElse String.IsNullOrWhiteSpace(Token) Then Return Nothing
        Dim Parts = Token.Split("."c)
        Dim Current As JToken = Vars
        For Each Part In Parts
            Dim Obj = TryCast(Current, JObject)
            If Obj Is Nothing Then Return Nothing
            Current = Obj(Part)
            If Current Is Nothing Then Return Nothing
        Next
        Return Current
    End Function

    Private Function ForkExtTokenScalar(Token As JToken) As String
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return ""
        If Token.Type = JTokenType.Boolean Then Return If(Token.Value(Of Boolean)(), "true", "false")
        If Token.Type = JTokenType.String Then Return Token.Value(Of String)()
        Return Token.ToString()
    End Function

    Private Function ForkExtResolvePath(Vars As JObject, Steps As JObject, PathText As String) As JToken
        Dim Clean = If(PathText, "").Trim()
        If Clean.StartsWith("steps.", StringComparison.OrdinalIgnoreCase) Then
            Return ForkExtResolveVariable(Steps, Clean.Substring(6))
        End If
        Return ForkExtResolveVariable(Vars, Clean)
    End Function

    Private Function ForkExtSubstitute(Text As String, Vars As JObject) As String
        If String.IsNullOrEmpty(Text) Then Return Text
        Return ForkExtVarRegex.Replace(Text, Function(M)
            Dim Key = M.Groups(1).Value
            Dim Token = ForkExtResolveVariable(Vars, Key)
            Return ForkExtTokenScalar(Token)
        End Function)
    End Function

    Private Function ForkExtSubstituteToken(Token As JToken, Vars As JObject) As JToken
        If Token Is Nothing Then Return JValue.CreateNull()
        Select Case Token.Type
            Case JTokenType.String
                Return New JValue(ForkExtSubstitute(Token.Value(Of String)(), Vars))
            Case JTokenType.Object
                Dim Obj As New JObject()
                For Each Prop In DirectCast(Token, JObject).Properties()
                    Obj(Prop.Name) = ForkExtSubstituteToken(Prop.Value, Vars)
                Next
                Return Obj
            Case JTokenType.Array
                Dim Arr As New JArray()
                For Each Item In DirectCast(Token, JArray)
                    Arr.Add(ForkExtSubstituteToken(Item, Vars))
                Next
                Return Arr
            Case Else
                Return Token.DeepClone()
        End Select
    End Function

    Private Function ForkExtEvalCondition(ConditionText As String, Vars As JObject, Steps As JObject, ByRef ErrorText As String) As Boolean
        ErrorText = ""
        Dim TextExpr = If(ConditionText, "").Trim()
        If TextExpr.Length = 0 Then Return True
        If String.Equals(TextExpr, "true", StringComparison.OrdinalIgnoreCase) Then Return True
        If String.Equals(TextExpr, "false", StringComparison.OrdinalIgnoreCase) Then Return False
        Dim Match = ForkExtCondRegex.Match(TextExpr)
        If Not Match.Success Then
            ErrorText = "无法解析条件表达式：" & TextExpr
            Return False
        End If
        Dim LeftToken = ForkExtResolvePath(Vars, Steps, Match.Groups(1).Value)
        If LeftToken Is Nothing Then
            ErrorText = "条件左侧变量不存在：" & Match.Groups(1).Value
            Return False
        End If
        Dim LeftText = ForkExtTokenScalar(LeftToken)
        Dim Op = Match.Groups(2).Value
        Dim RightText = Match.Groups(3).Value.Trim()
        If RightText.Length >= 2 AndAlso ((RightText.StartsWith("""") AndAlso RightText.EndsWith("""")) OrElse (RightText.StartsWith("'") AndAlso RightText.EndsWith("'"))) Then
            RightText = RightText.Substring(1, RightText.Length - 2)
        End If
        Dim LeftNumber As Double
        Dim RightNumber As Double
        Dim LeftIsNumber = Double.TryParse(LeftText, NumberStyles.Float, CultureInfo.InvariantCulture, LeftNumber)
        Dim RightIsNumber = Double.TryParse(RightText, NumberStyles.Float, CultureInfo.InvariantCulture, RightNumber)
        If LeftIsNumber AndAlso RightIsNumber Then
            Select Case Op
                Case "==" : Return LeftNumber = RightNumber
                Case "!=" : Return LeftNumber <> RightNumber
                Case ">" : Return LeftNumber > RightNumber
                Case "<" : Return LeftNumber < RightNumber
                Case ">=" : Return LeftNumber >= RightNumber
                Case "<=" : Return LeftNumber <= RightNumber
            End Select
        End If
        Dim LeftBool As Boolean
        Dim RightBool As Boolean
        If Boolean.TryParse(LeftText, LeftBool) AndAlso Boolean.TryParse(RightText, RightBool) Then
            If Op = "==" Then Return LeftBool = RightBool
            If Op = "!=" Then Return LeftBool <> RightBool
        End If
        Dim Compare = String.Compare(LeftText, RightText, StringComparison.OrdinalIgnoreCase)
        Select Case Op
            Case "==" : Return Compare = 0
            Case "!=" : Return Compare <> 0
            Case ">" : Return Compare > 0
            Case "<" : Return Compare < 0
            Case ">=" : Return Compare >= 0
            Case "<=" : Return Compare <= 0
        End Select
        Return False
    End Function

    ''' <summary>执行工作流（声明式 CLI 步骤编排，支持变量替换、条件、步骤结果引用）。</summary>
    Public Function ForkWorkflowRun(Workflow As JObject, Context As JObject, AppVersion As String, AppVersionCode As Integer) As JObject
        Dim Name = If(Workflow?("name")?.ToString, "未命名工作流")
        Dim ResultObj As New JObject()
        ResultObj("name") = Name
        ResultObj("success") = True
        Dim StepsNode As New JObject()
        Dim Vars As JObject = If(Context IsNot Nothing, DirectCast(Context.DeepClone(), JObject), New JObject())
        Dim StepsArray = TryCast(Workflow?("steps"), JArray)
        If StepsArray Is Nothing Then
            ResultObj("success") = False
            ResultObj("error") = "工作流缺少 steps 数组"
            ResultObj("steps") = StepsNode
            ResultObj("variables") = Vars
            ResultObj("summary") = $"工作流 {Name} 无效：缺少 steps 数组"
            Return ResultObj
        End If
        Dim Executed As Integer = 0
        Dim Skipped As Integer = 0
        Dim FailedStep As String = ""
        Dim ErrorText As String = ""
        For Index = 0 To StepsArray.Count - 1
            Dim StepObj = TryCast(StepsArray(Index), JObject)
            Dim StepId As String = "step" & Index
            Dim ContinueOnError As Boolean = False
            Try
                If StepObj Is Nothing Then
                    ResultObj("success") = False
                    FailedStep = StepId
                    ErrorText = $"步骤 #{Index} 不是 JSON 对象"
                    Exit For
                End If
                If StepObj("id") IsNot Nothing Then
                    Dim RawId = StepObj("id").ToString().Trim()
                    If RawId.Length > 0 Then StepId = RawId
                End If
                If StepObj("continueOnError") IsNot Nothing AndAlso StepObj("continueOnError").Type = JTokenType.Boolean Then
                    ContinueOnError = StepObj("continueOnError").Value(Of Boolean)()
                End If
                Dim ConditionText = If(StepObj("when") IsNot Nothing, ForkExtSubstitute(StepObj("when").ToString(), Vars), "")
                Dim CondError As String = ""
                Dim ShouldRun = ForkExtEvalCondition(ConditionText, Vars, StepsNode, CondError)
                If CondError.Length > 0 Then
                    ResultObj("success") = False
                    FailedStep = StepId
                    ErrorText = CondError
                    Exit For
                End If
                If Not ShouldRun Then
                    Skipped += 1
                    Dim SkipNode As New JObject()
                    SkipNode("ok") = True
                    SkipNode("skipped") = True
                    SkipNode("exitCode") = 0
                    SkipNode("result") = New JObject() From {{"summary", "条件不满足，已跳过"}}
                    StepsNode(StepId) = SkipNode
                    Continue For
                End If
                Dim Command = If(StepObj("command")?.ToString, "").Trim().ToLowerInvariant()
                If Command.Length = 0 Then
                    ResultObj("success") = False
                    FailedStep = StepId
                    ErrorText = "步骤缺少 command 字段"
                    Exit For
                End If
                Dim SubstitutedStep = DirectCast(ForkExtSubstituteToken(StepObj, Vars), JObject)
                Dim StepArgs = ForkCliBuildStepArgs(SubstitutedStep)
                Dim Outcome As ForkCliOutcome
                Try
                    Outcome = ForkCliExecute(Command, StepArgs.ToArray(), AppVersion, AppVersionCode)
                Catch ex As Exception
                    Outcome = New ForkCliOutcome With {.Command = Command, .Ok = False, .ExitCode = 3,
                        .Result = New JObject() From {{"error", "步骤执行异常：" & ex.Message}, {"errorType", ex.GetType().Name}, {"summary", "步骤执行异常：" & ex.Message}}}
                End Try
                Dim StepNode As New JObject()
                StepNode("ok") = Outcome.Ok
                StepNode("exitCode") = Outcome.ExitCode
                StepNode("command") = Outcome.Command
                StepNode("result") = Outcome.Result
                StepsNode(StepId) = StepNode
                Vars(StepId) = Outcome.Result
                Executed += 1
                If Not Outcome.Ok AndAlso Not ContinueOnError Then
                    ResultObj("success") = False
                    FailedStep = StepId
                    Dim Summary = TryCast(Outcome.Result, JObject)?("summary")?.ToString()
                    ErrorText = $"步骤 {StepId}（{Outcome.Command}）失败：{If(String.IsNullOrWhiteSpace(Summary), "退出码 " & Outcome.ExitCode, Summary)}"
                    Exit For
                End If
            Catch ex As Exception
                Dim ErrorNode As New JObject()
                ErrorNode("ok") = False
                ErrorNode("exitCode") = 3
                ErrorNode("command") = StepId
                ErrorNode("error") = ex.Message
                ErrorNode("result") = New JObject() From {{"error", ex.Message}, {"errorType", ex.GetType().Name}, {"summary", "步骤执行异常：" & ex.Message}}
                StepsNode(StepId) = ErrorNode
                Executed += 1
                If ContinueOnError Then
                    Vars(StepId) = ErrorNode("result")
                    Continue For
                End If
                ResultObj("success") = False
                FailedStep = StepId
                ErrorText = $"步骤 {StepId} 执行异常：{ex.Message}"
                Exit For
            End Try
        Next
        ResultObj("success") = ResultObj("success").Value(Of Boolean)() AndAlso ErrorText.Length = 0
        ResultObj("executed") = Executed
        ResultObj("skipped") = Skipped
        ResultObj("failedStep") = FailedStep
        If ErrorText.Length > 0 Then ResultObj("error") = ErrorText
        ResultObj("steps") = StepsNode
        ResultObj("variables") = Vars
        ResultObj("summary") = $"工作流 {Name}：执行 {Executed} 步，跳过 {Skipped} 步，{(If(ResultObj("success").Value(Of Boolean)(), "成功", "失败"))}" & If(ErrorText.Length > 0, vbCrLf & ErrorText, "")
        Return ResultObj
    End Function

    ''' <summary>扫描本地工作流目录。</summary>
    Public Function ForkWorkflowScanFiles(Optional Root As String = Nothing) As JArray
        Dim Arr As New JArray()
        Dim Dir = ForkExtWorkflowsDir(Root)
        If Not Directory.Exists(Dir) Then Return Arr
        Try
            For Each FilePath In Directory.GetFiles(Dir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(Function(P) P, StringComparer.OrdinalIgnoreCase)
                Dim Entry As New JObject()
                Entry("file") = FilePath
                Try
                    Dim ReadError As String = ""
                    Dim WorkflowText = ForkReadTextFileBounded(FilePath, 4L * 1024 * 1024, ReadError)
                    If WorkflowText Is Nothing Then Throw New Exception(ReadError)
                    Dim Obj = TryCast(JToken.Parse(WorkflowText), JObject)
                    If Obj Is Nothing Then Throw New Exception("不是 JSON 对象")
                    Entry("name") = If(Obj("name")?.ToString, Path.GetFileNameWithoutExtension(FilePath))
                    Dim Steps = TryCast(Obj("steps"), JArray)
                    Entry("stepCount") = If(Steps Is Nothing, 0, Steps.Count)
                    Entry("valid") = Steps IsNot Nothing
                    If Steps Is Nothing Then Entry("error") = "缺少 steps 数组"
                Catch ex As Exception
                    Entry("name") = Path.GetFileNameWithoutExtension(FilePath)
                    Entry("stepCount") = 0
                    Entry("valid") = False
                    Entry("error") = ex.Message
                End Try
                Arr.Add(Entry)
            Next
        Catch
        End Try
        Return Arr
    End Function

#End Region

End Module