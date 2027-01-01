' =========================================================================
' LogForm.vb - Tahta hata kaydi goruntuleyici:
' metin secilip kopyalanabilir (Ctrl+C / Tumunu Kopyala), istenirse
' tahtadaki kilit.log controller onayiyla temizlenir.
' =========================================================================
Imports System.Drawing
Imports System.Windows.Forms

Public Class LogForm
    Inherits Form

    Private Txt As New TextBox()
    Private WithEvents BtnKopyala As New Button()
    Private WithEvents BtnTemizle As New Button()
    Private WithEvents BtnKapat As New Button()
    Private LblBaslik As New Label()

    Private _temizleIstendi As Boolean = False

    Public ReadOnly Property TemizleIstendi As Boolean
        Get
            Return _temizleIstendi
        End Get
    End Property

    Public Sub New(baslik As String, satirlar As List(Of String))
        Me.Text = "Hata Kaydı - " & baslik
        Me.Size = New Size(720, 520)
        Me.StartPosition = FormStartPosition.CenterParent
        Me.ShowInTaskbar = False

        LblBaslik.AutoSize = True
        LblBaslik.Location = New Point(10, 10)
        LblBaslik.Width = 680
        LblBaslik.Text = baslik & " (" & satirlar.Count & " satır) - metni seçip kopyalayabilirsiniz"

        Txt.Multiline = True
        Txt.ReadOnly = True
        Txt.ScrollBars = ScrollBars.Both
        Txt.WordWrap = False
        Txt.Font = New Font("Consolas", 10, FontStyle.Regular)
        Txt.Location = New Point(10, 36)
        Txt.Size = New Size(680, 390)
        Txt.Text = String.Join(vbCrLf, satirlar)

        BtnKopyala.Text = "Tümünü Kopyala"
        BtnKopyala.Location = New Point(10, 436)
        BtnKopyala.Size = New Size(140, 32)

        BtnTemizle.Text = "Logu Temizle"
        BtnTemizle.ForeColor = Color.DarkRed
        BtnTemizle.Location = New Point(160, 436)
        BtnTemizle.Size = New Size(140, 32)

        BtnKapat.Text = "Kapat"
        BtnKapat.DialogResult = DialogResult.OK
        BtnKapat.Location = New Point(560, 436)
        BtnKapat.Size = New Size(130, 32)

        Me.Controls.AddRange({LblBaslik, Txt, BtnKopyala, BtnTemizle, BtnKapat})
        Me.AcceptButton = BtnKapat

        ' Koyu tema
        Tema.KoyuUygula(Me)
        Tema.StilBtn(BtnKapat, Nothing, True)
        Tema.StilBtn(BtnTemizle, Tema.C_BAD)
    End Sub

    Private Sub BtnKopyala_Click(sender As Object, e As EventArgs) Handles BtnKopyala.Click
        Try
            If Txt.Text <> "" Then Clipboard.SetText(Txt.Text)
        Catch ex As Exception
            MessageBox.Show(Me, "Kopyalanamadı: " & ex.Message, "Log", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End Try
    End Sub

    Private Sub BtnTemizle_Click(sender As Object, e As EventArgs) Handles BtnTemizle.Click
        Dim r As DialogResult = MessageBox.Show(Me, "Bu tahtadaki kilit.log silinsin mi?" & vbCrLf & "(İşlem loga E000 satırı olarak işlenir.)",
            "Log Temizle", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
        If r = DialogResult.Yes Then
            _temizleIstendi = True
            Me.DialogResult = DialogResult.Yes
            Me.Close()
        End If
    End Sub
End Class
