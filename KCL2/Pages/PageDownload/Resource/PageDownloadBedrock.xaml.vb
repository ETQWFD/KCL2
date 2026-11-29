Imports System.IO
Imports System.Diagnostics

Public Class PageDownloadBedrock

    Private Shadows IsLoaded As Boolean = False
    Private ReadOnly EntryMap As New Dictionary(Of String, ModBedrock.BedrockEntry)
    Private Busy As Boolean = False

    Private Sub PageLoaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        If IsLoaded Then Return
        IsLoaded = True

        For Each Item As ModBedrock.BedrockEntry In ModBedrock.Entries()
            EntryMap(Item.Id) = Item
        Next

        TextRoot.Text = "安装目录：" & ModBedrock.BedrockRoot
        SetMeta(Meta1, "bedrock-121114-x64")
        SetMeta(Meta2, "bedrock-121114-x86")
        SetMeta(Meta3, "edu-2633-uwp")
        RefreshStatus()
    End Sub

    Private Sub SetMeta(Block As TextBlock, Id As String)
        Dim E As ModBedrock.BedrockEntry = EntryMap(Id)
        Dim Parts As New List(Of String) From {E.Version, E.BuildType, E.Arch, E.SizeText, E.DateText}
        If E.Md5 <> "" Then Parts.Add("MD5 " & E.Md5)
        Block.Text = String.Join("  ·  ", Parts) & If(E.Note = "", "", vbCrLf & E.Note)
    End Sub

    Private Function StatusBlock(Id As String) As TextBlock
        Select Case Id
            Case "bedrock-121114-x64" : Return Status1
            Case "bedrock-121114-x86" : Return Status2
            Case "edu-2633-uwp" : Return Status3
            Case Else : Return Nothing
        End Select
    End Function

    ''' <summary>状态检测要起 PowerShell 查 UWP 包，放到后台线程做，避免切页卡顿。</summary>
    Private Sub RefreshStatus()
        If Busy Then Return
        Busy = True
        For Each E As ModBedrock.BedrockEntry In EntryMap.Values
            Dim Block As TextBlock = StatusBlock(E.Id)
            If Block IsNot Nothing Then Block.Text = "状态：检测中……"
        Next
        RunInThread(Sub()
                        Dim Texts As New Dictionary(Of String, String)
                        For Each E As ModBedrock.BedrockEntry In ModBedrock.Entries()
                            Dim Text As String
                            Dim Ver As String = ModBedrock.GetUwpVersionCached(E.PackageFamilyName)
                            Text = If(Ver <> "", "状态：已安装（系统包版本 " & Ver & "）", "状态：未安装")
                            Dim Pkg As String = ModBedrock.FindPackage(E)
                            Text &= If(Pkg = "", "；本地没有安装包", "；安装包：" & Path.GetFileName(Pkg) & "（" & Math.Round(New FileInfo(Pkg).Length / 1024.0 / 1024.0, 1) & " MB）")
                            Texts(E.Id) = Text
                        Next
                        RunInUi(Sub()
                                    For Each Pair As KeyValuePair(Of String, String) In Texts
                                        Dim Block As TextBlock = StatusBlock(Pair.Key)
                                        If Block IsNot Nothing Then Block.Text = Pair.Value
                                    Next
                                    Busy = False
                                End Sub)
                    End Sub)
    End Sub

    Private Function EntryFromSender(Sender As Object) As ModBedrock.BedrockEntry
        Dim B As FrameworkElement = TryCast(Sender, FrameworkElement)
        If B Is Nothing OrElse B.Tag Is Nothing Then Return Nothing
        Dim Id As String = B.Tag.ToString()
        If EntryMap.ContainsKey(Id) Then Return EntryMap(Id)
        Return Nothing
    End Function

    Private Sub BtnRefresh_Click(Sender As Object, Args As MouseButtonEventArgs) Handles BtnRefresh.Click
        RefreshStatus()
        Hint("状态已刷新。", HintType.Blue)
    End Sub

    Private Sub BtnOpenRoot_Click(Sender As Object, Args As MouseButtonEventArgs) Handles BtnOpenRoot.Click
        Try
            Directory.CreateDirectory(ModBedrock.BedrockRoot)
            Process.Start(New ProcessStartInfo(ModBedrock.BedrockRoot) With {.UseShellExecute = True})
        Catch Ex As Exception
            Hint("无法打开目录：" & Ex.Message, HintType.Red)
        End Try
    End Sub

    ''' <summary>从微软官方分发源下载安装包，再本地注册。</summary>
    Private Sub BtnDownload_Click(Sender As Object, Args As MouseButtonEventArgs)
        Dim E As ModBedrock.BedrockEntry = EntryFromSender(Sender)
        If E Is Nothing Then Return

        Dim Pkg As String = ModBedrock.FindPackage(E)
        If Pkg <> "" Then
            If MyMsgBox("本地已经有 " & Path.GetFileName(Pkg) & "，要重新下载并覆盖安装吗？", "重新下载", "下载", "取消") <> 1 Then Return
        ElseIf MyMsgBox("开始从微软官方分发源下载 " & E.Name & "（约 " & E.SizeText & "）？" & vbCrLf & "下载完成后会自动注册安装包，全程不经过 Microsoft Store。", "下载并安装", "开始", "取消") <> 1 Then
            Return
        End If

        Dim Block As TextBlock = StatusBlock(E.Id)
        If Block IsNot Nothing Then Block.Text = "正在解析官方下载地址……"
        Hint("正在解析 " & E.Version & " 的官方下载地址……", HintType.Blue)

        RunInThread(Sub()
                        Dim Err As String = ModBedrock.DownloadAndInstall(E, Sub(P As Double)
                                                                              RunInUi(Sub()
                                                                                          If Block IsNot Nothing Then Block.Text = "下载中：" & Math.Round(P * 100) & "%"
                                                                                      End Sub)
                                                                          End Sub)
                        RunInUi(Sub()
                                    If Err = "" Then
                                        Hint("安装完成：" & E.Name, HintType.Green)
                                    Else
                                        Hint(Err, HintType.Red)
                                    End If
                                    ModBedrock.InvalidateCache()
                                    RefreshStatus()
                                End Sub)
                    End Sub)
    End Sub

    Private Sub BtnFolder_Click(Sender As Object, Args As MouseButtonEventArgs)
        Dim E As ModBedrock.BedrockEntry = EntryFromSender(Sender)
        If E Is Nothing Then Return
        ModBedrock.OpenFolder(E)
    End Sub

    Private Sub BtnLaunch_Click(Sender As Object, Args As MouseButtonEventArgs)
        Dim E As ModBedrock.BedrockEntry = EntryFromSender(Sender)
        If E Is Nothing Then Return
        Dim Err As String = ModBedrock.Launch(E)
        If Err = "" Then Hint("已启动：" & E.Name, HintType.Green) Else Hint(Err, HintType.Red)
        RefreshStatus()
    End Sub

    Private Sub BtnUninstall_Click(Sender As Object, Args As MouseButtonEventArgs)
        Dim E As ModBedrock.BedrockEntry = EntryFromSender(Sender)
        If E Is Nothing Then Return
        If MyMsgBox("确定要卸载 " & E.Name & " 吗？", "卸载确认", "卸载", "取消") <> 1 Then Return
        Dim Err As String = ModBedrock.Uninstall(E)
        If Err = "" Then Hint("已卸载。", HintType.Green) Else Hint(Err, HintType.Red)
        RefreshStatus()
    End Sub

    Private Sub BtnImport_Click(Sender As Object, Args As MouseButtonEventArgs)
        Dim E As ModBedrock.BedrockEntry = EntryFromSender(Sender)
        If E Is Nothing Then Return
        Using Dlg As New System.Windows.Forms.OpenFileDialog
            Dlg.Title = "选择已下载的安装包"
            Dlg.Filter = "安装包|*.appx;*.appxbundle;*.msix;*.msixbundle;*.exe|所有文件|*.*"
            If Dlg.ShowDialog() <> System.Windows.Forms.DialogResult.OK Then Return
            Dim Src As String = Dlg.FileName
            Dim Folder As String = ModBedrock.EntryFolder(E)
            Dim Dst As String = Path.Combine(Folder, Path.GetFileName(Src))
            Hint("开始安装 " & E.Name & "，大包可能需要几分钟……", HintType.Blue)
            RunInThread(Sub()
                            Try
                                Directory.CreateDirectory(Folder)
                                If Not String.Equals(Path.GetFullPath(Src), Path.GetFullPath(Dst), StringComparison.OrdinalIgnoreCase) Then
                                    File.Copy(Src, Dst, True)
                                End If
                                Dim Err As String = ModBedrock.InstallPackage(E, Dst)
                                RunInUi(Sub()
                                            If Err = "" Then
                                                Hint("安装完成：" & E.Name, HintType.Green)
                                            Else
                                                Hint(Err, HintType.Red)
                                            End If
                                            RefreshStatus()
                                        End Sub)
                            Catch Ex As Exception
                                RunInUi(Sub() Hint("安装失败：" & Ex.Message, HintType.Red))
                            End Try
                        End Sub)
        End Using
    End Sub

End Class
