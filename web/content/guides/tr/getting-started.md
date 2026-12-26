# Başlarken

[README'ye dön](../../README.md)

Bu kılavuz ana pencereyi, pencerede nasıl gezineceğinizi, dosyaları nasıl seçeceğinizi ve günlük dosya işlemlerini
nasıl yapacağınızı anlatır.

## Pencere

![Ana pencere](../screenshots/main-light.png)

Yukarıdan aşağıya:

- **Menü çubuğu:** Dosya, Düzenle, İşaretle, Komutlar, Bağlantı, Göster, Yapılandırma, Başlat ve sağda Yardım.
- **Düğme çubuğu:** sık kullanılan komutlar için tek tıklık düğmeler (dahili terminal kendi sekmesiyle bir sayfa olarak
  açılır; sonda bağlantı yöneticisi ve ayarlar). Üzerinde herhangi bir yere (bir düğmeye ya da boş kısma) sağ tıklayarak
  düğme ekleyebilir, değiştirebilir veya kaldırabilirsiniz; ya da *Yapılandırma > Düğme çubuğu...* menüsünü kullanın.
  İki panelin arasında ikinci bir dikey düğme çubuğu bulunur.
- **Sayfa sekmeleri:** seçenekler, bağlantı yöneticisi veya dahili terminal dosya panellerinin yanında açıkken bir sekme
  şeridi sayfaları gösterir: dosyalar sekmesi (etkin panelin klasörü, bulunduğu yerin simgesiyle: Karşıdan yüklenenler
  gibi bir kullanıcı klasörü için sistemin simgesi, bir sürücü, bir sunucunun ürün işareti, bir arşiv ...),
  **Seçenekler** ve **Terminal**. Tıklamak sayfa değiştirir; `nc_SwitchWorkspaceTab` sonraki sayfaya geçer. Dosyalar
  dışında bir sayfa gösterilirken panellerle çalışan menü öğeleri, düğmeler, sürücü çubuğu, işlev tuşları, komut satırı
  ve kısayollar kapatılır; Yapılandırma, Başlat, Yardım, terminal, bağlantı yöneticisi, sistem bilgisi ve Çıkış yine
  çalışır.
- **Sürücü düğmeleri:** her sürücü için bir düğme. Sağ uçta ana klasörünüze, Belgeler'e ve İndirilenler'e kısayollar
  vardır (Masaüstü *Yapılandırma > Seçenekler > Düzen* içinden açılabilir). Bir USB disk, hafıza kartı veya telefon
  taktığınızda ya da çıkardığınızda sürücüler bir iki saniye içinde kendiliğinden güncellenir; çıkarılmış bir sürücüyü
  gösteren panel hâlâ var olan en yakın klasöre geçer (Windows'ta ana klasörünüze).
- **Telefonlar ve kameralar:** USB ile "Dosya aktarımı" kipinde (MTP) bağlanan bir telefon, telefon simgeli bir sürücü
  düğmesi alır. İlk düzeyi telefonun depolama alanlarıdır (dahili depolama, SD kart); kopyalama, taşıma, yeni klasör,
  yeniden adlandırma ve silme bir diskteki gibi çalışır. Telefonun kilidini açın ve sorduğunda dosya aktarımına izin
  verin ("Telefon verilerine erişime izin verilsin mi?"): o zamana kadar telefon hiçbir depolama alanı göstermez ve
  NextCommander, siz yanıtlarken bunu söylemeden önce telefonu birkaç kez yeniden açar. Linux'ta telefon, masaüstünün
  (GNOME) onun için bağladığı klasör olarak görünür; diğer masaüstlerinde (KDE ...) ve macOS'ta NextCommander telefonla
  libmtp üzerinden kendisi konuşur (Linux: `libmtp` paketi, NextCommander'ın paketiyle birlikte kurulur; macOS:
  uygulamanın içinde gelir). macOS'ta önce Fotoğraflar'ı, Görüntü Yakalama'yı ve Android File Transfer'i kapatın:
  telefonu ilk alan program onu elinde tutar.
- **Sürücü kutusu:** geçerli sürücü, etiketi ve boş alanıyla birlikte, ayrıca `\` (kök) ve `..` (üst klasör)
  düğmeleri. Alt+F1 ve Alt+F2 sol ve sağ panelin sürücü listesini açar. Liste her sürücünün etiketini ya da ne olduğunu
  ("Yerel Disk", "Çıkarılabilir Disk", "Ağ Sürücüsü" ...) gösterir. Sürücülerin altında: `+` Bilgisayar, `\` Ağ ve
  `×` çöp kutusu. `+` girdisi sürücüleri panelde listeler (Bilgisayar görünümü): önce harf sırasıyla sürücüler, sonra
  harici diskler, sonra telefonlar, sonra çöp kutusu.
- **Sürücü simgeleri**, sürücülerin göründüğü her yerde (sürücü düğmeleri, sürücü kutusu, Bilgisayar görünümü)
  sistemin kendi simgeleridir: Windows'ta Gezgin'inkiler (Geri Dönüşüm Kutusu, Bu Bilgisayar ve Ağ da dahil), Linux'ta
  masaüstünün simge teması, macOS'ta Finder'ınkiler. *Yapılandırma > Seçenekler > Simgeler* bunları kapatabilir
  (o zaman yerleşik simgeler kullanılır).
- **Bir sürücüye sağ tıklamak** (sürücü düğmeleri, sürücü listesi, Bilgisayar görünümü) o sürücünün sistem menüsünü
  açar: Windows'ta Gezgin'inki (aç, çıkar, biçimlendir, özellikler ...). Shift+sağ tıklama ya da diğer sistemlerde:
  uygulamanın kısa bir menüsü.
- **Çöp kutusu / Geri Dönüşüm Kutusu:** sürücü çubuğunun sonundaki çöp kutusu düğmesi (*Yapılandırma > Seçenekler >
  Düzen* içinden gizlenebilir), sürücü kutusunun `×` girdisi ve Bilgisayar görünümünün sonu silinen dosyaları panelde,
  özgün adlarıyla ve silinme tarihiyle gösterir. Onları dışarı kopyalayabilir (F5), bir yere taşıyabilir (F6), eski
  yerlerine geri koyabilir (sağ tık menüsündeki *Çöp kutusundan geri yükle*), kalıcı olarak silebilir (F8) ya da çöp
  kutusunu boşaltabilirsiniz (sağ tık menüsü ya da çöp kutusu düğmesinin menüsü). macOS'ta öğeler geri konamaz (Finder
  yerlerini kendisi tutar) ve Çöp'ü okumak için Tam Disk Erişimi gerekir.
- **Klasör sekmeleri:** her panelin birkaç sekmesi olabilir. `+` düğmesi yeni bir sekme açar. Bir sürücünün kökündeki
  sekme sürücünün sistem simgesini (sabit, çıkarılabilir, ağ ...), bir sistem klasörü (Belgeler, İndirilenler,
  Masaüstü ...) kendi simgesini, diğer klasörler klasör simgesini gösterir (*Yapılandırma > Klasör sekmeleri >
  Sekmelerde simge göster*).
- **Yol satırı:** geçerli klasör. Oraya gitmek için yolun bir parçasına tıklayın, bir alt klasör seçmek için parçalar
  arasındaki küçük oka tıklayın ya da bir yol yazmak için boş alana tıklayın (veya Alt+D'ye basın).
- **İki panel:** dosya listeleri. Etkin panelin yol satırı vurgulanır; Tab iki panel arasında geçiş yapar. Klasörler
  `[ad]` olarak gösterilir ve `[..]` bir üst düzeye çıkar. Boyutlarını ayarlamak için aralarındaki ayırıcıyı sürükleyin;
  sağ tık menüsü sol panelin payını %20'den %80'e kadar onar onar ayarlar (yan yana).
- **Durum satırı:** her panelin altında, seçili ve tüm dosyaların boyutu ve sayısı.
- **Komut satırı:** bir komut yazıp Enter'a basın. Etkin panelin klasöründe çalışır.
- **İşlev tuşu çubuğu:** F3 Görüntüle, F4 Düzenle, F5 Kopyala, F6 Taşı, F7 Yeni klasör, F8 Sil, Alt+F4 Çıkış.
  Bu düğmelere tıklayabilir ya da tuşlara basabilirsiniz.

Bu parçaların her biri *Yapılandırma > Seçenekler > Düzen* içinden açılıp kapatılabilir.

Dosya menüsü ilgili komutları alt menülerde toplar (Arşiv, İlişkilendirmeler, Yazdır, Böl / birleştir,
Kodla / çöz, Sağlama toplamı):

![Dosya menüsü](../screenshots/menu-files.png)

Göster menüsü görünümleri, ağacı, Hızlı görünümü, panel düzenini, dosya süzgeçlerini, sıralamayı ve nelerin
gösterileceğini barındırır:

![Göster menüsü](../screenshots/menu-show.png)

## macOS görünümü

macOS'ta pencere Finder gibi görünür ve çalışır (Yapılandırma > Seçenekler > Düzen > *macOS görünümünü kullan*,
varsayılan olarak açık):

- Soldaki **kenar çubuğu** (*Göster > Kenar çubuğu*; genişletmek için kenarını sürükleyin): üstte *Son kullanılanlar*
  (son açtığınız dosyalar) ve *Paylaşılan* (iCloud ile sizinle paylaşılan dosyalar), sonra **Favoriler**
  (Uygulamalar, Masaüstü, Belgeler, İndirilenler, ev klasörünüz ve yol satırının ☆ işaretiyle yıldızladığınız
  klasörler), **Konumlar** (kullanılan alan çubuğuyla diskler, çıkarılabilen diskler ve disk görüntüleri için bir
  çıkarma düğmesi, Ağ, Çöp kutusu), **Uzak bağlantılar** (kayıtlı bağlantılarınız; açık olanın bağlantıyı kesen bir
  çıkarma düğmesi vardır) ve **Etiketler** (bir tık yalnızca o etiketli dosyaları gösterir). Bir bölümü katlamak için
  başlığına tıklayın.
- Başlık çubuğundaki **araç çubuğu**: geri / ileri, etkin panelin klasörü (simgesini görmek için adının üzerine gelin,
  üstündeki klasörler için sağ tıklayın), görünüm kipleri ve Hızlı görünüm, tuş başlıklarıyla F3 … F8 işlev tuşları
  (Shift komutlarını görmek ve çalıştırmak için Shift'i basılı tutun), Terminal ve Gizli dosyalar, etkin panel için bir
  süzme kutusu, asistan ve komut paleti için ⋯.
- Finder'ın satırları (Ad, Değiştirilme Tarihi, Boyut, Tür; yakın tarihler için bugün / dün), klasör ve uygulama
  simgeleri, listenin altındaki yol çubuğu ve durum satırı ("14 öğe", "14 öğeden 3'ü seçili").
- Menü ekranın üstündeki menü çubuğundadır; sağ tık menüleri sistemin menüleri gibi saydamdır.
- **Hızlı Bakış:** Cmd+Y (*Göster > Hızlı Bakış* ya da dosya listesinin sağ tık menüsü) işaretli dosyaların ya da
  imleçteki dosyanın macOS'un kendi önizlemesini Finder'daki gibi açar; imleci izler, ok tuşları listede gezdirir.
  *Yapılandırma > Seçenekler > Düzen > Boşluk tuşu Hızlı Bakış'ı açar* bu işi Finder'daki gibi Boşluk tuşuna verir.
- **Özelleştirme:** *Yapılandırma > Araç çubuğunu özelleştir...* (ya da araç çubuğuna sağ tık) araç çubuğunun
  öğelerini seçer: sürükleyerek ekleyin, çıkarın ya da sıralayın, veya birini seçip Ekle / Kaldır / Taşı'yı kullanın;
  *Varsayılan set* ilk çubuğu geri getirir, araç çubuğu simgeleri yazıyla ya da yalnız simge olarak gösterebilir. Kenar
  çubuğunda bir satıra sağ tık onu yeni sekmede açar, kenar çubuğundan kaldırır ya da kenar çubuğu ayarlarını açar;
  favorilerinizi sürükleyerek sıralayın ya da aralarına bir klasör bırakarak ekleyin. Bir yerin üzerine bırakılan
  öğeler oraya kopyalanır (taşımak için Shift'i basılı tutun), Çöp kutusuna bırakılanlar hemen oraya taşınır (Ctrl+Z
  geri koyar), AirDrop'a bırakılanlar AirDrop ile gönderilir.
- **Paylaşma:** *Dosya > Paylaş* seçili dosyalar için sistemin hizmetlerini (AirDrop, Mesajlar, Mail, Notlar ...)
  listeler; *Daha fazla...* sistemin paylaşım menüsünü açar. *Dosya > AirDrop ile gönder* onları hemen gönderir.
- **iCloud Drive** kenar çubuğunun Konumlar bölümünde Finder'daki gibi durur; uygulamaların klasörleri (Pages, Numbers,
  Kestirmeler ...) en üsttedir. Yalnız iCloud'da tutulan dosyaların simgesinde küçük bir bulut vardır; *Dosya > Şimdi
  indir* onları bu Mac'e getirir (indirmeyi bir halka gösterir), *İndirmeyi kaldır* yeniden yalnız iCloud'da bırakır.
- *Yapılandırma > Seçenekler > Düzen* görünümü ya da yalnızca araç çubuğundaki işlev tuşlarını kapatır. *macOS* ve
  *macOS Dark* onun için yapılmış renk temalarıdır (Yapılandırma > Renk teması).

![macOS görünümü](../screenshots/main-macos.png)

![Koyu temada macOS görünümü](../screenshots/main-macos-dark.png)

## Gezinme

- **Yukarı / Aşağı, Page Up / Page Down, Home / End** imleci hareket ettirir.
- **Enter** imlecin altındaki klasörü (veya arşivi) açar ya da bir dosyayı kendi programıyla açar.
- **Backspace** veya **Ctrl+Page Up** üst klasöre gider; **Ctrl+Backspace** köke gider. Yol satırının sonundaki
  düğmeler aynı işi kendi panelleri için yapar: turuncu "\" köke, yeşil ".." üst klasöre gider.
- Yol satırının sonundaki **yıldız** panelin klasörünü favorilerinize (sık kullanılan klasörler listesine) ekler ya da
  çıkarır. Yıldızın yanındaki **Konumlar** düğmesi (iğne) *Favoriler*, panelin *Son kullanılan*
  klasörleri ve *Sık kullanılan* klasörlerinizi tek listede gösterir: yazarak süzün, ↑ / ↓ ve Enter ile birini açın, Tab
  ile sonraki listeye geçin, Esc ile kapatın. Son satırı sık kullanılanlar düzenleyicisini, klasör geçmişini ya da en sık
  kullanılan klasörler penceresini açar.
- **Durum satırı** panelin sürücüsünün ne kadar dolu olduğunu (mavi, %80'den sonra turuncu, %90'dan sonra kırmızı) ve
  boş alanını gösterir; tıklayınca sürücü değiştirilir.
- **Tab** diğer panele geçer.
- **Alt+Left / Alt+Right** geri ve ileri gider; **Alt+Down** klasör geçmişini, **Alt+Shift+Down** ise en sık
  kullandığınız klasörleri gösterir.
- **Klasör geçmişi** penceresi klasörleri *Sabitlenenler*, *Bugün*, *Dün* ve *Daha önce* diye gruplar; oraya en son ne
  zaman gittiğinizi ve ne sıklıkta gittiğinizi gösterir. İçinde arama yapabilir, yalnızca tek bir sürücüyü
  gösterebilir ve klasör başına şunları yapabilirsiniz: en üste sabitlemek (Ctrl+P), diğer panelde (Shift+Enter) ya da
  yeni bir sekmede (Ctrl+Enter) açmak veya kaldırmak (Del). 1–9 ilk dokuz klasörü hemen açar. Bir klasörü kaldırmak ya
  da geçmişi temizlemek geri alınabilir; sabitlenen klasörler kalır.
- **En sık kullanılan klasörler** penceresi klasörleri oraya ne sıklıkla gittiğinize göre sıralar (eski ziyaretler daha
  az sayılır) ve her biri için bir çubuk gösterir. Birini bulmak için birkaç harf yazın: harfler yolun herhangi bir
  yerinde, sırasıyla olabilir ("dl" İndirilenler'i bulur) ve klasörün kendi adındaki bir eşleşme öne gelir. Enter onu
  açar, Shift+Enter diğer panelde, Ctrl+Enter yeni bir sekmede açar; Del onu listeden kaldırır (Geri al geri koyar).
  Hiçbir şey eşleşmediğinde Enter, yazdığınızı bir yol olarak açar.
- **Alt+F10** **klasör ağacı** penceresini açar: o ana kadar okunan klasörleri süzün, gizli klasörleri gösterin ya da
  gizleyin, Ana klasöre, Masaüstüne, Belgelere veya İndirilenlere atlayın ve altta seçilen klasörün yolunu görün. Bu
  bilgisayardaki bir klasör için her sabit sürücüyü gösterir (klasörün kendi sürücüsü ona kadar açılır); sağ tık menüsü
  klasör oluşturur, yeniden adlandırır, siler ya da birini diğer panelde veya yeni bir sekmede açar.
- **Ctrl+D** favori klasörlerinizin listesi olan **Hotlist**'i açar. *Göster > Gezinme > Bu klasörü Hotlist'e ekle...*
  geçerli klasörü ekler.
- *Yapılandırma > Hotlist'i düzenle...* **hotlist penceresini** açar. Solda girdiler bir ağaç olarak yer alır: **Ekle ▾**
  bir klasör, bir komut, bir alt menü ya da bir ayırıcı çizgi ekler; oklar (Alt+↑ / Alt+↓) bir girdiyi taşır, ← onu alt
  menüsünden çıkarır, çöp kutusu (Del) onu siler (Geri al ile); bir girdiyi taşımak için sürükleyin, bir alt menünün
  ortasına bırakarak onu içine koyun. Süzgeç eşleşen girdileri alt menüleriyle gösterir. Sağda seçili girdi yer alır:
  türü, adı (bir harfin önündeki `&` onu menü tuşu yapar, örn. `&Movie`; aynı ada veya tuşa sahip ikinci bir girdi
  işaretlenir), klasörü (gözat ya da geçerli klasör; `%USERPROFILE%` gibi ortam değişkenleri çalışır) ve isteğe bağlı
  olarak aynı anda açılan diğer panel için bir klasör; ya da parametreleriyle bir komut. Aşağıda girdinin içinde
  bulunduğu menünün önizlemesi vardır. Değişiklikler bir kopya üzerinde yapılır: **Tamam** onları kaydeder,
  **İptal** onları atar.
- **Ctrl+Left / Ctrl+Right** imlecin altındaki klasörü sol ya da sağ panelde açar.
- **Ctrl+U** iki paneli yer değiştirir. *Komutlar > Hedef = Kaynak* diğer panelin aynı klasörü göstermesini sağlar.
- **Hızlı arama:** bir ada atlamak için Ctrl+Alt tuşlarını basılı tutup adın ilk harflerini yazın. Yukarı / Aşağı önceki
  / sonraki eşleşmeye atlar. Yalnızca harflerin aramayı başlatmasını *Yapılandırma > Seçenekler > İşlem > Hızlı arama*
  içinden ayarlayabilirsiniz.
- **Hızlı süzgeç (Ctrl+S):** yalnızca eşleşen dosyaları göstermek için yazın; **Ctrl+Y** süzgeci temizler.

### Sekmeler

- **Ctrl+T** yeni bir sekme açar, **Ctrl+W** kapatır, **Ctrl+Shift+T** en son kapatılan sekmeyi yeniden açar.
- **Ctrl+Tab / Ctrl+Shift+Tab** sekmeler arasında geçer; **Ctrl+1 … Ctrl+9** bir sekmeye atlar.
- **Ctrl+Up** imlecin altındaki klasörü yeni bir sekmede açar.
- Bir sekmeyi taşımak için sürükleyin. Orta tık onu kapatır.
- Klasörüne artık ulaşılamayan bir sekme (silinmiş, sürücü çıkarılmış, sunucu kapanmış) yeniden gösterildiğinde kapanır;
  bir panelin son sekmesi hâlâ var olan en yakın klasöre gider.
- *Göster > Sekmeler* daha fazlasını sunar: bir sekmeyi kilitleyin (klasör değişiklikleri o zaman yeni bir sekmede
  açılır), yeniden adlandırın, yinelenen sekmeleri kapatın ve bir sekme kümesini kaydedin ya da yükleyin.

### Görünümler

- **Ctrl+F1** kısa görünüm (adlar birkaç sütunda), **Ctrl+F2** tam görünüm (boyut, tarih ve özniteliklerle),
  **Ctrl+Shift+F1** küçük resimler (Ctrl+fare tekerleği boyutlarını değiştirir).
- **Ctrl+F8** panelin içinde bir klasör ağacı gösterir.
- **Shift+F1** özel bir sütun seti seçer, örneğin fotoğraf veya müzik ayrıntılarıyla.
  Sütun setleri klasöre göre kendiliğinden de değişebilir (*Göster > Görünüm > Özel görünüm modları*).
- *Yapılandırma > Sütun setlerini düzenle...* **sütun setleri** penceresini açar: solda setler (Yeni set, Çoğalt,
  Sil), sağda seçili set adıyla birlikte; sütunları (başlık, alan, bir kaydırıcıyla genişlik, oklarla sıra; listeden
  bir alan ekleme); boyut, tarih ve öznitelik sütunlarının kalıp kalmayacağı; ölçekli çizilmiş bir önizleme; ona geçiş
  yapan klasörler (`*Pictures*` gibi yol maskeleri, Enter veya `;` ile eklenir); liste arka planı, sekme rengi ve
  simgesi; ve girerken ve çıkarken çalıştırılan komutlar. Değişiklikler bir kopya üzerinde yapılır: **Uygula** onları
  panellerde gösterir, **Tamam** uygular ve kapatır, **İptal** onları atar.
- **Ctrl+F3 … Ctrl+F6** ada, uzantıya, zamana ve boyuta göre sıralar. Ona göre sıralamak için bir sütun başlığına
  tıklayın.
- Tam görünümde **bir sütun başlığına sağ tıklayarak** bu klasörde başka sütunlar da gösterebilirsiniz:
  **Oluşturulma**, **Değiştirilme**, **Tür** (belgeler, resimler ...), **Sürüm** (programların: Windows'ta sürüm
  bilgisi, macOS'ta uygulamanın sürümü), **Açıklama** ve **Etiketler**. Aynı menü listeyi imlecin altındaki sütuna göre
  gruplar.
- **Göster > Grupla** dosyaları panelin gösterdiği her sütuna göre gruplar: **türe** (belgeler, resimler, arşivler
  ...), **tarihe** (bugün, dün, bu hafta daha önce ... eski yıllar; Oluşturulma ve Değiştirilme için de), adın **ilk
  harfine**, **boyuta** (boş, çok küçük, küçük, orta, büyük, çok büyük), uzantıya, etiketlere (aynı etiketler bir
  arada) ya da başka bir sütunun değerine göre; klasörler önce gelir. Dosyalardan okunan değerler (satır sayısı,
  fotoğraf bilgileri ...) okundukça gruplanır. Bir grubun
  başlığı Gezgin'deki gibi çizilir (bir ok, dosya sayısıyla başlık, ince bir çizgi): grubu katlamak ve yeniden açmak
  için oka tıklayın ya da başlıkta Sol / Sağ veya Enter'a basın; başlığın geri kalanına tıklamak grubun tüm dosyalarını
  seçer (Ctrl+tık grubu ekler ya da çıkarır, Shift+tık aralığı işaretler), Insert / Space tüm dosyalarını işaretler.
  *Gruplama yok* onu kapatır.
- **Her klasör görünümünü hatırlar**: sıralama, görünüm kipi, gruplama, eklenen sütunlar ve tam görünümde
  sürüklediğiniz sütun genişlikleri klasör için saklanır ve klasörü yeniden açtığınızda geri gelir; değiştirmediğiniz bir klasör
  varsayılanları gösterir. *Göster > Bu klasörün görünümünü unut* geçerli klasörü varsayılanlara döndürür;
  *Yapılandırma > Seçenekler > İşlem > Gezinme* kendi görünümü olan klasörlerin sayısını gösterir, hepsini unutur ya
  da özelliği kapatır (görünüm o zaman eskisi gibi sekmeye aittir).
- **Ctrl+H** gizli ve sistem dosyalarını gösterir ya da gizler.

![Ağaç paneli ve küçük resim görünümü](../screenshots/tree-and-thumbnails.png)

Sol panelde satır sayısı ve kodlama sütunları olan özel bir sütun seti:

![Özel sütunlar](../screenshots/custom-columns.png)

Türe göre gruplanmış belgeler:

![Türe göre gruplama](../screenshots/group-by.png)

### Son açılan dosyalar

*Dosyalar > Son açılan dosyalar* son açtığınız dosyaları (Enter, çift tık ya da *Birlikte aç* ile) listeler; bir tık
birini yeniden açar. *Panelde göster* onları panelde bir dosya listesi olarak gösterir; orada diğer dosyalar gibi
kopyalanabilir, paketlenebilir ya da silinebilirler; *Temizle* listeyi boşaltır. Yapılandırma > Seçenekler > Geçmiş
kaç tanesinin saklanacağını belirler (0: hiç).

### Hızlı aç

*Komutlar > Hızlı aç...* (Ctrl+Shift+O) bir dosyayı ya da klasörü adının birkaç harfiyle bulur: önce son açılan
dosyalar, sık kullanılan klasörler, sık kullanılanlar listesi ve etkin klasör, sonra [dosya indeksi](tools.md#file-index)
(ya da sistemin indeksi). Harflerin yan yana olması gerekmez (`qrep`, `quarterly-report.pdf`'i bulur); `belge/rap`,
`belge`'ye uyan klasörlerde `rap`'ı arar. Enter bir dosyayı paneldeki Enter gibi açar, bir klasöre girer. Komut
satırında `z sözcükler`, sözcüklere uyan en çok kullanılan klasöre atlar.

### Panel düzenleri

*Göster > Paneller > Düzenler* panellerin gösterilişi arasında geçer: yan yana iki panel (Ctrl+Alt+1), tek panel
(Ctrl+Alt+2), üst üste (Ctrl+Alt+3), dört panel (her taraf bölünmüş, Ctrl+Alt+4), Hızlı görünümle bir panel
(Ctrl+Alt+5) ve klasör ağacıyla bir panel (Ctrl+Alt+6). *Düzeni kaydet...* şimdikini kendi verdiğiniz bir adla saklar
(boş bir Ctrl+Alt+7 … 9 alır); *Yapılandırma > Seçenekler > Düzen* düzenlerinizi düzenler ve siler. Bir düzen klasör
tutmaz: onları bir çalışma alanı (*Göster > Çalışma alanları*) saklar. Bölünmüş bir tarafın bölme oranı saklanır.

### Klasör notları

Bir klasörün `README.md`, `README`, `readme.txt` ya da `notes.md` dosyası dosya listesinin altında gösterilebilir
(*Göster > Klasör notları*; *Yapılandırma > Seçenekler > Görünüm*). Markdown notları başlıkları, listeleri,
bağlantıları ve resimleriyle çizilir; web sayfası bağlantıları tarayıcıda, klasörler panelde, dosyalar Lister'da açılır.
Notu uzatmak için üst kenarını sürükleyin, katlamak için okuna tıklayın; *Düzenle* onu düzenleyicide açar. *Göster >
Yeni klasör notu* geçerli klasörde bir `notes.md` yapar ve açar.

## Dosyaları seçme

Çoğu işlem seçili (işaretli) dosyalar üzerinde, hiçbir şey seçili değilse imlecin altındaki dosya üzerinde çalışır.

- **Insert** veya **Space** imlecin altındaki dosyayı işaretler ve aşağı iner. Bir klasör üzerinde Space ayrıca
  boyutunu hesaplar.
- **Shift+Up / Shift+Down** hareket ederken işaretler.
- **Ctrl+A** (veya **Ctrl+Num +**) tümünü seçer; **Ctrl+Num -** tüm seçimi kaldırır.
- **Num +** `*.jpg` gibi bir kalıpla bir grubu seçer, **Num -** bir grubun seçimini kaldırır, **Num \*** seçimi
  tersine çevirir.
- **Alt+Num +** imlecin altındaki dosyayla aynı uzantıya sahip tüm dosyaları seçer.
- **Num /** önceki seçimi geri yükler.
- Fareyle: Ctrl+tıklama ve Shift+tıklama ya da boş bir alanda sürükleyerek bir seçim çerçevesi çizin.
- Varsayılan olarak **sağ fare düğmesi** dosyaları **işaretler** (klasik iki panelli dosya yöneticilerindeki gibi);
  bağlam menüsünü açmak için onu bir an basılı tutun. Bu, *Yapılandırma > Seçenekler > İşlem* içinden kapatılabilir.

İşaretle menüsü ayrıca seçimleri kaydeder ve yükler, dosya adlarını panoya kopyalar ve iki paneli karşılaştırır
(*Klasörleri karşılaştır*, Shift+F2); bu, diğer tarafta eksik ya da daha yeni olan dosyaları işaretler.

## Temel işlemler

| Tuş | Ne yapar |
|---|---|
| F3 | Dosyayı Lister'da görüntüler |
| F4 | Dosyayı düzenler; Shift+F4 yeni bir dosya oluşturur |
| F5 | Diğer panele kopyalar |
| F6 | Diğer panele taşır (ya da yeniden adlandırır) |
| Shift+F6 | Yerinde yeniden adlandırma: ad listede düzenlenir; Enter yeniden adlandırır, Esc vazgeçer, ↑ / ↓ yeniden adlandırıp önceki / sonraki dosyaya geçer. İmlecin altındaki dosyanın adına bir kez daha tıklamak da aynı şeyi yapar (tıklamadan bir an sonra, böylece çift tıklama yine de açar) |
| F7 | Yeni klasör (`a/b/c` iç içe klasörler oluşturur); Shift+F7 onu diğer panelde oluşturur |
| F8 veya Delete | Siler (geri dönüşüm kutusuna / çöp kutusuna) |
| Shift+Delete | Kalıcı olarak siler |
| Alt+F4 | Çıkış |

Kopyalarken veya taşırken bir iletişim kutusu hedefi gösterir. Hedef klasörü değiştirebilir ya da kopyalarken
yeniden adlandırmak için yeni bir ad veya `*.bak` gibi bir kalıp yazabilirsiniz.

- **Hedef:** açılır liste sakladığınız hedefleri, diğer paneli ve son hedefleri listeler. **+ F7** (veya F7) bir menü
  açar: *Geçerli klasörü ekle (Konum=0)* hedefi listenin başında tutar (*Geçerli klasörü çıkar* onu yeniden çıkarır) ve
  *Sık kullanılan klasörler (hotlist)* (ayrıca Ctrl+D) hotlist'ten bir klasörü hedef olarak alır. **Ağaç** (F10)
  hedef panelin bir klasörünü bir ağaçtan seçer.
- **Yalnızca bu türdeki dosyalar:** bir dosya süzgeci (`*.jpg *.png`, hariç tutmak için `| thumbs\`); açılır liste daha
  önce kullanılan süzgeçleri listeler. **+ F8** (veya F8) iletişim kutusunun üzerinde *Dosya bul* penceresini açar ve
  seçili klasörlerde (ya da kaynak klasörde) arar: herhangi bir ölçütle arayın, sonra **Sonuçları kopyala** düğmesine
  tıklayın. Bulunan dosyalar o zaman seçim yerine kopyalanır ve kaynak klasörün altındaki klasörleri korunur; süzgeç
  kutusu kaç tane olduğunu gösterir. Bir süzgeci yeniden yazmak seçime geri döner. Aynı satır boyutu ile dosya ve
  klasör sayısını gösterir (klasörler arka planda sayılır).
- **NTFS izinlerini kopyala** (Windows) ve **Doğrula** (kopyayı özgün dosyayla karşılaştırır).
- **Tamam** hemen kopyalar, **F2 Kuyruk** dosyaları kuyruğa ekler. Tamam veya F2 Kuyruk üzerinde sağ tıklama kopyalamak
  yerine taşır (ve Taşı iletişim kutusunda kopyalar).
- **Seçenekler >>** gelişmiş seçenekleri açar: hedef dosya zaten varsa ne yapılacağı (sor, tümünün üzerine yaz, tümünü
  atla, eski olanların üzerine yaz, kopyayı ya da hedefi yeniden adlandır, yalnızca daha büyük ya da yalnızca daha küçük
  dosyaları kopyala, eski hedefleri yeniden adlandır) (disk düğmesi yanıtı varsayılan olarak tutar, raptiye iletişim
  kutusunu her zaman bu seçeneklerle açar), okunamayan dosyaları atlama, salt okunur / gizli / sistem dosyalarının
  üzerine sormadan yazma ve hedef panelde işaretli her klasörün içine kopyalama.

Uzun işler bir **ilerleme penceresi** gösterir: durum ve yüzde, nereden ve nereye; tüm dosyalar ve kaç tanesinin
bittiği, çalıştığı, beklediği, atlandığı ve başarısız olduğu; geçerli dosya; hız ve son eğrisi, kalan süre, geçen süre
ve dosyalar; ve durumlarıyla dosya listesi (başarısız bir dosya hatasıyla; liste katlanır). **Duraklat** /
**Sürdür** (Space), **Dosyayı atla** (kısmen kopyalanan dosya silinir ve iş devam eder), **Bu dosyadan sonra dur**,
**Arka plan** (halkalı küçük bir pencere; ⤢ ayrıntıları yeniden gösterir) ve **İptal** (Esc; önce sorulur, kısmen
kopyalanan dosya silinir). Hız sınırı iş çalışırken değiştirilebilir. **Bitince kapat** kapalıyken pencere sonunda
özetle ve **Hedefi aç** ile açık kalır.

Bir dosya **yapılamadığında** (kopyalama, taşıma, silme ...) iş duraklar ve ilerleme penceresinin üzerinde bir soru
açılır. İşin nerede olduğunu (14 dosyadan 6.'sı), ne olduğunu sade sözcüklerle ve neler yapılabileceğini söyler:
- **Dosya kullanımda:** dosyayı açık tutan program adıyla belirtilir (Windows); programın kendi bugünkü günlüğü
  tanınır (onu atlayın). O programı kapattıktan sonra **Tekrar dene**.
- **İznin yok:** **Yönetici olarak yeniden dene** işi bittiğinde yönetici haklarıyla yapar (reddedilen sonraki
  dosyalar sormadan katılır); *Özellikler* dosyanın özelliklerini açar.
- Hedef sürücüde **yeterli alan yok**, **ağ bağlantısı koptu** (bir geri sayımdan sonra kendiliğinden yeniden dener;
  *Yeniden denemeyi durdur*), **dosya yok** (bu arada taşınmış ya da silinmiş).

Dosyanın klasörü, boyutu ve tarihi ile **teknik ayrıntılar** (işlem, hata numarası ve iletisi, zaman;
*Ayrıntıları kopyala*) da gösterilir. **Atla**, **Tekrar dene** (Alt+R), **İşlemi durdur** (Esc); **Bunun gibi sonraki
hatalar için de aynısını yap** ile Atla, aynı türdeki sonraki hataları sormadan atlar.

**Kuyruk** penceresi (F2 Kuyruk, Kopyala ve Paketle iletişim kutularındaki *Kuyruğa ekle*) işlerini sırasıyla arka
planda çalıştırır:

- En üstte durumu (çalışıyor, duraklatıldı, bitti) ile **Tümünü duraklat** / **Tümünü sürdür** (Space) ve hâlâ
  yapılacak tüm işlerin ilerlemesi, hızı ve kalan süre.
- **Aynı anda 1 / 2 / 3 çalıştır**: aynı anda kaç işin çalışacağı; tüm kuyruk için **Hız sınırı** (çalışan işler onu
  paylaşır); **Seçilenleri ekle** etkin panelde seçili dosyaları kuyruğa alır (diğer panele kopyalanır).
- **Sıradakiler**: iş başına bir kart (ne yaptığı ve ne kadarını, nereden nereye, öğe sayısı ve boyut), çalışanlar
  ilerlemeleri, geçerli dosya, hız ve kalan süreyle. Sırayı değiştirmek için bekleyen bir işi tutamacından sürükleyin
  (veya seçili olan üzerinde Alt+↑ / ↓); her kartın kendi düğmeleri vardır: duraklat / sürdür, **Sıradaki yap**,
  iptal et ya da kaldır (Delete).
- **Bitti**: biten, başarısız (hatasıyla) ya da iptal edilen işler ve bittikleri zaman; **Hedefi aç** klasörü etkin
  panelde gösterir; **Bitenleri temizle** listeyi boşaltır.
- En altta durum başına bir sayı ve **Bitince**: hiçbir şey yapma ya da pencereyi kapat.

*Komutlar > Arka plan aktarım yöneticisi...* çalışan her işi listeler.

NextCommander kapanırken (ya da kapanmadan durduğunda) bitmemiş işler bir sonraki açılışta yeniden önerilir:
kopyalama ve taşıma, paketleme, silme, sağlama toplamları, bölme, PDF ve resim işleri, şifreleme ve diğerleri.
Kopyalama kaldığı yerden devam eder, SFTP, FTP ve SMB sunucularında da; tamamı kopyalanmış bir dosya yeniden
kopyalanmaz. Parolalar hiçbir zaman saklanmaz: parolalı bir arşiv, PDF ya da şifreleme parolasını yeniden sorar,
kalıcı silme de yeniden kuyruğa alınmadan önce bir kez onay ister.

### Düzenle menüsü

Düzenle menüsü günlük dosya komutlarını tuşlarıyla birlikte tek bir yerde toplar: Görüntüle, Düzenle, Yeni dosya,
Birlikte aç..., Arşiv olarak aç, Kopyala, Taşı / yeniden adlandır, Yerinde yeniden adlandır, Yeni klasör, Hedef
panelde yeni klasör, Sil, Kalıcı olarak sil, Panoya kopyala, Panoya kes, Panodan yapıştır ve
Liste dosyasını panelde göster....

### Pano

Ctrl+C, Ctrl+X ve Ctrl+V dosyaları kopyalar, keser ve yapıştırır ve sisteminizin dosya yöneticisiyle birlikte çalışır.
Pano bir web adresi tutuyorsa Ctrl+V onu indirmeyi önerir.

*Düzen > Pano geçmişi* (Ctrl+Shift+V) kopyalananları en yenisi başta olmak üzere listeler: kopyalanan ya da kesilen
dosyalar ve metinler. Dosyaları seçmek onları etkin panele yapıştırır; bir metni seçmek onu yeniden panoya koyar.
NextCommander çalışırken diğer programların kopyaladıkları da saklanır; yalnızca bir parola yöneticisinin gizli olarak
işaretlediği kopyalar saklanmaz (*Yapılandırma > Seçenekler > Geçmiş*: kayıt sayısı ve diğer programların kopyaları için
bir anahtar).

## Sağ tık

- **Windows'ta**, yerel dosyaların bağlam menüsü Windows Gezgini'nin kendi menüsüdür; "Birlikte aç", "Gönder",
  paylaşım ve kurulu programlarınızın girdileri bulunur. **Shift+sağ tıklama** bunun yerine NextCommander'ın kendi
  menüsünü açar. Gezgin menüsünü *Yapılandırma > Seçenekler > İşlem* içinden ("Sistemin bağlam menüsünü göster")
  kapatabilirsiniz.
- **Linux ve macOS'ta**, ayrıca arşivlerdeki ya da sunuculardaki dosyalar için NextCommander'ın kendi menüsü açılır.

Varsayılan ayarlarla kısa bir sağ tıklamanın dosyayı işaretlediğini unutmayın; menüyü açmak için düğmeyi basılı tutun.
macOS'ta fareyle sağ tıklama (iki parmak ya da Ctrl+tıklama) her zaman menüyü açar ve Cmd+tıklama işaretler.

## Sürükle ve bırak

- Dosyaları kopyalamak için diğer panele sürükleyin; bunun yerine taşımak için **Shift** tuşunu basılı tutun.
- Bir klasörün üzerine bırakmak içine kopyalar; yol satırının bir parçasına bırakmak o klasöre kopyalar.
- Dosyaları diğer programlara ve sisteminizin dosya yöneticisine ya da onlardan sürükleyin. Linux'ta Wayland
  oturumunda (Ubuntu'nun varsayılanı) program, dosyaları dışarıdaki programlara sürüklemek için gereken yerel Wayland
  altyapısını kullanır; bu, *Yapılandırma > Seçenekler > İşlem > Yerel Wayland altyapısını kullan* ayarıdır (yeniden
  başlatınca geçerli olur).
- Bir dosyayı silmek için F8 Sil düğmesine bırakın.
- Bir program için düğme oluşturmak üzere programı düğme çubuğuna bırakın.

## Komut satırı

Bir panel odaktayken yazdığınız her şey komut satırına gider. Geçerli klasörde çalıştırmak için Enter'a basın;
Shift+Enter onu açık kalan bir terminal penceresinde çalıştırır.

- `cd path` klasörü değiştirir; `md name` bir klasör oluşturur.
- Tab dosya ve klasör adlarını tamamlar.
- Ctrl+Enter imlecin altındaki adı komut satırına ekler, Ctrl+Shift+Enter tam yolu ekler.
- Satırın sonundaki ok (veya Alt+F8) son komutlarınızı listeler.
- Yapay zekâ özellikleri açıkken (Yapılandırma > İşlem > Yapay zekâ) `? ne istediğiniz` + Enter (veya *Komutlar > Komut
  öner (yapay zekâ)...*) bir komut ister: tarifiniz, kabuk, sistem ve NextCommander'ın kendi komutları gönderilir (önce
  gösterilir; klasör veya dosya adı gönderilmez). Öneri, bir kabuk komutu ya da `nc_SelectAll, nc_Copy` gibi bir zincir,
  kontrol edip düzenlemeniz için bir pencerede açılır, sonra komut satırına konur; ancak Enter'a bastığınızda çalışır.
- Sondaki terminal düğmesi [dahili terminali](tools.md#built-in-terminal) panellerin altında açar (Ctrl+`
  onu kendi sekmesiyle bir sayfa olarak açar).

## Asistan (yapay zekâ)

Yapay zekâ özellikleri açıkken (Yapılandırma > İşlem > Yapay zekâ) asistan, kendi sözlerinizle herhangi bir dilde
istediğinizi yapar: "bir yıldan eski kurulum dosyalarını seç", "seçili dosyaları diğer panele taşı", "bunları
yedek.zip olarak sıkıştır", "buradaki en büyük dosyalar hangileri?", "yeniden adlandır: boşlukları tire yap",
"İndirilenler klasörüne git".

Yapay zekâ özellikleri Claude, OpenAI, Google Gemini, DeepSeek, Mistral, Groq, xAI (Grok), OpenRouter, Ollama ile bu
bilgisayardaki bir model ya da başka herhangi bir OpenAI uyumlu sunucuyla çalışabilir (Yapılandırma > İşlem > Yapay
zekâ > *Servis*). Her servis kendi API anahtarını parola deposunda tutar (*Anahtar al...* anahtarın oluşturulduğu
sayfayı açar); *Modelleri getir* servisin modellerini listeler, ya da bir model adı yazabilirsiniz.

Her istekten önce bilgisayardan çıkacak metin (konuşmada kaydın süresi) gösterilir; gönderebilir veya iptal
edebilirsiniz. *Her istekten önce gönderilecek bilgiyi göster* (Yapılandırma > İşlem > Yapay zekâ) bu pencereyi kapatır:
istekler o zaman hemen gönderilir.

![Bir klasörü düzenleyen asistan](../screenshots/assistant.png)

- Sağdaki paneli **araç çubuğundaki asistan düğmesi**, **Ctrl+Shift+I** (*Komutlar > Asistan (yapay zekâ)*) ya da
  **Ctrl+K** (imleci kutusuna koyar) açar. İstekler panelin altındaki kutuya yazılır (komut satırı komut satırı olarak
  kalır): Enter gönderir, Shift+Enter yeni satır açar, boş kutuda ↑ son isteği geri getirir. Kutuyu yükseltmek veya
  alçaltmak için üstündeki çizgiyi sürükleyin. Kutunun üstündeki satır klasörü ve kaç dosyanın seçili olduğunu gösterir.
- Kutunun yanındaki **mikrofon** (Ctrl+Space; seçili servis konuşmayı yazıya dökebiliyorsa görünür: OpenAI, Gemini,
  Groq, Mistral ya da OpenAI uyumlu bir sunucu) söylediklerinizi kaydeder; ikinci tık ya da Enter durdurur, Esc kaydı
  atar. Kayıt servise gider (önce süresiyle birlikte sorulur) ve söylenenler kutuya eklenir; Enter ile siz gönderirsiniz.
  Kayıt için mikrofon gerekir; Linux'ta pw-record, parecord ya da arecord, macOS'ta sox ya da ffmpeg. Servisin konuşma
  modeli Yapılandırma > İşlem > Yapay zekâ altında (*Konuşma modeli*) değiştirilebilir.
- **Geçmiş** (panel başlığındaki saat) saklanan konuşmaları en yenisi önce listeler; bir tık birini geri okur, *Sil*
  kaldırır, *Geçmişi temizle* hepsini kaldırır. Yalnızca bu bilgisayarda saklanırlar.
- Yalnızca iki panelin klasörleri ile etkin klasördeki adlar, boyutlar ve tarihler gönderilir (önce gösterilir,
  gönderebilir veya iptal edebilirsiniz) — içerik asla. Dosyaları sonra programın kendisi bulur.
- Bir değişiklik (yeni klasör, Geri Dönüşüm Kutusu'na silme, taşıma, kopyalama, zip, yeniden adlandırma) önce bir
  kartta gösterilir: anlaşılan (her koşul × ile kaldırılabilir), dosyalar (yeniden adlandırmada eski ve yeni adlar),
  üzerine yazılacak dosyalar gibi notlar; dosyalar panelde de işaretlenir. **Enter** (ya da kartın düğmesi)
  çalıştırır, **Esc** iptal eder, *İsteği değiştir* isteği düzenlemek için geri koyar. Kartın **Geri al** düğmesi
  değişikliği geri alır.
- Seçme, en büyük dosyalar, aynı programın eski sürümleri, iki paneli karşılaştırma, sıralama, görünüm ve boş alan
  onay gerektirmez; kartları sırada yapılabilecekleri sunar (Kopyala..., Taşı..., Zip..., Sil...).
- Yapılandırma > İşlem > Yapay zekâ, *Yapay zekâ özelliklerini sun* altında (kapalıyken bunlar da devre dışıdır):
  *Asistanı sun*, her değişiklikten önce sor (varsayılan) ya da yalnızca silme, taşıma ve üzerine yazmada, bir
  değişiklik çalışmadan önce dosyaları panellerde işaretle, konuşma geçmişini sakla.

## Dışarıdan dosya açma

NextCommander'ı bir klasör ya da dosyayla başlatabilirsiniz: `NextCommander C:\Projects` veya
`NextCommander report.txt`. NextCommander zaten çalışıyorsa klasör çalışan pencerenin yeni bir sekmesinde açılır, dosya
ise klasöründe imleç üzerindeyken açılır. `NextCommander --lister file` yalnızca görüntüleyiciyi,
`NextCommander --edit file` yalnızca düzenleyiciyi açar.

## Uygulama ve paket kurma

- **macOS:** Bir `.dmg` üzerinde Enter (ya da çift tık) onu Finder gibi bağlar ve içinde bir uygulama ya da kurulum
  paketi varsa **kurulum penceresini** açar: uygulamanın kendi simgesi, bir ok ve Uygulamalar klasörü. *Yükle*'ye
  tıklayın ya da uygulamayı klasörün üzerine sürükleyin; orada zaten olan bir uygulama değiştirilebilir. Sonra *Aç*
  onu başlatır, *Klasörde göster* gösterir; anahtarlar pencere kapanınca görüntüyü çıkarır ve `.dmg`'yi çöp kutusuna
  taşır. Bir `.pkg` sistemin Yükleyici'sine gider. *Yükle...* (bir `.dmg` / `.pkg` dosyasının sağ tık menüsünde
  kalın ve ilk sırada) aynısını yapar.
- **Linux:** Bir `.deb` ya da `.rpm` üzerinde Enter paketin adını, sürümünü, açıklamasını ve şu an kurulu sürümü
  gösteren bir pencere açar. *Yükle* (ya da *Güncelle* / *Yeniden yükle*) onu sistemin parola isteminden sonra apt,
  dnf, zypper ya da yum ile (yoksa dpkg / rpm) kurar; çıktı geldikçe gösterilir. Bir anahtar paketi sonra çöp kutusuna
  taşır. Ctrl+PgDn paketin dosyalarına bakmak için onu yine açar.

![Disk görüntüsünden uygulama kurma](../screenshots/install-app.png)

## Yönetici hakları

Bazı dosyalar ve klasörler yalnızca yönetici (root) haklarıyla değiştirilebilir; örneğin program klasörleri ya da başka
bir kullanıcının dosyaları. Erişim reddedildiği için kopyalama, taşıma, silme, yeniden adlandırma ya da klasör
oluşturma başarısız olduğunda NextCommander yönetici haklarıyla yeniden denemeyi önerir. Kabul ederseniz sisteminiz
kendi izin iletişim kutusunu gösterir:

- **Windows:** Kullanıcı Hesabı Denetimi (UAC) istemi.
- **Linux:** masaüstünün parola istemi (polkit).
- **macOS:** sistemin yetkilendirme iletişim kutusu.

Yalnızca o tek işlem yüksek haklarla çalışır; NextCommander'ın kendisi sizin kullanıcınız olarak çalışmaya devam eder.

Bir düğme çubuğu düğmesinde, bir program adının önündeki `*` o programı yönetici olarak çalıştırır.

## Erişilebilirlik

- **Ekran okuyucular** (Ekran Okuyucusu, NVDA, VoiceOver, Orca): dosya listeleri imleç hareket ettikçe imlecin
  altındaki dosyayı söyler (adı, klasör ya da dosya olduğu, boyutu, tarihi ve işaretli olup olmadığı), kısa
  görünümde ve küçük resimlerde de; yalnızca simgesi olan düğmeler ipucu metinleriyle okunur.
- **Yüksek kontrast:** Yapılandırma > Renk teması > *Yüksek kontrast* (beyaz üzerine siyah) ya da *Yüksek kontrast
  koyu* (siyah üzerine beyaz): her metin arka planına karşı en az 7:1, çizgiler ve imleç çubuğu düz renkte. Varsayılan
  *Sistemi izle* ile sistem daha fazla kontrast istediğinde (Windows'un kontrast temaları, macOS'un *Kontrastı
  artır* ayarı) kendiliğinden seçilirler. *Monochrome* simge paketi her simgeyi temanın simge renginde çizer.
- **Klavye:** F10 (ya da Alt) ana menüyü ok tuşlarıyla açar; her komut adıyla komut paletinde (Ctrl+Shift+P)
  bulunabilir ve Yapılandırma > Komutlar ve kısayollar'dan kendi tuşunuz verilebilir.

## Çöktükten sonra

NextCommander çalışırken sekmelerinin ve bitmemiş işlerinin notunu tutar. Kapanmadan biterse (bir çökme, elektrik
kesintisi), sonraki açılış **oturumu geri yüklemeyi** önerir: sekmeler geri gelir, bitmemiş kopyalama, taşıma ve diğer
işler yeniden kuyruğa girer (artık olmayan dosyalar atlanır; kopyalanmış kısım aynıysa kopya kaldığı yerden sürer).
Normal bir çıkışta bitmemiş aktarımlar da *Devam et* ve *Vazgeç* ile önerilir. Parola gereken işler (parolalı
paketleme, şifreleme) parolayı yeniden sorar; kalıcı silme bir kez daha onaylatılır.

## Sonraki adımlar

- *Yardım > Tanıtım turu* ana tuşları ve özellikleri sayfa sayfa yeniden gösterir (ilk açılışta
  kendiliğinden açılır).

![Tanıtım turu](../screenshots/welcome-tour.png)

- [Klavye kısayolları](keyboard-shortcuts.md)
- [Araçlar](tools.md)
- [Yapılandırma](configuration.md)
