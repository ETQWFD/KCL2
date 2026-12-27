Imports System.Windows.Input
Imports System.Windows.Media

Public Class PageSetupAI

    Private Sub PageSetupAI_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        Static IsLoaded As Boolean = False
        If IsLoaded Then Return
        IsLoaded = True
        AniControlEnabled += 1
        Reload()
        AniControlEnabled -= 1
    End Sub

    Public Sub Reload()
        SettingService.RefreshSettings(Me)
    End Sub

    Public Sub Reset()
        Try
            SettingService.ResetSettings(Me)
            Logger.Info("已初始化 AI 接口页设置")
            Hint("已初始化 AI 接口页设置！", HintType.Green, False)
        Catch ex As Exception
            Logger.Error(ex, "初始化 AI 接口页设置失败", LogBehavior.Alert)
        End Try
        Reload()
    End Sub

    Private Sub BtnAiTest_Click(sender As Object, e As MouseButtonEventArgs)
        If ModAiAngel.IsAgentBusy() Then
            LabAiTestResult.Text = "AIangel 正在处理其他请求，请稍候再测试。"
            Return
        End If
        '先保存当前输入，避免还没失焦时测试用到旧值
        SettingService.SaveSetting(TextAiBaseUrl)
        SettingService.SaveSetting(TextAiApiKey)
        SettingService.SaveSetting(TextAiModel)
        LabAiTestResult.Text = "正在测试连接……"
        ModAiAngel.TestConnection(
            Sub(Message As String, Success As Boolean)
                RunInUi(
                Sub()
                    LabAiTestResult.Text = Message
                    LabAiTestResult.Foreground = If(Success, New SolidColorBrush(Color.FromRgb(46, 158, 91)), New SolidColorBrush(Color.FromRgb(217, 59, 59)))
                End Sub)
            End Sub)
    End Sub

    Private Sub BtnAiResetChat_Click(sender As Object, e As MouseButtonEventArgs)
        ModAiAngel.ResetConversation()
        LabAiTestResult.Text = "已清空 AIangel 的对话记录。"
    End Sub

End Class