'AIangel：KCL2 内置的崩溃修复助手
'通过 OpenAI 兼容的 /chat/completions 接口调用模型，并只暴露修复 KCL2 自身所需的受限工具
Imports System.IO
Imports System.Net.Http
Imports System.Text

Public Module ModAiAngel

    '设置项键名（定义在 Settings.vb）
    Public Const KeyBaseUrl As String = "AiAngelBaseUrl"
    Public Const KeyApiKey As String = "AiAngelApiKey"
    Public Const KeyModel As String = "AiAngelModel"
    Public Const KeyAutoDiagnose As String = "AiAngelAutoDiagnose"

    Private ReadOnly AgentLock As New Object()
    Private Busy As Boolean = False
    Private Messages As JArray = Nothing
    Private LastCrashInstance As McInstance = Nothing
    Private PendingCrashContext As String = ""

    Private ReadOnly SystemPrompt As String =
        "你是「AIangel」，KCL2（Minecraft 启动器）内置的崩溃修复助手。" & vbCrLf &
        "你的唯一职责是：诊断并修复 KCL2 启动器自身、启动器配置、缓存与日志相关问题，使启动器和游戏启动恢复正常。" & vbCrLf &
        "必须遵守的规则：" & vbCrLf &
        "1. 必须先调用工具读取真实状态或日志，再根据证据下结论或执行修复，禁止凭空猜测。" & vbCrLf &
        "2. 只能通过提供的工具修改 KCL2 自身的数据（启动器设置、启动器缓存、配置备份）。禁止修改系统文件、其他软件、网络设置或游戏安装目录内的文件。" & vbCrLf &
        "3. 调用修复类工具前先简短说明将要做什么；修复后要重新调用状态或日志工具验证结果。" & vbCrLf &
        "4. 不要索要、输出密码、令牌、API Key 等敏感信息。" & vbCrLf &
        "5. 使用简体中文回答，尽量简洁，按「原因 → 已执行的修复 → 验证结果 → 后续建议」的结构回答。若工具无法解决，明确说明未解决的部分，不要编造已经修复。"
    Private ReadOnly ResettableKeys As String() =
        {"SystemDebugDelay", "SystemDebugAnim", "SystemDebugMode", "SystemSoftRender", "SystemSystemCache",
         "UiCustomType", "UiCustomPreset", "UiCustomNet", "CacheSavedPageUrl", "CacheSavedPageVersion",
         "ToolDownloadThread", "ToolDownloadSpeed", "ToolDownloadSource", "UiBackgroundBlur", "UiBackgroundSuit",
         "UiHiddenPageLink", "CrashSafeMode"}
    Private ReadOnly ConfigReadKeys As String() =
        {"UiCustomType", "UiCustomPreset", "UiCustomNet", "CacheSavedPageUrl", "CacheSavedPageVersion",
         "SystemDebugMode", "SystemDebugAnim", "SystemDebugDelay", "SystemSoftRender", "SystemSystemCache",
         "CrashSafeMode", "CrashCount", "ToolDownloadSource", "ToolDownloadThread", "ToolDownloadSpeed",
         "UiBackgroundBlur", "UiBackgroundSuit", "UiLogoType", "UiLogoText", "UiHiddenPageLink",
         KeyBaseUrl, KeyModel, KeyAutoDiagnose}

