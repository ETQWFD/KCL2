Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Diagnostics

''' <summary>
''' 基岩版 / 教育版的安装与启动支持。
''' 安装包统一放在 Minecraft 根目录下的 bedrock\ 里，和 Java 版本共用同一个根目录。
''' UWP（Appx）走系统包注册，GDK / Win32 走安装器的静默安装（/DIR 指到 bedrock 子目录）。
''' </summary>
Public Module ModBedrock

    Public Class BedrockEntry
        Public Id As String = ""
        Public Name As String = ""
        Public Version As String = ""
        ''' <summary>GDK / UWP / Win32。</summary>
        Public BuildType As String = ""
        ''' <summary>exe / appx。</summary>
        Public PackageType As String = ""
        Public SizeText As String = ""
        Public DateText As String = ""
        Public Arch As String = "x64"
        Public Md5 As String = ""
        ''' <summary>微软分发包服务的更新标识（GetExtendedUpdateInfo2 用）。</summary>
        Public UpdateId As String = ""
        ''' <summary>UWP 的包族名，例如 Microsoft.MinecraftUWP_8wekyb3d8bbwe。</summary>
        Public PackageFamilyName As String = ""
        ''' <summary>UWP 的 AUMID，例如 Microsoft.MinecraftUWP_8wekyb3d8bbwe!App。</summary>
        Public AppUserModelId As String = ""
        ''' <summary>优先查找的可执行文件名。</summary>
        Public ExpectedExe As String = ""
        Public Note As String = ""
    End Class

''' summary
''' 可安装的条目。版本信息与更新标识取自 MCAPPX 公开数据源（mcappx.com），
''' 安装包本体一律由微软分发包服务解析，来源是微软官方 CDN。
''' /summary
    Public Function Entries() As List(Of BedrockEntry)
        Dim L As New List(Of BedrockEntry)

        L.Add(New BedrockEntry With {
            .Id = "bedrock-121114-x64", .Name = "基岩版 1.21.114（64 位）", .Version = "1.21.114",
            .BuildType = "UWP", .PackageType = "appx", .SizeText = "886.76 MB", .DateText = "2025-10-16",
            .Arch = "x64", .Md5 = "b181ac1d6608e5cf6049518cd9701a7e",
            .UpdateId = "3738c248-0603-4560-abf4-fdd66e7cd852",
            .PackageFamilyName = "Microsoft.MinecraftUWP_8wekyb3d8bbwe",
            .AppUserModelId = "Microsoft.MinecraftUWP_8wekyb3d8bbwe!App",
            .Note = "从微软官方分发源取包并本地注册，不经过 Microsoft Store；游玩仍需要拥有该游戏的微软账号。"})

        L.Add(New BedrockEntry With {
            .Id = "bedrock-121114-x86", .Name = "基岩版 1.21.114（32 位）", .Version = "1.21.114",
            .BuildType = "UWP", .PackageType = "appx", .SizeText = "859.82 MB", .DateText = "2025-10-16",
            .Arch = "x86", .Md5 = "75664f682c4dceda7f498d1827ac9249",
            .UpdateId = "9b928164-b915-48a7-a958-afc6e7cbc02f",
            .PackageFamilyName = "Microsoft.MinecraftUWP_8wekyb3d8bbwe",
            .AppUserModelId = "Microsoft.MinecraftUWP_8wekyb3d8bbwe!App",
            .Note = "只有 32 位系统才需要这一份；64 位系统请用上一张卡。"})

        L.Add(New BedrockEntry With {
            .Id = "edu-2633-uwp", .Name = "教育版 26.33", .Version = "26.33",
            .BuildType = "UWP", .PackageType = "appx", .SizeText = "1.18 GB", .DateText = "2026-10-28",
            .Arch = "x64", .Md5 = "",
            .UpdateId = "33fde01a-69b0-41f5-a91a-8dc6ee2c0320",
            .PackageFamilyName = "Microsoft.MinecraftEducationEdition_8wekyb3d8bbwe",
            .AppUserModelId = "Microsoft.MinecraftEducationEdition_8wekyb3d8bbwe!App",
            .Note = "完整功能需要学校或机构的教育账号。"})

        Return L
    End Function

    ''' <summary>基岩版根目录，和 Java 版本共用 McFolderSelected。</summary>
    Public ReadOnly Property BedrockRoot As String
        Get
            Return McFolderSelected & "bedrock\"
        End Get
    End Property

    Public Function EntryFolder(Entry As BedrockEntry) As String
        Return BedrockRoot & Entry.Id & "\"
    End Function

    ''' <summary>在条目目录里找已下载的安装包。</summary>
    Public Function FindPackage(Entry As BedrockEntry) As String
        Dim Folder As String = EntryFolder(Entry)
        If Not Directory.Exists(Folder) Then Return Nothing
        Try
            Dim Pattern As String = If(Entry.PackageType = "appx", "*.appx", "*.exe")
            Dim Files = Directory.GetFiles(Folder, Pattern)
            If Entry.PackageType <> "appx" Then
                ' 装完之后目录里会多出 unins000.exe 之类，别把卸载器当安装包
                Files = Files.Where(Function(F) Not Path.GetFileName(F).ToLowerInvariant().StartsWith("unins") AndAlso New FileInfo(F).Length > 10 * 1024 * 1024).ToArray()
            End If
            If Files.Length = 0 AndAlso Entry.PackageType = "appx" Then Files = Directory.GetFiles(Folder, "*.msix")
            If Files.Length = 0 Then Return Nothing
            Array.Sort(Files, Function(A, B) File.GetLastWriteTimeUtc(B).CompareTo(File.GetLastWriteTimeUtc(A)))
            Return Files(0)
        Catch
            Return Nothing
        End Try
    End Function

    ''' <summary>在安装目录里找游戏可执行文件。</summary>
    Public Function FindGameExe(Entry As BedrockEntry) As String
        Dim Folder As String = EntryFolder(Entry)
        If Not Directory.Exists(Folder) Then Return Nothing
        Dim Preferred As String = Folder & Entry.ExpectedExe
        If Entry.ExpectedExe <> "" AndAlso File.Exists(Preferred) Then Return Preferred
        Try
            For Each F As String In Directory.GetFiles(Folder, "*.exe", SearchOption.AllDirectories)
                Dim N As String = Path.GetFileName(F).ToLowerInvariant()
                If N.StartsWith("unins") OrElse N.Contains("installer") OrElse N.Contains("setup") OrElse N.Contains("vcredist") OrElse N.Contains("gameinput") Then Continue For
                If N.Contains("minecraft") Then Return F
            Next
        Catch
        End Try
        ' 兜底：安装器没按 /DIR 落地时，去系统默认位置找一次
        For Each Root As String In {Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) & "\Programs"}
            Try
                If Not Directory.Exists(Root) Then Continue For
                For Each D As String In Directory.GetDirectories(Root)
                    If Not Path.GetFileName(D).ToLowerInvariant().Contains("minecraft") Then Continue For
                    Dim F As String = Path.Combine(D, "Minecraft.Windows.exe")
                    If File.Exists(F) Then Return F
                Next
            Catch
            End Try
        Next
        Return Nothing
    End Function

    ''' <summary>查询 UWP 包是否已安装，返回版本号；未安装返回空字符串。</summary>
    Public Function GetUwpVersionCached(PackageFamilyName As String) As String
        If PackageFamilyName = "" Then Return ""
        If UwpVersionCache.ContainsKey(PackageFamilyName) Then Return UwpVersionCache(PackageFamilyName)
        Dim V As String = GetUwpVersion(PackageFamilyName)
        UwpVersionCache(PackageFamilyName) = V
        Return V
    End Function

    Public Function GetUwpVersion(PackageFamilyName As String) As String
        If String.IsNullOrWhiteSpace(PackageFamilyName) Then Return ""
        Try
            Dim Cmd As String = "(Get-AppxPackage -Name '" & PackageFamilyName.Split("_"c)(0) & "' | Select-Object -First 1).Version"
            Dim Psi As New ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -Command """ & Cmd & """") With {
                .UseShellExecute = False, .CreateNoWindow = True,
                .RedirectStandardOutput = True, .RedirectStandardError = True}
            Using P As Process = Process.Start(Psi)
                Dim Out As String = P.StandardOutput.ReadToEnd()
                P.WaitForExit(8000)
                Return Out.Trim()
            End Using
        Catch
            Return ""
        End Try
    End Function

    Private ReadOnly UwpVersionCache As New Dictionary(Of String, String)

    ''' <summary>安装 / 卸载后清空缓存，让下一次检测拿到真实状态。</summary>
    Public Sub InvalidateCache()
        UwpVersionCache.Clear()
    End Sub

    ''' <summary>最近一次解析失败的原因，给界面显示用。</summary>
    Public LastResolveError As String = ""

    ''' <summary>把更新标识交给微软分发包服务，换回微软 CDN 上的真实下载地址。</summary>
    Public Function ResolveOfficialUrl(UpdateId As String) As String
        If String.IsNullOrWhiteSpace(UpdateId) Then Return ""
        LastResolveError = ""
        ' 分发包服务有两个入口，先用 cr，失败再换备用主机重试一次。
        Dim Hosts As String() = {"fe3cr.delivery.mp.microsoft.com", "fe3.delivery.mp.microsoft.com"}
        For Each Host As String In Hosts
            Dim Endpoint As String = "https://" & Host & "/ClientWebService/client.asmx/secured"
            Dim Soap As String = "<Envelope xmlns=""http://www.w3.org/2003/05/soap-envelope"" xmlns:a=""http://www.w3.org/2005/08/addressing"" xmlns:u=""http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd"">" &
                "<Header><a:Action mustUnderstand=""1"">http://www.microsoft.com/SoftwareDistribution/Server/ClientWebService/GetExtendedUpdateInfo2</a:Action>" &
                "<a:To mustUnderstand=""1"">" & Endpoint & "</a:To>" &
                "<Security mustUnderstand=""1"" xmlns=""http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd"">" &
                "<WindowsUpdateTicketsToken xmlns=""http://schemas.microsoft.com/msus/2014/10/WindowsUpdateAuthorization"" u:id=""ClientMSA""></WindowsUpdateTicketsToken></Security></Header>" &
                "<Body><GetExtendedUpdateInfo2 xmlns=""http://www.microsoft.com/SoftwareDistribution/Server/ClientWebService"">" &
                "<updateIDs><UpdateIdentity><UpdateID>" & UpdateId & "</UpdateID><RevisionNumber>1</RevisionNumber></UpdateIdentity></updateIDs>" &
                "<infoTypes><XmlUpdateFragmentType>FileUrl</XmlUpdateFragmentType></infoTypes>" &
                "<deviceAttributes>FlightRing=RP;</deviceAttributes></GetExtendedUpdateInfo2></Body></Envelope>"
            Try
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12
                Dim Req As HttpWebRequest = CType(WebRequest.Create(Endpoint), HttpWebRequest)
                Req.Method = "POST"
                Req.ContentType = "application/soap+xml; charset=utf-8"
                ' 分发包服务对没有 UA 的请求会直接回 400，按 Windows 更新客户端的标识发。
                Req.UserAgent = "Windows-Update-Agent/10.0.10011.16384 Client-Protocol/2.31"
                Req.Timeout = 30000
                Req.ReadWriteTimeout = 30000
                Req.Proxy = Nothing
                Dim Payload As Byte() = Encoding.UTF8.GetBytes(Soap)
                Req.ContentLength = Payload.Length
                Using ReqStream As Stream = Req.GetRequestStream()
                    ReqStream.Write(Payload, 0, Payload.Length)
                End Using
                Dim Body As String
                Using Resp As HttpWebResponse = CType(Req.GetResponse(), HttpWebResponse)
                    Using Reader As New StreamReader(Resp.GetResponseStream(), Encoding.UTF8)
                        Body = Reader.ReadToEnd()
                    End Using
                End Using
                For Each M As Match In Regex.Matches(Body, "<Url>(.*?)</Url>")
                    Dim U As String = M.Groups(1).Value.Replace("&amp;", "&")
                    ' 长度 99 的那条是 blockmap，真正的安装包地址不是它。
                    If U.Length <> 99 Then Return U
                Next
                LastResolveError = "分发服务没有返回这个版本的下载地址"
            Catch Ex As Exception
                LastResolveError = Ex.Message
            End Try
        Next
        Return ""
    End Function

    ''' <summary>把安装包下载到条目目录，Progress 收到 0 到 1 之间的进度。</summary>
    Public Function DownloadPackage(Entry As BedrockEntry, Url As String, Progress As Action(Of Double), ByRef ErrMsg As String) As String
        ErrMsg = ""
        Try
            Dim Folder As String = EntryFolder(Entry)
            Directory.CreateDirectory(Folder)
            Dim Target As String = Path.Combine(Folder, Entry.Id & ".appx")
            Dim Temp As String = Target & ".part"
            If File.Exists(Temp) Then File.Delete(Temp)
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12
            Dim Req As HttpWebRequest = CType(WebRequest.Create(Url), HttpWebRequest)
            Req.Timeout = 30000
            Req.ReadWriteTimeout = 30000
            Req.Proxy = Nothing
            Req.UserAgent = "KCL2"
            Using Resp As HttpWebResponse = CType(Req.GetResponse(), HttpWebResponse)
                Dim Total As Long = Resp.ContentLength
                Using Remote As Stream = Resp.GetResponseStream()
                    Using Local As New FileStream(Temp, FileMode.Create, FileAccess.Write, FileShare.None, 8192, True)
                        Dim Buf(8191) As Byte
                        Dim N As Integer
                        Dim Got As Long = 0
                        Dim LastPct As Integer = -1
                        Do
                            N = Remote.Read(Buf, 0, Buf.Length)
                            If N <= 0 Then Exit Do
                            Local.Write(Buf, 0, N)
                            Got += N
                            If Total > 0 AndAlso Progress IsNot Nothing Then
                                Dim Pct As Integer = CInt(Got * 100 / Total)
                                If Pct <> LastPct Then
                                    LastPct = Pct
                                    Progress(Pct / 100.0)
                                End If
                            End If
                        Loop
                    End Using
                End Using
            End Using
            If File.Exists(Target) Then File.Delete(Target)
            File.Move(Temp, Target)
            Return Target
        Catch Ex As Exception
            ErrMsg = "下载失败：" & Ex.Message
            Return ""
        End Try
    End Function

    ''' <summary>一键下载并安装，走微软官方分发源。</summary>
    Public Function DownloadAndInstall(Entry As BedrockEntry, Progress As Action(Of Double)) As String
        InvalidateCache()
        Dim Url As String = ResolveOfficialUrl(Entry.UpdateId)
        If Url = "" Then
            Return "没能从微软分发包服务取到下载地址" & If(LastResolveError = "", "。", "（" & LastResolveError & "）。") &
                "这个更新标识可能已失效，也可能本机网络连不上分发服务。可以先用「导入安装包」选本机已有的官方安装包。"
        End If
        Dim ErrMsg As String = ""
        Dim Pkg As String = DownloadPackage(Entry, Url, Progress, ErrMsg)
        If Pkg = "" Then Return If(ErrMsg = "", "下载失败。", ErrMsg)
        Return InstallPackage(Entry, Pkg)
    End Function

    Public Function IsInstalled(Entry As BedrockEntry) As Boolean
        If Entry.PackageType = "appx" Then Return GetUwpVersionCached(Entry.PackageFamilyName) <> ""
        Return FindGameExe(Entry) IsNot Nothing
    End Function

    ''' <summary>用 Appx 安装（不对商店做任何改动，只是本地包注册）。</summary>
    Public Function InstallAppx(PackagePath As String) As String
        Try
            Dim Cmd As String = "Add-AppxPackage -Path '" & PackagePath.Replace("'", "''") & "' -ForceApplicationShutdown -ErrorAction Stop"
            Dim Psi As New ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -Command """ & Cmd & """") With {
                .UseShellExecute = False, .CreateNoWindow = True,
                .RedirectStandardOutput = True, .RedirectStandardError = True}
            Using P As Process = Process.Start(Psi)
                Dim ErrText As String = P.StandardError.ReadToEnd()
                P.WaitForExit()
                If P.ExitCode = 0 Then Return ""
                Return "Appx 安装失败：" & ErrText.Trim()
            End Using
        Catch Ex As Exception
            Return "Appx 安装失败：" & Ex.Message
        End Try
    End Function

    ''' <summary>执行安装器的静默安装，把游戏装到 bedrock 子目录。</summary>
    Public Function InstallExe(Entry As BedrockEntry, InstallerPath As String) As String
        Dim Target As String = EntryFolder(Entry).TrimEnd("\"c)
        Directory.CreateDirectory(Target)
        Try
            ' mcappx 的 GDK / Win32 安装器基于 Inno Setup，支持 /VERYSILENT 与 /DIR
            Dim Args As String = "/VERYSILENT /DIR=""" & Target & """ /NORESTART /LOG=""" & Target & "\install.log"""
            Dim Psi As New ProcessStartInfo(InstallerPath, Args) With {
                .UseShellExecute = False, .WorkingDirectory = Path.GetDirectoryName(InstallerPath)}
            Using P As Process = Process.Start(Psi)
                P.WaitForExit()
                If P.ExitCode = 0 Then Return ""
                Return "安装器返回错误码 " & P.ExitCode & "，详见 " & Target & "\install.log"
            End Using
        Catch Ex As Exception
            Return "安装失败：" & Ex.Message
        End Try
    End Function

    ''' <summary>按扩展名分派安装。</summary>
    Public Function InstallPackage(Entry As BedrockEntry, PackagePath As String) As String
        If Not File.Exists(PackagePath) Then Return "文件不存在：" & PackagePath
        InvalidateCache()
        Dim Ext As String = Path.GetExtension(PackagePath).ToLowerInvariant()
        Select Case Ext
            Case ".appx", ".appxbundle", ".msix", ".msixbundle"
                Return InstallAppx(PackagePath)
            Case ".exe"
                Dim Err As String = InstallExe(Entry, PackagePath)
                If Err = "" AndAlso FindGameExe(Entry) = "" Then
                    Hint("安装器已完成，但 bedrock 目录里没找到游戏主程序，可能装进了系统默认位置；点「启动」会让 KCL 再找一次。", HintType.Blue)
                End If
                Return Err
            Case ".msixvc"
                Return "msixvc 需要 GDK 安装器才能展开，KCL 不内置这条通道；请改用 UWP 版本，或用「导入安装包」。"
            Case Else
                Return "不支持的安装包格式：" & Ext
        End Select
    End Function

    ''' <summary>启动游戏。</summary>
    Public Function Launch(Entry As BedrockEntry) As String
        Try
            If Entry.PackageType = "appx" Then
                If GetUwpVersion(Entry.PackageFamilyName) = "" Then Return "还没有安装，先安装 Appx。"
                Process.Start(New ProcessStartInfo("explorer.exe", "shell:AppsFolder\" & Entry.AppUserModelId) With {.UseShellExecute = True})
                Return ""
            End If
            Dim Exe As String = FindGameExe(Entry)
            If Exe Is Nothing Then Return "没有找到游戏可执行文件，可能还没安装完成。"
            Process.Start(New ProcessStartInfo(Exe) With {.WorkingDirectory = Path.GetDirectoryName(Exe), .UseShellExecute = True})
            Return ""
        Catch Ex As Exception
            Return "启动失败：" & Ex.Message
        End Try
    End Function

    ''' <summary>卸载 UWP 包（exe 版只提示手动删除目录）。</summary>
    Public Function Uninstall(Entry As BedrockEntry) As String
        Try
            If Entry.PackageType = "appx" Then
                Dim Cmd As String = "Get-AppxPackage -Name '" & Entry.PackageFamilyName.Split("_"c)(0) & "' | Remove-AppxPackage -ErrorAction Stop"
                Dim Psi As New ProcessStartInfo("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -Command """ & Cmd & """") With {
                    .UseShellExecute = False, .CreateNoWindow = True,
                    .RedirectStandardError = True}
                Using P As Process = Process.Start(Psi)
                    Dim ErrText As String = P.StandardError.ReadToEnd()
                    P.WaitForExit()
                    InvalidateCache()
                    If P.ExitCode = 0 Then Return ""
                    Return "卸载失败：" & ErrText.Trim()
                End Using
            End If
            ' exe 版（GDK / Win32）是用 Inno Setup 装进 bedrock 的，目录里有 unins*.exe 就走它自带的卸载
            Dim Folder As String = EntryFolder(Entry)
            Dim Unins As String = ""
            If Directory.Exists(Folder) Then
                Dim Found As String() = Directory.GetFiles(Folder, "unins*.exe")
                If Found.Length > 0 Then Unins = Found(0)
            End If
            If Unins <> "" Then
                Dim P As Process = Process.Start(New ProcessStartInfo(Unins, "/VERYSILENT /NORESTART") With {
                    .UseShellExecute = False, .WorkingDirectory = Folder})
                P.WaitForExit(60000)
            Else
                Return "没有找到卸载程序，直接删除 " & Folder & " 即可。"
            End If
            InvalidateCache()
            Return ""
        Catch Ex As Exception
            Return "卸载失败：" & Ex.Message
        End Try
    End Function

    ''' <summary>打开条目目录。</summary>
    Public Sub OpenFolder(Entry As BedrockEntry)
        Try
            Dim Folder As String = EntryFolder(Entry)
            Directory.CreateDirectory(Folder)
            Process.Start(New ProcessStartInfo(Folder) With {.UseShellExecute = True})
        Catch Ex As Exception
            Hint("无法打开目录：" & Ex.Message, HintType.Red)
        End Try
    End Sub

End Module
