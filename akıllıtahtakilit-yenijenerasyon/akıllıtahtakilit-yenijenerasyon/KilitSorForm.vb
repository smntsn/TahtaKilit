' =========================================================================
' KilitSorForm.vb - "Tahta kilitlensin mi?" sorusu + otomatik kilit geri sayimi.
' Sure dolarsa kilitler (guvenli varsayilan). Her zaman rozete en yakin
' konumda (birincil ekran disina tasmayacak sekilde) gosterilir.
' =========================================================================
Imports System.Drawing
Imports System.Windows.Forms

Public Class KilitSorForm
    Inherits Form

    Private Const TOPLAM_SN As Integer = 10
    Private Kalan As Integer = TOPLAM_SN

    Private WithEvents Sayac As New Timer()
    Private Lbl As New Label()
    Private WithEvents BtnEvet As New Button()
    Private WithEvents BtnHayir As New Button()

    Public Sub New(anchor As Rectangle)
        Me.Text = "Kilit"
        Me.FormBorderStyle = FormBorderStyle.FixedDialog
        Me.MaximizeBox = False
        Me.MinimizeBox = False
        Me.ShowInTaskbar = False
        Me.TopMost = True
        Me.StartPosition = FormStartPosition.Manual
        Me.Size = New Size(380, 190)
        Me.BackColor = Color.White

        Lbl.AutoSize = False
        Lbl.Size = New Size(340, 64)
        Lbl.Location = New Point(20, 12)
        Lbl.Font = New Font("Segoe UI", 13, FontStyle.Bold)
        Lbl.TextAlign = ContentAlignment.MiddleCenter

        BtnEvet.Text = "Evet, Kilitle"
        BtnEvet.Font = New Font("Segoe UI", 11, FontStyle.Bold)
        BtnEvet.BackColor = Color.Gold
        BtnEvet.FlatStyle = FlatStyle.Flat
        BtnEvet.Size = New Size(150, 44)
        BtnEvet.Location = New Point(40, 100)

        BtnHayir.Text = "Vazgeç"
        BtnHayir.Font = New Font("Segoe UI", 11, FontStyle.Regular)
        BtnHayir.Size = New Size(150, 44)
        BtnHayir.Location = New Point(200, 100)

        Me.Controls.Add(Lbl)
        Me.Controls.Add(BtnEvet)
        Me.Controls.Add(BtnHayir)
        Me.CancelButton = BtnHayir

        Konumla(anchor)
        Guncelle()
        Sayac.Interval = 1000
        Sayac.Start()
    End Sub

    Private Sub Konumla(anchor As Rectangle)
        Try
            Dim wa As Rectangle = Screen.PrimaryScreen.WorkingArea
            Dim x As Integer, y As Integer
            If anchor = Rectangle.Empty Then
                x = wa.Left + (wa.Width - Me.Width) \ 2
                y = wa.Top + (wa.Height - Me.Height) \ 2
            Else
                x = anchor.Left + (anchor.Width - Me.Width) \ 2
                y = anchor.Top - Me.Height - 12
                If y < wa.Top Then y = anchor.Bottom + 12
            End If
            If x < wa.Left Then x = wa.Left + 8
            If x + Me.Width > wa.Right Then x = wa.Right - Me.Width - 8
            If y < wa.Top Then y = wa.Top + 8
            If y + Me.Height > wa.Bottom Then y = wa.Bottom - Me.Height - 8
            Me.Location = New Point(x, y)
        Catch
        End Try
    End Sub

    Private Sub Guncelle()
        Lbl.Text = "Tahta kilitlensin mi?" & vbCrLf & "(" & Kalan & " sn içinde otomatik kilitlenir)"
    End Sub

    Private Sub Sayac_Tick(sender As Object, e As EventArgs) Handles Sayac.Tick
        Kalan -= 1
        If Kalan <= 0 Then
            Sayac.Stop()
            Me.DialogResult = DialogResult.Yes
            Me.Close()
        Else
            Guncelle()
        End If
    End Sub

    Private Sub BtnEvet_Click(sender As Object, e As EventArgs) Handles BtnEvet.Click
        Sayac.Stop()
        Me.DialogResult = DialogResult.Yes
        Me.Close()
    End Sub

    Private Sub BtnHayir_Click(sender As Object, e As EventArgs) Handles BtnHayir.Click
        Sayac.Stop()
        Me.DialogResult = DialogResult.No
        Me.Close()
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        Try
            Sayac.Stop()
        Catch
        End Try
        MyBase.OnFormClosed(e)
    End Sub
End Class