#Region "配置与状态"

    ''' <summary>是否已配置可用的 AI 接口。</summary>
    Public Function IsConfigured() As Boolean
        Try
            Dim BaseUrl As String = Settings.Get(Of String)(KeyBaseUrl).Trim()
            Dim ModelName As String = Settings.Get(Of String)(KeyModel).Trim()
            If String.IsNullOrWhiteSpace(BaseUrl) OrElse String.IsNullOrWhiteSpace(ModelName) Then Return False
            '有 API Key 直接视为已配置；无 Key 时仅允许本地/自建兼容接口，避免对默认 OpenAI 地址空跑
            Dim ApiKey As String = Settings.Get(Of String)(KeyApiKey).Trim()
            If ApiKey <> "" Then Return True
            Return Not BaseUrl.ToLower().Contains("api.openai.com")
        Catch
            Return False
        End Try
    End Function

    Public Function IsAgentBusy() As Boolean
        Return Busy
    End Function

    Private Function GetEndpoint() As String
        Dim BaseUrl As String = Settings.Get(Of String)(KeyBaseUrl).Trim().TrimEnd("/"c)
        If BaseUrl.EndsWithF("/chat/completions") Then Return BaseUrl
        Return BaseUrl & "/chat/completions"
    End Function

    Private Function BuildAuthHeaders() As String(,)
        Dim ApiKey As String = Settings.Get(Of String)(KeyApiKey).Trim()
        If ApiKey = "" Then Return Nothing
        Dim Headers(0, 1) As String
        Headers(0, 0) = "Authorization"
        Headers(0, 1) = "Bearer " & ApiKey
        Return Headers
    End Function

    Public Sub ResetConversation()
        SyncLock AgentLock
            Messages = Nothing
        End SyncLock
    End Sub

    Private Sub ResetConversationInternal()
        Messages = New JArray()
        Messages.Add(Msg("system", SystemPrompt))
    End Sub

    Private Sub EnsureConversation()
        If Messages Is Nothing Then ResetConversationInternal()
    End Sub

#End Region

#Region "游戏崩溃钩子"

    ''' <summary>由 Minecraft 监视器在检测到游戏崩溃时调用（可在任意线程）。</summary>
    Public Sub NotifyGameCrash(Instance As McInstance)
        If Instance Is Nothing Then Return
        LastCrashInstance = Instance
        RunInNewThread(
        Sub()
            Try
                Dim Context As String = CollectCrashContext(Instance)
                PendingCrashContext = Context
                RunInUi(
                Sub()
                    If FrmLaunchRight IsNot Nothing Then FrmLaunchRight.OnAiAngelGameCrashed(Context)
                End Sub)
            Catch ex As Exception
                Logger.Warn(ex, "AIangel 收集崩溃上下文失败")
            End Try
        End Sub, "AIangel Crash Context")
    End Sub

    ''' <summary>取出尚未交给界面的崩溃上下文，取出后清空。</summary>
    Public Function TakePendingCrashContext() As String
        Dim Value = PendingCrashContext
        PendingCrashContext = ""
        Return Value
    End Function

    ''' <summary>收集最近一次游戏崩溃的证据文本。</summary>
    Public Function CollectCrashContext(Instance As McInstance) As String
        Dim SB As New StringBuilder()
        If Instance Is Nothing Then Return "未提供游戏实例。"
        SB.AppendLine($"游戏实例：{Instance.Name}")
        SB.AppendLine($"实例目录：{Instance.PathIndie}")
        SB.AppendLine($"收集时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}")
        Try
            Dim CrashDir As String = Path.Combine(Instance.PathIndie, "crash-reports")
            Dim LatestReport As String = Nothing
            If Directory.Exists(CrashDir) Then
                LatestReport = Directory.GetFiles(CrashDir, "*.txt").
                    OrderByDescending(Function(f) File.GetLastWriteTimeUtc(f)).FirstOrDefault()
            End If
            SB.AppendLine()
            SB.AppendLine("===== 最新 crash-reports 报告 =====")
            If LatestReport IsNot Nothing Then
                SB.AppendLine("文件：" & LatestReport)
                SB.AppendLine(ReadTextSafe(LatestReport, 6000))
            Else
                SB.AppendLine("没有找到 crash-reports 报告。")
            End If
            Dim LatestLog As String = Path.Combine(Instance.PathIndie, "logs", "latest.log")
            SB.AppendLine()
            SB.AppendLine("===== logs\latest.log 末尾及错误行 =====")
            Dim LogText As String = ReadTextSafe(LatestLog, 20000)
            If LogText = "" Then
                SB.AppendLine("没有找到 logs\latest.log。")
            Else
                Dim ErrorLines = LogText.Split(New String() {vbCrLf, vbLf}, StringSplitOptions.None).
                    Where(Function(l) l.Contains("ERROR") OrElse l.Contains("Exception") OrElse l.Contains("Caused by") OrElse l.Contains("FATAL")).
                    TakeLast(40)
                SB.AppendLine("--- 错误关键行 ---")
                SB.AppendLine(String.Join(vbCrLf, ErrorLines))
                SB.AppendLine("--- 日志末尾 ---")
                SB.AppendLine(TailLines(LogText, 80))
            End If
        Catch ex As Exception
            SB.AppendLine("收集游戏日志失败：" & ex.Message)
        End Try
        SB.AppendLine()
        SB.AppendLine("===== KCL2 CrashReports.txt 末尾 =====")
        SB.AppendLine(ReadTailLines(Path.Combine(Paths.Base, "KCL", "CrashReports.txt"), 40))
        SB.AppendLine()
        SB.AppendLine("===== KCL2 Log1.txt 末尾 =====")
        SB.AppendLine(ReadTailLines(Path.Combine(Paths.Base, "KCL", "Log1.txt"), 50))
        Return SB.ToString()
    End Function

