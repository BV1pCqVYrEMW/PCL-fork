Imports System
Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>Fork 实验室：共享下载缓存统计。</summary>
Public Class ForkDownloadCacheStats
    Public Property Root As String = ""
    Public Property BlobCount As Integer = 0
    Public Property IndexCount As Integer = 0
    Public Property TotalBytes As Long = 0
End Class

''' <summary>Fork 实验室：下载调度任务。</summary>
Public Class ForkDownloadTask
    Public Property Id As String = ""
    Public Property Url As String = ""
    Public Property TargetPath As String = ""
    Public Property ExpectedHash As String = ""
    Public Property Priority As Integer = 0
    Public Property MaxRetries As Integer = 2
    Public Property TimeoutMs As Integer = 30000
    Public Property Success As Boolean = False
    Public Property CacheHit As Boolean = False
    Public Property Attempts As Integer = 0
    Public Property ErrorMessage As String = ""
    Public Property Bytes As Long = 0
End Class

''' <summary>Fork 实验室：下载调度批处理结果。</summary>
Public Class ForkDownloadBatchResult
    Public Property Success As Boolean = True
    Public Property Total As Integer = 0
    Public Property Succeeded As Integer = 0
    Public Property Failed As Integer = 0
    Public Property CacheHits As Integer = 0
    Public Property Fetches As Integer = 0
    Public Property ElapsedMs As Long = 0
    Public Property Tasks As New List(Of ForkDownloadTask)
End Class

