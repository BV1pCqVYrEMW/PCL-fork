Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports Newtonsoft.Json.Linq

Module Program
    Private Failures As Integer

    Private Sub Check(Condition As Boolean, Name As String)
        If Condition Then
            Console.WriteLine("PASS " & Name)
        Else
            Console.WriteLine("FAIL " & Name)
            Failures += 1
        End If
    End Sub

    Private Function NewTempDir() As String
        Dim Dir = Path.Combine(Path.GetTempPath(), "pcl-fork-tests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(Dir)
        Return Dir
    End Function

    Private Sub TestTrustedUpdate()
        Console.WriteLine("== 1. 可信更新链 ==")
        Dim Dir = NewTempDir()
        Try
            Dim FilePath = Path.Combine(Dir, "sample.bin")
            File.WriteAllText(FilePath, "hello", New UTF8Encoding(False))
            Dim Expected = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824"
            Check(ForkComputeSha256(FilePath) = Expected, "SHA256 计算与已知向量一致")
            Check(ForkVerifyFileSha256(FilePath, Expected), "SHA256 校验通过")
            Check(ForkVerifyFileSha256(FilePath, Expected.ToUpperInvariant()), "SHA256 大小写不敏感")
            Check(Not ForkVerifyFileSha256(FilePath, New String("0"c, 64)), "SHA256 错误值被拒绝")
            File.WriteAllText(FilePath, "tampered")
            Check(Not ForkVerifyFileSha256(FilePath, Expected), "篡改后的文件被拒绝")

            Dim Ok = ForkValidateUpdateManifest("3.00.0.6", "3.00.0.7", 426,
                "https://github.com/BV1pCqVYrEMW/PCL-fork/releases/tag/v3.00.0.7-fork",
                "beta", New String("a"c, 64), New String("b"c, 64))
            Check(Ok.Count = 1 AndAlso Ok(0).Level = "info", "合法更新清单通过")

            Dim Old = ForkValidateUpdateManifest("3.00.0.6", "3.00.0.7", 426,
                "https://example.com/release", "stable", "", "")
            Check(Old.Any(Function(x) x.Level = "warn"), "旧版无 SHA256 清单兼容并提示")

            Dim Bad = ForkValidateUpdateManifest("3.00.0.6", "bad-version", 0,
                "http://insecure.example/release", "weird", "xyz", "123")
            Check(Bad.Any(Function(x) x.Level = "error" AndAlso x.Message.Contains("version")), "非法 version 被识别")
            Check(Bad.Any(Function(x) x.Level = "error" AndAlso x.Message.Contains("versionCode")), "非法 versionCode 被识别")
            Check(Bad.Any(Function(x) x.Level = "error" AndAlso x.Message.Contains("HTTPS")), "非 HTTPS 地址被识别")
            Check(Bad.Any(Function(x) x.Level = "warn" AndAlso x.Message.Contains("通道")), "未知通道被提示")
            Check(Bad.Where(Function(x) x.Level = "error").Count() >= 4, "非法 SHA256 被识别")

            Dim Rng As New Random(20261227)
            Dim Chars = "abcdefghijklmnopqrstuvwxyz0123456789.-_/"
            For i = 1 To 3000
                Dim Len = Rng.Next(0, 40)
                Dim Sb As New StringBuilder()
                For j = 1 To Len
                    Sb.Append(Chars(Rng.Next(Chars.Length)))
                Next
                Dim RandomText = Sb.ToString()
                Dim Results = ForkValidateUpdateManifest(RandomText, RandomText, Rng.Next(-5, 1000), RandomText, RandomText, RandomText, RandomText)
                If Results Is Nothing OrElse Results.Count = 0 Then
                    Check(False, "随机模糊测试第 " & i & " 轮返回结果")
                    Exit For
                End If
            Next
            Check(True, "3000 轮更新清单随机模糊测试无异常")
        Finally
            IO.Directory.Delete(Dir, True)
        End Try
    End Sub

    Private Sub WriteValidJar(FilePath As String, Optional EntryName As String = "fabric.mod.json")
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath))
        If File.Exists(FilePath) Then File.Delete(FilePath)
        Using Archive As ZipArchive = ZipFile.Open(FilePath, ZipArchiveMode.Create)
            Dim Entry = Archive.CreateEntry(EntryName)
            Using Writer As New StreamWriter(Entry.Open(), New UTF8Encoding(False))
                Writer.Write("{}")
            End Using
        End Using
    End Sub

    Private Sub WriteModJar(FilePath As String, ModId As String, Optional Version As String = "1.0.0")
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath))
        If File.Exists(FilePath) Then File.Delete(FilePath)
        Using Archive As ZipArchive = ZipFile.Open(FilePath, ZipArchiveMode.Create)
            Dim Entry = Archive.CreateEntry("fabric.mod.json")
            Using Writer As New StreamWriter(Entry.Open(), New UTF8Encoding(False))
                Writer.Write("{""id"":""" & ModId & """,""name"":""" & ModId & """,""version"":""" & Version & """}")
            End Using
        End Using
    End Sub

    Private Function CreateDemoInstance(GameDir As String, Name As String) As String
        Dim VerDir = Path.Combine(GameDir, "versions", Name)
        Directory.CreateDirectory(VerDir)
        File.WriteAllText(Path.Combine(VerDir, Name & ".json"), "{""id"":""" & Name & """}", New UTF8Encoding(False))
        WriteValidJar(Path.Combine(VerDir, Name & ".jar"), "META-INF/MANIFEST.MF")
        Directory.CreateDirectory(Path.Combine(GameDir, "mods"))
        Directory.CreateDirectory(Path.Combine(GameDir, "logs"))
        Directory.CreateDirectory(Path.Combine(GameDir, "crash-reports"))
        Directory.CreateDirectory(Path.Combine(GameDir, "saves"))
        Return VerDir
    End Function

    Private Sub TestHealthCheck()
        Console.WriteLine("== 2. 实例健康检查与崩溃急救 ==")
        Dim Root = NewTempDir()
        Try
            Dim GameDir = Path.Combine(Root, ".minecraft")
            Dim VerDir = CreateDemoInstance(GameDir, "demo")
            Check(ForkHealthInferGameDirectory(VerDir) = GameDir, "可从 versions\实例 推断游戏根目录")

            WriteValidJar(Path.Combine(GameDir, "mods", "good.jar"))
            File.WriteAllBytes(Path.Combine(GameDir, "mods", "broken.jar"), Encoding.UTF8.GetBytes("not a zip"))
            File.WriteAllBytes(Path.Combine(GameDir, "mods", "empty.jar"), Array.Empty(Of Byte)())
            File.WriteAllText(Path.Combine(GameDir, "options.txt"), "", New UTF8Encoding(False))
            File.WriteAllText(Path.Combine(GameDir, "options.txt.bak"), "fov:0.0" & vbLf, New UTF8Encoding(False))
            File.WriteAllText(Path.Combine(GameDir, "logs", "latest.log"), String.Join(vbLf, Enumerable.Repeat("ERROR boom", 30)), New UTF8Encoding(False))
            File.WriteAllText(Path.Combine(GameDir, "crash-reports", "crash-2026-12-27.txt"), "---- Minecraft Crash Report ----", New UTF8Encoding(False))

            Dim Report = ForkHealthInspectInstance(VerDir)
            Check(Report.ErrorCount >= 4, "健康检查发现损坏 Mod/空 Mod/崩溃报告/日志错误")
            Check(Report.Issues.Any(Function(I) I.Message.Contains("损坏")), "识别损坏 Jar")
            Check(Report.Issues.Any(Function(I) I.Message.Contains("0 字节")), "识别 0 字节 Mod")
            Check(Report.Issues.Any(Function(I) I.Message.Contains("崩溃报告")), "识别崩溃报告")
            Check(Report.Issues.Any(Function(I) I.Message.Contains("配置备份")), "识别可恢复配置备份")
            Check(Report.Score < 100, "健康评分下降")

            Dim AllReports = ForkHealthScanVersions(Path.Combine(GameDir, "versions"), GameDir)
            Check(AllReports.Count = 1 AndAlso AllReports(0).InstanceName = "demo", "批量扫描 versions 目录")

            Dim Rescue = ForkHealthRescue(GameDir, GameDir, False)
            Check(Rescue.Success, "智能急救执行成功")
            Check(File.Exists(Path.Combine(Rescue.BackupDirectory, "rescue-report.txt")), "生成急救报告")
            Check(Rescue.Actions.Any(Function(A) A.Contains("隔离损坏 Mod")), "隔离损坏 Mod")
            Check(Not File.Exists(Path.Combine(GameDir, "mods", "broken.jar")), "损坏 Mod 已移走")
            Check(Not File.Exists(Path.Combine(GameDir, "mods", "empty.jar")), "空 Mod 已移走")
            Check(File.Exists(Path.Combine(GameDir, "mods", "good.jar")), "正常 Mod 保留")
            Check(File.ReadAllText(Path.Combine(GameDir, "options.txt")).StartsWith("fov:0.0"), "已从备份恢复 options.txt")
            Check(Directory.GetFiles(Path.Combine(GameDir, "crash-reports"), "crash-*.txt").Length = 0, "崩溃报告已归档")
            Check(Not File.Exists(Path.Combine(GameDir, "logs", "latest.log")), "最新日志已归档")
            Dim After = ForkHealthInspectInstance(VerDir, GameDir)
            Check(After.ErrorCount = 0, "急救后不再存在错误级问题")

            WriteValidJar(Path.Combine(GameDir, "mods", "a.jar"))
            WriteValidJar(Path.Combine(GameDir, "mods", "b.jar"))
            Dim Safe = ForkHealthRescue(GameDir, GameDir, True)
            Check(Safe.Success AndAlso Safe.SafeMode, "安全模式急救执行成功")
            Check(Directory.GetFiles(Path.Combine(GameDir, "mods"), "*.jar").Length = 0, "安全模式隔离全部 Mod")
            Check(Directory.GetFiles(Path.Combine(Safe.BackupDirectory, "safe-mode-mods"), "*.jar").Length = 3, "安全模式备份全部 Mod")

            File.WriteAllText(Path.Combine(VerDir, "demo.json"), "{broken", New UTF8Encoding(False))
            Dim BadJson = ForkHealthInspectInstance(VerDir, GameDir)
            Check(BadJson.Issues.Any(Function(I) I.Message.Contains("结构损坏")), "识别损坏版本 JSON")
            Dim Missing = ForkHealthInspectInstance(Path.Combine(GameDir, "versions", "missing"), GameDir)
            Check(Missing.Score = 0 AndAlso Not Missing.IsHealthy, "不存在实例返回 0 分错误报告")
            Dim MissingRescue = ForkHealthRescue(Path.Combine(GameDir, "versions", "missing"), GameDir)
            Check(Not MissingRescue.Success, "不存在实例急救安全失败")
        Finally
            Directory.Delete(Root, True)
        End Try
    End Sub

    Private Sub TestManifest()
        Console.WriteLine("== 3. 可复现实例清单 ==")
        Dim Root = NewTempDir()
        Try
            Dim GameDir = Path.Combine(Root, ".minecraft")
            Dim VerDir = CreateDemoInstance(GameDir, "demo")
            WriteValidJar(Path.Combine(GameDir, "mods", "foo.jar"), "fabric.mod.json")
            Directory.CreateDirectory(Path.Combine(GameDir, "config", "sub"))
            File.WriteAllText(Path.Combine(GameDir, "config", "a.toml"), "key=1", New UTF8Encoding(False))
            File.WriteAllText(Path.Combine(GameDir, "config", "sub", "b.txt"), "nested", New UTF8Encoding(False))
            File.WriteAllText(Path.Combine(GameDir, "options.txt"), "fov:0.0", New UTF8Encoding(False))
            File.WriteAllText(Path.Combine(GameDir, "servers.dat"), "servers", New UTF8Encoding(False))

            Dim OutputPath = Path.Combine(Root, "demo-manifest.json")
            Dim Json = ForkManifestExport(VerDir, GameDir, OutputPath)
            Check(File.Exists(OutputPath), "清单文件写入指定路径")
            Dim Parsed = JObject.Parse(Json)
            Check(Parsed("format")?.ToString = ForkManifestFormat, "清单 format 字段正确")
            Check(Integer.Parse(Parsed("formatVersion")?.ToString) = 1, "清单 formatVersion 正确")
            Check(Parsed("gameFiles").Count() = 5, "清单包含 mod/config/options/servers 共 5 个游戏文件")
            Check(Parsed("versionFiles").Count() = 2, "清单包含版本 JSON 与核心 Jar")
            Check(Parsed("minecraftVersion")?.ToString = "demo", "清单记录 Minecraft/版本 ID")

            Dim Ok = ForkManifestVerify(Json, VerDir, GameDir)
            Check(Ok.IsConsistent AndAlso Ok.TotalExpected = 7, "刚导出的清单校验一致")
            Check(Ok.Extra.Count = 0 AndAlso Ok.Missing.Count = 0 AndAlso Ok.Modified.Count = 0, "清单无差异")

            File.WriteAllBytes(Path.Combine(GameDir, "mods", "foo.jar"), Encoding.UTF8.GetBytes("corrupted"))

            File.Delete(Path.Combine(GameDir, "config", "a.toml"))

            WriteValidJar(Path.Combine(GameDir, "mods", "extra.jar"), "fabric.mod.json")
            Dim Drift = ForkManifestVerify(Json, VerDir, GameDir)
            Check(Not Drift.IsConsistent, "内容漂移后清单校验不一致")
            Check(Drift.Modified.Contains("mods/foo.jar"), "识别 Mod 内容变更")
            Check(Drift.Missing.Contains("config/a.toml"), "识别配置缺失")
            Check(Drift.Extra.Contains("mods/extra.jar"), "识别额外文件")
            Check(Drift.ToSummary().Contains("不一致"), "校验摘要给出不一致结论")

            Dim Traversal = "{""format"":""pcl-fork-instance-manifest"",""formatVersion"":1,""name"":""demo"",""versionFiles"":[],""gameFiles"":[{""path"":""../evil.txt"",""size"":0,""sha256"":""""}]}"
            Dim BadPath = ForkManifestVerify(Traversal, VerDir, GameDir)
            Check(BadPath.Errors.Any(Function(E) E.Contains("非法")), "拒绝路径穿越清单")
            Dim BadJson = ForkManifestVerify("{not-json", VerDir, GameDir)
            Check(BadJson.Errors.Any(Function(E) E.Contains("JSON")), "拒绝非法 JSON 清单")

            File.Delete(Path.Combine(GameDir, "mods", "extra.jar"))
            WriteValidJar(Path.Combine(GameDir, "mods", "foo.jar"), "fabric.mod.json")
            File.WriteAllText(Path.Combine(GameDir, "config", "a.toml"), "key=1", New UTF8Encoding(False))
            Dim ReExport = ForkManifestExport(VerDir, GameDir)
            Dim ReVerify = ForkManifestVerify(ReExport, VerDir, GameDir)
            Check(ReVerify.IsConsistent, "重新导出后清单恢复一致")
            Check(ForkManifestDefaultPath(VerDir).EndsWith(Path.Combine("demo", "PCL", "Fork", "manifest.json")), "默认清单路径规则正确")
        Finally
            Directory.Delete(Root, True)
        End Try
    End Sub

    Private Sub WriteJarText(FilePath As String, EntryName As String, Text As String)
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath))
        If File.Exists(FilePath) Then File.Delete(FilePath)
        Using Archive As ZipArchive = ZipFile.Open(FilePath, ZipArchiveMode.Create)
            Dim Entry = Archive.CreateEntry(EntryName)
            Using Writer As New StreamWriter(Entry.Open(), New UTF8Encoding(False))
                Writer.Write(Text)
            End Using
        End Using
    End Sub

    Private Function FabricJson(Id As String, Version As String, Optional Depends As String = "{}", Optional Conflicts As String = "{}") As String
        Return "{""id"":""" & Id & """,""name"":""" & Id & """,""version"":""" & Version & """,""depends"":" & Depends & ",""conflicts"":" & Conflicts & "}"
    End Function

    Private Sub TestMods()
        Console.WriteLine("== 4. Mod 依赖图与冲突预检 ==")
        Dim Root = NewTempDir()
        Try
            Dim ModsDir = Path.Combine(Root, "mods")
            Directory.CreateDirectory(ModsDir)
            WriteJarText(Path.Combine(ModsDir, "a.jar"), "fabric.mod.json", FabricJson("a", "1.0.0", "{""b"":"" >=1.0.0"",""minecraft"":""1.20.1""}"))
            WriteJarText(Path.Combine(ModsDir, "b.jar"), "fabric.mod.json", FabricJson("b", "1.2.0"))
            WriteJarText(Path.Combine(ModsDir, "c.jar"), "fabric.mod.json", FabricJson("c", "1.0.0", "{}", "{""b"":""*""}"))
            WriteJarText(Path.Combine(ModsDir, "d.jar"), "fabric.mod.json", FabricJson("d", "1.0.0", "{""missing"":""*""}"))
            WriteJarText(Path.Combine(ModsDir, "opt.jar"), "fabric.mod.json", "{""id"":""opt"",""name"":""opt"",""version"":""1.0.0"",""recommends"":{""optionaldep"":""*""}}")
            WriteJarText(Path.Combine(ModsDir, "neednew.jar"), "fabric.mod.json", FabricJson("neednew", "1.0.0", "{""b"":"" >=2.0.0""}"))
            WriteJarText(Path.Combine(ModsDir, "dup1.jar"), "fabric.mod.json", FabricJson("dup", "1.0.0"))
            WriteJarText(Path.Combine(ModsDir, "dup2.jar"), "fabric.mod.json", FabricJson("dup", "2.0.0"))
            Dim ForgeToml = "modLoader=""javafml""" & vbLf & "loaderVersion=""[47,)""" & vbLf & "modId=""forgeone""" & vbLf & "version=""1.0.0""" & vbLf & "displayName=""Forge One""" & vbLf &
                "[[dependencies.forgeone]]" & vbLf & "modId=""b""" & vbLf & "mandatory=true" & vbLf & "versionRange=""[1.0,2.0)""" & vbLf & "ordering=""NONE""" & vbLf & "side=""BOTH"""
            WriteJarText(Path.Combine(ModsDir, "forge.jar"), "META-INF/mods.toml", ForgeToml)
            WriteJarText(Path.Combine(ModsDir, "x.jar"), "fabric.mod.json", FabricJson("x", "1.0.0", "{""y"":""*""}"))
            WriteJarText(Path.Combine(ModsDir, "y.jar"), "fabric.mod.json", FabricJson("y", "1.0.0", "{""x"":""*""}"))

            Dim Graph = ForkModsAnalyze(ModsDir)
            Check(Graph.Mods.Count = 11, "解析 11 个 Mod Jar")
            Dim ForgeInfo = Graph.Mods.First(Function(M) M.FileName = "forge.jar")
            Check(ForgeInfo.Loader = "forge" AndAlso ForgeInfo.ModId = "forgeone" AndAlso ForgeInfo.Version = "1.0.0", "解析 Forge mods.toml 元数据")
            Check(ForgeInfo.Dependencies.Any(Function(D) D.ModId = "b" AndAlso D.VersionRange = "[1.0,2.0)" AndAlso D.Mandatory), "解析 Forge 依赖与版本范围")
            Check(Graph.MissingDependencies.Contains("d -> missing"), "识别缺失必需依赖")
            Check(Graph.Issues.Any(Function(I) I.Level = "error" AndAlso I.Message.Contains("必需依赖") AndAlso I.Message.Contains("missing")), "缺失依赖产生错误")
            Check(Graph.Issues.Any(Function(I) I.Level = "info" AndAlso I.Message.Contains("可选依赖")), "可选依赖缺失仅提示")
            Check(Graph.DuplicateIds.Contains("dup"), "识别重复 Mod ID")
            Check(Graph.ConflictsFound.Any(Function(C) C.Contains("b") AndAlso C.Contains("c")), "识别 Mod 冲突对")
            Check(Graph.Issues.Any(Function(I) I.Level = "error" AndAlso I.Message.Contains("版本") AndAlso I.Message.Contains("neednew")), "识别版本范围不满足")
            Check(Graph.Issues.Any(Function(I) I.Level = "warn" AndAlso I.Message.Contains("循环")), "识别循环依赖")
            Check(Graph.LoadOrder.IndexOf("b") < Graph.LoadOrder.IndexOf("a"), "依赖 b 排在 a 之前")
            Check(Graph.LoadOrder.IndexOf("b") < Graph.LoadOrder.IndexOf("forgeone"), "依赖 b 排在 forgeone 之前")
            Check(Graph.IsHealthy = False AndAlso Graph.ErrorCount >= 4, "预检汇总错误数量正确")
            Check(Graph.ToSummary().Contains("建议加载顺序"), "预检摘要包含加载顺序")

            Check(ForkModsCompareVersion("1.2.0", "1.10.0") < 0, "版本号按数值比较而非字符串")
            Check(ForkModsVersionSatisfies("1.2.0", ">=1.0.0"), "版本满足 >=")
            Check(ForkModsVersionSatisfies("1.2.0", "[1.0,2.0)"), "版本满足 Maven 区间")
            Check(Not ForkModsVersionSatisfies("2.0.0", "[1.0,2.0)"), "版本不满足上界")
            Check(ForkModsVersionSatisfies("1.5.0", "^1.2.0"), "版本满足 ^ 范围")
            Check(Not ForkModsVersionSatisfies("2.0.0", "^1.2.0"), "版本超出 ^ 上界")
            Check(ForkModsVersionSatisfies("1.2.9", "~1.2.0"), "版本满足 ~ 范围")
            Check(ForkModsVersionSatisfies("1.2.9", "1.2.x"), "版本满足通配符")
            Check(ForkModsVersionSatisfies("2.1.0", ">=1.0.0 <2.0.0 || >=2.1.0"), "版本满足 OR 条件")
            Check(Not ForkModsVersionSatisfies("2.0.0", ">=1.0.0 <2.0.0 || >=2.1.0"), "版本不满足 OR 任一分支")

            Dim EmptyGraph = ForkModsAnalyze(Path.Combine(Root, "no-mods"))
            Check(EmptyGraph.IsHealthy AndAlso EmptyGraph.Mods.Count = 0, "不存在的 Mods 目录安全处理")
        Finally
            Directory.Delete(Root, True)
        End Try
    End Sub

    Private Sub TestCli()
        Console.WriteLine("== 5. 无头 CLI 与本地自动化接口 ==")
        Dim Root = NewTempDir()
        Try
            Dim VerOutcome = ForkCliExecute("version", Array.Empty(Of String)(), "3.00.1.0", 430)
            Check(VerOutcome.Ok AndAlso VerOutcome.ExitCode = 0 AndAlso VerOutcome.Result("version").ToString() = "3.00.1.0", "CLI version 输出版本")
            Dim CapOutcome = ForkCliExecute("capabilities", Array.Empty(Of String)(), "3.00.1.0", 430)
            Check(CapOutcome.Ok AndAlso CapOutcome.Result("features").Values(Of String)().Contains("headless-cli"), "CLI capabilities 声明无头能力")
            Check(CapOutcome.Result("features").Values(Of String)().Contains("batch-automation"), "CLI capabilities 声明批处理能力")
            Dim HelpOutcome = ForkCliExecute("help", Array.Empty(Of String)(), "3.00.1.0", 430)
            Check(HelpOutcome.Ok AndAlso HelpOutcome.Result("text").ToString().Contains("--fork-cli"), "CLI help 输出用法")
            Dim BadOutcome = ForkCliExecute("no-such-command", Array.Empty(Of String)(), "3.00.1.0", 430)
            Check(Not BadOutcome.Ok AndAlso BadOutcome.ExitCode = 2, "未知命令返回用法错误退出码 2")

            Dim GameDir = Path.Combine(Root, ".minecraft")
            Dim VerDir = CreateDemoInstance(GameDir, "demo")
            WriteJarText(Path.Combine(GameDir, "mods", "good.jar"), "fabric.mod.json", FabricJson("good", "1.0.0"))
            Dim Health = ForkCliExecute("health", {VerDir, "--game", GameDir}, "3.00.1.0", 430)
            Check(Health.Ok AndAlso Health.Result("healthy").Value(Of Boolean)() AndAlso Health.Result("score").Value(Of Integer)() = 100, "CLI health 输出健康 JSON")
            Check(Health.Result("issues") IsNot Nothing, "CLI health 包含 issues 数组")

            Dim ManifestPath = Path.Combine(Root, "cli-manifest.json")
            Dim Export = ForkCliExecute("manifest-export", {VerDir, "--game", GameDir, "--dest", ManifestPath}, "3.00.1.0", 430)
            Check(Export.Ok AndAlso File.Exists(ManifestPath) AndAlso Export.Result("written").Value(Of Boolean)(), "CLI manifest-export 写出清单文件")
            Dim Verify = ForkCliExecute("manifest-verify", {ManifestPath, VerDir, "--game", GameDir}, "3.00.1.0", 430)
            Check(Verify.Ok AndAlso Verify.Result("consistent").Value(Of Boolean)(), "CLI manifest-verify 校验一致")
            WriteJarText(Path.Combine(GameDir, "mods", "extra.jar"), "fabric.mod.json", FabricJson("extra", "1.0.0"))
            Dim Drift = ForkCliExecute("manifest-verify", {ManifestPath, VerDir, "--game", GameDir}, "3.00.1.0", 430)
            Check(Not Drift.Ok AndAlso Drift.ExitCode = 1 AndAlso Drift.Result("extra").Count() = 1, "CLI manifest-verify 识别漂移并返回 1")
            File.Delete(Path.Combine(GameDir, "mods", "extra.jar"))

            Dim ModsDir = Path.Combine(Root, "mods-check")
            Directory.CreateDirectory(ModsDir)
            WriteJarText(Path.Combine(ModsDir, "a.jar"), "fabric.mod.json", FabricJson("a", "1.0.0", "{""b"":"" >=1.0.0""}"))
            WriteJarText(Path.Combine(ModsDir, "b.jar"), "fabric.mod.json", FabricJson("b", "1.2.0"))
            Dim ModsOutcome = ForkCliExecute("mods-check", {ModsDir}, "3.00.1.0", 430)
            Check(ModsOutcome.Ok AndAlso ModsOutcome.Result("modCount").Value(Of Integer)() = 2, "CLI mods-check 输出 Mod 数量")
            Dim ModLoadOrder = ModsOutcome.Result("loadOrder").Values(Of String)().ToList()
            Check(ModLoadOrder.IndexOf("b") < ModLoadOrder.IndexOf("a"), "CLI mods-check 输出拓扑顺序")
            WriteJarText(Path.Combine(ModsDir, "c.jar"), "fabric.mod.json", FabricJson("c", "1.0.0", "{""missing"":""*""}"))
            Dim ModsBad = ForkCliExecute("mods-check", {ModsDir}, "3.00.1.0", 430)
            Check(Not ModsBad.Ok AndAlso ModsBad.ExitCode = 1 AndAlso ModsBad.Result("missingDependencies").Count() = 1, "CLI mods-check 缺依赖返回 1")
            File.Delete(Path.Combine(ModsDir, "c.jar"))

            Dim UpdatePath = Path.Combine(Root, "update.json")
            File.WriteAllText(UpdatePath, "{""version"":""3.00.1.0"",""versionCode"":430,""zipUrl"":""https://github.com/BV1pCqVYrEMW/PCL-fork/releases/tag/v3.00.1.0-fork"",""channel"":""stable"",""sha256"":{""release"":""" & New String("a"c, 64) & """,""debug"":""" & New String("b"c, 64) & """}}", New UTF8Encoding(False))
            Dim UpdateOk = ForkCliExecute("update-validate", {UpdatePath, "--current", "3.00.0.6"}, "3.00.0.6", 425)
            Check(UpdateOk.Ok AndAlso UpdateOk.Result("hasUpdate").Value(Of Boolean)(), "CLI update-validate 识别可更新")
            Dim BadUpdatePath = Path.Combine(Root, "update-bad.json")
            File.WriteAllText(BadUpdatePath, "{""version"":""bad"",""versionCode"":0,""zipUrl"":""http://insecure""}", New UTF8Encoding(False))
            Dim UpdateBad = ForkCliExecute("update-validate", {BadUpdatePath, "--current", "3.00.0.6"}, "3.00.0.6", 425)
            Check(Not UpdateBad.Ok AndAlso UpdateBad.ExitCode = 1, "CLI update-validate 拒绝非法清单")

            Dim RequestPath = Path.Combine(Root, "batch.json")
            File.WriteAllText(RequestPath, "{""steps"":[{""command"":""version""},{""command"":""health"",""instance"":""" & VerDir.Replace("\", "\\") & """,""game"":""" & GameDir.Replace("\", "\\") & """},{""command"":""manifest-verify"",""manifest"":""" & ManifestPath.Replace("\", "\\") & """,""instance"":""" & VerDir.Replace("\", "\\") & """,""game"":""" & GameDir.Replace("\", "\\") & """},{""command"":""mods-check"",""path"":""" & ModsDir.Replace("\", "\\") & """},{""command"":""update-validate"",""manifest"":""" & UpdatePath.Replace("\", "\\") & """,""current"":""3.00.0.6""}]}", New UTF8Encoding(False))
            Dim BatchOut = Path.Combine(Root, "batch-result.json")
            Dim BatchCode = ForkCliRun({"--fork-cli", "batch", RequestPath, "--json", "--out", BatchOut}, "3.00.1.0", 430)
            Check(BatchCode = 0 AndAlso File.Exists(BatchOut), "CLI batch 执行并写出 JSON 文件")
            Dim BatchEnvelope = JObject.Parse(File.ReadAllText(BatchOut, Encoding.UTF8))
            Check(BatchEnvelope("schema").Value(Of Integer)() = 1 AndAlso BatchEnvelope("ok").Value(Of Boolean)(), "CLI 输出包含 schema 与 ok")
            Check(BatchEnvelope("result")("count").Value(Of Integer)() = 5 AndAlso BatchEnvelope("result")("failed").Value(Of Integer)() = 0, "CLI batch 5 个步骤全部成功")
            Check(BatchEnvelope("result")("results")(2)("result")("consistent").Value(Of Boolean)(), "CLI batch 内嵌 manifest-verify 结果")

            Dim Rescue = ForkCliExecute("rescue", {GameDir, "--game", GameDir, "--safe"}, "3.00.1.0", 430)
            Check(Rescue.Ok AndAlso Rescue.Result("safeMode").Value(Of Boolean)(), "CLI rescue --safe 执行成功")
            Check(Directory.GetFiles(Path.Combine(GameDir, "mods"), "*.jar").Length = 0, "CLI rescue --safe 隔离全部 Mod")

            Dim DriveOut = Path.Combine(Root, "version.json")
            Dim DriveCode = ForkCliRun({"--cli", "version", "--json", "--out", DriveOut}, "3.00.1.0", 430)
            Check(DriveCode = 0 AndAlso JObject.Parse(File.ReadAllText(DriveOut, Encoding.UTF8))("result")("versionCode").Value(Of Integer)() = 430, "CLI 别名 --cli 与 --out 可用")
        Finally
            Directory.Delete(Root, True)
        End Try
    End Sub

    Private Sub TestDownload()
        Console.WriteLine("== 6. 下载调度与共享缓存 ==")
        Dim Root = NewTempDir()
        Try
            Dim DataDir = Path.Combine(Root, "data")
            Directory.CreateDirectory(DataDir)
            Dim Hello = Path.Combine(DataDir, "hello.txt")
            File.WriteAllText(Hello, "hello", New UTF8Encoding(False))
            Check(ForkDownloadHashMatches(Hello, "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824"), "SHA256 哈希匹配")
            Check(ForkDownloadHashMatches(Hello, "aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d"), "SHA1 哈希按长度自动匹配")
            Check(ForkDownloadHashMatches(Hello, "5d41402abc4b2a76b9719d911017c592"), "MD5 哈希按长度自动匹配")
            Check(Not ForkDownloadHashMatches(Hello, New String("0"c, 64)), "错误哈希不匹配")
            Check(ForkDownloadNormalizeHash("xyz").Length = 0, "非法哈希文本被拒绝")
            Check(ForkDownloadNormalizeHash(" 2CF24DBA5FB0A30E26E83B2AC5B9E29E1B161E5C1FA7425E73043362938B9824 ").Length = 64, "哈希空白与大写被规范化")

            Dim FileA = Path.Combine(DataDir, "a.bin")
            Dim FileB = Path.Combine(DataDir, "b.bin")
            Dim FileC = Path.Combine(DataDir, "c.bin")
            File.WriteAllText(FileA, "alpha", New UTF8Encoding(False))
            File.WriteAllText(FileB, "beta", New UTF8Encoding(False))
            File.WriteAllText(FileC, "gamma", New UTF8Encoding(False))
            Dim HashA = ForkDownloadComputeHash(FileA, 64)
            Dim HashB = ForkDownloadComputeHash(FileB, 64)
            Dim HashC = ForkDownloadComputeHash(FileC, 64)
            Check(HashA.Length = 64 AndAlso HashB.Length = 64 AndAlso HashA <> HashB, "不同内容 SHA256 不同")

            Dim CacheRoot = Path.Combine(Root, "cache")
            Dim Blob = ForkDownloadCacheStore(CacheRoot, FileA, HashA, "https://example.com/a.jar")
            Check(Blob IsNot Nothing AndAlso File.Exists(Blob), "文件写入共享缓存 Blob")
            Dim Stats = ForkDownloadGetCacheStats(CacheRoot)
            Check(Stats.BlobCount = 1 AndAlso Stats.IndexCount = 2 AndAlso Stats.TotalBytes = 5, "缓存统计 Blob 数/索引数/字节数正确")
            Check(ForkDownloadCacheTryGet(CacheRoot, HashA) = Blob, "按 SHA256 命中共享缓存")
            Check(ForkDownloadCacheTryGet(CacheRoot, "", "https://example.com/a.jar") = Blob, "按 URL 索引命中共享缓存")
            Check(ForkDownloadCacheTryGet(CacheRoot, New String("0"c, 64)) Is Nothing, "错误哈希不会命中缓存")

            File.WriteAllText(Blob, "corrupted", New UTF8Encoding(False))
            Check(ForkDownloadCacheTryGet(CacheRoot, HashA) Is Nothing, "篡改 Blob 后缓存自动失效")
            Blob = ForkDownloadCacheStore(CacheRoot, FileA, HashA, "https://example.com/a.jar")
            Check(Blob IsNot Nothing AndAlso ForkDownloadCacheTryGet(CacheRoot, HashA) = Blob, "重新写入后缓存恢复可用")
            Check(ForkDownloadCacheStore(CacheRoot, FileA, New String("0"c, 64), "https://example.com/bad") Is Nothing, "校验失败的文件不会写入缓存")

            Dim UrlCache = Path.Combine(Root, "cache-url")
            Dim UrlBlob = ForkDownloadCacheStore(UrlCache, FileA, "", "https://example.com/nohash")
            Check(UrlBlob IsNot Nothing AndAlso ForkDownloadCacheTryGet(UrlCache, "", "https://example.com/nohash") = UrlBlob, "无哈希 URL 也可按 URL 共享缓存")

            Dim CliStats = ForkCliExecute("cache-stats", {"--cache", CacheRoot}, "3.00.1.0", 430)
            Check(CliStats.Ok AndAlso CliStats.Result("blobCount").Value(Of Integer)() >= 1, "CLI cache-stats 输出缓存统计")
            Dim CliClear = ForkCliExecute("cache-clear", {"--cache", CacheRoot}, "3.00.1.0", 430)
            Check(CliClear.Ok AndAlso CliClear.Result("removedBytes").Value(Of Long)() > 0, "CLI cache-clear 清理缓存")
            Check(ForkDownloadGetCacheStats(CacheRoot).BlobCount = 0, "清理后缓存 Blob 归零")

            Dim PriorityCache = Path.Combine(Root, "cache-priority")
            Dim Order As New List(Of String)
            Dim PrioTasks As ForkDownloadTask() = {
                New ForkDownloadTask With {.Url = "https://x/a", .TargetPath = Path.Combine(Root, "prio", "a.bin"), .ExpectedHash = HashA, .Priority = 1, .MaxRetries = 0},
                New ForkDownloadTask With {.Url = "https://x/b", .TargetPath = Path.Combine(Root, "prio", "b.bin"), .ExpectedHash = HashB, .Priority = 10, .MaxRetries = 0}
            }
            Dim PrioResult = ForkDownloadRunBatch(PrioTasks, 1, PriorityCache,
                Function(U As String) As String
                    SyncLock Order
                        Order.Add(U)
                    End SyncLock
                    Return If(U.EndsWith("/a"), FileA, FileB)
                End Function, 0)
            Check(PrioResult.Success AndAlso Order.Count = 2 AndAlso Order(0).EndsWith("/b"), "高优先级任务先被调度")

            Dim SchedulerCache = Path.Combine(Root, "cache-sched")
            Dim OutDir = Path.Combine(Root, "out")
            Dim Calls As New Dictionary(Of String, Integer)
            Dim Fetcher As Func(Of String, String) =
                Function(U As String) As String
                    SyncLock Calls
                        If Not Calls.ContainsKey(U) Then Calls(U) = 0
                        Calls(U) += 1
                    End SyncLock
                    If U.EndsWith("/a") Then Return FileA
                    If U.EndsWith("/b") Then Return FileB
                    If U.EndsWith("/flaky") Then
                        Dim Current As Integer
                        SyncLock Calls
                            Current = Calls(U)
                        End SyncLock
                        If Current = 1 Then Throw New Exception("模拟网络失败")
                        Return FileC
                    End If
                    Throw New Exception("404")
                End Function
            Dim Tasks As New List(Of ForkDownloadTask) From {
                New ForkDownloadTask With {.Id = "a1", .Url = "https://x/a", .TargetPath = Path.Combine(OutDir, "a1.bin"), .ExpectedHash = HashA, .Priority = 10, .MaxRetries = 0},
                New ForkDownloadTask With {.Id = "a2", .Url = "https://x/a", .TargetPath = Path.Combine(OutDir, "a2.bin"), .ExpectedHash = HashA, .Priority = 1, .MaxRetries = 0},
                New ForkDownloadTask With {.Id = "b1", .Url = "https://x/b", .TargetPath = Path.Combine(OutDir, "b1.bin"), .ExpectedHash = HashB, .Priority = 5, .MaxRetries = 0},
                New ForkDownloadTask With {.Id = "c1", .Url = "https://x/flaky", .TargetPath = Path.Combine(OutDir, "c1.bin"), .ExpectedHash = HashC, .Priority = 8, .MaxRetries = 2},
                New ForkDownloadTask With {.Id = "missing", .Url = "https://x/missing", .TargetPath = Path.Combine(OutDir, "missing.bin"), .ExpectedHash = New String("d"c, 64), .Priority = 0, .MaxRetries = 0}
            }
            Dim Res = ForkDownloadRunBatch(Tasks, 2, SchedulerCache, Fetcher, 0)
            Check(Res.Total = 5 AndAlso Res.Succeeded = 4 AndAlso Res.Failed = 1 AndAlso Not Res.Success, "批处理成功/失败计数正确")
            Check(Res.Fetches = 3, "相同内容请求合并后只实际获取 3 次")
            Check(Calls("https://x/a") = 1 AndAlso Calls("https://x/flaky") = 2, "重复请求合并且失败任务按次重试")
            Check(Tasks(3).Attempts = 2 AndAlso Tasks(3).Success, "重试成功后记录尝试次数")
            Check(Not Tasks(4).Success AndAlso Tasks(4).ErrorMessage.Contains("404"), "失败任务记录错误信息")
            Check(File.ReadAllText(Path.Combine(OutDir, "a1.bin")) = "alpha" AndAlso File.ReadAllText(Path.Combine(OutDir, "a2.bin")) = "alpha", "同内容任务写入全部目标文件")
            Check(File.ReadAllText(Path.Combine(OutDir, "c1.bin")) = "gamma", "重试成功的目标文件内容正确")

            Directory.Delete(OutDir, True)
            Dim Res2 = ForkDownloadRunBatch(Tasks.Where(Function(T) T.Id <> "missing").ToList(), 2, SchedulerCache,
                Function(U As String) As String
                    Throw New Exception("不应再联网")
                End Function, 0)
            Check(Res2.Success AndAlso Res2.Fetches = 0 AndAlso Res2.CacheHits = 4, "二次批处理全部命中共享缓存且零联网")
            Check(File.Exists(Path.Combine(OutDir, "a1.bin")) AndAlso File.Exists(Path.Combine(OutDir, "a2.bin")) AndAlso File.Exists(Path.Combine(OutDir, "b1.bin")) AndAlso File.Exists(Path.Combine(OutDir, "c1.bin")), "命中缓存后目标文件全部恢复")
            Check(Tasks(0).CacheHit AndAlso Tasks(3).CacheHit, "任务结果标记为缓存命中")
        Finally
            Directory.Delete(Root, True)
        End Try
    End Sub

    Private Sub TestExtensibility()
        Console.WriteLine("== 7. 主题 / 插件 / 工作流扩展 ==")
        Dim Root = NewTempDir()
        Try
            Dim ThemeRoot = Path.Combine(Root, "fork")
            Dim PackPath = ForkThemePackCreate(ThemeRoot, "暖阳", 33, 80, 5, 10, "测试主题", "tester")
            Check(File.Exists(PackPath), "创建主题包文件")
            Dim Packs = ForkThemePackList(ThemeRoot)
            Check(Packs.Count = 1 AndAlso Packs(0).Valid AndAlso Packs(0).Hue = 33 AndAlso Packs(0).Sat = 80 AndAlso Packs(0).LightAdjust = 5 AndAlso Packs(0).TopbarDelta = 10, "主题包创建后可列出并校验")
            Check(ForkThemeSetActive(ThemeRoot, "暖阳"), "激活已有主题包")
            Dim Active = ForkThemeGetActivePack(ThemeRoot)
            Check(Active IsNot Nothing AndAlso Active.Name = "暖阳" AndAlso Active.Hue = 33, "读取当前激活主题包")
            Check(ForkThemeGetActiveName(ThemeRoot) = "暖阳", "active.txt 记录激活名称")
            Check(Not ForkThemeSetActive(ThemeRoot, "不存在"), "激活不存在的主题包失败")
            Check(ForkThemeSetActive(ThemeRoot, ""), "取消激活主题包")
            Check(ForkThemeGetActivePack(ThemeRoot) Is Nothing, "取消后不使用主题包")

            Dim Threw As Boolean = False
            Try
                ForkThemePackCreate(ThemeRoot, "非法色相", 999, 80)
            Catch ex As ArgumentException
                Threw = True
            End Try
            Check(Threw, "主题包创建拒绝越界色相")
            Directory.CreateDirectory(ForkExtThemesDir(ThemeRoot))
            File.WriteAllText(Path.Combine(ForkExtThemesDir(ThemeRoot), "broken.json"), "{""name"":""坏包"",""hue"":999,""sat"":200}", New UTF8Encoding(False))
            Dim AllPacks = ForkThemePackList(ThemeRoot)
            Check(AllPacks.Any(Function(P) Not P.Valid AndAlso P.Errors.Count >= 2), "校验失败主题包给出错误清单")

            Dim CliTheme = ForkCliExecute("theme", {"create", "海盐蓝", "--hue", "200", "--sat", "70", "--light", "-3", "--topbar", "4", "--root", ThemeRoot}, "3.00.1.0", 430)
            Check(CliTheme.Ok AndAlso File.Exists(Path.Combine(ForkExtThemesDir(ThemeRoot), "海盐蓝.json")), "CLI theme create 创建主题包")
            Dim CliList = ForkCliExecute("theme", {"list", "--root", ThemeRoot}, "3.00.1.0", 430)
            Check(CliList.Ok AndAlso CliList.Result("packs").Count() = 3, "CLI theme list 列出主题包及坏包")
            Dim CliActivate = ForkCliExecute("theme", {"activate", "海盐蓝", "--root", ThemeRoot}, "3.00.1.0", 430)
            Dim CliCurrent = ForkCliExecute("theme", {"current", "--root", ThemeRoot}, "3.00.1.0", 430)
            Check(CliActivate.Ok AndAlso CliCurrent.Ok AndAlso CliCurrent.Result("active").ToString() = "海盐蓝" AndAlso CliCurrent.Result("hue").Value(Of Integer)() = 200, "CLI theme activate/current 生效")
            Dim CliBadActivate = ForkCliExecute("theme", {"activate", "不存在", "--root", ThemeRoot}, "3.00.1.0", 430)
            Check(Not CliBadActivate.Ok AndAlso CliBadActivate.ExitCode = 1, "CLI theme activate 失败包返回 1")
            Dim CliDeactivate = ForkCliExecute("theme", {"deactivate", "--root", ThemeRoot}, "3.00.1.0", 430)
            Check(CliDeactivate.Ok AndAlso ForkThemeGetActivePack(ThemeRoot) Is Nothing, "CLI theme deactivate 恢复内置主题")

            Dim GameDir = Path.Combine(Root, ".minecraft")
            Dim VerDir = CreateDemoInstance(GameDir, "demo")
            Dim ModsDir = Path.Combine(Root, "mods")
            Directory.CreateDirectory(ModsDir)
            WriteJarText(Path.Combine(ModsDir, "a.jar"), "fabric.mod.json", FabricJson("a", "1.0.0"))
            Dim CacheDir = Path.Combine(Root, "cache")
            Directory.CreateDirectory(CacheDir)
            Dim OutFile = Path.Combine(Root, "workflow-out", "wf-manifest.json")
            Directory.CreateDirectory(Path.GetDirectoryName(OutFile))

            Dim ExtDir = Path.Combine(ForkExtExtensionsDir(ThemeRoot), "demo")
            Directory.CreateDirectory(ExtDir)
            Dim ExtJson As JObject = JObject.Parse("{""id"":""demo.ext"",""name"":""演示扩展"",""version"":""1.2.3"",""apiVersion"":1,""enabled"":true,""description"":""测试用"",""hooks"":[""instance-ready""],""workflows"":[{""name"":""auto-health"",""steps"":[" &
                "{""id"":""scan"",""command"":""health"",""instance"":""{{instance}}"",""game"":""{{game}}""}," &
                "{""id"":""skipme"",""command"":""health"",""instance"":""{{instance}}"",""when"":""scan.score < 0""}," &
                "{""id"":""mods"",""command"":""mods-check"",""path"":""{{mods}}"",""when"":""scan.score >= 90""}," &
                "{""id"":""export"",""command"":""manifest-export"",""instance"":""{{instance}}"",""game"":""{{game}}"",""dest"":""{{out}}""}," &
                "{""id"":""stats"",""command"":""cache-stats"",""cache"":""{{cache}}""}" &
                "]}]}")
            File.WriteAllText(Path.Combine(ExtDir, "extension.json"), ExtJson.ToString(), New UTF8Encoding(False))
            Dim Exts = ForkExtensionsList(ThemeRoot)
            Check(Exts.Count = 1 AndAlso Exts(0).Valid AndAlso Exts(0).Id = "demo.ext" AndAlso Exts(0).Enabled AndAlso Exts(0).Hooks.Contains("instance-ready") AndAlso Exts(0).WorkflowNames.Contains("auto-health"), "扫描并校验声明式扩展")

            Dim ContextPath = Path.Combine(Root, "context.json")
            Dim ContextObj As New JObject()
            ContextObj("instance") = VerDir
            ContextObj("game") = GameDir
            ContextObj("mods") = ModsDir
            ContextObj("cache") = CacheDir
            ContextObj("out") = OutFile
            File.WriteAllText(ContextPath, ContextObj.ToString(), New UTF8Encoding(False))
            Dim RunHook = ForkCliExecute("extensions", {"run-hook", "instance-ready", "--root", ThemeRoot, "--context", ContextPath}, "3.00.1.0", 430)
            Check(RunHook.Ok AndAlso RunHook.Result("matchedExtensions").Value(Of Integer)() = 1 AndAlso RunHook.Result("succeeded").Value(Of Integer)() = 1 AndAlso RunHook.Result("failed").Value(Of Integer)() = 0, "扩展钩子执行成功")
            Dim WfEntry = RunHook.Result("results")(0)
            Dim WfResult = WfEntry("result")
            Check(WfResult("success").Value(Of Boolean)() AndAlso WfResult("executed").Value(Of Integer)() = 4 AndAlso WfResult("skipped").Value(Of Integer)() = 1, "工作流执行 4 步并因条件跳过 1 步")
            Check(WfResult("steps")("skipme")("skipped").Value(Of Boolean)(), "条件不满足步骤标记 skipped")
            Check(WfResult("steps")("mods")("ok").Value(Of Boolean)(), "条件满足步骤执行 mods-check")
            Check(File.Exists(OutFile), "工作流变量替换后 manifest-export 写出目标文件")
            Check(WfResult("variables")("scan")("score").Value(Of Integer)() = 100, "步骤结果写入工作流变量表")

            Dim CliListExt = ForkCliExecute("extensions", {"list", "--root", ThemeRoot}, "3.00.1.0", 430)
            Check(CliListExt.Ok AndAlso CliListExt.Result("extensions").Count() = 1, "CLI extensions list 列出扩展")
            Dim CliDisable = ForkCliExecute("extensions", {"disable", "demo.ext", "--root", ThemeRoot}, "3.00.1.0", 430)
            Check(CliDisable.Ok AndAlso Not ForkExtensionsList(ThemeRoot)(0).Enabled, "CLI extensions disable 禁用扩展")
            Dim RunDisabled = ForkCliExecute("extensions", {"run-hook", "instance-ready", "--root", ThemeRoot, "--context", ContextPath}, "3.00.1.0", 430)
            Check(RunDisabled.Ok AndAlso RunDisabled.Result("matchedExtensions").Value(Of Integer)() = 0, "禁用扩展后钩子不再匹配")
            Dim CliEnable = ForkCliExecute("extensions", {"enable", "demo.ext", "--root", ThemeRoot}, "3.00.1.0", 430)
            Check(CliEnable.Ok AndAlso ForkExtensionsList(ThemeRoot)(0).Enabled, "CLI extensions enable 重新启用扩展")

            Dim WfFile = Path.Combine(Root, "fail-workflow.json")
            File.WriteAllText(WfFile, "{""name"":""fail-flow"",""steps"":[{""id"":""missing"",""command"":""health"",""instance"":""{{instance}}""},{""id"":""never"",""command"":""version""}]}", New UTF8Encoding(False))
            Dim FailWf = ForkCliExecute("workflow-run", {WfFile, "--context", ContextPath}, "3.00.1.0", 430)
            Dim BadVars As New JObject()
            BadVars("instance") = Path.Combine(Root, "does-not-exist")
            Dim BadCtx = Path.Combine(Root, "badctx.json")
            File.WriteAllText(BadCtx, BadVars.ToString(), New UTF8Encoding(False))
            Dim FailWf2 = ForkCliExecute("workflow-run", {WfFile, "--context", BadCtx}, "3.00.1.0", 430)
            Check(Not FailWf2.Ok AndAlso FailWf2.ExitCode = 1 AndAlso FailWf2.Result("success").Value(Of Boolean)() = False AndAlso FailWf2.Result("failedStep").ToString() = "missing" AndAlso FailWf2.Result("steps")("never") Is Nothing, "步骤失败中止后续步骤并返回 1")

            Dim CondFile = Path.Combine(Root, "cond-workflow.json")
            File.WriteAllText(CondFile, "{""name"":""cond-flow"",""steps"":[{""id"":""weird"",""command"":""version"",""when"":""missing.value > 1""}]}", New UTF8Encoding(False))
            Dim CondWf = ForkCliExecute("workflow-run", {CondFile}, "3.00.1.0", 430)
            Check(Not CondWf.Ok AndAlso CondWf.Result("error").ToString().Contains("条件左侧变量不存在"), "引用不存在变量的条件报错")

            Dim RetryFile = Path.Combine(Root, "continue-workflow.json")
            File.WriteAllText(RetryFile, "{""name"":""continue-flow"",""steps"":[{""id"":""bad"",""command"":""no-such-command"",""continueOnError"":true},{""id"":""ok"",""command"":""version""}]}", New UTF8Encoding(False))
            Dim ContinueWf = ForkCliExecute("workflow-run", {RetryFile}, "3.00.1.0", 430)
            Check(ContinueWf.Ok AndAlso ContinueWf.Result("steps")("ok")("ok").Value(Of Boolean)(), "continueOnError 步骤失败后继续执行")

            Directory.CreateDirectory(ForkExtWorkflowsDir(ThemeRoot))
            File.WriteAllText(Path.Combine(ForkExtWorkflowsDir(ThemeRoot), "w1.json"), "{""name"":""wf1"",""steps"":[{""id"":""v"",""command"":""version""}]}", New UTF8Encoding(False))
            Dim WfList = ForkCliExecute("workflow-list", {"--root", ThemeRoot}, "3.00.1.0", 430)
            Check(WfList.Ok AndAlso WfList.Result("workflows").Count() = 1 AndAlso WfList.Result("workflows")(0)("valid").Value(Of Boolean)(), "CLI workflow-list 列出有效工作流")

            Dim BadExtDir1 = Path.Combine(ForkExtExtensionsDir(ThemeRoot), "bad1")
            Dim BadExtDir2 = Path.Combine(ForkExtExtensionsDir(ThemeRoot), "bad2")
            Directory.CreateDirectory(BadExtDir1)
            Directory.CreateDirectory(BadExtDir2)
            File.WriteAllText(Path.Combine(BadExtDir1, "extension.json"), "{""id"":""dup.ext"",""apiVersion"":2,""hooks"":[""Bad Hook!""]}", New UTF8Encoding(False))
            File.WriteAllText(Path.Combine(BadExtDir2, "extension.json"), "{""id"":""dup.ext"",""apiVersion"":1}", New UTF8Encoding(False))
            Dim BadExts = ForkExtensionsList(ThemeRoot)
            Check(BadExts.Count = 3, "扩展列表包含全部目录")
            Check(BadExts.Any(Function(E) E.Id = "dup.ext" AndAlso Not E.Valid AndAlso E.Errors.Any(Function(X) X.Contains("API 版本"))), "拒绝不支持的扩展 API 版本")
            Check(BadExts.Where(Function(E) E.Id = "dup.ext").All(Function(E) E.Errors.Any(Function(X) X.Contains("重复"))), "重复扩展 ID 全部标记为无效")
            Dim RunBad = ForkCliExecute("extensions", {"run-hook", "instance-ready", "--root", ThemeRoot, "--context", ContextPath}, "3.00.1.0", 430)
            Check(RunBad.Ok AndAlso RunBad.Result("matchedExtensions").Value(Of Integer)() = 1, "无效扩展不会被执行")

            Dim Cap = ForkCliExecute("capabilities", Array.Empty(Of String)(), "3.00.1.0", 430)
            Check(Cap.Result("features").Values(Of String)().Contains("theme-plugin-workflow-extensions"), "CLI capabilities 声明主题/扩展/工作流能力")
        Finally
            Directory.Delete(Root, True)
        End Try
    End Sub

    Private Sub TestDiagnose()
        Console.WriteLine("== 8. 隐私优先本地智能诊断 ==")
        Dim Root = NewTempDir()
        Try

            Dim RawText = "路径 C:\Users\alice\AppData\.minecraft\latest.log 邮箱 alice@example.com IP 192.168.1.50 UUID 123e4567-e89b-12d3-a456-426614174000 accessToken=abcd1234 Authorization: Bearer xyz.abc password: p@ss"
            Dim Count As Integer = 0
            Dim Redacted = ForkDiagnoseRedact(RawText, Count)
            Check(Redacted.Contains("<本机路径>") AndAlso Not Redacted.Contains("C:\Users\alice"), "脱敏本机路径")
            Check(Redacted.Contains("<邮箱>") AndAlso Not Redacted.Contains("alice@example.com"), "脱敏邮箱")
            Check(Redacted.Contains("<IP>") AndAlso Not Redacted.Contains("192.168.1.50"), "脱敏 IPv4")
            Check(Redacted.Contains("<UUID>") AndAlso Not Redacted.Contains("123e4567-e89b-12d3-a456-426614174000"), "脱敏 UUID")
            Check(Not Redacted.Contains("abcd1234") AndAlso Not Redacted.Contains("xyz.abc") AndAlso Not Redacted.Contains("p@ss"), "脱敏令牌与密码")
            Check(Count >= 5, "统计脱敏次数")
            Dim Count2 As Integer = 0
            Dim RedactedAgain = ForkDiagnoseRedact(Redacted, Count2)
            Check(RedactedAgain = Redacted AndAlso Count2 = 0, "脱敏输出幂等且无残留敏感项")

            Dim GameDir = Path.Combine(Root, ".minecraft")
            Dim VerDir = CreateDemoInstance(GameDir, "demo")
            WriteValidJar(Path.Combine(GameDir, "mods", "good.jar"))
            File.WriteAllBytes(Path.Combine(GameDir, "mods", "broken.jar"), Encoding.UTF8.GetBytes("not a zip"))
            Directory.CreateDirectory(Path.Combine(GameDir, "logs"))
            Dim LogText = String.Join(vbLf, {
                "[12:00:00] [main/ERROR]: java.lang.OutOfMemoryError: Java heap space",
                "[12:00:01] [main/ERROR]: Mixin apply failed for mod demo: C:\Users\alice\AppData\Roaming\.minecraft\mods\demo.jar",
                "[12:00:02] [main/WARN]: Failed to connect to 192.168.1.50 token=abcd1234 contact alice@example.com",
                "[12:00:03] [main/INFO]: Loading from C:\Users\alice\Documents\instance"
            })
            File.WriteAllText(Path.Combine(GameDir, "logs", "latest.log"), LogText, New UTF8Encoding(False))
            Directory.CreateDirectory(Path.Combine(GameDir, "crash-reports"))
            File.WriteAllText(Path.Combine(GameDir, "crash-reports", "crash-2026-12-27.txt"),
                "---- Minecraft Crash Report ----" & vbLf & "java.lang.NoClassDefFoundError: demo/Class" & vbLf & "at C:\Users\alice\game", New UTF8Encoding(False))

            Dim Report = ForkDiagnoseInstance(VerDir, GameDir)
            Check(Report.PrivacyMode = "local-only" AndAlso Not Report.NetworkUsed, "诊断声明本地离线且未联网")
            Check(Report.Status = "critical" AndAlso Report.ErrorCount >= 4, "诊断汇总为严重并包含多项错误")
            Check(Report.Findings.Any(Function(F) F.Code = "LOG_MEMORY"), "日志规则识别内存不足")
            Check(Report.Findings.Any(Function(F) F.Code = "LOG_MIXIN"), "日志规则识别 Mixin 失败")
            Check(Report.Findings.Any(Function(F) F.Code = "LOG_MISSING_CLASS"), "日志规则识别缺类错误")
            Check(Report.Findings.Any(Function(F) F.Code = "LOG_NETWORK"), "日志规则识别网络失败")
            Check(Report.Findings.Any(Function(F) F.Code = "CRASH_REPORT_PRESENT"), "识别最近崩溃报告")
            Check(Report.Findings.All(Function(F) Not String.IsNullOrWhiteSpace(F.Suggestion)), "每条结论均给出处理建议")
            Check(Report.LogAnalyzed AndAlso Report.LogLinesRead >= 4 AndAlso Report.LogFindings >= 4, "日志分析统计正确")
            Check(Report.ModCount >= 1, "包含 Mod 依赖图解析结果")

            Dim JsonText = Report.ToJson().ToString()
            Dim SummaryText = Report.ToSummary()
            Check(Not JsonText.Contains("C:\Users\alice") AndAlso Not SummaryText.Contains("C:\Users\alice"), "报告输出不泄露 Windows 路径")
            Check(Not JsonText.Contains("alice@example.com") AndAlso Not SummaryText.Contains("alice@example.com"), "报告输出不泄露邮箱")
            Check(Not JsonText.Contains("192.168.1.50") AndAlso Not SummaryText.Contains("192.168.1.50"), "报告输出不泄露 IP")
            Check(Not JsonText.Contains("abcd1234") AndAlso Not SummaryText.Contains("abcd1234"), "报告输出不泄露令牌")
            Check(Not JsonText.Contains(GameDir) AndAlso Not JsonText.Contains(VerDir), "报告输出不泄露实例绝对路径")
            Check(Report.RedactionCount > 0, "报告记录脱敏命中次数")
            Check(Report.ToJson()("privacyMode").ToString() = "local-only" AndAlso Not Report.ToJson()("networkUsed").Value(Of Boolean)(), "报告 JSON 声明离线隐私模式")

            Dim ExportPath = Path.Combine(Root, "diag-out", "report.json")
            Dim Cli = ForkCliExecute("diagnose", {VerDir, "--game", GameDir, "--export", ExportPath}, "3.00.1.0", 430)
            Check(Not Cli.Ok AndAlso Cli.ExitCode = 1, "CLI diagnose 对严重问题返回退出码 1")
            Check(Cli.Result("status").ToString() = "critical" AndAlso Cli.Result("findings").Count() >= 4, "CLI diagnose 输出结构化诊断结果")
            Check(Cli.Result("findings").Values(Of JObject)().Any(Function(F) F("code").ToString() = "REPORT_EXPORTED"), "CLI diagnose 标注已导出报告")
            Check(File.Exists(ExportPath), "CLI diagnose --export 写出脱敏文件")
            Dim ExportedText = File.ReadAllText(ExportPath, Encoding.UTF8)
            Dim ExportedObj = JToken.Parse(ExportedText)
            Check(ExportedObj("privacyMode").ToString() = "local-only" AndAlso Not ExportedObj("networkUsed").Value(Of Boolean)(), "导出报告为离线隐私模式")
            Check(Not ExportedText.Contains("C:\Users\alice") AndAlso Not ExportedText.Contains(GameDir) AndAlso Not ExportedText.Contains("alice@example.com"), "导出文件不包含敏感原始数据")
            Check(ForkDiagnoseExportJson(Nothing, ExportPath) = False, "导出空报告安全失败")

            Dim CleanRoot = Path.Combine(Root, "clean")
            Dim CleanGame = Path.Combine(CleanRoot, ".minecraft")
            Dim CleanVer = CreateDemoInstance(CleanGame, "clean")
            Dim CleanReport = ForkDiagnoseInstance(CleanVer, CleanGame)
            Check(CleanReport.Status = "healthy" AndAlso CleanReport.ErrorCount = 0 AndAlso CleanReport.HealthScore = 100, "健康实例诊断通过")
            Dim CleanCli = ForkCliExecute("diagnose", {CleanVer, "--game", CleanGame}, "3.00.1.0", 430)
            Check(CleanCli.Ok AndAlso CleanCli.ExitCode = 0, "CLI diagnose 对健康实例返回 0")
            Dim Scan = ForkCliExecute("diagnose-scan", {Path.Combine(CleanGame, "versions"), "--game", CleanGame}, "3.00.1.0", 430)
            Check(Scan.Ok AndAlso Scan.Result("count").Value(Of Integer)() = 1 AndAlso Scan.Result("privacyMode").ToString() = "local-only" AndAlso Scan.Result("reports").Count() = 1, "CLI diagnose-scan 批量诊断实例")

            Dim WfPath = Path.Combine(Root, "diag-workflow.json")
            File.WriteAllText(WfPath, "{""name"":""diag-flow"",""steps"":[{""id"":""d"",""command"":""diagnose"",""instance"":""{{instance}}"",""game"":""{{game}}"",""continueOnError"":true},{""id"":""cap"",""command"":""capabilities""}]}", New UTF8Encoding(False))
            Dim Ctx As New JObject()
            Ctx("instance") = VerDir
            Ctx("game") = GameDir
            Dim CtxPath = Path.Combine(Root, "diag-ctx.json")
            File.WriteAllText(CtxPath, Ctx.ToString(), New UTF8Encoding(False))
            Dim WfRun = ForkCliExecute("workflow-run", {WfPath, "--context", CtxPath}, "3.00.1.0", 430)
            Check(WfRun.Ok AndAlso WfRun.Result("steps")("d")("ok").Value(Of Boolean)() = False AndAlso WfRun.Result("steps")("cap")("ok").Value(Of Boolean)(), "工作流可调用 diagnose 且 continueOnError 生效")

            Dim Cap = ForkCliExecute("capabilities", Array.Empty(Of String)(), "3.00.1.0", 430)
            Check(Cap.Result("features").Values(Of String)().Contains("privacy-local-diagnosis"), "CLI capabilities 声明隐私本地诊断能力")
        Finally
            Directory.Delete(Root, True)
        End Try
    End Sub

    Private Sub TestCrashCare()
        Console.WriteLine("== 9. 崩溃自助修复与可选 AI 修复 ==")
        Dim Root = NewTempDir()
        Try
            Dim InstDir = Path.Combine(Root, "crash-instance")
            Directory.CreateDirectory(InstDir)
            File.WriteAllText(Path.Combine(InstDir, "crash-instance.json"), "{""id"":""crash-instance""}", New UTF8Encoding(False))
            WriteValidJar(Path.Combine(InstDir, "crash-instance.jar"), "META-INF/MANIFEST.MF")
            Directory.CreateDirectory(Path.Combine(InstDir, "mods"))
            Directory.CreateDirectory(Path.Combine(InstDir, "logs"))
            Directory.CreateDirectory(Path.Combine(InstDir, "crash-reports"))
            Directory.CreateDirectory(Path.Combine(InstDir, "saves"))
            File.WriteAllText(Path.Combine(InstDir, "saves", "world.dat"), "keep-me", New UTF8Encoding(False))
            WriteModJar(Path.Combine(InstDir, "mods", "mixconflict.jar"), "mixmod")
            WriteValidJar(Path.Combine(InstDir, "mods", "good.jar"))
            File.WriteAllBytes(Path.Combine(InstDir, "mods", "broken.jar"), Encoding.UTF8.GetBytes("not-a-zip"))
            File.WriteAllText(Path.Combine(InstDir, "options.txt"), "", New UTF8Encoding(False))
            File.WriteAllText(Path.Combine(InstDir, "options.txt.bak"), "fov:0.0" & vbLf, New UTF8Encoding(False))
            File.WriteAllText(Path.Combine(InstDir, "logs", "latest.log"), String.Join(vbLf, {
                "[12:00:00] [main/ERROR]: Mixin apply failed for mod mixmod at C:\Users\alice\AppData\.minecraft\mods\mixconflict.jar",
                "[12:00:01] [main/WARN]: contact alice@example.com token=abcd1234"
            }), New UTF8Encoding(False))
            File.WriteAllText(Path.Combine(InstDir, "crash-reports", "crash-2026-12-31.txt"),
                "---- Minecraft Crash Report ----" & vbLf & "Description: Mixin apply failed" & vbLf & "Suspected Mods: mixmod (Mix Mod)" & vbLf & "at mixmod.Class.mix(C:\Users\alice\game) alice@example.com" & vbLf & "Mod List: | mixmod | 1.0 |", New UTF8Encoding(False))

            Dim Report = ForkCrashCareAnalyzeInstance(InstDir, InstDir)
            Check(Report.CrashCategory = "mod-conflict", "自助修复用小白分类识别 Mod 冲突")
            Check(Report.SuspectMods.Contains("mixconflict.jar", StringComparer.OrdinalIgnoreCase), "从崩溃报告与 Mod 元数据锁定可疑 Mod")
            Check(Report.LocalPlan.ExecutableSteps().Any(Function(S) S.Kind = "disable-mod" AndAlso S.Target = "mixconflict.jar"), "本地方案生成一键隔离可疑 Mod 步骤")
            Check(Report.LocalPlan.ExecutableSteps().Any(Function(S) S.Kind = "restore-config"), "检测到可恢复配置备份并生成恢复步骤")
            Dim Summary = Report.ToSummary()
            Check(Summary.Contains("mixconflict.jar") AndAlso Summary.Contains("修复方案"), "摘要面向小白并列出可疑 Mod 与步骤")
            Check(Not Summary.Contains("C:\Users\alice") AndAlso Not Summary.Contains("alice@example.com"), "小白摘要不泄露本机路径与邮箱")
            Check(Report.PrivacyMode = "local-only" AndAlso Not Report.NetworkUsed, "默认保持本地离线分析")
            Dim ReportJson = Report.ToJson().ToString()
            Check(Not ReportJson.Contains("C:\Users\alice") AndAlso Not ReportJson.Contains("alice@example.com"), "崩溃自助报告 JSON 已脱敏")

            Dim ConfigPath = Path.Combine(Root, "api-config.json")
            Dim Config As New ForkCrashCareApiConfig With {
                .Enabled = True,
                .Endpoint = "https://api.example.com/v1/chat/completions",
                .Model = "test-model",
                .ApiKey = "sk-secret-123",
                .TimeoutSeconds = 25
            }
            Check(ForkCrashCareSaveConfig(Config, ConfigPath), "保存 AI 配置到指定文件")
            Dim Loaded = ForkCrashCareLoadConfig(ConfigPath)
            Check(Loaded.Enabled AndAlso Loaded.Endpoint = Config.Endpoint AndAlso Loaded.Model = "test-model" AndAlso Loaded.ApiKey = "sk-secret-123" AndAlso Loaded.TimeoutSeconds = 25, "读取 AI 配置一致")
            Check(Not ForkCrashCareConfigSummary(Loaded).Contains("sk-secret-123"), "配置摘要不显示 API Key")
            Check(ForkCrashCareValidateEndpoint("https://api.example.com/v1/chat/completions") = "", "HTTPS API 地址通过校验")
            Check(ForkCrashCareValidateEndpoint("http://api.example.com/v1/chat") <> "", "非本机 HTTP 地址被拒绝")
            Check(ForkCrashCareValidateEndpoint("http://127.0.0.1:11434/v1/chat/completions") = "", "本机 HTTP 地址允许")
            Check(ForkCrashCareValidateEndpoint("https://user:pass@example.com/v1") <> "", "拒绝带凭据的 API 地址")

            Dim Payload = ForkCrashCareBuildApiPayload(Report, InstDir, InstDir, Loaded)
            Check(Not Payload.Contains("sk-secret-123"), "API 请求体不包含 API Key")
            Check(Not Payload.Contains("alice@example.com") AndAlso Not Payload.Contains("C:\\Users\\alice"), "API 请求体已脱敏路径与邮箱")
            Dim PayloadObj = JObject.Parse(Payload)
            Check(PayloadObj("model").ToString() = "test-model" AndAlso PayloadObj("messages").Count() = 2, "API 请求体携带模型与系统/用户消息")
            Check(PayloadObj("messages")(1)("content").ToString().Contains("<本机路径>"), "发送给 API 的日志摘要包含脱敏占位符")

            Dim ApiContent As New JObject From {
                {"title", "AI 建议隔离冲突 Mod"},
                {"explanation", "mixmod 在注入时失败了，先隔离它再启动游戏。"},
                {"confidence", 88},
                {"steps", New JArray(
                    New JObject From {{"title", "隔离 mixconflict.jar"}, {"detail", "先备份再移出 mods 目录"}, {"kind", "disable-mod"}, {"target", "mixconflict.jar"}},
                    New JObject From {{"title", "路径穿越目标"}, {"kind", "disable-mod"}, {"target", "..\evil.jar"}},
                    New JObject From {{"title", "执行命令"}, {"kind", "run-command"}, {"target", "calc.exe"}},
                    New JObject From {{"title", "进入安全模式"}, {"kind", "safe-mode"}},
                    New JObject From {{"title", "恢复配置"}, {"kind", "restore-config"}}
                )},
                {"safetyNotes", New JArray("不要删除存档")}
            }
            Dim ApiResponse As New JObject From {
                {"choices", New JArray(New JObject From {{"message", New JObject From {{"content", ApiContent.ToString()}}}})}
            }
            Dim ParseErr As String = ""
            Dim ApiPlan = ForkCrashCareParseApiResponse(ApiResponse.ToString(), New List(Of String) From {"mixconflict.jar", "good.jar"}, True, ParseErr)
            Check(ApiPlan IsNot Nothing AndAlso ApiPlan.Source = "api" AndAlso ApiPlan.ExecutableSteps().Count = 3, "解析 API 方案并保留 3 个白名单动作")
            Check(ApiPlan.Steps.Count = 3, "非法或越界的 API 步骤被完全丢弃")
            Check(ApiPlan.Steps.Any(Function(S) S.Kind = "disable-mod" AndAlso S.Target = "mixconflict.jar"), "AI 方案合法 Mod 隔离动作通过")
            Check(ApiPlan.Steps.All(Function(S) Not (S.Kind = "disable-mod" AndAlso S.Target.Contains(".."))), "拒绝路径穿越的 Mod 目标")
            Check(ApiPlan.Steps.All(Function(S) S.Kind <> "run-command" AndAlso S.Kind <> "manual"), "拒绝非白名单自动操作步骤")
            Check(ApiPlan.SafetyNotes.Any(Function(N) N.Contains("已忽略")), "忽略危险动作时写入安全说明")
            Dim BadParseErr As String = ""
            Check(ForkCrashCareParseApiResponse("not json", New List(Of String), False, BadParseErr) Is Nothing AndAlso BadParseErr.Length > 0, "非法 API 响应安全失败")

            Dim Cli = ForkCliExecute("crash-care", {InstDir}, "3.00.1.0", 431)
            Check(Not Cli.Ok AndAlso Cli.Result("localPlan")("executableCount").Value(Of Integer)() >= 2, "CLI crash-care 输出本地方案并标记待处理")
            Dim CliDry = ForkCliExecute("crash-care", {InstDir, "--apply", "--dry-run"}, "3.00.1.0", 431)
            Check(CliDry.Ok AndAlso CliDry.Result("repair")("dryRun").Value(Of Boolean)() AndAlso File.Exists(Path.Combine(InstDir, "mods", "mixconflict.jar")), "CLI crash-care --apply --dry-run 只演练不修改")
            Dim CliAiConfig = Path.Combine(Root, "ai-disabled.json")
            ForkCrashCareSaveConfig(New ForkCrashCareApiConfig With {.Enabled = False, .Endpoint = "https://api.example.com/v1/chat/completions", .Model = "m"}, CliAiConfig)
            Dim CliAi = ForkCliExecute("crash-care-ai", {InstDir, "--config", CliAiConfig}, "3.00.1.0", 431)
            Check(Not CliAi.Ok AndAlso CliAi.Result("error").ToString().Contains("尚未启用"), "CLI crash-care-ai 未启用时安全失败且不联网")
            Dim Cap = ForkCliExecute("capabilities", Array.Empty(Of String)(), "3.00.1.0", 431)
            Check(Cap.Result("features").Values(Of String)().Contains("crash-care-self-repair") AndAlso Cap.Result("features").Values(Of String)().Contains("opt-in-ai-crash-repair"), "CLI capabilities 声明崩溃自助修复与可选 AI 修复能力")

            Dim Dry = ForkCrashCareApplyPlan(InstDir, InstDir, Report.LocalPlan, True)
            Check(Dry.Success AndAlso Dry.DryRun AndAlso Dry.AppliedCount >= 2 AndAlso File.Exists(Path.Combine(InstDir, "mods", "mixconflict.jar")), "演练模式展示计划且不修改文件")
            Dim Applied = ForkCrashCareApplyPlan(InstDir, InstDir, Report.LocalPlan, False)
            Check(Applied.Success AndAlso Applied.AppliedCount >= 2, "一键修复执行备份并应用方案")
            Check(Not File.Exists(Path.Combine(InstDir, "mods", "mixconflict.jar")), "疑似 Mod 已从 mods 隔离")
            Check(Directory.GetFiles(Applied.BackupDirectory, "mixconflict.jar", SearchOption.AllDirectories).Length = 1, "隔离 Mod 保存在备份目录可恢复")
            Check(File.ReadAllText(Path.Combine(InstDir, "options.txt")).StartsWith("fov:0.0"), "从 options 备份恢复配置")
            Check(File.Exists(Path.Combine(InstDir, "saves", "world.dat")) AndAlso File.ReadAllText(Path.Combine(InstDir, "saves", "world.dat")) = "keep-me", "自动修复不会删除存档")
            Check(File.Exists(Path.Combine(Applied.BackupDirectory, "crash-care-report.txt")), "生成崩溃自助修复报告")

            Dim SharedRoot = Path.Combine(Root, "shared")
            Dim SharedGame = Path.Combine(SharedRoot, ".minecraft")
            Dim SharedVer = CreateDemoInstance(SharedGame, "demo")
            WriteModJar(Path.Combine(SharedGame, "mods", "mixconflict.jar"), "mixmod")
            Dim SharedPlan As New ForkCrashCarePlan
            SharedPlan.Steps.Add(New ForkCrashCareStep With {.Kind = "disable-mod", .Target = "mixconflict.jar", .Title = "隔离"})
            Dim SharedResult = ForkCrashCareApplyPlan(SharedVer, SharedGame, SharedPlan, False)
            Check(Not SharedResult.Success AndAlso SharedResult.Warnings.Any(Function(W) W.Contains("共享游戏目录")) AndAlso File.Exists(Path.Combine(SharedGame, "mods", "mixconflict.jar")), "共享游戏目录拒绝自动改动")
        Finally
            Directory.Delete(Root, True)
        End Try
    End Sub

    Sub Main(args As String())
        Console.OutputEncoding = Encoding.UTF8
        TestTrustedUpdate()
        TestHealthCheck()
        TestManifest()
        TestMods()
        TestCli()
        TestDownload()
        TestExtensibility()
        TestDiagnose()
        TestCrashCare()
        If Failures > 0 Then
            Console.WriteLine("FAILED: " & Failures)
            Environment.Exit(1)
        End If
        Console.WriteLine("ALL TESTS PASSED")
    End Sub
End Module