#End Region

#Region "AI 调用"

    Private Function Msg(Role As String, Content As String) As JObject
        Dim O As New JObject()
        O("role") = Role
        O("content") = Content
        Return O
    End Function

    Private Function PostChat(Body As JObject, Optional Timeout As Integer = 120000) As String
        Return NetRequestByClient(GetEndpoint(), HttpMethod.Post, Body.ToString(Newtonsoft.Json.Formatting.None), "application/json",
                                  "application/json", Timeout, BuildAuthHeaders(), True, Encoding.UTF8, False, False)
    End Function

    ''' <summary>测试 AI 接口连通性（后台线程执行，结果通过回调返回）。</summary>
    Public Sub TestConnection(OnResult As Action(Of String, Boolean))
        If Not IsConfigured() Then
            OnResult("请先填写接口地址与模型名称。", False)
            Return
        End If
        RunInNewThread(
        Sub()
            Try
                Dim Body As New JObject()
                Body("model") = Settings.Get(Of String)(KeyModel).Trim()
                Dim Msgs As New JArray()
                Msgs.Add(Msg("user", "请只回复两个字：正常"))
                Body("messages") = Msgs
                Body("max_tokens") = 16
                Dim Response As String = PostChat(Body, 30000)
                Dim Root As JObject = JObject.Parse(Response)
                Dim Choices = TryCast(Root("choices"), JArray)
                Dim ReplyText As String = ""
                If Choices IsNot Nothing AndAlso Choices.Count > 0 Then
                    Dim MessageObj = TryCast(Choices(0)("message"), JObject)
                    If MessageObj IsNot Nothing AndAlso MessageObj("content") IsNot Nothing AndAlso MessageObj("content").Type <> JTokenType.Null Then
                        ReplyText = MessageObj("content").ToString()
                    End If
                End If
                OnResult(If(ReplyText.Trim() = "", "连接成功，接口已响应（模型未返回文本内容）。", $"连接成功，模型回复：{ReplyText.Trim()}"), True)
            Catch ex As Exception
                OnResult("连接失败：" & ex.Message, False)
            End Try
        End Sub, "AIangel Test")
    End Sub

    ''' <summary>
    ''' 向 AIangel 发送一条消息并执行完整的工具调用循环。
    ''' 回调均在后台线程触发，调用方需自行切回 UI 线程。
    ''' </summary>
    Public Sub Ask(UserText As String, OnProgress As Action(Of String), OnReply As Action(Of String, Boolean))
        If Not IsConfigured() Then
            OnReply("尚未配置 AI 接口，请在 设置 → AI 接口 中填写接口地址与模型名称。", False)
            Return
        End If
        If Busy Then
            OnReply("AIangel 正在处理上一个请求，请稍候……", False)
            Return
        End If
        Busy = True
        RunInNewThread(
        Sub()
            Try
                SyncLock AgentLock
                    EnsureConversation()
                    If Messages.Count > 24 Then ResetConversationInternal()
                    Messages.Add(Msg("user", UserText))
                    Dim FinalText As String = ""
                    For RoundIndex As Integer = 1 To 10
                        OnProgress?.Invoke($"正在请求 AI（第 {RoundIndex} 轮）……")
                        Dim Reply As JObject = CallChat(Messages)
                        Messages.Add(Reply)
                        Dim ToolCalls = TryCast(Reply("tool_calls"), JArray)
                        If ToolCalls Is Nothing OrElse ToolCalls.Count = 0 Then
                            Dim ContentToken = Reply("content")
                            If ContentToken IsNot Nothing AndAlso ContentToken.Type <> JTokenType.Null Then FinalText = ContentToken.ToString()
                            Exit For
                        End If
                        For Each CallToken As JToken In ToolCalls
                            Dim CallObj = CType(CallToken, JObject)
                            Dim Fn = CallObj("function")
                            Dim ToolName As String = Fn("name").ToString()
                            Dim ToolId As String = CallObj("id").ToString()
                            Dim ArgsText As String = If(Fn("arguments") Is Nothing, "{}", Fn("arguments").ToString())
                            OnProgress?.Invoke($"调用工具：{ToolName}")
                            Dim Result As String
                            Try
                                Dim Args As JObject = Nothing
                                If Not String.IsNullOrWhiteSpace(ArgsText) Then Args = JObject.Parse(ArgsText)
                                Result = ExecuteTool(ToolName, Args)
                            Catch ex As Exception
                                Result = "工具执行失败：" & ex.Message
                            End Try
                            If Result.Length > 12000 Then Result = Result.Substring(0, 12000) & vbLf & "…（内容过长已截断）"
                            Dim ToolMsg As New JObject()
                            ToolMsg("role") = "tool"
                            ToolMsg("tool_call_id") = ToolId
                            ToolMsg("content") = Result
                            Messages.Add(ToolMsg)
                            OnProgress?.Invoke($"工具 {ToolName} 已返回（{Result.Length} 字符）")
                        Next
                    Next
                    If FinalText = "" Then FinalText = "AIangel 已完成工具调用，但没有返回文字总结。你可以继续追问，或查看上方工具执行记录。"
                    OnReply?.Invoke(FinalText, True)
                End SyncLock
            Catch ex As Exception
                Logger.Warn(ex, "AIangel 请求失败")
                OnReply?.Invoke("AI 请求失败：" & ex.Message, False)
            Finally
                Busy = False
            End Try
        End Sub, "AIangel Agent")
    End Sub

    Private Function CallChat(CurrentMessages As JArray) As JObject
        Dim Body As New JObject()
        Body("model") = Settings.Get(Of String)(KeyModel).Trim()
        Body("messages") = CurrentMessages.DeepClone()
        Body("tools") = BuildTools()
        Body("tool_choice") = "auto"
        Body("temperature") = 0.2
        Dim Response As String = PostChat(Body, 120000)
        Dim Root As JObject = JObject.Parse(Response)
        Dim Err = Root("error")
        If Err IsNot Nothing AndAlso Err.Type <> JTokenType.Null Then
            Dim ErrMsg = If(Err("message") IsNot Nothing, Err("message").ToString(), Err.ToString())
            Throw New Exception("接口返回错误：" & ErrMsg)
        End If
        Dim Choices = TryCast(Root("choices"), JArray)
        If Choices Is Nothing OrElse Choices.Count = 0 Then Throw New Exception("AI 返回内容缺少 choices")
        Dim MessageObj = TryCast(Choices(0)("message"), JObject)
        If MessageObj Is Nothing Then Throw New Exception("AI 返回内容缺少 message")
        Dim Result = CType(MessageObj.DeepClone(), JObject)
        If Result("role") Is Nothing Then Result("role") = "assistant"
        Return Result
    End Function

#End Region

#Region "工具定义"

    Private Function PropDef(TypeName As String, Description As String, Optional EnumValues As String() = Nothing) As JObject
        Dim P As New JObject()
        P("type") = TypeName
        P("description") = Description
        If EnumValues IsNot Nothing Then P("enum") = New JArray(EnumValues)
        Return P
    End Function

    Private Function ToolDef(Name As String, Description As String, Properties As JObject, Optional Required As String() = Nothing) As JObject
        Dim Params As New JObject()
        Params("type") = "object"
        Params("properties") = Properties
        If Required IsNot Nothing AndAlso Required.Length > 0 Then Params("required") = New JArray(Required)
        Dim Fn As New JObject()
        Fn("name") = Name
        Fn("description") = Description
        Fn("parameters") = Params
        Dim T As New JObject()
        T("type") = "function"
        T("function") = Fn
        Return T
    End Function

    Private Function BuildTools() As JArray
        Dim Tools As New JArray()

        Tools.Add(ToolDef("get_launcher_status", "获取 KCL2 启动器的当前状态：版本、构建类型、系统、路径、崩溃统计、安全模式、AI 配置等。", New JObject()))

        Dim P1 As New JObject()
        P1("file") = PropDef("string", "要读取的日志文件名，只能为 Log1.txt 或 CrashReports.txt。", {"Log1.txt", "CrashReports.txt"})
        P1("lines") = PropDef("integer", "读取末尾的行数，10 到 600，默认 200。")
        Tools.Add(ToolDef("get_launcher_logs", "读取 KCL2 启动器日志或启动器崩溃报告的末尾内容。", P1))

        Dim P2 As New JObject()
        P2("lines") = PropDef("integer", "读取末尾的行数，10 到 400，默认 200。")
        Tools.Add(ToolDef("get_game_crash_info", "读取最近一次 Minecraft 崩溃的信息：最新 crash-reports 报告、logs/latest.log 关键错误行与末尾。", P2))

        Tools.Add(ToolDef("read_launcher_config", "读取 KCL2 启动器的关键设置项（不含 API Key 等敏感信息）。", New JObject()))

        Dim P3 As New JObject()
        P3("folder") = PropDef("string", "要列出的文件夹，KCL 为启动器数据目录，Cache 为临时缓存目录。", {"KCL", "Cache"})
        Tools.Add(ToolDef("list_launcher_folder", "列出 KCL2 启动器自身数据目录或缓存目录中的文件（名称、大小、修改时间）。", P3))

        Dim P4 As New JObject()
        P4("target") = PropDef("string", "清理目标：all 为全部，http 为网络请求缓存，homepage 为主页缓存。", {"all", "http", "homepage"})
        Tools.Add(ToolDef("clear_launcher_cache", "清理 KCL2 启动器的缓存文件（HTTP 缓存、损坏的主页缓存等）。", P4))

        Dim P5 As New JObject()
        P5("key") = PropDef("string", "要重置的设置项键名，必须位于允许重置的白名单中。", ResettableKeys)
        Tools.Add(ToolDef("reset_launcher_setting", "把某个 KCL2 设置项恢复为默认值。可用键：" & String.Join(", ", ResettableKeys), P5))

        Tools.Add(ToolDef("repair_launcher_config", "一键修复 KCL2 启动器配置：先备份，再重置明显异常的设置并清理缓存。只影响 KCL2 自身。", New JObject()))

        Tools.Add(ToolDef("backup_launcher_config", "把 KCL2 启动器配置与日志备份到 KCL\Backup_时间 文件夹。", New JObject()))

        Dim P6 As New JObject()
        P6("path") = PropDef("string", "要读取的文件的路径，只允许 KCL2 数据目录下 KCL 文件夹内的 .txt/.log/.ini/.json/.bat 文件（Setup.ini 除外）。")
        Tools.Add(ToolDef("read_launcher_file", "读取 KCL2 自身目录或日志目录下的某个文本文件末尾内容。", P6, {"path"}))

        Return Tools
    End Function

#End Region

#Region "工具执行"

    Private Function GetStr(Args As JObject, Key As String, DefaultValue As String) As String
        If Args Is Nothing Then Return DefaultValue
        Dim T = Args(Key)
        If T Is Nothing OrElse T.Type = JTokenType.Null Then Return DefaultValue
        Return T.ToString()
    End Function

    Private Function GetInt(Args As JObject, Key As String, DefaultValue As Integer) As Integer
        If Args Is Nothing Then Return DefaultValue
        Dim T = Args(Key)
        If T Is Nothing OrElse T.Type = JTokenType.Null Then Return DefaultValue
        Dim V As Integer
        If Integer.TryParse(T.ToString(), V) Then Return V
        Return DefaultValue
    End Function

    Private Function ExecuteTool(ToolName As String, Args As JObject) As String
        If Args Is Nothing Then Args = New JObject()
        Select Case ToolName
            Case "get_launcher_status"
                Return ToolStatus().ToString(Newtonsoft.Json.Formatting.Indented)
            Case "get_launcher_logs"
                Return ToolLogs(Args)
            Case "get_game_crash_info"
                Return ToolGameCrashInfo(Args)
            Case "read_launcher_config"
                Return ToolReadConfig().ToString(Newtonsoft.Json.Formatting.Indented)
            Case "list_launcher_folder"
                Return ToolListFolder(Args)
            Case "clear_launcher_cache"
                Return ToolClearCache(Args)
            Case "reset_launcher_setting"
                Return ToolResetSetting(Args)
            Case "repair_launcher_config"
                Return ToolRepair()
            Case "backup_launcher_config"
                Return "已备份到：" & BackupLauncherConfigInternal()
            Case "read_launcher_file"
                Return ToolReadFile(Args)
            Case Else
                Return "未知工具：" & ToolName
        End Select
    End Function

    Private Function ToolStatus() As JObject
        Dim O As New JObject()
        O("version") = VersionBaseName
        O("versionCode") = VersionCode
        O("buildType") = BuildType.ToString()
        O("os") = Environment.OSVersion.VersionString
        O("is64BitProcess") = Environment.Is64BitProcess
        O("basePath") = Paths.Base
        O("tempPath") = PathTemp
        O("aiConfigured") = IsConfigured()
        O("endpoint") = GetEndpoint()
        O("model") = Settings.Get(Of String)(KeyModel)
        O("crashCount") = Settings.Get(Of Integer)("CrashCount")
        O("crashSafeMode") = Settings.Get(Of Boolean)("CrashSafeMode")
        O("softRender") = Settings.Get(Of Boolean)("SystemSoftRender")
        O("debugDelay") = Settings.Get(Of Boolean)("SystemDebugDelay")
        O("downloadThread") = Settings.Get(Of Integer)("ToolDownloadThread")
        O("customPageType") = Settings.Get(Of Integer)("UiCustomType")
        O("pendingCrashContext") = (PendingCrashContext <> "")
        Dim InstName As String = ""
        If LastCrashInstance IsNot Nothing Then InstName = LastCrashInstance.Name
        O("lastCrashInstance") = InstName
        O("time") = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
        Return O
    End Function

    Private Function ToolLogs(Args As JObject) As String
        Dim FileName As String = GetStr(Args, "file", "Log1.txt")
        If FileName <> "CrashReports.txt" AndAlso FileName <> "Log1.txt" Then FileName = "Log1.txt"
        Dim Lines As Integer = Math.Max(10, Math.Min(600, GetInt(Args, "lines", 200)))
        Dim FullPath As String = Path.Combine(Paths.Base, "KCL", FileName)
        Dim Text As String = ReadTailLines(FullPath, Lines)
        If Text = "" Then Return "日志文件不存在或为空：" & FullPath
        Return Text
    End Function

    Private Function ToolGameCrashInfo(Args As JObject) As String
        Dim Lines As Integer = Math.Max(10, Math.Min(400, GetInt(Args, "lines", 200)))
        Dim SB As New StringBuilder()
        Dim Inst As McInstance = LastCrashInstance
        If Inst Is Nothing Then Inst = McInstanceSelected
        If Inst Is Nothing Then
            SB.AppendLine("当前没有选中的 Minecraft 实例，无法读取游戏崩溃报告。")
        Else
            SB.AppendLine("实例：" & Inst.Name)
            SB.AppendLine("实例目录：" & Inst.PathIndie)
            Try
                Dim CrashDir As String = Path.Combine(Inst.PathIndie, "crash-reports")
                Dim LatestReport As String = Nothing
                If Directory.Exists(CrashDir) Then
                    LatestReport = Directory.GetFiles(CrashDir, "*.txt").
                        OrderByDescending(Function(f) File.GetLastWriteTimeUtc(f)).FirstOrDefault()
                End If
                SB.AppendLine()
                SB.AppendLine("===== 最新 crash-reports 报告 =====")
                If LatestReport IsNot Nothing Then
                    SB.AppendLine("文件：" & LatestReport)
                    SB.AppendLine(ReadTailLines(LatestReport, Lines))
                Else
                    SB.AppendLine("没有找到 crash-reports 报告。")
                End If
                Dim LatestLog As String = Path.Combine(Inst.PathIndie, "logs", "latest.log")
                SB.AppendLine()
                SB.AppendLine("===== logs\latest.log =====")
                Dim LogText As String = ReadTextSafe(LatestLog, 30000)
                If LogText = "" Then
                    SB.AppendLine("没有找到 logs\latest.log。")
                Else
                    Dim ErrorLines = LogText.Split(New String() {vbCrLf, vbLf}, StringSplitOptions.None).
                        Where(Function(l) l.Contains("ERROR") OrElse l.Contains("Exception") OrElse l.Contains("Caused by") OrElse l.Contains("FATAL")).
                        TakeLast(40)
                    SB.AppendLine("--- 错误关键行 ---")
                    SB.AppendLine(String.Join(vbCrLf, ErrorLines))
                    SB.AppendLine("--- 日志末尾 ---")
                    SB.AppendLine(TailLines(LogText, Lines))
                End If
            Catch ex As Exception
                SB.AppendLine("读取游戏崩溃信息失败：" & ex.Message)
            End Try
        End If
        SB.AppendLine()
        SB.AppendLine("===== KCL\CrashReports.txt 末尾 =====")
        Dim KclCrash As String = ReadTailLines(Path.Combine(Paths.Base, "KCL", "CrashReports.txt"), 40)
        SB.AppendLine(If(KclCrash = "", "（无）", KclCrash))
        Return SB.ToString()
    End Function

    Private Function ToolReadConfig() As JObject
        Dim O As New JObject()
        For Each KeyName As String In ConfigReadKeys
            Try
                Dim V = Settings.Get(KeyName)
                If V Is Nothing Then
                    O(KeyName) = JValue.CreateNull()
                Else
                    O(KeyName) = JToken.FromObject(V)
                End If
            Catch ex As Exception
                O(KeyName) = "<读取失败：" & ex.Message & ">"
            End Try
        Next
        Return O
    End Function

    Private Function ToolListFolder(Args As JObject) As String
        Dim Folder As String = GetStr(Args, "folder", "KCL").ToLower()
        Dim Dir As String
        Select Case Folder
            Case "cache"
                Dir = Path.Combine(PathTemp, "Cache")
            Case Else
                Dir = Path.Combine(Paths.Base, "KCL")
        End Select
        If Not Directory.Exists(Dir) Then Return "文件夹不存在：" & Dir
        Dim SB As New StringBuilder()
        SB.AppendLine("目录：" & Dir)
        Try
            Dim Files = Directory.GetFiles(Dir, "*", SearchOption.AllDirectories).
                OrderByDescending(Function(f) File.GetLastWriteTimeUtc(f)).Take(80)
            Dim Count As Integer = 0
            For Each F As String In Files
                Dim Info As New FileInfo(F)
                SB.AppendLine($"{Info.FullName.Substring(Dir.Length).TrimStart("\"c)} | {Info.Length} 字节 | {Info.LastWriteTime:yyyy-MM-dd HH:mm:ss}")
                Count += 1
            Next
            If Count = 0 Then SB.AppendLine("（空）")
        Catch ex As Exception
            SB.AppendLine("列出文件失败：" & ex.Message)
        End Try
        Return SB.ToString()
    End Function

    Private Function ToolClearCache(Args As JObject) As String
        Dim Target As String = GetStr(Args, "target", "all").ToLower()
        If Target <> "all" AndAlso Target <> "http" AndAlso Target <> "homepage" Then Target = "all"
        Dim Removed As Integer = 0
        If Target = "all" OrElse Target = "http" Then
            Removed += ClearFolderFiles(Path.Combine(PathTemp, "Cache", "Http"))
        End If
        If Target = "all" OrElse Target = "homepage" Then
            If SafeDeleteFile(Path.Combine(PathTemp, "Cache", "Custom.xaml")) Then Removed += 1
            Settings.Set("CacheSavedPageUrl", "")
            Settings.Set("CacheSavedPageVersion", "")
        End If
        Return $"已清理 {Removed} 个缓存文件（目标：{Target}）。主页缓存被清理后回到首页会重新加载主页。"
    End Function

    Private Function ToolResetSetting(Args As JObject) As String
        Dim KeyName As String = GetStr(Args, "key", "").Trim()
        If KeyName = "" OrElse Not ResettableKeys.Contains(KeyName) Then
            Return "不允许重置该设置项。可用键：" & String.Join(", ", ResettableKeys)
        End If
        Settings.Reset(KeyName)
        Dim NewValue As String = ""
        Try
            NewValue = Convert.ToString(Settings.Get(KeyName))
        Catch
        End Try
        Return $"已把设置 {KeyName} 重置为默认值，当前值：{NewValue}"
    End Function

    Private Function ToolRepair() As String
        Dim Actions As New List(Of String)
        Dim BackupDir As String = BackupLauncherConfigInternal()
        Actions.Add("已备份启动器配置到 " & BackupDir)
        Try
            If Settings.Get(Of Boolean)("SystemDebugDelay") Then
                Settings.Reset("SystemDebugDelay")
                Actions.Add("已关闭 系统调试延迟（SystemDebugDelay）")
            End If
        Catch
        End Try
        Try
            If Settings.Get(Of Integer)("SystemDebugAnim") > 29 Then
                Settings.Reset("SystemDebugAnim")
                Actions.Add("已重置异常的动画速度（SystemDebugAnim）")
            End If
        Catch
        End Try
        Try
            If Settings.Get(Of Integer)("ToolDownloadThread") > 100 Then
                Settings.Reset("ToolDownloadThread")
                Actions.Add("已把过高的下载线程数恢复为默认值")
            End If
        Catch
        End Try
        Try
            Dim CustomType As Integer = Settings.Get(Of Integer)("UiCustomType")
            Dim CustomNet As String = Settings.Get(Of String)("UiCustomNet")
            If CustomType < 0 OrElse CustomType > 3 OrElse (CustomType = 2 AndAlso String.IsNullOrWhiteSpace(CustomNet)) Then
                Settings.Reset("UiCustomType")
                Actions.Add("已把主页来源恢复为默认（避免损坏的自定义主页导致启动卡顿）")
            End If
        Catch
        End Try
        Dim Removed As Integer = ClearFolderFiles(Path.Combine(PathTemp, "Cache", "Http"))
        If SafeDeleteFile(Path.Combine(PathTemp, "Cache", "Custom.xaml")) Then Removed += 1
        Settings.Set("CacheSavedPageUrl", "")
        Settings.Set("CacheSavedPageVersion", "")
        Actions.Add($"已清理 {Removed} 个缓存文件")
        Return "修复完成：" & vbCrLf & "- " & String.Join(vbCrLf & "- ", Actions)
    End Function

    Private Function ToolReadFile(Args As JObject) As String
        Dim InputPath As String = GetStr(Args, "path", "").Trim()
        If InputPath = "" Then Return "缺少参数 path。"
        If InputPath.Contains("..") Then Return "路径中不允许包含 .."
        Dim FullPath As String = Path.GetFullPath(InputPath)
        Dim BaseDir As String = Path.GetFullPath(Path.Combine(Paths.Base, "KCL"))
        If Not FullPath.StartsWith(BaseDir.TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) Then
            Return "只能读取 KCL2 自身 KCL 数据目录下的文件。"
        End If
        If String.Equals(Path.GetFileName(FullPath), "Setup.ini", StringComparison.OrdinalIgnoreCase) Then
            Return "出于安全考虑，不允许读取 Setup.ini；请使用 read_launcher_config 读取白名单设置项。"
        End If
        Dim Ext As String = Path.GetExtension(FullPath).ToLower()
        If Not (Ext = ".txt" OrElse Ext = ".log" OrElse Ext = ".ini" OrElse Ext = ".json" OrElse Ext = ".bat") Then
            Return "只允许读取 .txt / .log / .ini / .json / .bat 文件。"
        End If
        If Not File.Exists(FullPath) Then Return "文件不存在：" & FullPath
        Dim Text As String = ReadTextSafe(FullPath, 20000)
        If Text = "" Then Text = "（文件为空）"
        Return $"文件：{FullPath}{vbCrLf}{Text}"
    End Function

#End Region

#Region "文件工具"

    Private Function BackupLauncherConfigInternal() As String
        Dim Dir As String = Path.Combine(Paths.Base, "KCL", "Backup_" & DateTime.Now.ToString("yyyyMMdd_HHmmss"))
        Directory.CreateDirectory(Dir)
        For Each FileName As String In {"Setup.ini", "CrashReports.txt", "Log1.txt"}
            Dim Src As String = Path.Combine(Paths.Base, "KCL", FileName)
            Try
                If File.Exists(Src) Then File.Copy(Src, Path.Combine(Dir, FileName), True)
            Catch ex As Exception
                Logger.Warn(ex, $"AIangel 备份文件失败：{FileName}")
            End Try
        Next
        Return Dir
    End Function

    Private Function ClearFolderFiles(Folder As String) As Integer
        Dim Count As Integer = 0
        If Not Directory.Exists(Folder) Then Return 0
        Try
            For Each F As String In Directory.GetFiles(Folder, "*", SearchOption.AllDirectories)
                If SafeDeleteFile(F) Then Count += 1
            Next
        Catch
        End Try
        Return Count
    End Function

    Private Function SafeDeleteFile(FullPath As String) As Boolean
        Try
            If File.Exists(FullPath) Then
                File.Delete(FullPath)
                Return True
            End If
        Catch
        End Try
        Return False
    End Function

    Private Function ReadTextSafe(FullPath As String, Optional MaxChars As Integer = 20000) As String
        Try
            If Not File.Exists(FullPath) Then Return ""
            Using Fs As New FileStream(FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                Dim Len As Long = Math.Min(Fs.Length, MaxChars)
                If Len <= 0 Then Return ""
                Fs.Seek(-Len, SeekOrigin.End)
                Using Sr As New StreamReader(Fs, Encoding.UTF8, True)
                    Return Sr.ReadToEnd()
                End Using
            End Using
        Catch ex As Exception
            Return "读取失败：" & ex.Message
        End Try
    End Function

    Private Function ReadTailLines(FullPath As String, LineCount As Integer) As String
        Dim Text As String = ReadTextSafe(FullPath, 200000)
        If Text = "" Then Return ""
        Return TailLines(Text, LineCount)
    End Function

    Private Function TailLines(Text As String, LineCount As Integer) As String
        If String.IsNullOrEmpty(Text) Then Return ""
        Dim Lines = Text.Replace(vbCrLf, vbLf).Split(ChrW(10))
        If Lines.Length <= LineCount Then Return String.Join(vbCrLf, Lines)
        Return String.Join(vbCrLf, Lines.Skip(Lines.Length - LineCount))
    End Function

    <System.Runtime.CompilerServices.Extension>
    Private Function TakeLast(Of T)(Source As IEnumerable(Of T), Count As Integer) As IEnumerable(Of T)
        If Source Is Nothing Then Return Enumerable.Empty(Of T)()
        Return Source.Skip(Math.Max(0, Source.Count() - Count))
    End Function

#End Region

End Module