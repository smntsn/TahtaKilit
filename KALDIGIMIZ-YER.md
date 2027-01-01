# TAHTA KILIT - PROJE NOTLARI (sifirdan baslayan buradan okusun)

## Durum
- Aktif, sahada test ediliyor. Son derleme: Release, 0 hata.
- Git: ./ de main branch (ilk commit aacf87a). KURAL: her degisiklik ayri commit.
- Calisma klasoru: C:\Users\smntsn\Desktop\tahta-reedit
- Cozum: akilli.../Security-BackgroundService.sln (ana app net10.0-windows7.0
  + keepalive + kur self-contained + TahtaController self-contained)
- Orijinal yedek (EL DEGMEZ): C:\Users\smntsn\Desktop\tahta
- Dagitim USB icerigi: akilli.../USB/ (uretici: USB-HAZIRLA.ps1)

## Kilit acma yollari (hepsi gecerli)
- TOTP (RFC 6238, okul geneli secret, +-60sn pencere). Anahtar programa
  GOMULUDUR; registry "TotpSecret" doluysa o ezer, "TotpKapali=1" ise TOTP
  bilerek kapalidir. USB/OKUL-SECRET.txt artik zorunlu degil.
- 1000 tek kullanimlik yedek kod (SHA256, yedek.dat; tuketilir; %80 uyarisi)
- Hiz limiti: 5 hatali denemede 30sn blok + kilit.log denetimi
- Klavye kisayolu: kilitliyken **Ctrl+T+K** -> tahtayi **10 dakika** acar,
  sure bitince otomatik kilitlenir (sifre/TOTP istemez; kilit.log E420).
