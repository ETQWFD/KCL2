'3D 皮肤预览窗口
'使用 WPF Viewport3D + 贴图立方体拼出完整的 Minecraft 皮肤模型，支持鼠标拖动旋转与滚轮缩放
Imports System.IO
Imports System.Windows
Imports System.Windows.Input
Imports System.Windows.Media
Imports System.Windows.Media.Imaging
Imports System.Windows.Media.Media3D
Imports System.Windows.Threading

Public Class MySkin3D

    Private ReadOnly YawRotation As New AxisAngleRotation3D(New Vector3D(0, 1, 0), -22)
    Private ReadOnly PitchRotation As New AxisAngleRotation3D(New Vector3D(1, 0, 0), -8)
    Private ReadOnly Camera3D As New PerspectiveCamera(New Point3D(0, 17, 56), New Vector3D(0, 0, -1), New Vector3D(0, 1, 0), 36)
    Private ReadOnly RotateTimer As New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(33)}
    Private IsDragging As Boolean = False
    Private DragPoint As Point
    Private SkinBitmap As BitmapSource = Nothing
    Private SkinAddress As String = ""

    Public Sub New()
        InitializeComponent()
        Viewport.Camera = Camera3D
        AddHandler RotateTimer.Tick, AddressOf RotateTimer_Tick
        AddHandler Viewport.MouseLeftButtonDown, AddressOf Viewport_MouseLeftButtonDown
        AddHandler Viewport.MouseLeftButtonUp, AddressOf Viewport_MouseLeftButtonUp
        AddHandler Viewport.MouseMove, AddressOf Viewport_MouseMove
        AddHandler Viewport.MouseWheel, AddressOf Viewport_MouseWheel
        AddHandler Me.Closed, AddressOf MySkin3D_Closed
    End Sub

    Public Sub New(SkinPath As String)
        Me.New()
        Try
            LoadSkin(SkinPath)
        Catch ex As Exception
            Logger.Warn(ex, $"3D 皮肤预览加载失败：{SkinPath}")
            Hint($"3D 皮肤预览加载失败：{ex.Message}", HintType.Red)
        End Try
    End Sub

    ''' <summary>
    ''' 供其他页面直接调用，打开指定皮肤的 3D 预览窗口。
    ''' </summary>
    Public Shared Sub ShowPreview(SkinPath As String)
        If String.IsNullOrWhiteSpace(SkinPath) Then
            Hint("皮肤尚未加载完成，请稍后再试！", HintType.Red)
            Return
        End If
        Dim Win As New MySkin3D(SkinPath)
        Win.Show()
    End Sub

    Public Sub LoadSkin(SkinPath As String)
        SkinAddress = SkinPath
        If String.IsNullOrWhiteSpace(SkinPath) Then Throw New Exception("尚未加载皮肤")
        Dim Bmp As New BitmapImage()
        Try
            Bmp.BeginInit()
            Bmp.UriSource = New Uri(SkinPath, UriKind.Absolute)
            Bmp.CacheOption = BitmapCacheOption.OnLoad
            Bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache
            Bmp.EndInit()
            Bmp.Freeze()
        Catch ex As Exception
            Throw New Exception($"读取皮肤图片失败（{ex.Message}）", ex)
        End Try
        If Bmp.PixelWidth < 32 OrElse Bmp.PixelHeight < 32 Then Throw New Exception("皮肤图片尺寸过小")
        SkinBitmap = Bmp
        BuildModel()
        ResetView()
        RotateTimer.Start()
    End Sub

#Region "构建 3D 模型"

    Private Sub BuildModel()
        Dim Model As New Model3DGroup()
        Dim SkinW As Integer = SkinBitmap.PixelWidth
        Dim SkinH As Integer = SkinBitmap.PixelHeight
        Dim Scale As Double = SkinW / 64.0
        Dim Is64x64 As Boolean = SkinH >= 64

        '检测是否为纤细手臂（Slim）皮肤：经典 4px 手臂在该区域有像素，纤细皮肤为透明
        Dim IsSlim As Boolean = False
        If Is64x64 Then
            Try
                Dim Conv As New FormatConvertedBitmap(SkinBitmap, PixelFormats.Bgra32, Nothing, 0)
                Dim Stride As Integer = Conv.PixelWidth * 4
                Dim Data(Stride * Conv.PixelHeight - 1) As Byte
                Conv.CopyPixels(Data, Stride, 0)
                IsSlim = IsRegionClear(Data, Scale, 50, 20, 54, 32)
            Catch
                IsSlim = False
            End Try
        End If

        '头部（8×8×8）
        AddFace(Model, 0, 28, 0, 8, 8, 8, 0, 8, 8, 8, 8, Scale)
        AddFace(Model, 0, 28, 0, 8, 8, 8, 1, 24, 8, 8, 8, Scale)
        AddFace(Model, 0, 28, 0, 8, 8, 8, 2, 0, 8, 8, 8, Scale)
        AddFace(Model, 0, 28, 0, 8, 8, 8, 3, 16, 8, 8, 8, Scale)
        AddFace(Model, 0, 28, 0, 8, 8, 8, 4, 8, 0, 8, 8, Scale)
        AddFace(Model, 0, 28, 0, 8, 8, 8, 5, 16, 0, 8, 8, Scale)

        '身体（8×12×4）
        AddFace(Model, 0, 18, 0, 8, 12, 4, 0, 20, 20, 8, 12, Scale)
        AddFace(Model, 0, 18, 0, 8, 12, 4, 1, 32, 20, 8, 12, Scale)
        AddFace(Model, 0, 18, 0, 8, 12, 4, 2, 16, 20, 4, 12, Scale)
        AddFace(Model, 0, 18, 0, 8, 12, 4, 3, 28, 20, 4, 12, Scale)
        AddFace(Model, 0, 18, 0, 8, 12, 4, 4, 20, 16, 8, 4, Scale)
        AddFace(Model, 0, 18, 0, 8, 12, 4, 5, 28, 16, 8, 4, Scale)

        '右臂（经典 4px / 纤细 3px）
        Dim ArmW As Double = If(IsSlim, 3, 4)
        Dim RightArmX As Double = -(4 + ArmW / 2)
        Dim LeftArmX As Double = 4 + ArmW / 2
        If IsSlim Then
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 0, 44, 20, 3, 12, Scale)
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 1, 50, 20, 3, 12, Scale)
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 2, 40, 20, 4, 12, Scale)
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 3, 47, 20, 3, 12, Scale)
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 4, 44, 16, 3, 4, Scale)
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 5, 47, 16, 3, 4, Scale)
        Else
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 0, 44, 20, 4, 12, Scale)
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 1, 52, 20, 4, 12, Scale)
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 2, 40, 20, 4, 12, Scale)
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 3, 48, 20, 4, 12, Scale)
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 4, 44, 16, 4, 4, Scale)
            AddFace(Model, RightArmX, 18, 0, ArmW, 12, 4, 5, 48, 16, 4, 4, Scale)
        End If

        '左臂（64×32 旧格式皮肤没有左臂区域，复用右臂纹理并镜像位置）
        If Is64x64 Then
            If IsSlim Then
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 0, 36, 52, 3, 12, Scale)
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 1, 42, 52, 3, 12, Scale)
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 2, 32, 52, 4, 12, Scale)
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 3, 39, 52, 3, 12, Scale)
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 4, 36, 48, 3, 4, Scale)
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 5, 39, 48, 3, 4, Scale)
            Else
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 0, 36, 52, 4, 12, Scale)
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 1, 44, 52, 4, 12, Scale)
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 2, 32, 52, 4, 12, Scale)
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 3, 40, 52, 4, 12, Scale)
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 4, 36, 48, 4, 4, Scale)
                AddFace(Model, LeftArmX, 18, 0, ArmW, 12, 4, 5, 40, 48, 4, 4, Scale)
            End If
        Else
            AddFace(Model, LeftArmX, 18, 0, 4, 12, 4, 0, 44, 20, 4, 12, Scale)
            AddFace(Model, LeftArmX, 18, 0, 4, 12, 4, 1, 52, 20, 4, 12, Scale)
            AddFace(Model, LeftArmX, 18, 0, 4, 12, 4, 2, 40, 20, 4, 12, Scale)
            AddFace(Model, LeftArmX, 18, 0, 4, 12, 4, 3, 48, 20, 4, 12, Scale)
            AddFace(Model, LeftArmX, 18, 0, 4, 12, 4, 4, 44, 16, 4, 4, Scale)
            AddFace(Model, LeftArmX, 18, 0, 4, 12, 4, 5, 48, 16, 4, 4, Scale)
        End If

        '右腿（4×12×4）
        AddFace(Model, -2, 6, 0, 4, 12, 4, 0, 4, 20, 4, 12, Scale)
        AddFace(Model, -2, 6, 0, 4, 12, 4, 1, 12, 20, 4, 12, Scale)
        AddFace(Model, -2, 6, 0, 4, 12, 4, 2, 0, 20, 4, 12, Scale)
        AddFace(Model, -2, 6, 0, 4, 12, 4, 3, 8, 20, 4, 12, Scale)
        AddFace(Model, -2, 6, 0, 4, 12, 4, 4, 4, 16, 4, 4, Scale)
        AddFace(Model, -2, 6, 0, 4, 12, 4, 5, 8, 16, 4, 4, Scale)

        '左腿
        If Is64x64 Then
            AddFace(Model, 2, 6, 0, 4, 12, 4, 0, 20, 52, 4, 12, Scale)
            AddFace(Model, 2, 6, 0, 4, 12, 4, 1, 28, 52, 4, 12, Scale)
            AddFace(Model, 2, 6, 0, 4, 12, 4, 2, 16, 52, 4, 12, Scale)
            AddFace(Model, 2, 6, 0, 4, 12, 4, 3, 24, 52, 4, 12, Scale)
            AddFace(Model, 2, 6, 0, 4, 12, 4, 4, 20, 48, 4, 4, Scale)
            AddFace(Model, 2, 6, 0, 4, 12, 4, 5, 24, 48, 4, 4, Scale)
        Else
            AddFace(Model, 2, 6, 0, 4, 12, 4, 0, 4, 20, 4, 12, Scale)
            AddFace(Model, 2, 6, 0, 4, 12, 4, 1, 12, 20, 4, 12, Scale)
            AddFace(Model, 2, 6, 0, 4, 12, 4, 2, 0, 20, 4, 12, Scale)
            AddFace(Model, 2, 6, 0, 4, 12, 4, 3, 8, 20, 4, 12, Scale)
            AddFace(Model, 2, 6, 0, 4, 12, 4, 4, 4, 16, 4, 4, Scale)
            AddFace(Model, 2, 6, 0, 4, 12, 4, 5, 8, 16, 4, 4, Scale)
        End If

        '整体变换与灯光
        Dim Transform As New Transform3DGroup()
        Transform.Children.Add(New RotateTransform3D(PitchRotation))
        Transform.Children.Add(New RotateTransform3D(YawRotation))
        Model.Transform = Transform

        Dim Lights As New Model3DGroup()
        Lights.Children.Add(New AmbientLight(Color.FromRgb(110, 110, 110)))
        Lights.Children.Add(New DirectionalLight(Colors.White, New Vector3D(-0.35, -0.4, -1)))
        Lights.Children.Add(New DirectionalLight(Color.FromRgb(180, 200, 230), New Vector3D(0.8, 0.15, -0.6)))

        Viewport.Children.Clear()
        Viewport.Children.Add(New ModelVisual3D With {.Content = Lights})
        Viewport.Children.Add(New ModelVisual3D With {.Content = Model})
    End Sub

    Private Shared Function IsRegionClear(Data() As Byte, Scale As Double, X0 As Integer, Y0 As Integer, X1 As Integer, Y1 As Integer) As Boolean
        Dim PixelW As Integer = CInt(Math.Round(64 * Scale))
        Dim SX0 As Integer = CInt(Math.Floor(X0 * Scale))
        Dim SX1 As Integer = CInt(Math.Ceiling(X1 * Scale))
        Dim SY0 As Integer = CInt(Math.Floor(Y0 * Scale))
        Dim SY1 As Integer = CInt(Math.Ceiling(Y1 * Scale))
        For Y As Integer = SY0 To SY1 - 1
            For X As Integer = SX0 To SX1 - 1
                If X < 0 OrElse Y < 0 OrElse X >= PixelW Then Continue For
                Dim Idx As Integer = (Y * PixelW + X) * 4 + 3
                If Idx < Data.Length AndAlso Data(Idx) > 8 Then Return False
            Next
        Next
        Return True
    End Function

    'Face：0=正面(+Z) 1=背面(-Z) 2=右侧(+X) 3=左侧(-X) 4=顶面(+Y) 5=底面(-Y)
    Private Sub AddFace(Group As Model3DGroup, CX As Double, CY As Double, CZ As Double, W As Double, H As Double, D As Double,
                        FaceIndex As Integer, U As Integer, V As Integer, TW As Integer, TH As Integer, Scale As Double)
        Dim SX As Integer = CInt(Math.Round(U * Scale))
        Dim SY As Integer = CInt(Math.Round(V * Scale))
        Dim SW As Integer = CInt(Math.Round(TW * Scale))
        Dim SH As Integer = CInt(Math.Round(TH * Scale))
        If SX < 0 OrElse SY < 0 OrElse SX >= SkinBitmap.PixelWidth OrElse SY >= SkinBitmap.PixelHeight Then Return
        SW = Math.Min(SW, SkinBitmap.PixelWidth - SX)
        SH = Math.Min(SH, SkinBitmap.PixelHeight - SY)
        If SW <= 0 OrElse SH <= 0 Then Return

        Dim Crop As New CroppedBitmap(SkinBitmap, New Int32Rect(SX, SY, SW, SH))
        Crop.Freeze()

        Dim Pts() As Point3D
        Select Case FaceIndex
            Case 0 '正面 +Z
                Pts = {New Point3D(CX - W / 2, CY + H / 2, CZ + D / 2), New Point3D(CX + W / 2, CY + H / 2, CZ + D / 2),
                       New Point3D(CX + W / 2, CY - H / 2, CZ + D / 2), New Point3D(CX - W / 2, CY - H / 2, CZ + D / 2)}
            Case 1 '背面 -Z
                Pts = {New Point3D(CX + W / 2, CY + H / 2, CZ - D / 2), New Point3D(CX - W / 2, CY + H / 2, CZ - D / 2),
                       New Point3D(CX - W / 2, CY - H / 2, CZ - D / 2), New Point3D(CX + W / 2, CY - H / 2, CZ - D / 2)}
            Case 2 '右侧 +X
                Pts = {New Point3D(CX + W / 2, CY + H / 2, CZ + D / 2), New Point3D(CX + W / 2, CY + H / 2, CZ - D / 2),
                       New Point3D(CX + W / 2, CY - H / 2, CZ - D / 2), New Point3D(CX + W / 2, CY - H / 2, CZ + D / 2)}
            Case 3 '左侧 -X
                Pts = {New Point3D(CX - W / 2, CY + H / 2, CZ - D / 2), New Point3D(CX - W / 2, CY + H / 2, CZ + D / 2),
                       New Point3D(CX - W / 2, CY - H / 2, CZ + D / 2), New Point3D(CX - W / 2, CY - H / 2, CZ - D / 2)}
            Case 4 '顶面 +Y
                Pts = {New Point3D(CX - W / 2, CY + H / 2, CZ - D / 2), New Point3D(CX + W / 2, CY + H / 2, CZ - D / 2),
                       New Point3D(CX + W / 2, CY + H / 2, CZ + D / 2), New Point3D(CX - W / 2, CY + H / 2, CZ + D / 2)}
            Case Else '底面 -Y
                Pts = {New Point3D(CX - W / 2, CY - H / 2, CZ + D / 2), New Point3D(CX + W / 2, CY - H / 2, CZ + D / 2),
                       New Point3D(CX + W / 2, CY - H / 2, CZ - D / 2), New Point3D(CX - W / 2, CY - H / 2, CZ - D / 2)}
        End Select

        Dim Mesh As New MeshGeometry3D()
        Mesh.Positions = New Point3DCollection(Pts)
        Mesh.TriangleIndices = New Int32Collection({0, 1, 2, 0, 2, 3})
        Mesh.TextureCoordinates = New PointCollection({New Point(0, 0), New Point(1, 0), New Point(1, 1), New Point(0, 1)})

        Dim Brush As New ImageBrush(Crop) With {.Stretch = Stretch.Fill}
        Dim Mat As New DiffuseMaterial(Brush) With {.AmbientColor = Color.FromRgb(95, 95, 95)}
        Dim Part As New GeometryModel3D(Mesh, Mat) With {.BackMaterial = Mat}
        Group.Children.Add(Part)
    End Sub

#End Region

#Region "视角交互"

    Public Sub ResetView()
        YawRotation.Angle = -22
        PitchRotation.Angle = -8
        Camera3D.Position = New Point3D(0, 17, 56)
    End Sub

    Private Sub RotateTimer_Tick(sender As Object, e As EventArgs)
        If IsDragging Then Return
        YawRotation.Angle += 0.35
        If YawRotation.Angle > 360 Then YawRotation.Angle -= 360
    End Sub

    Private Sub Viewport_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs)
        IsDragging = True
        DragPoint = e.GetPosition(Viewport)
        Viewport.CaptureMouse()
    End Sub

    Private Sub Viewport_MouseLeftButtonUp(sender As Object, e As MouseButtonEventArgs)
        IsDragging = False
        Viewport.ReleaseMouseCapture()
    End Sub

    Private Sub Viewport_MouseMove(sender As Object, e As MouseEventArgs)
        If Not IsDragging Then Return
        Dim P As Point = e.GetPosition(Viewport)
        YawRotation.Angle += (P.X - DragPoint.X) * 0.65
        PitchRotation.Angle = Math.Max(-50, Math.Min(50, PitchRotation.Angle + (P.Y - DragPoint.Y) * 0.45))
        DragPoint = P
    End Sub

    Private Sub Viewport_MouseWheel(sender As Object, e As MouseWheelEventArgs)
        Dim Z As Double = Camera3D.Position.Z - e.Delta * 0.03
        Z = Math.Max(32, Math.Min(120, Z))
        Camera3D.Position = New Point3D(0, 17, Z)
    End Sub

    Private Sub BtnReset3D_Click(sender As Object, e As MouseButtonEventArgs)
        ResetView()
    End Sub

    Private Sub MySkin3D_Closed(sender As Object, e As EventArgs)
        RotateTimer.Stop()
    End Sub

#End Region

End Class