''' <summary>
''' Fork 实验室：下载调度与共享缓存。
''' 共享缓存按校验哈希（或 URL）索引、按内容 SHA256 存储，下载前命中则直接复用；
''' 调度器支持优先级、并发上限、失败重试与同内容请求合并。
''' </summary>
Public Module ForkDownload

    Private ReadOnly ForkDownloadHashChars As String = "0123456789abcdef"
    Private ReadOnly ForkDownloadSync As New Object()
    Private Const ForkDownloadMaxCacheBytes As Long = 2L * 1024 * 1024 * 1024

    ''' <summary>获取 PCL 共享缓存目录。BaseCacheDirectory 为空时使用本地应用数据目录。</summary>
    Public Function ForkDownloadSharedCacheRoot(Optional BaseCacheDirectory As String = Nothing) As String
        If Not String.IsNullOrWhiteSpace(BaseCacheDirectory) Then
            Return Path.Combine(BaseCacheDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), "ForkSharedCache")
        End If
        Dim Base = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        If String.IsNullOrWhiteSpace(Base) Then Base = Path.GetTempPath()
        Return Path.Combine(Base, "PCL", "Fork", "SharedCache")
    End Function

    ''' <summary>规范化并校验 MD5/SHA1/SHA256/SHA512 哈希文本，无效时返回空字符串。</summary>
    Public Function ForkDownloadNormalizeHash(HashText As String) As String
        Dim Raw = If(HashText, "").Trim().ToLowerInvariant()
        If Raw.Length <> 32 AndAlso Raw.Length <> 40 AndAlso Raw.Length <> 64 AndAlso Raw.Length <> 128 Then Return ""
        For Each Ch In Raw
            If ForkDownloadHashChars.IndexOf(Ch) < 0 Then Return ""
        Next
        Return Raw
    End Function

    Private Function ForkDownloadBytesToHex(Bytes As Byte()) As String
        Dim Builder As New StringBuilder(Bytes.Length * 2)
        For Each B In Bytes
            Builder.Append(B.ToString("x2"))
        Next
        Return Builder.ToString()
    End Function

    ''' <summary>计算文件哈希（按期望长度自动选择 MD5/SHA1/SHA256/SHA512）。</summary>
    Public Function ForkDownloadComputeHash(FilePath As String, HashLength As Integer) As String
        If Not File.Exists(FilePath) Then Return ""
        Try
            Using Stream As FileStream = File.OpenRead(FilePath)
                Using Alg As HashAlgorithm = ForkDownloadCreateHash(HashLength)
                    If Alg Is Nothing Then Return ""
                    Return ForkDownloadBytesToHex(Alg.ComputeHash(Stream))
                End Using
            End Using
        Catch
            Return ""
        End Try
    End Function

    Private Function ForkDownloadCreateHash(HashLength As Integer) As HashAlgorithm
        Select Case HashLength
            Case 32 : Return MD5.Create()
            Case 40 : Return SHA1.Create()
            Case 64 : Return SHA256.Create()
            Case 128 : Return SHA512.Create()
            Case Else : Return Nothing
        End Select
    End Function

    Public Function ForkDownloadHashMatches(FilePath As String, ExpectedHash As String) As Boolean
        Dim Normalized = ForkDownloadNormalizeHash(ExpectedHash)
        If Normalized.Length = 0 Then Return False
        Dim Actual = ForkDownloadComputeHash(FilePath, Normalized.Length)
        Return Actual.Length > 0 AndAlso String.Equals(Actual, Normalized, StringComparison.OrdinalIgnoreCase)
    End Function

    Private Function ForkDownloadSha256Text(Text As String) As String
        Using Alg As SHA256 = SHA256.Create()
            Return ForkDownloadBytesToHex(Alg.ComputeHash(Encoding.UTF8.GetBytes(If(Text, ""))))
        End Using
    End Function

    ''' <summary>共享缓存键：优先按校验哈希归并，其次按 URL 归并。</summary>
    Public Function ForkDownloadCacheKey(Url As String, ExpectedHash As String) As String
        Dim Hash = ForkDownloadNormalizeHash(ExpectedHash)
        If Hash.Length > 0 Then Return "hash:" & Hash
        If Not String.IsNullOrWhiteSpace(Url) Then Return "url:" & Url.Trim().ToLowerInvariant()
        Return ""
    End Function

    Private Function ForkDownloadCacheBlobPath(CacheRoot As String, ContentSha256 As String) As String
        Return Path.Combine(CacheRoot, "blobs", ContentSha256 & ".bin")
    End Function

    Private Function ForkDownloadCacheIndexPath(CacheRoot As String, Key As String) As String
        Return Path.Combine(CacheRoot, "index", ForkDownloadSha256Text(Key) & ".txt")
    End Function

    ''' <summary>按最近使用时间淘汰共享缓存，确保 Blob 总大小不超过上限。</summary>
    Private Sub ForkDownloadCacheTrim(Root As String, ProtectPath As String)
        Try
            Dim BlobDir = Path.Combine(Root, "blobs")
            If Not Directory.Exists(BlobDir) Then Return
            Dim Files = New DirectoryInfo(BlobDir).GetFiles("*.bin")
            Dim Total As Long = Files.Sum(Function(F) F.Length)
            If Total <= ForkDownloadMaxCacheBytes Then Return
            For Each Item In Files.OrderBy(Function(F) F.LastWriteTimeUtc)
                If Total <= ForkDownloadMaxCacheBytes Then Exit For
                If Not String.IsNullOrWhiteSpace(ProtectPath) AndAlso String.Equals(Item.FullName, ProtectPath, StringComparison.OrdinalIgnoreCase) Then Continue For
                Try
                    Dim Length = Item.Length
                    Item.Delete()
                    Total -= Length
                Catch
                End Try
            Next
        Catch
        End Try
    End Sub

    ''' <summary>清理共享缓存中的全部 Blob 与索引，返回释放的字节数。</summary>
    Public Function ForkDownloadCacheClear(CacheRoot As String) As Long
        Dim Root = If(String.IsNullOrWhiteSpace(CacheRoot), ForkDownloadSharedCacheRoot(), CacheRoot)
        Dim Removed As Long = 0
        Try
            For Each SubName In {"blobs", "index", "pending"}
                Dim Dir = Path.Combine(Root, SubName)
                If Not Directory.Exists(Dir) Then Continue For
                For Each FilePath In Directory.GetFiles(Dir, "*", SearchOption.AllDirectories)
                    Try
                        Removed += New FileInfo(FilePath).Length
                        File.Delete(FilePath)
                    Catch
                    End Try
                Next
            Next
        Catch
        End Try
        Return Removed
    End Function

    ''' <summary>统计共享缓存占用。</summary>
    Public Function ForkDownloadGetCacheStats(CacheRoot As String) As ForkDownloadCacheStats
        Dim Root = If(String.IsNullOrWhiteSpace(CacheRoot), ForkDownloadSharedCacheRoot(), CacheRoot)
        Dim Stats As New ForkDownloadCacheStats With {.Root = Root}
        Try
            Dim BlobDir = Path.Combine(Root, "blobs")
            If Directory.Exists(BlobDir) Then
                For Each FilePath In Directory.GetFiles(BlobDir, "*.bin", SearchOption.TopDirectoryOnly)
                    Stats.BlobCount += 1
                    Try
                        Stats.TotalBytes += New FileInfo(FilePath).Length
                    Catch
                    End Try
                Next
            End If
            Dim IndexDir = Path.Combine(Root, "index")
            If Directory.Exists(IndexDir) Then
                Stats.IndexCount = Directory.GetFiles(IndexDir, "*.txt", SearchOption.TopDirectoryOnly).Length
            End If
        Catch
        End Try
        Return Stats
    End Function

    ''' <summary>查询共享缓存：命中时返回已校验的 Blob 路径，否则返回 Nothing。</summary>
    Public Function ForkDownloadCacheTryGet(CacheRoot As String, ExpectedHash As String, Optional Url As String = Nothing) As String
        Dim Root = If(String.IsNullOrWhiteSpace(CacheRoot), ForkDownloadSharedCacheRoot(), CacheRoot)
        Dim Key = ForkDownloadCacheKey(Url, ExpectedHash)
        If Key.Length = 0 Then Return Nothing
        Try
            Dim IndexPath = ForkDownloadCacheIndexPath(Root, Key)
            If Not File.Exists(IndexPath) Then Return Nothing
            Dim BlobSha = File.ReadAllText(IndexPath, Encoding.ASCII).Trim().ToLowerInvariant()
            If ForkDownloadNormalizeHash(BlobSha).Length <> 64 Then Return Nothing
            Dim BlobPath = ForkDownloadCacheBlobPath(Root, BlobSha)
            If Not File.Exists(BlobPath) Then
                ForkDownloadTryDelete(IndexPath)
                Return Nothing
            End If
            ' 内容寻址完整性校验
            If Not String.Equals(ForkDownloadComputeHash(BlobPath, 64), BlobSha, StringComparison.OrdinalIgnoreCase) Then
                ForkDownloadTryDelete(IndexPath)
                Return Nothing
            End If
            Dim Expected = ForkDownloadNormalizeHash(ExpectedHash)
            If Expected.Length > 0 Then
                If Not ForkDownloadHashMatches(BlobPath, Expected) Then Return Nothing
            End If
            Try
                File.SetLastWriteTimeUtc(BlobPath, DateTime.UtcNow)
            Catch
            End Try
            Return BlobPath
        Catch
            Return Nothing
        End Try
    End Function

    ''' <summary>将已下载并校验通过的文件写入共享缓存，返回 Blob 路径；校验失败返回 Nothing。</summary>
    Public Function ForkDownloadCacheStore(CacheRoot As String, SourceFile As String, ExpectedHash As String, Optional Url As String = Nothing) As String
        If Not File.Exists(SourceFile) Then Return Nothing
        Dim Root = If(String.IsNullOrWhiteSpace(CacheRoot), ForkDownloadSharedCacheRoot(), CacheRoot)
        Dim Expected = ForkDownloadNormalizeHash(ExpectedHash)
        Try
            If Expected.Length > 0 AndAlso Not ForkDownloadHashMatches(SourceFile, Expected) Then Return Nothing
            Dim ContentSha = ForkDownloadComputeHash(SourceFile, 64)
            If ContentSha.Length <> 64 Then Return Nothing
            Dim BlobDir = Path.Combine(Root, "blobs")
            Dim IndexDir = Path.Combine(Root, "index")
            Directory.CreateDirectory(BlobDir)
            Directory.CreateDirectory(IndexDir)
            Dim BlobPath = ForkDownloadCacheBlobPath(Root, ContentSha)
            SyncLock ForkDownloadSync
                If Not File.Exists(BlobPath) OrElse New FileInfo(BlobPath).Length <> New FileInfo(SourceFile).Length Then
                    Dim Tmp = BlobPath & "." & Guid.NewGuid().ToString("N") & ".tmp"
                    File.Copy(SourceFile, Tmp, True)
                    Try
                        If File.Exists(BlobPath) Then File.Delete(BlobPath)
                        File.Move(Tmp, BlobPath)
                    Catch
                        ForkDownloadTryDelete(Tmp)
                        If Not File.Exists(BlobPath) Then Throw
                    End Try
                End If
                Dim IndexKeys As New List(Of String)
                Dim Key = ForkDownloadCacheKey(Url, Expected)
                If Key.Length > 0 Then IndexKeys.Add(Key)
                If Not String.IsNullOrWhiteSpace(Url) Then
                    Dim UrlKey = ForkDownloadCacheKey(Url, "")
                    If UrlKey.Length > 0 AndAlso Not IndexKeys.Contains(UrlKey, StringComparer.Ordinal) Then IndexKeys.Add(UrlKey)
                End If
                For Each IndexKey In IndexKeys
                    Dim IndexPath = ForkDownloadCacheIndexPath(Root, IndexKey)
                    Dim TmpIndex = IndexPath & "." & Guid.NewGuid().ToString("N") & ".tmp"
                    File.WriteAllText(TmpIndex, ContentSha, Encoding.ASCII)
                    Try
                        If File.Exists(IndexPath) Then File.Delete(IndexPath)
                        File.Move(TmpIndex, IndexPath)
                    Catch
                        ForkDownloadTryDelete(TmpIndex)
                        If Not File.Exists(IndexPath) Then Throw
                    End Try
                Next
                Try
                    File.SetLastWriteTimeUtc(BlobPath, DateTime.UtcNow)
                Catch
                End Try
                ForkDownloadCacheTrim(Root, BlobPath)
            End SyncLock
            Return BlobPath
        Catch
            Return Nothing
        End Try
    End Function

    Private Function ForkDownloadHttpFetch(Url As String, DestFile As String, TimeoutMs As Integer) As String
        Dim Parent = Path.GetDirectoryName(DestFile)
        If Not String.IsNullOrWhiteSpace(Parent) Then Directory.CreateDirectory(Parent)
        Dim Request = DirectCast(WebRequest.Create(Url), HttpWebRequest)
        Request.Method = "GET"
        Request.Timeout = Math.Max(1000, TimeoutMs)
        Request.ReadWriteTimeout = Math.Max(1000, TimeoutMs)
        Request.AllowAutoRedirect = True
        Request.UserAgent = "PCL-Fork/3.00 (+https://github.com/BV1pCqVYrEMW/PCL-fork)"
        Try
            Request.AutomaticDecompression = DecompressionMethods.GZip Or DecompressionMethods.Deflate
        Catch
        End Try
        Using Response = DirectCast(Request.GetResponse(), HttpWebResponse)
            If Response.StatusCode <> HttpStatusCode.OK Then Throw New Exception("HTTP 状态码：" & CInt(Response.StatusCode))
            Using Input = Response.GetResponseStream()
                Using Output As FileStream = File.Create(DestFile)
                    Input.CopyTo(Output)
                End Using
            End Using
        End Using
        Return DestFile
    End Function

    ''' <summary>运行下载批处理：按优先级调度、限制并发、重试失败并使用共享缓存去重。</summary>
    Public Function ForkDownloadRunBatch(Tasks As IEnumerable(Of ForkDownloadTask),
                                         Optional MaxConcurrency As Integer = 4,
                                         Optional CacheRoot As String = Nothing,
                                         Optional Fetcher As Func(Of String, String) = Nothing,
                                         Optional RetryDelayMs As Integer = 200) As ForkDownloadBatchResult
        Dim Result As New ForkDownloadBatchResult()
        Dim Watch As Stopwatch = Stopwatch.StartNew()
        Dim TaskList = If(Tasks Is Nothing, New List(Of ForkDownloadTask), Tasks.ToList())
        Result.Total = TaskList.Count
        Result.Tasks = TaskList
        If TaskList.Count = 0 Then
            Result.ElapsedMs = Watch.ElapsedMilliseconds
            Return Result
        End If
        Dim Root = If(String.IsNullOrWhiteSpace(CacheRoot), ForkDownloadSharedCacheRoot(), CacheRoot)
        Dim PendingDir = Path.Combine(Root, "pending")
        Try
            Directory.CreateDirectory(PendingDir)
        Catch
        End Try
        Dim Concurrency = Math.Max(1, Math.Min(MaxConcurrency, 64))

        ' 按缓存键分组以合并同内容/同 URL 请求；组内按最高优先级排序
        Dim Groups As New List(Of ForkDownloadGroup)
        Dim GroupMap As New Dictionary(Of String, ForkDownloadGroup)(StringComparer.Ordinal)
        Dim Order = 0
        For Each TaskItem In TaskList
            If TaskItem Is Nothing Then Continue For
            Dim Key = ForkDownloadCacheKey(TaskItem.Url, TaskItem.ExpectedHash)
            If Key.Length = 0 Then Key = "task:" & Order
            Dim Group As ForkDownloadGroup = Nothing
            If Not GroupMap.TryGetValue(Key, Group) Then
                Group = New ForkDownloadGroup With {.Index = Order}
                GroupMap(Key) = Group
                Groups.Add(Group)
            End If
            Group.Tasks.Add(TaskItem)
            If TaskItem.Priority > Group.Priority Then Group.Priority = TaskItem.Priority
            Order += 1
        Next
        Dim OrderedGroups = Groups.OrderByDescending(Function(G) G.Priority).ThenBy(Function(G) G.Index).ToList()
        Dim Queue As New ConcurrentQueue(Of ForkDownloadGroup)(OrderedGroups)
        Dim State As New ForkDownloadBatchState()

        Dim WorkerAction As Action =
            Sub()
                Dim Group As ForkDownloadGroup = Nothing
                While Queue.TryDequeue(Group)
                    Dim GroupTasks = Group.Tasks
                    Dim FirstTask = GroupTasks(0)
                    Dim BlobPath As String = ForkDownloadCacheTryGet(Root, FirstTask.ExpectedHash, FirstTask.Url)
                    If BlobPath IsNot Nothing Then
                        ' 缓存命中：直接分发给组内全部目标
                        Dim CacheLength As Long = 0
                        CacheLength = ForkDownloadSafeLength(BlobPath)
                        For Each Item In GroupTasks
                            Try
                                If String.IsNullOrWhiteSpace(Item.TargetPath) Then Throw New Exception("目标路径为空")
                                ForkDownloadCopyAtomic(BlobPath, Item.TargetPath)
                                Item.Success = True
                                Item.CacheHit = True
                                Item.Attempts = 0
                                Item.Bytes = CacheLength
                                Item.ErrorMessage = ""
                                SyncLock State
                                    State.CacheHits += 1
                                End SyncLock
                            Catch ex As Exception
                                Item.Success = False
                                Item.ErrorMessage = ex.Message
                                SyncLock State
                                    State.Failed += 1
                                End SyncLock
                            End Try
                        Next
                        Continue While
                    End If

                    ' 网络获取（组内共享一次下载）
                    Dim MaxAttempts = Math.Max(1, GroupTasks.Max(Function(T) Math.Max(0, T.MaxRetries)) + 1)
                    Dim LastError As String = "下载失败"
                    Dim FetchedPath As String = Nothing
                    Dim AdditionalTemp As Boolean = False
                    Dim AttemptsUsed As Integer = 0
                    For Attempt = 1 To MaxAttempts
                        AttemptsUsed = Attempt
                        Try
                            If String.IsNullOrWhiteSpace(FirstTask.Url) Then Throw New Exception("下载地址为空")
                            If Fetcher IsNot Nothing Then
                                FetchedPath = Fetcher(FirstTask.Url)
                            Else
                                Dim TempFile = Path.Combine(PendingDir, Guid.NewGuid().ToString("N") & ".download")
                                FetchedPath = ForkDownloadHttpFetch(FirstTask.Url, TempFile, FirstTask.TimeoutMs)
                                AdditionalTemp = True
                            End If
                            If String.IsNullOrWhiteSpace(FetchedPath) OrElse Not File.Exists(FetchedPath) Then Throw New Exception("下载结果文件不存在")
                            If ForkDownloadNormalizeHash(FirstTask.ExpectedHash).Length > 0 AndAlso Not ForkDownloadHashMatches(FetchedPath, FirstTask.ExpectedHash) Then
                                Throw New Exception("文件校验哈希不匹配")
                            End If
                            SyncLock State
                                State.Fetches += 1
                            End SyncLock
                            LastError = ""
                            Exit For
                        Catch ex As Exception
                            LastError = ex.Message
                            FetchedPath = Nothing
                            If Attempt < MaxAttempts AndAlso RetryDelayMs > 0 Then
                                Thread.Sleep(Math.Min(3000, RetryDelayMs * (1 << Math.Min(Attempt - 1, 4))))
                            End If
                        End Try
                    Next
                    If FetchedPath Is Nothing OrElse LastError.Length > 0 Then
                        For Each Item In GroupTasks
                            Item.Success = False
                            Item.Attempts = AttemptsUsed
                            Item.ErrorMessage = LastError
                            SyncLock State
                                State.Failed += 1
                            End SyncLock
                        Next
                        Continue While
                    End If
                    Dim StoredBlob = ForkDownloadCacheStore(Root, FetchedPath, FirstTask.ExpectedHash, FirstTask.Url)
                    Dim SourcePath = If(StoredBlob IsNot Nothing, StoredBlob, FetchedPath)
                    Dim NetLength As Long = 0
                    NetLength = ForkDownloadSafeLength(SourcePath)
                    For Each Item In GroupTasks
                        Try
                            If String.IsNullOrWhiteSpace(Item.TargetPath) Then Throw New Exception("目标路径为空")
                            ForkDownloadCopyAtomic(SourcePath, Item.TargetPath)
                            Item.Success = True
                            Item.CacheHit = False
                            Item.Attempts = AttemptsUsed
                            Item.Bytes = NetLength
                            Item.ErrorMessage = ""
                        Catch ex As Exception
                            Item.Success = False
                            Item.Attempts = AttemptsUsed
                            Item.ErrorMessage = ex.Message
                            SyncLock State
                                State.Failed += 1
                            End SyncLock
                        End Try
                    Next
                    If AdditionalTemp AndAlso FetchedPath IsNot Nothing Then
                        ForkDownloadTryDelete(FetchedPath)
                    End If
                End While
            End Sub

        Dim WorkerCount = Math.Min(Concurrency, OrderedGroups.Count)
        Dim Workers As New List(Of Task)
        For i = 1 To WorkerCount
            Workers.Add(Task.Run(WorkerAction))
        Next
        Task.WaitAll(Workers.ToArray())

        Result.Fetches = State.Fetches
        Result.CacheHits = State.CacheHits
        Result.Succeeded = TaskList.Where(Function(T) T IsNot Nothing AndAlso T.Success).Count()
        Result.Failed = TaskList.Where(Function(T) T Is Nothing OrElse Not T.Success).Count()
        Result.Success = Result.Failed = 0
        Result.ElapsedMs = Watch.ElapsedMilliseconds
        Return Result
    End Function

    Private Class ForkDownloadGroup
        Public Property Priority As Integer = Integer.MinValue
        Public Property Index As Integer = 0
        Public Property Tasks As New List(Of ForkDownloadTask)
    End Class

    Private Class ForkDownloadBatchState
        Public Property CacheHits As Integer = 0
        Public Property Failed As Integer = 0
        Public Property Fetches As Integer = 0
    End Class

    Private Sub ForkDownloadTryDelete(FilePath As String)
        Try
            If Not String.IsNullOrWhiteSpace(FilePath) AndAlso File.Exists(FilePath) Then File.Delete(FilePath)
        Catch
        End Try
    End Sub

    Private Function ForkDownloadSafeLength(FilePath As String) As Long
        Try
            If File.Exists(FilePath) Then Return New FileInfo(FilePath).Length
        Catch
        End Try
        Return 0
    End Function

    Private Sub ForkDownloadCopyAtomic(SourcePath As String, TargetPath As String)
        If String.Equals(Path.GetFullPath(SourcePath), Path.GetFullPath(TargetPath), StringComparison.OrdinalIgnoreCase) Then Return
        Dim Parent = Path.GetDirectoryName(TargetPath)
        If Not String.IsNullOrWhiteSpace(Parent) Then Directory.CreateDirectory(Parent)
        Dim Tmp = TargetPath & "." & Guid.NewGuid().ToString("N") & ".tmp"
        File.Copy(SourcePath, Tmp, True)
        Try
            If File.Exists(TargetPath) Then File.Delete(TargetPath)
            File.Move(Tmp, TargetPath)
        Catch
            ForkDownloadTryDelete(Tmp)
            If Not File.Exists(TargetPath) Then Throw
        End Try
    End Sub

End Module