' =========================================================================
' RozetForm.vb - Kilit acikken saat yakininda duran yuzen kilit rozeti.
' Odak calmaz (WS_EX_NOACTIVATE + ShowWithoutActivation).
' Davranis: TEK dokunus/tik -> KilitIstendi olayi (onay penceresi acar).
'   (Eski 3 sn basili tutma, dokunmatik tahtada sag tik olarak algilanip
'    calismiyordu.)
'   Suruklenirse (12px+) kilit sorusu iptal olur, rozet tasinir;
'   yalnizca BIRINCIL ekran calisma alaninda kalir (projeksiyon/
'   uzatilmis ekrana gecemez).
' Cozunurluk degisince saate yakin konuma doner.
' =========================================================================
Imports System.Drawing
Imports System.Runtime.InteropServices
Imports System.Windows.Forms

Public Class RozetForm
    Inherits Form

    Public Event KilitIstendi()

    Private Const SURUKLE_ESIK_PX As Integer = 12

    Private Const TABAN_YAZI As String = "🔒"

    Private WithEvents Btn As New Button()

    Private _basili As Boolean = False
    Private _surukleniyor As Boolean = False
    ' Rozet alani: kilit formunun ekrani (dokunulan ekran). Surukleme ve
    ' konum hep bu alanin icinde kalir; projeksiyona/ikinci ekrana tasamaz.
    Private _alan As Rectangle = Rectangle.Empty
    Private _baslangicCursor As Point = Point.Empty
    Private _baslangicForm As Point = Point.Empty

    Private Function Alan() As Rectangle
        If _alan.Width > 0 AndAlso _alan.Height > 0 Then Return _alan
        Try
            Return Screen.PrimaryScreen.WorkingArea
        Catch
            Return New Rectangle(0, 0, 800, 600)
        End Try
    End Function

    Public Sub New()
        Me.AutoScaleMode = AutoScaleMode.None
        Me.FormBorderStyle = FormBorderStyle.None
        Me.ShowInTaskbar = False
        Me.TopMost = True
        Me.StartPosition = FormStartPosition.Manual
        Me.Size = New Size(32, 32)
        Me.BackColor = Color.Gold
        Me.Padding = New Padding(0)

        Btn.Dock = DockStyle.Fill
        Btn.Text = TABAN_YAZI
        Btn.Font = New Font("Segoe UI", 12, FontStyle.Bold)
        Btn.BackColor = Color.Gold
        Btn.ForeColor = Color.Black
        Btn.FlatStyle = FlatStyle.Flat
        Btn.FlatAppearance.BorderSize = 0
        Btn.Cursor = Cursors.Hand
        Me.Controls.Add(Btn)

        Konumla()
    End Sub

    Protected Overrides ReadOnly Property ShowWithoutActivation() As Boolean
        Get
            Return True
        End Get
    End Property

    Protected Overrides ReadOnly Property CreateParams() As CreateParams
        Get
            Dim cp As CreateParams = MyBase.CreateParams
            cp.ExStyle = cp.ExStyle Or &H8000000 ' WS_EX_NOACTIVATE
            Return cp
        End Get
    End Property

    Private Const WM_GETMINMAXINFO As Integer = &H24

    <StructLayout(LayoutKind.Sequential)>
    Private Structure MINMAXINFO
        Public ptReserved As Point
        Public ptMaxSize As Point
        Public ptMaxPosition As Point
        Public ptMinTrackSize As Point
        Public ptMaxTrackSize As Point
    End Structure

    Protected Overrides Sub WndProc(ByRef m As Message)
        ' Windows en kucuk pencere olcusunu dayatir (~132x37); rozet daha kucuk
        ' olabilsin diye minimum takip olcusu SABIT kucuk bildirilir.
        ' (O anki olcu bildirilirse buyukten kucuge gecis engellenir.)
        If m.Msg = WM_GETMINMAXINFO Then
            Try
                Dim mmi As MINMAXINFO = Marshal.PtrToStructure(Of MINMAXINFO)(m.LParam)
                mmi.ptMinTrackSize = New Point(16, 16)
                Marshal.StructureToPtr(mmi, m.LParam, False)
                m.Result = IntPtr.Zero
                Return
            Catch
            End Try
        End If
        MyBase.WndProc(m)
    End Sub

    Public Sub Konumla()
        Konumla(Rectangle.Empty)
    End Sub

    ' Kayıtlı boyutu uygular (menüden anlık değişim + her gösterimde hatırlama).
    Public Sub BoyutAyarla(px As Integer)
        Try
            If px < 16 Then px = 16
            If px > 256 Then px = 256
            Me.Size = New Size(px, px)
            YaziOlceginiUyarla()
            Konumla(_alan)
        Catch
        End Try
    End Sub

    ' Simge + geri sayim rakamini kutuya olculerek sigdirir: hem kilit hem
    ' rakam ayni kutuda ayni olcekte gorunur, tasmaz/kucuk kalmaz.
    Public Sub YaziOlceginiUyarla()
        Try
            Dim kutu As Integer = Me.ClientSize.Width
            If kutu <= 0 Then kutu = Me.Width
            If kutu <= 0 Then Exit Sub
            Dim hedef As Integer = CInt(kutu * 0.8)
            If hedef < 8 Then hedef = 8
            Dim boy As Single = CSng(kutu * 0.75)
            Using g As Graphics = Btn.CreateGraphics()
                While boy > 6
                    Using f As New Font("Segoe UI", boy, FontStyle.Bold)
                        Dim s1 As Size = TextRenderer.MeasureText(g, TABAN_YAZI, f)
                        Dim s2 As Size = TextRenderer.MeasureText(g, "8", f)
                        If s1.Width <= hedef AndAlso s1.Height <= kutu AndAlso
                           s2.Width <= hedef AndAlso s2.Height <= kutu Then
                            Dim eski As Font = Btn.Font
                            Btn.Font = New Font("Segoe UI", boy, FontStyle.Bold)
                            If eski IsNot Nothing Then eski.Dispose()
                            Exit While
                        End If
                    End Using
                    boy -= 1
                End While
            End Using
        Catch
            ' Olculemezse (handle yoksa) orantili degere dus.
            Try
                Btn.Font = New Font("Segoe UI", CSng(Me.Width * 0.6), FontStyle.Bold)
            Catch
            End Try
        End Try
    End Sub

    ' wa: rozetin kalacagi calisma alani (kilit formunun ekrani).
    ' Bos verilirse birincil ekran kullanilir.
    Public Sub Konumla(wa As Rectangle)
        Try
            Dim a As Rectangle = wa
            If a.Width <= 0 OrElse a.Height <= 0 Then a = Screen.PrimaryScreen.WorkingArea
            _alan = a
            ' Gercek pencere olcusune gore hesapla (ilk gosterimde DPI olcegi
            ' konumu kaydirir; Konumla her zaman guncel Size ile calisir).
            Dim w As Integer = Me.Width
            Dim h As Integer = Me.Height
            If Me.IsHandleCreated Then
                Try
                    Dim r As Rectangle = Me.Bounds
                    w = r.Width
                    h = r.Height
                Catch
                End Try
            End If
            Me.Location = New Point(a.Right - w - 12, a.Bottom - h - 12)
        Catch
        End Try
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        ' Ilk gosterimde olcekleme biter; konumu gercek boyuta gore sabitle.
        Konumla(_alan)
        ' Handle simdi var: yaziyi kutuya olculerek sigdir.
        YaziOlceginiUyarla()
    End Sub

    Private Sub Btn_MouseDown(sender As Object, e As MouseEventArgs) Handles Btn.MouseDown
        If e.Button <> MouseButtons.Left Then Exit Sub
        _basili = True
        _surukleniyor = False
        _baslangicCursor = Cursor.Position
        _baslangicForm = Me.Location
    End Sub

    Private Sub Btn_MouseMove(sender As Object, e As MouseEventArgs) Handles Btn.MouseMove
        If Not _basili Then Exit Sub
        Dim dx As Integer = Cursor.Position.X - _baslangicCursor.X
        Dim dy As Integer = Cursor.Position.Y - _baslangicCursor.Y
        If Not _surukleniyor Then
            If Math.Abs(dx) < SURUKLE_ESIK_PX AndAlso Math.Abs(dy) < SURUKLE_ESIK_PX Then Exit Sub
            _surukleniyor = True
        End If
        Try
            Dim wa As Rectangle = Alan()
            Dim x As Integer = _baslangicForm.X + dx
            Dim y As Integer = _baslangicForm.Y + dy
            If x < wa.Left Then x = wa.Left
            If x + Me.Width > wa.Right Then x = wa.Right - Me.Width
            If y < wa.Top Then y = wa.Top
            If y + Me.Height > wa.Bottom Then y = wa.Bottom - Me.Height
            Me.Location = New Point(x, y)
        Catch
        End Try
    End Sub

    Private Sub Btn_MouseUp(sender As Object, e As MouseEventArgs) Handles Btn.MouseUp
        ' Tek dokunus/tik (surukleme yoksa) -> kilit onayi.
        Dim tiklandi As Boolean = _basili AndAlso Not _surukleniyor
        _basili = False
        If tiklandi Then RaiseEvent KilitIstendi()
    End Sub
End Class