- USB ile acma KALDIRILDI (duyuru USB'den okuma duruyor)

## Secret (gomulu + uzaktan degistirme)
- Okul TOTP/imza anahtari program icine GOMULUDUR (kaynakta duz metin degil;
  XOR+Base64 kodlu, GomuluSecret.vb). Amac: USB'den secret.dat/totp-secret.txt
  gelmese veya tahtada eski surum kalsa bile sari "TOTP KURULUMU" butonu
  gorunmesin.
- Controller da ayni gomulu varsayilana duser (secret.dat yoksa
  totp-secret.txt, o da yoksa gomulu). Boylece controller anahtarsiz kalmaz.
- Oncelik (tahta): TotpKapali=1 -> kapali | TotpSecret dolu -> o | bos -> kapali
  | deger yok -> GOMULU.
- Rotation: Controller "🔁 Yeni Secret Üret ve Gönder" -> 20 bayt rastgele
  Base32 uretir, secili TUM tahtalara MEVCUT anahtarla imzali "secret" komutu
  gonderir. Butun tahtalar basariliysa controller yeni anahtari secret.dat'a
  kaydeder; herhangi biri basarisizsa yeni anahtari almis tahtalar ESKI
  anahtara GERI cevrilir (kismi dagitim olmaz). E420. UYARI: rotation sonrasi
  eski Authenticator kayitlari gecersizdir; yeni anahtar eklenmelidir.

## Kilit ekrani / arayuz
- Sari TOTP KURULUMU butonu ARTIK normalde GORUNMEZ: gomulu anahtar sayesinde
  USB'den secret gelmese / eski surum kurulu olsa da TOTP calisir. Yalnizca
  TOTP elle kapatilirsa ("TotpKapali=1") kurulum dugmesi cikar. Tepsi sag tik ->
  "TOTP Kur / Degistir" ile degistirilebilir.
- Sifre kutusu acik gosterir (yildiz yok), iki kutuda da
- Kilit mesaji: "Authenticator kodunu veya yedek kodu girin"
- Kapat dugmesi: "BILGISAYARI KAPAT" -> TEK dokunus + onay penceresi
  ("Kapatmayi onayliyorum" kutusu isaretlenmeden Kapat etkinlesmez)
- Mesai disi kilitlenmede otomatik-kapat kutusu varsayilan KAPALI
- "🔒 Tahta kilitli" rozetine, saate ve tarihe cift tiklama -> sifre padi
- Rozet (RozetForm.vb): kilit acikken saat yaninda kilit simgesi, odaksiz.
  Boyut: tepsi sag tik -> Rozet Boyutu -> 32/64/128 (32 en kucuk ve varsayilan).
  Secim registry RozetBoyut'ta saklanir, her gosterimde + menude aninda uygulanir.
  TEK dokunus -> 10sn geri sayimli soru (KilitSorForm.vb, sure biterse otomatik kilitler).
  (Uzun basma dokunmatikte sag tik oldugu icin kaldirildi.)
  Suruklenebilir ama kilit formunun ekraninda kalir (projeksiyona gecemez).
  Tam ekran/maximize uygulamada arkaya gecer, masaustunde/normalde one doner.
  Windows min pencere olcusunu dayatir (~132x37); WM_GETMINMAXINFO ile asildi.
- Tepsi cift tik: ayni kilit sorusu
- Dev cikis butonu ("Gelistirme Cikisi", sari): yalnizca DevMod=1 registry'li
  makinede kilit ekraninda gorunur; tiklayinca keepalive + program kapanir.
  Tahtalarda DevMod olmaz -> buton yok. Tus kombinasyonu kaldirildi.

## Kilit sertligi (ClassroomControl uyarlamasi)
- Hook: Win/Alt+Tab/Ctrl+Esc/Alt+F4 blok, ciplak Tab serbest; Ctrl hook icinde
  takip edilir; Ctrl+T+K (2.5sn icinde) -> 10dk gecici kilit acma; enjekte
  tuslar gecer; 3 denemeli kurulum
- Kilitliyken gorev cubugu gizli; acilinca/Form_Load/crash-sonrasi geri gelir
- keepalive bekcisi: ana program yokken gizli cubugu geri acar + programi yasatir.
  keepalive Run kaydi kur.exe + SetAutoStart ile yazilir
- 500ms bekci: Baslat/Arama/Gorev Gorunumu/widget/bildirim merkezini kapatir,
  perdeyi one alir; sanal masaustunde Ctrl+Win+Sol ile geri yurutur (8x),
  olmazsa perdeyi aktif masaya tasir. Alt+F4 FormClosing ile de engelli
- KilitKapat reentrancy kilitli (_kilitSuruyor); soru acikken one-getirme/agir is durur
- Telefonda dosya alma (QR + yerel HTTP 47822/TCP): kilitlenince tek kullanimlik
  jetonlu URL; resim JPG/PNG, PDF (WebView2), video MP4/MOV/WebM (LibVLC,
  HEVC dahil, oynat/duraklat + seek cubugu + kucuk/buyuk dugme duzeni); sihirli bayt + boyut (25MB, video 100MB);
  ilerleme cubugu, karar penceresi (Kilit Ekranda Goster / Belgelere Kaydet /
  Kaydet ve Ac / Sil), sure bitince kendiliginden temizlik. Kur urlacl +
  firewall + WebView2 + nativler (libvlc/runtime win-x64) dagitir. E423.
- Duyuru yalnizca controller push ile gelir (registry "Duyuru" + "DuyuruBitis", 30sn'de tazelenir);
  yazi veya tam-ekran gorsel (JPG/PNG, HMAC imzali, sure bitince kendiliginden temizlenir).
  USB/ag dosyasi okuma KALDIRILDI. Kod: E422 duyuru
- PerformShutdown korumali; yakalanmayan hata kilit.log'a duser, program ayakta kalir

## kur.exe (USB kokunde tek dosya) - ARTIK GRAFIK ARAYUZLU (2027.01.01)
- KurForm.vb: WinForms penceresi, hedef klasor secimi, canli log + ilerleme
  cubugu (1/5..5/5 adimlarindan). Tum kurulum mantigi aynen Program.vb'de
  (KurulumuCalistir); konsol beklemeleri kaldirildi, pencere bitene kadar acik.
- Windows 11 x64: PlatformTarget x64, app.manifest (Win10/11 supportedOS,
  PerMonitorV2 DPI, longPathAware), PE subsystem GUI dogrulandi. Yukselme
  (runas) mantigi ayni. USB\kur.exe yeni GUI build ile yenilendi.
- Simge: kur\kur.ico (tasarim: akilli tahta + ogretmen + kurulum rozeti
  (turuncu disli/indirme), koyu lacivert zemin; kaynak kur\kur-icon.png).
  vbproj ApplicationIcon ile gomulur, USB\kur.exe yenilendi.
- TOTP bolumu (2027.01.01): sihirbaz acilista USB payload/totp-secret.txt
  degerini gosterir + QR uretir (otpauth://, QRCoder; telefona Authenticator
  ekleme onerisi yazili). "Yeni Secret Uret" 20 bayt rastgele Base32 yaratir;
  kurulumda kutudaki deger kullanilir (Program.TotpOverride > USB dosyasi).
- Farkli secret secimi: sistemdeki kurulu TotpSecret (registry) USB'dekinden
  farkliysa sihirbaz acilista sorar (panel): "Mevcut kurulu secret'i koru"
  (varsayilan; telefon kayitlari calismaya devam eder) / "USB secret'ini
  kullan" (QR telefona yeniden eklenmeli). Secim kutudaki degeri degistirir.
- Bitis: program artik otomatik BASLATILMAZ. Kurulum sonrasi sihirbaz sorar:
  "Simdi Baslat ve Kilitle" (exe baslatilir) / "Sonraki Acilista Kilitle"
  (yalniz Run kayitlari; sonraki logon'da acilir ve kilitlenir).
- oldur (watchdog once) -> .NET 10 kontrol/kurulum (2dk bekle-tekrar-dene)
  -> yedekle -> payload kopyala -> 2 Run kaydi -> version.txt AppVersion
  -> firewall 47820/TCP -> totp-secret.txt varsa secret yaz (opsiyonel;
  secret artik programa gomulu)
  -> baslat. Hedef: %ProgramFiles%\AkilliTahtaKilit. Log: kur-log.txt

## Uzaktan islemler (TCP 47820, JSON satir; lock/unlock/logs/clearlogs/begin HMAC imzali)
- status imzasiz (surum + kilit durumu); logs kilit.log son N + update.log son 30
  + INFO basligi (version.txt|AppVersion|exe tarihi) dondurur
- clearlogs kilit.log'u sifirlar (E000 acilis satiri kalir)
- Guncelleme: parcali zip, boyut+SHA256+surum kontrolu; app paketi ajana devreder
  (applyupdate, HMAC imzali), ajan yonetimli kurar: oldur -> yedekle -> cikart
  (uzerine yaz) -> yedek.dat'i koru -> AppVersion/stash/Run -> baslat.
  cmd/bat YOK (VM'de konsolsuz zincirden dogan cmd satir isletemiyordu).
- Guncelleme kilit durumunu korur (aciksa acik + "Program guncellendi." balonu)
- Hata kodlari: E000 temizlik | E100 hatali kod | E101 blokaj | E200 kapatma |
  E300 beklenmeyen | E310 rozet/soru | E312 rozetgoster | E313 rozet-durum |
  E401 imza red | E410 dogrulama | E411 uygulandi | E420 uzaktan kilit/ac
- Controller: pano + ag tarama + surum yoklama (ESKI otomatik tik) + toplu gonderim
  (once taze surum kontrolu; guncel/ulasilamaz atlanir). Secret DPAPI sifreli
  (secret.dat) + totp-secret.txt yedegi. Paket otomatik bulunur (USB/publish/dev/bellek).
  Liste: Kilit + Son Hata + Ajan sutunlari; Secililerin Logu (kopyalanabilir + temizleme onayli).
- Recover (TahtaAgent 47821/TCP): silinen program klasorunu bastan kurar.
  Ajan ayri klasorde (%ProgramFiles%\TahtaKilitAgent), kur.exe kurar + Run yazar.
  Secilileri Kurtar = surum kontrolsuz tam kurulum; sartlar ajan ayakta + secret kayitli.
  VM'de DOGRULANDI (22.10.2026): yonetimli kur zinciri E412 ile tamamladi.
  kur.exe hedefe Users:Modify verir (ajan yazabilsin diye). DOGRULANDI (bu PC).
- HIBRIT onarim: ajan %ProgramFiles%\TahtaKilitAgent\stash.zip tutar (~230KB).
  Taze paketi kim alirsa stash'i o yeniler (app updater + ajan recover + kur ilk kurulum;
  hash registry StashSha256). Ajan 30sn'de eksik kritik dosyayi hash dogrulayip
  geri yazar (yedek.dat varsa ezilmez), AppVersion tazeler, olu sureci kaldirir,
  calisani oldurmez. Guncelleme bayragi (10dk timeout) cakismayi onler.
  Stash bozuksa E415 + ellememe; o durumda controller Kurtar (taze dosya).
  Kodlar: E412 recover | E413 oto-onarim | E415 stash bozuk.
  DOGRULANDI: stash dolumu + version.txt sil->E413 geri yazim + app updater stash tazeleme.
- GONDER-GUNCELLEME.ps1: tek seferlik script alternatifi (ayni protokol)

## VM saha dogrulamasi (22.10.2026, Bridged VM, ogrenci profili) - HEPSI TAMAM
- HKLM tasiyici: UAC baska adminle calissa da Run+config ogrenci icin gecerli,
  reboot sonrasi kilit + 3 surec otomatik ayakta. Tek ajan (Global mutex).
- Batsiz push: controller -> app -> ajan devri (HMAC); ajan yonetimli kurar
  (yedek ProgramData altinda, EXTRACT uzerine yaz, yedek.dat korunur,
  AppVersion/stash/Run, baslat). UPDATE+AGENT bolumleri canli.
- Konsol penceresi sorunu cozuldu (WinExe ajan + cmd/bat kalmadi).
- AV notu: kur Defender dislamasi ekler (3 klasor); staging prob + karantina
  temiz cikti. Eski bat'taki YEDEK exit:4, PF koku yazma izni yokmus.
- Kilit sertlestirme DOGRULANDI (VM): ShowTaskViewButton=0, 3/4-parmak kaydirma
  kapali, kilitliyken 2. masaya gecince bekci 1. masaya geri cekiyor.
  kur HKLM'e de yazar (NoDesktopCreation=1 + ActivityFeed uclusu=0, DOGRULANDI),
  degisiklik WM_SETTINGCHANGE ile duyurulur.

## Dagitim sirasi (tahta basi)
1. USB\ bellege kopyala (+ opsiyonel payload\totp-secret.txt otomatik kurulur)
2. kur.exe -> UAC -> 5/5 tamamlandi (kur-log.txt kontrol)
3. Secret yoksa sari buton; saat dogru olmali (TOTP sart)
4. Authenticator + 1 yedek kod testi. Bitdefender dislama: kurulum klasoru

## Secret/kod disiplini (ASLA commitleme)
- OKUL-SECRET.txt (idare), totp-secret.txt, secret.dat, boards.json, yedek.dat,
  yedek-dagitim, *.log, USB/, bin/, obj/ -> .gitignore'lu
- USB-HAZIRLA secret.dat/boards.json/totp-secret.txt + USB\yedek-dagitim'i korur
- yedek.dat SIFIR olmali dagitimda (tukenmis kodla dagitma!)

## Bilinen notlar / acik konular
- Bitdefender .vb karantinasi yasandi; klasor dislama sart. 16.10.2026'da vbproj
  eski haline donmus bulundu, onarildi. Tuhaf dosya donuslerinde `git status/diff`.
- Program tek-ornek; farkli yetkiyle 2 ornek calismaz.
- Kaynak dosyaya powershell Get-Content/Set-Content ile DOKUNMA (kodlama bozulur);
  duzenleme icin edit araci kullan. (22.10.2026 dersi: 3 dosya geri alindi.)
- Taban RAM ~100MB (.NET tabani).
- Tahta profili sorusu COZULDU (18.10.2026 VM kaniti): kur UAC ile baska admin
  olarak yukselince HKCU yazilari admin kovanina gidiyor, ogrenci profili bos
  kaliyor (Run yok, secret yok, reboot sonrasi kilit acilmiyor). Config +
  Run HKLM'e tasindi (kur Users:Modify ACL'li acar; okuma HKLM->HKCU yedeklidir).
- Dokunmatik jestler hook'tan gecmez; bekci telafisiyle karsilanir.

---
Guncelleme (2026.10.22.2148): LibVLCSharp eksik kurulumlarda uygulama acilisi crash'i onlendi (video ozelligi kosullu, gec baglama). Dosya alma (auto-save + gelen-dosyalar listesi) geri yuklendi. USB payload'a LibVLCSharp/WebView2 managed DLL'leri eklendi; kur varlik kontrolleri eklendi.

---
Guncelleme (2026.10.23): surum 2026.10.23.1358
- Dosya alma saglamlastirildi: her istek ayri is parcaciginda (takilan istek tum
  sunucuyu bloke etmez), HttpListener zaman asimi 30 dk, yarida kesilen aktarim
  eksik veri KAYDETMEZ + net Turkce hata doner, istek/boyut ve hatalar loglanir,
  log yazimi SyncLock ile korunur.
- Ayni isim ayni kilit oturumunda tekrar gonderilemez (409 + telefonda uyari);
  basarisiz gonderim kaydedilmez (ayni isim yine gonderilebilir); "Sil" adi
  serbest birakir; yeni kilit oturumunda (jeton yenilenince) sifirlanir.
- Web arayuzu (QR sonrasi): modern koyu tasarim + tamamen Turkce; baglanilan
  tahta IP'si rozet; "bu oturumda gonderilenler" listesi EN YENI USTTE; gonderim
  %100 tamamlaninca secim sifirlanip "Dosya secmek icin dokunun" geri gelir.
- Duyuru: gorsel + kayan yazi BIRLIKTE gosterilir (kilit ekrani + controller
  onizleme/tam ekran); "kilitlenince" tahta ZATEN kilitliyse hemen gosterir,
  acikken bekleyen + balon ("Duyuru geldi, tahta kilitlenince gosterilecek").
  Temizle 3 secenek: gosterilen / gosterilecek / hepsi (onayli). Sure varsayilan 40 dk.
  Girilen duyuru taslagi (metin+sure+gorsel+mod) saklanir; "Her sey tamam mi?"
  sorusuna Hayir dense kaybolmaz.
- Video: ilerleme cubugu + ses kontrolu (ses registry'de); on-isitilan LibVLC
  motoru korunur (ilk video dahil hizli) ve --no-plugins-cache kaldirildi;
  oynarken PDF/resim acilinca video durur; "Duraklat" simgesi duzeltildi.
- Goruntuleyici: "Kilit Ekranina Don" tusu metne gore otomatik boyutlanir (kucuk
  modda yazi kirpilmasi giderildi).
- Acilis hizi: bekleme ekrani arayuz hazir olunca hemen kapanir; politika
  HWND_BROADCAST ve bildirim COM kisayolu arka planda (4659ms -> ~600ms);
  HKCU Explorer\Serialize\StartupDelayInMSec=0 (Run gecikmesi kaldirilir).
  ONEMLI: logon ZAMANLANMIS GOREVI denendi ve KALDIRILDI (masaustu hazir olmadan
  baslatinca siyah ekranda kilitlenme). kur var olan "AkilliTahtaKilitLogon"
  gorevini de siler. Otomatik baslatma: HKLM Run (app+watchdog) + HKCU gecikme=0.
---
Guncelleme (2027.01.01): GitHub otomatik guncelleme (GithubGuncelleme.vb, E424 log).
Repo PUBLIC (smntsn/TahtaKilit). Acilistan 120sn sonra ilk, sonra 6 saatte bir
api.github.com/repos/smntsn/TahtaKilit/releases/latest sorgulanir (token yok).
Yeni surum -> zip asset indirilir -> SHA-256 (asset digest veya SHA256SUMS.txt)
dogrulanir -> ayni ajana devir hatti (AgGuncelleme.Uygula). Kapatma: registry
GithubGuncellemeKapali=1. Release zip'inde yedek.dat/totp-secret/log OLMAZ.
NOT: updater'siz eski tahta surumleri bunu yapamaz; updater'li surum bir kez
controller/USB ile yuklenmeli, sonrasi kendiliginden gelir.
Anahtarlar release paketine GOMULMEZ; tahta bunlari kendi sisteminden alir
(AnahtarKorumasi.vb, E424 log, deger loglanmaz): acilista + her devirden once
etkin deger registry'ye kalici yazilir (TotpSecret / WeatherApiKey). Registry
bossa ajan backup-* ve kur'un *-eski-* klasorlerindeki eski dll taranir
(TOTP: XOR+Base64 gomulu sabit cozulup Base32 dogrulanir; Weather: 32 kucuk
hex token). Tekil aday yoksa hicbir sey yazilmaz.
Hava durumu (2027.01.01): OpenWeatherMAP KALDIRILDI -> Open-Meteo
(anahtarsiz, api.open-meteo.com, Iznik 40.429/29.722, Europe/Istanbul).
Gunluk weather_code (WMO) -> mevcut emoji kartlari; sicaklik max/min.
CC BY 4.0 atfi: "Veri: Open-Meteo" etiketi hava kartlarinin altinda.
API_KEY / WeatherApiKey / AnahtarKorumasi weather kurtarmasi silindi.
Cihaz tespiti (2027.01.01): client ping yanitina model+panel eklendi
(AgGuncelleme.CihazModel BIOS registry, PanelBilgi monitor EDID; sonuc
cache'lenir, eski client bos doner). Controller listesinde "Marka / Model"
sutunu: "<uretici urun> • <panel kodu ad>" (yoksa "?"). Model-ozel fix/
ozelliklerde bu bilgi kullanilacak. USB\TahtaController.exe yenilendi;
client tarafi bir sonraki release/USB kurulumuyla tahtalara gider.
Hava efektleri (2027.01.01): bugunun WMO koduna gore sprite tabanli
kar (55 parcacik, 10fps) / yagmur (45, 20fps) / firtina (yagmur + 2 karelik
simsek parlamasi) / gunes (sol ustte nabiz atan parlamada sprite).
Arka plan artik bitmap cache'li (gradyan/gorsel bir kez cizilir);
efekt OnPaintBackground'da arka planin ustune, kontrollerin altina cizilir
(seffaf kontrollerde de gorunur bozulmaz). Efekt yalnizca hava durumu
aciksa + kilitliyken + mod!=2 (projeksiyon) calisir; pad acikken ve kilit
acilinca timer durur. Kapatma: registry AnimasyonKapali=1.
Dokunmatik sagligi (2027.01.01, HNC/Hancer): Dokunmatik.vb - Hancer dizini
(Program Files (x86)\Hancer BoardV1.0), TouchServer sureci, WMI HID touch
tespiti; ping'e touch=OK/TSYOK/HIDYOK/YOK alani. Bekci 60sn'de bir:
TouchServer olu ise RunServer/TouchServer baslatilir (E425). Cozunurluk
baseline TouchCalRes registry'de; degisirse E425 uyarisi. Kilit ekraninda
"Kalibrasyon" dugmesi (yalniz Hancer kurulu+kilitliyken gorunur): kilit
acilmadan servertool\Cal2.exe (yoksa Cal.exe) yukseltilmis baslatilir,
kilit formu gecici gizlenir, bitince doner (E425 log). kur: HID touch
USB aygitlarina SelectiveSuspendEnabled=0 yazar. VM'de dogrulandi:
ping model="VMware, Inc. VMware20,1" panel="" touch="OK" (panel VM'de EDID yok).
VM kalibrasyon siniri (2027.01.01, karar verildi): Cal.exe VM'de 3-4sn calisip
kapaniyor; nokta ekrani yalnizca gercek STM32 IR kontrol kartiyla aciliyor
(service VID/PID 1FF7:0013/285F/08D3 + "Infrared touchscreen made in PRC"
uretici bekliyor). Dugmenin baslat/gizle/geri-getir akisi VM'de E425 log ile
dogrulandi; nokta ekraninin uctan uca testi GERCEK HNC tahtada yapilacak.
VM servertool'daki yamali multitouch_hw_service.dll (.bak yedekli) zararsiz.
Tema tamamlama (2027.01.01): duyuru WebBrowser yerine MarqueePanel sprite
blit (metin bir kez bitmap, 33ms adim, IE sureci yok); sifre paneline cam
kenarligi (Paint) + acilista 10 karelik kayma animasyonu; baslik
"Tahta Kilitli". VM 1944'te duyuru testi ile dogrulandi.

- Not: eski "karar penceresi (Kilit Ekranda Goster / Belgelere Kaydet / ...)"
  maddesi gecersiz; dosyalar OTOMATIK oturum kullanicisinin Belgeler'ine kaydedilir,
  alim sonrasi tek onay kutusu cikar ("Kilit ekranda gosterilsin mi?").
