# Araçlar

[README'ye dön](../../README.md)

- [Lister (F3)](#lister-f3)
- [Hızlı görünüm (Ctrl+Q)](#quick-view-ctrlq)
- [Komut paleti (Ctrl+Shift+P)](#command-palette-ctrlshiftp)
- [Geri al (Ctrl+Z)](#undo-ctrlz)
- [Düzenleyici (F4)](#editor-f4)
- [Dosya bul (Alt+F7)](#find-files-altf7)
- [Çoklu yeniden adlandırma (Ctrl+M)](#multi-rename-tool-ctrlm)
- [Resim aracı](#picture-tool)
- [Fotoğraf haritası](#map-of-photos)
- [Klasörleri eşitle](#synchronize-directories)
- [İçeriğe göre karşılaştır](#compare-by-content)
- [Yinelenen dosyalar](#duplicate-files)
- [Klasör boyutları](#folder-sizes)
- [Disk temizliği](#disk-cleanup)
- [Sağlama toplamları](#checksums)
- [Böl ve birleştir](#split-and-combine)
- [Diğer dosya araçları](#more-file-tools)
- [Seçim havuzları](#selection-pools)
- [Dahili terminal](#built-in-terminal)
- [Dosya indeksi](#file-index)
- [PDF araçları](#pdf-tools)
- [Galeri (F11)](#gallery-f11)
- [Müzik etiketleri](#music-tags)
- [Yedekleme işleri](#backup-jobs)
- [Önceki sürümler](#previous-versions)
- [Kişisel verileri kaldırma](#remove-personal-data)
- [Şifreleme ve kasalar](#encryption-and-vaults)
- [Resimlerdeki metin](#text-in-pictures)
- [Arşivleri karşılaştırma](#compare-archives)
- [Ek programlar](#extra-programs)

## Lister (F3)

Lister, bir dosyayı değiştirmeden gösterir (yalnızca hex düzenleyicisi, Ctrl+E, bayt değiştirir). Sayı tuşları
görünümler arasında geçiş yapar:

| Tuş | Görünüm |
|---|---|
| 1 | Metin; kaynak kod için sözdizimi renkleri ve tıklanabilir bağlantılar |
| 2 | İkili (sabit genişlik) |
| 3 | Hex |
| 4 | Resim: pencereye sığdır veya yakınlaştır, L / R ile döndür, kamera RAW önizlemeleri |
| 5 | Belge önizlemesi: PDF sayfaları, Word / Excel / PowerPoint ve OpenDocument dosyaları, HTML, Markdown, RTF |
| 6 | Bir eklentinin eklediği görünüm (ör. bir fotoğrafın üst verisi: kamera, çekim tarihi, harita bağlantılı GPS konumu, IPTC / XMP açıklaması, tüm etiketler) |
| 7 | Ses ve video |

![Kaynak kodu gösteren Lister](../screenshots/lister.png)

- **Kodlama:** otomatik algılanır. A / S / U / 8 metni ANSI, DOS, UTF-16 veya UTF-8 olarak gösterir; sağ tık
  menüsü tüm kod sayfalarını listeler.
- **Büyük dosyalar** hemen açılır: yalnızca görünen kısım okunur.
- **Bul:** F7 arama çubuğunu açar (büyük/küçük harf, tam sözcük, düzenli ifade, hex); F3 / Shift+F3 sonraki ve
  önceki eşleşmeyi bulur.
- **N / P** panelin sonraki / önceki dosyasına geçer (seçili dosya varsa yalnızca seçili dosyalar arasında).
- **W** sözcük kaydırmayı açar ve kapatır; Ctrl+fare tekerleği yazı boyutunu değiştirir.
- **F4** dosyayı düzenler, **F2** yeniden yükler. Lister, dosya değiştiğinde kendiliğinden de yeniden yükler.
- **Hex düzenleyici:** Ctrl+E (ya da sağ tık menüsündeki *Baytları düzenle*) hex görünümünü bir düzenleyiciye çevirir.
  Hex sütununa onaltılık rakamlar (iki rakam bir bayt) ya da metin sütununa karakterler yazın (Tab ikisi arasında
  geçer); ok tuşları, Page Up / Page Down ve Home / End imleci taşır. Değişen baytlar kırmızıyla işaretlenir ve yalnızca
  **Ctrl+S** ile yazılır; Ctrl+Z / Ctrl+Y geri alır ve yineler. Yazılan baytlar mevcutların üzerine yazılır; **Insert**
  ekle kipine geçer, bu kipte yazılan baytlar imlecin önüne girer (dosyanın sonunda son baytın arkasına; boş bir dosya
  bu kipte başlar). **Delete** imleçteki baytı, ekle kipinde **Backspace** ondan öncekini çıkarır. Ok tuşlarıyla Shift
  (ya da sürükleme) baytları seçer: Delete onları siler, yazmak ya da **Ctrl+V** onların yerine koyar, sağ tık
  menüsündeki *Seçimi doldur...* bir baytı ya da bir deseni (`00`, `DE AD BE EF`) üzerlerinde yineler. Ctrl+V hex
  sütununda onaltılık rakamları bayt olarak, başka metni dosyanın kodlamasıyla yapıştırır. **Ctrl+G** bir konuma gider
  (`0x1F0`, `1F0h`, `496`, imleçten `+16`); düzenleyici kapalıyken hex görünümünde de çalışır. Yalnızca değişiklikler
  tutulduğu için her boyutta dosya düzenlenebilir: boyu ve sırası aynı kaldıkça yalnızca değişen baytlar yazılır, yoksa
  dosya baştan bütün olarak yazılır (sunucudaki ya da buluttaki bir dosya her zaman öyle yazılır). Durum satırı kipi ve
  dosyanın ne kadar uzayıp kısaldığını gösterir. Değişikliklerle dosyadan çıkarken (kapatma, N / P, başka bir görünüm)
  kaydedilip kaydedilmeyeceği sorulur. Hızlı görünüm panelinde yoktur.
- **Yapay zekâ** (sağ tık menüsü, yapay zekâ özellikleri açıkken, Yapılandırma > İşlem > Yapay zekâ): *Özetle*, *Çevir*
  (programın diline) ve *Bu dosya hakkında sor...* dosyanın adını ve metnini gönderir (PDF ya da Office belgesinin
  baytlarını değil metnini; en çok 60.000 karakter, çeviri için 20.000); bir resim için *Resmi açıkla* resmi (uzun kenarı en
  çok 1568 piksel) gönderir ve ne gösterdiğini ve içindeki metni verir, *Bu dosya hakkında sor...* onun hakkında sorar.
  Gönderilecekler önce gösterilir, gönderebilir veya iptal edebilirsiniz; yanıt kopyalanabileceği bir pencerede açılır.
- HTML ve Markdown **önizlemeleri** internetten resim yüklemez; bağlantılar tarayıcınızda açılır.
- **Belgeler** önizlemede açılır (Hızlı görünüm panelinde de, Ctrl+Q):
  - **PDF:** sayfalar alt alta gösterilir; yalnızca görünüme yakın sayfalar çizilir, bu yüzden büyük PDF'ler hemen açılır.
    Ctrl+fare tekerleği (veya Ctrl + / Ctrl -) yakınlaştırır, Ctrl+0 genişliğe yeniden sığdırır; durum satırı sayfayı gösterir.
    **F7** sayfalarda metin arar (F3 / Shift+F3 sonraki / önceki eşleşme; eşleşme işaretlenir ve oraya kaydırılır);
    metni seçmek için fareyle sürükleyin, sayfalar arasında da olur (üstten veya alttan öteye sürüklemek kaydırır;
    Shift+tık seçimi genişletir), Ctrl+A sayfanın metnini seçer, Ctrl+C kopyalar (her sayfanın parçası ayrı bir satırda).
    Korumalı bir PDF parolasını sorar (yanlışsa yeniden sorar).
  - **Word, Excel, PowerPoint** (docx, xlsx, pptx ve makro / şablon türleri) ve **OpenDocument** (odt, ods,
    odp) dosyaları Office olmadan okunur: başlıklar, vurgular, listeler, tablolar ve resimlerle metin; bir çalışma
    kitabının görünür her sayfası sütun harfleri ve satır numaralarıyla bir tablo olarak (tarihler tarih olarak);
    slaytlar başlıkları ve metinleriyle.
    Bu, içeriğin önizlemesidir, sayfa düzeninin değil; uzun belgeler kesilir (sonda "(…)" görünür).
  - **Eski Office dosyaları** (Office 97-2003'ün doc, xls, ppt dosyaları): LibreOffice kuruluysa PDF'ye çevrilir
    (gerçek sayfa düzeni); kurulu değilse metinleri doğrudan okunur: belgenin başlıklı paragrafları, tabloları
    ve kalın / italik / altı çizili / üstü çizili sözcükleri, bir çalışma kitabının görünür sayfaları (metinler, sayılar,
    tarihler, formül sonuçları; kalın hücreler), slaytların başlıkları ve metinleri.
  - **Diğer belgeler** (Visio, Publisher, WordPerfect, Keynote ...) **LibreOffice** kuruluysa onunla PDF'ye
    çevrilir (bir kez: PDF geçici klasörde saklanır); kurulu değilse ikili olarak gösterilir.
  - *Yapılandırma > Düzenle ve görüntüle > PDF, Office, HTML, Markdown ve RTF dosyalarını önizlemeyle aç* kapalıysa bunlar
    metin / hex olarak açılır; 5 tuşu yine de önizlemeyi gösterir.
- **Ses ve video**, bilgisayarınızda kurulu VLC oynatıcıyla oynatılır (programa dahil değildir). Oynat ve duraklat,
  10 veya 60 saniye atla, hızı ve sesi değiştir, bölüm seç ve kaldığın yerden devam et.

![Markdown önizlemesi](../screenshots/markdown-preview.png)

![Koyu temada Lister](../screenshots/lister-dark.png)

Yazılan baytları işaretli hex düzenleyici:

![Hex düzenleyici](../screenshots/hex-editor.png)

## Hızlı görünüm (Ctrl+Q)

Hızlı görünüm, imlecin altındaki dosyayı diğer panelin yerinde gösterir ve imleci izler.
Tab görünüme geçirir ve geri getirir.

Başlığındaki ⇄ düğmesi onu taşır: diğer panelin yerine, dosya listesinin altına veya sağına. Dosya listesinin altında veya
sağında iki panel de kalır; Hızlı görünüm etkin paneldedir ve panel değiştirdiğinizde onunla birlikte gider, liste ile
görünüm arasındaki çizgi sürüklenebilir. Konum hatırlanır (*Yapılandırma > Seçenekler > Düzen/Görünüm > Lister*).

![Hızlı görünüm](../screenshots/quick-view.png)

![Dosya listesinin sağındaki Hızlı görünüm](../screenshots/quick-view-right.png)

## Komut paleti (Ctrl+Shift+P)

Ctrl+Shift+P (Komutlar > Komut paleti...) pencereyi karartır ve üstünde bir kutu açar. Birkaç sözcük yazın: tüm komutları
(menüsü ve kısayoluyla), makrolarınızı (adımlarıyla), Hotlist'i ve en çok kullanılan klasörleri, ayrıca kayıtlı
bağlantıları bulur. Her sözcüğün başlıkla, adla, menüyle veya türle eşleşmesi gerekir; sözcüğün başı en çok
puan alır, sonra bir parçası, sonra harflerinin sırayla geçmesi (`nmk`, *nc_MkDir* komutunu bulur); tam yazılmış bir kısayol (`f5`,
`ctrl+p`) kendi komutunu bulur. Büyük/küçük harf ve aksanlar önemli değildir; bulunan harfler vurgulanır.

- **Gruplar:** hiçbir şey yazılmamışsa en son kullandıklarınız, ardından birkaç komut, klasör ve bağlantı; sözcük
  yazılınca önce en iyi eşleşme, sonra her türün en iyisi ("Tümünü göster" hepsini listeler).
- **Kapsamlar:** Tümü, Komutlar, Klasörler, Bağlantılar; Tab bunlar arasında dolaşır, ya da `>` (komutlar), `/` (klasörler) veya
  `@` (bağlantılar) ile başlayın.
- **Bir yol** (`D:\Projects`, `\\nas\share`, `~/docs`) *Git* seçeneğini ve altındaki klasörleri sunar; **bir adres**
  (`sftp://host`) *Bağlan* (kaydedilmeden) veya *Yeni bağlantı olarak kaydet* seçeneğini sunar; geri kalan her şey dosya
  adı olarak aranabilir (*Adı ... olan dosyaları bul*).
- **Tuşlar:** ↑ / ↓ seçer, Enter çalıştırır; klasör için Ctrl+Enter yeni sekmede, Shift+Enter diğer panelde açar;
  bağlantı için Ctrl+E düzenler; komut için Ctrl+C adını kopyalar, Ctrl+K tuşunu değiştirmek üzere *Komutlar ve kısayollar*
  penceresini o komutta açar. Esc önce metni siler, sonra kapatır; karartılmış pencereye tıklamak da kapatır.

![Komut paleti](../screenshots/command-palette.png)

## Geri al (Ctrl+Z)

Ctrl+Z (Düzen > Geri al) son dosya işlemini geri alır; yeniden basarsanız bir öncekini geri alır (en fazla 30). Bir şey
yapmadan önce ne yapılacağını söyler (hangi kopyalar silinir, neyin nereye döneceği, hangi adların geri geleceği, geri
getirilemeyen dosyalar) ve sorar:

- **Kopyalama**: kopyalar silinir (yerel dosyalarda geri dönüşüm kutusuna), ardından kopyalamanın oluşturduğu klasörler. Kopyalamanın
  üzerine yazdığı bir dosya geri getirilemez; kopyası saklanır ve size bildirilir.
- **Taşıma**: her şey eski yerine döner (mümkün olan yerde adı geri değiştirilir, değilse geri kopyalanır).
- **Yeniden adlandırma** ve **Çoklu yeniden adlandırma**: eski adlar geri gelir.
- **Resim aracı**: oluşturduğu resimler silinir (yerel dosyalarda geri dönüşüm kutusuna); yerine geçtiği asıl
  dosyalar geri dönüşüm kutusundan geri gelir.
- **Yeni klasör**: klasörler, hâlâ boş oldukları sürece silinir.
- **Geri dönüşüm kutusuna silme**: dosyalar oradan geri gelir (Windows ve Linux'ta; macOS'ta Çöp Sepeti'ni kullanın).

Kalıcı silme, Windows Gezgini ile kopyalama ve yönetici haklarıyla yeniden yapılan işlemler geri alınamaz. Bir metin kutusu
odaktayken (komut satırı, hızlı süzgeç) Ctrl+Z her zamanki gibi yazmayı geri alır. Açıklama düzenleme Ctrl+Z'den
Ctrl+Alt+Z'ye, klasör yolunu kopyalama Ctrl+Shift+P'den Ctrl+Alt+P'ye taşındı.

*Düzen > Geri alma geçmişi...* geri alınabilecek her adımı en yenisi başta, zamanı ve dosyalarıyla listeler. Daha
eski bir adımı seçip *Buraya kadar geri al* (Enter) onu ve ondan sonraki her adımı en yeniden başlayarak geri alır;
geri alınamayan bir adımda durur, komut satırının üstündeki şeritteki *Durdur* adımların arasında durdurur.

## Düzenleyici (F4)

F4 yerleşik metin düzenleyiciyi açar; Shift+F4 yeni bir dosya oluşturur.

![Düzenleyici](../screenshots/editor.png)

- Dosyanın kodlamasını ve satır sonlarını korur; ikisini de menüsünden ya da durum çubuğunda üzerlerine tıklayarak
  değiştirebilirsiniz.
- Ctrl+S kaydeder, Ctrl+Shift+S başka bir ad ya da yolla kaydeder (sunucularda ve arşivlerde de), Ctrl+F bulur, Ctrl+H
  değiştirir, Ctrl+G bir satıra gider. Menünün altındaki araç çubuğunda en çok kullanılan komutlar vardır.
- **Satırlar:** Ctrl+D satırı (ya da seçili satırları) çoğaltır, Ctrl+Shift+K siler, Alt+↑ / Alt+↓ taşır, Ctrl+/
  dosyanın dilinin yorum biçimiyle yorum yapar ya da yorumu kaldırır, F5 tarih ve saati ekler.
- **Düzen > Metin:** büyük / küçük / baş harfleri büyük, sıralama (sayılar sırasıyla: "dosya2", "dosya10"dan önce),
  yinelenen satırları kaldırma, ters çevirme, sondaki boşlukları silme, satırları birleştirme, sekmeleri boşluğa
  çevirme ve geri. Seçili satırlarda, seçim yoksa metnin tamamında çalışırlar; Ctrl+Z her birini tek adımda geri alır.
- **Görünüm:** sözcük kaydırma, satır numaraları, boşlukların ve satır sonlarının işaretlerle gösterilmesi, `{ }`
  bloklarının ve XML öğelerinin katlanması, son kayıttan beri değişen satırların işaretleri (yeşil: eklendi, turuncu:
  değişti, kırmızı: üstünde silindi), sözdizimi renklendirmesinin dili (durum çubuğunda üzerine tıklayarak da), sütun
  cetveli. Ctrl+tekerlek yazı boyutunu değiştirir. Bu seçimler sonraki dosyalar için saklanır; varsayılanları, sekme
  genişliği ve boşlukla girinti Yapılandırma penceresinin *Düzenle ve görüntüle* sayfasındadır. İmlecin yanındaki parantez
  ve eşi işaretlenir.
- **Araçlar:** JSON'ı biçimlendirme ya da sıkıştırma, XML'i biçimlendirme, Base64 ve URL kodlama / çözme (seçimde, seçim
  yoksa metnin tamamında; çözümlenemeyen metin olduğu gibi kalır), sonraki / önceki değişiklik (Alt+F5 / Shift+Alt+F5),
  istatistikler (satır, kelime, karakter, bayt). *Dosya > Kayıtlıyla karşılaştır* değişikliklerinizi karşılaştırma
  penceresinde gösterir.
- **Salt okunur:** salt okunur bir dosya (ya da yazılamayan bir yerdeki dosya) salt okunur açılır; Kaydet o zaman Farklı
  kaydet'i önerir. *Dosya > Salt okunur* yalnızca bakmak istediğiniz bir dosyayı da kilitler.
- Yapılandırma penceresindeki sınırdan (50 MB) büyük dosyalar önce sorulur; bunun yerine Lister'da açılabilirler. Her
  kayıtta önceki sürümün bir yedeği (`ad.bak`) tutulabilir.
- **AI** (AI özellikleri açıkken): seçimi açıklama, bir talimata göre yeniden yazma, hatalarını düzeltme ya da çevirme.
  Öneri mevcut metnin yanında gösterilir ve yalnızca *Değiştir*'i seçtiğinizde onun yerine geçer.
- *Görünüm > Yazı tipi...* düzenleyicinin yazı tipini ve boyutunu seçer (önce sabit genişlikli yazı tipleri, önizlemeyle); sonraki
  dosyalar için saklanır. Aynı ayar Yapılandırma penceresinde *Yazı tipi > Düzenleyici yazı tipi* olarak da vardır; boş bırakılırsa düzenleyici
  Lister'ın yazı tipini kullanır.
- Kaydedilmemiş değişiklikler varken kapatmadan önce sorar ve başka bir program dosyayı değiştirdiğinde uyarır.
- Bir karakter dosyanın kodlamasında saklanamıyorsa uyarır ve kaydetmez.
- Bunun yerine başka bir düzenleyici kullanabilirsiniz: [Yapılandırma penceresinin](configuration.md) *İşlem > Düzenle ve görüntüle* sayfasında,
  dosya türüne göre de ayarlayabilirsiniz (örneğin `*.docx` için bir kelime işlemci).
  İkili dosyalar harici düzenleyicinizle veya sistemin programıyla açılır.

## Dosya bul (Alt+F7)

![Dosya bul](../screenshots/find-files.png)

- **Aranacak:** `*.cs *.xaml` gibi bir ad deseni veya düzenli ifade. Klasörleri atlamak için `| obj\ bin\` ekleyin:
  `*.cs | obj\ bin\`.
- **Aranacak yer:** `;` ile ayrılmış bir veya daha fazla klasör ya da *Tüm sürücüler*. Derinliği sınırlayabilir ve
  dosya, klasör veya ikisini birden arayabilirsiniz.
- **İçerik:** dosyaların içindeki metni bulur; UTF-16 metinlerde ve Office, OpenDocument ve EPUB dosyalarının içinde de. Seçenekler:
  büyük/küçük harf duyarlı, tam sözcük, düzenli ifade, *İçermeyenler* ve *İkili dosyaları atla* (programlar,
  resimler ve arşivler okunmaz). Birkaç dosya aynı anda okunur. Her sonuç, ilk eşleşmesinin satırını numarasıyla
  gösterir; F3 Lister'ı o eşleşmede açar (orada F3 sonrakine gider).
- **Gelişmiş:** boyut (`10k`, `2M`), tarih (`2024-05-01` veya son yedi gün için `7d`), öznitelikler, gizli klasörleri atlama,
  yalnızca önceki sonuçlarda arama ve yinelenenleri bulma.
- **Sonuçlar:** her satırda türünün simgesi vardır (klasör, belge, resim, arşiv ...). F3 görüntüler, F4 düzenler,
  Enter dosyaya gider, Shift+Enter dosyayı kendi programıyla açar, Delete çöp kutusuna taşır (Shift+Delete
  kalıcı olarak siler), Ctrl+C tam yolu kopyalar. Ctrl ve Shift ile birden çok sonuç seçilebilir.
  - Bir sonuca **sağ tık**: aç, panelde ona git, sistem dosya yöneticisinde göster, görüntüle, düzenle,
    yolu veya adı kopyala, sil, yalnızca listeden kaldır ve Windows'ta özellikleri.
  - **Dışa aktar...** sonuçları yol listesi olarak (`.txt`, satır başına bir yol; *LOADLIST* onu bir panelde açar) ya da
    elektronik tablo için bir tablo olarak (`.csv`: yol, ad, klasör, tür, boyut, değiştirilme tarihi ve yinelenenler
    aranmışsa grup) kaydeder.
  - **Panele aktar** tüm sonuçları bir panelde gösterir; orada bunları normal dosyalar gibi kopyalayabilir, taşıyabilir veya silebilirsiniz.
- **Kayıtlı aramalar:** bir aramayı kaydedin ve daha sonra yeniden çalıştırın.
- [Dosya indeksi](#file-index) açıkken ad aramaları neredeyse anında yanıtlanır. *Sistemin içerik dizinini kullan*
  metni her dosyayı okumak yerine Windows Search, Spotlight, Baloo ya da LocalSearch'e sorar (yalnızca bütün sözcükler
  ve sözcük başları, yalnızca sistemin indekslediği yerler).
- **Sunucuda ara** (Gelişmiş, varsayılan olarak açık): bir SFTP ya da SCP bağlantısında arama sunucuda tek bir `find` /
  `grep` olarak çalışır, ağdan yalnızca eşleşmeler gelir; sunucunun eşleşen satırları arama bitince gösterilir. Bu
  programları olmayan bir sunucuda her zamanki gibi aranır.
- **Resimlerdeki metin (OCR):** resimlerdeki ve taranmış PDF'lerdeki metni de bulur; metin bu bilgisayarda okunur
  (bkz. [Resimlerdeki metin](#text-in-pictures)).
- **Aramayı tarif edin (yapay zekâ)**, yapay zekâ özellikleri açıkken (Yapılandırma > İşlem > Yapay zekâ): aramayı
  sözle yazın ("son 7 günde değişen 100 MB'tan büyük PDF'ler") ve *Doldur*'a basın. Yalnızca tarif ve bugünün tarihi
  gönderilir (önce gösterilir, gönderebilir veya iptal edebilirsiniz; klasör adı gönderilmez); yanıt formu doldurur,
  aranacak klasörler kalır ve arama ancak siz başlattığınızda başlar.

*Komutlar > Ayrı süreçte dosya bul...* (Alt+Shift+F7) siz çalışmaya devam ederken aramayı kendi penceresinde çalıştırır.

## Çoklu yeniden adlandırma (Ctrl+M)

Birçok dosyayı bir seferde yeniden adlandırır. Liste, siz yazarken eski ve yeni adları canlı gösterir.

![Çoklu yeniden adlandırma](../screenshots/multi-rename.png)

- **Ad maskesi** ve **Uzantı:** yeni adı yer tutuculardan oluşturun. `[N]` eski addır (parçaları da:
  `[N2-5]` 2'den 5'e kadar karakterler), `[E]` uzantı, `[P]` üst klasör, `[C]` sayaç, `[YMD]` ve `[hms]`
  tarih ve saat, `[S]` boyut. `[...]` düğmeleri bunları ekler.
- **Tarihler:** *Son değişiklik* ya da *Çekim tarihi (EXIF)*: çekim tarihiyle `[YMD]` ve `[hms]` fotoğrafın ne zaman
  çekildiğini gösterir (`[YMD]_[hms]` → `20190701_090807.jpg`); çekim tarihi olmayan dosyalar son değişiklik
  tarihini kullanır, kart kaç dosyada bulunduğunu söyler.
- **Bul / Şununla değiştir:** adlardaki metni değiştirir; `|` ile ayrılmış birkaç terim, düzenli ifadeler,
  *Yalnızca ilki* ve *Uzantı dahil* seçenekleriyle.
- **Büyük/küçük harf:** küçük harf, BÜYÜK HARF, İlk harf büyük, Her Sözcük Büyük.
- **Sayaç:** başlangıç, adım ve basamak sayısı.
- Çakışacak, zaten var olan veya geçersiz adlar işaretlenir ve atlanır.
- Yeni addaki bir `/` dosyayı o alt klasöre taşır.
- **Geri al** son yeniden adlandırmayı geri alır. Ayarlar kaydedilip yüklenebilir.
- **Akıllı hazır ayarlar ▾:** sık durumlar için hazır kurallar: fotoğraflar çekim tarihlerine göre
  (`2026-12-20 093015.jpg`, ya da gün ve sayaç), şarkılar etiketlerine göre (`01 Sanatçı - Başlık`), belgeler
  başlıklarına göre, adları toparlama (boşluklar, ayırıcılar, büyük-küçük harf). Etiketler ve başlıklar arka planda
  okunur; önizleme bu sırada *okunuyor...* gösterir. Alanlar yazılabilir de: `[ExifDate:yyyy-MM-dd]`, `[Artist]`,
  `[Title]`, `[Album]`, `[Track:2]`, `[DocTitle]`. Değeri olmayan bir dosyanın adı değiştirilmez.
- **Aynı adlar:** birkaç dosya aynı adı alınca ne olacağı: işaretlenir (adı değişmez), ` (2)` diye numaralanır ya da her
  ad için bir sayaç (`_001`). *Boşlukları düzenle* yinelenen ve baştaki / sondaki boşlukları kaldırır.
- **Düzenli ifadeler:** *Düzenli ifadeler* açıkken önizleme her eşleşmeyi ve gruplarını renklendirir, açıklama hangi
  grubun hangisi olduğunu söyler, *Kalıplar ▾* sık kullanılanları (bir tarih, bir sayı, bir sözcük ...) ekler,
  değiştirme metnindeki `${1:000}` 1. grubu üç basamağa sıfırla tamamlar.
- **Kuralı tarif edin (yapay zekâ)**, yapay zekâ özellikleri açıkken (Yapılandırma > İşlem > Yapay zekâ): kuralı sözle
  yazın ("önce tarih, boşluklar alt çizgi olsun, sayaç ekle") ve *Doldur*'a basın. Gönderilecek metin (kuralınız ve
  tarihleriyle ilk 20 ad) önce gösterilir; gönderebilir veya iptal edebilirsiniz. Yanıt yukarıdaki seçenekleri doldurur,
  önizleme de bir şey yeniden adlandırılmadan önce ne yapacaklarını gösterir.

## Resim aracı

Araçlar > Resim aracı seçili resimleri boyutlandırır, dönüştürür ve döndürür (JPEG, PNG, WebP, GIF, BMP, HEIC /
HEIF / AVIF ve fotoğraf makinesi RAW: CR2, CR3, NEF, ARW, DNG, ORF, RW2, RAF, PEF, SRW ...; diğer dosyalar dışarıda
kalır). HEIC ve RAW resimler sistemin bir programıyla okunur: macOS'un kendi `sips`'i (RAW için Apple'ın RAW
çözücüsü), diğer sistemlerde HEIC için `heif-dec` (libheif) ya da ImageMagick, RAW için ImageMagick ya da
`darktable-cli` (biri yoksa dışarıda kalırlar); verileri de aktarılır, biçim korunduğunda yeni resim JPEG olur. Bir
RAW dosyası programın varsayılan ayarlarıyla (çekimdeki beyaz dengesiyle) işlenir, bir RAW düzenleyicisi gibi değil. Ayarlar bir sonraki kullanım için saklanır. Klasör boyutları gibi diğer panelin yerinde
açılır; sağ üstteki düğme (*Büyüt*) onu resimleri ve süren işiyle birlikte sekmesi olan kendi sayfasına taşır, *Panele
geri koy* onu yeniden diğer panelin yerine getirir. Dar ve uzun bir panelde ayarlar resmin altına geçer. ✕ ya da Esc kapatır.

![Resim aracı](../screenshots/picture-tool.png)

- **Soldaki resim** sonucu gösterir (*Önce* / *Sonra* ya da Boşluk) ve notlar düşer: yan çekilmiş, zaten küçük,
  konum bilgisi var; altında önceki ve sonraki boyutu ile tahmini dosya boyutu yazar. ← / → ve şerit resimler arasında
  gezer; bir resmin üzerindeki × onu listeden çıkarır. Rozetler hangilerinin düzeltileceğini, hangilerinin boyutunun
  değişmeyeceğini söyler.
- **Boyut:** Asıl, 4K, Full HD, HD, Web (uzun kenar) ya da Özel: uzun veya kısa kenar, genişlik, yükseklik, yüzde ya
  da kutuya sığdırma. Oranlar hep korunur; *Küçük resimleri büyüt* açık değilse küçük resimler boyutunu korur.
- **Biçim:** olduğu gibi, JPEG, PNG, WebP ya da AVIF; JPEG, WebP ve AVIF için kalite. GIF ve BMP, PNG olarak yazılır
  (hareketli GIF'in ilk karesi). AVIF'i sistemin bir programı yazar: macOS'ta kendi aracı, başka sistemlerde avifenc
  (libavif) ya da ImageMagick; hiçbiri yoksa AVIF seçeneği görünmez. Fotoğraf verisi de taşınır; macOS yazarı EXIF
  yerine XMP'de tutar.
- **Döndür:** iki yöne 90°, 180° ya da **herhangi bir açı**: dereceyi yazın (saat yönünde, eksi bir açı sola döndürür,
  ondalık olabilir) ya da eğri bir ufuk için kaydırıcıyı sürükleyin. *Boş köşeleri kırp* (açık) döndürülmüş resmin
  içindeki en büyük düz dikdörtgeni bırakır; kapalıyken resmin tamamı kalır, köşeler JPEG'de beyaz, diğerlerinde saydam
  olur. *Yan çekilmiş fotoğrafları düzelt*, makinenin döndürülmüş olarak işaretlediği fotoğrafı (EXIF yönü) her yerde
  doğru görünecek şekilde döndürür.
- **Fotoğraf verileri:** sahnedeki resmin içerdikleri: kamera, objektif, çekim tarihi, pozlama, konum, program, yazar,
  telif hakkı ve açıklama; *Tüm veriler* her etiketi grubuyla listeler (XMP özellikleri de). *Kopyala* bunları metin olarak panoya
  koyar; *Dışa aktar…* seçtiğiniz uzantıya göre metin, CSV tablosu (File, Group, Name, Value) ya da JSON olarak bir
  dosyaya yazar; *Tümünü dışa aktar…* listedeki her resmin verilerini tek bir dosyaya yazar. *Fotoğraf verilerini yeni görsele aktar*, EXIF
  ve XMP verilerini biçim ne olursa olsun yeni resme koyar (JPEG, PNG ve WebP, her yönde); pikseller döndürüldüyse yön
  düz olarak, piksel boyutu yenisi olarak yazılır. *Konum bilgisini sil* (varsayılan olarak açık) önce GPS konumunu
  çıkarır.
  *Yeni görsellerde değiştir*, her yeni görsele bir **yazar**, **telif hakkı** ve **açıklama** yazar (boş alanlar her
  görselin kendi değerini korur; yazar ve telif hakkı bir dahaki sefere hatırlanır); **Çekim tarihini kaydır** çekim,
  sayısallaştırma ve değişiklik tarihlerini saat ya da saat:dakika kadar kaydırır (`+2`, `-1:30`, `+1d 0:00`), saati
  yanlış ayarlı bir fotoğraf makinesi için. XMP verisi olan bir görselde aynı değerler oraya da yazılır (dc:creator,
  dc:rights, dc:description; tarihleri de aynı şekilde kaydırılır), böylece XMP'yi önce okuyan Lightroom ya da Bridge
  gibi programlar da bunları gösterir. Verilerin geri kalanı olduğu gibi kalır; *Fotoğraf verilerini yeni görsele
  aktar* kapalıyken yeni görsellere yalnızca bunlar yazılır. **Orijinallere yaz…** aynı değişiklikleri yeni görsel
  yapmadan seçili JPEG, PNG ve WebP dosyalarının kendisine yazar: yalnızca veriler yazılır, görsel yeniden
  kodlanmaz, böylece kalitesinden hiçbir şey kaybolmaz (başka biçimlerdeki görseller atlanır). Önce sorar; sonra
  *Geri al* eski verileri geri koyar.
- **Kaydedilecek yer:** diğer panelin klasörü, asıl dosyanın yanına bir ekle (`photo_edited.webp`) ya da asılların
  yerine (asıllar geri dönüşüm kutusuna gider). Diğer panelde adlar doluysa pencere kaç tane olduğunu söyler ve yeni
  ad verme (`… (2)`), üzerine yazma ya da atlama seçeneği sunar.

Alt bilgi toplam boyutu önce ve sonra olarak (tahmini) gösterir. Ctrl+Enter başlatır; şerit her resmi kaydedildikçe
işaretler, Durdur (ya da Esc) işi bitirir; aracı kapatmak da durdurur. Sonra *Klasörü aç* klasörü panelde gösterir, *Geri al* değiştirilen
asılları geri getirir ve ana penceredeki Ctrl+Z bu işi geri alır.

## Fotoğraf haritası

Araçlar > Fotoğraf haritası, GPS konumu olan seçili fotoğrafları (JPEG, HEIC, PNG, WebP, TIFF, fotoğraf makinesi
RAW) OpenStreetMap haritasında işaret olarak gösterir; kaçının konumu olmadığını söyler. Birbirine yakın
fotoğraflar, yakınlaştırana kadar sayılarıyla tek bir işarettir. Resim aracı gibi diğer panelin yerinde açılır: sağ
üstteki *Büyüt* onu sekmesi olan kendi sayfasına taşır, *Panele geri koy* yeniden panelin yerine getirir, ✕ ya da Esc
kapatır. Bu araçlardan aynı anda biri açık olur: resim aracını açmak haritayı kapatır, haritayı açmak da resim aracını.

- Haritayı fareyle sürükleyin; tekerlek, çift tıklama, + ve - yakınlaştırır; ok tuşları kaydırır. *Tümünü göster*
  bütün işaretleri yeniden sığdırır.
- Bir işarete tıklamak fotoğraflarını haritanın altında küçük resimleriyle, çekim tarihine göre listeler. Çift
  tıklama ya da *Panelde göster*, haritanın yanındaki paneli fotoğrafın klasörüne götürür, imlecini fotoğrafın
  üzerine getirir, odağı panele verir ve paneli bir an vurgular; büyütülmüş haritadan önce dosyalar sayfasına döner
  (harita kendi sekmesinde kalır).
- Harita karoları OpenStreetMap sunucularından gelir (haritanın hangi bölümüne baktığınızı bu yüzden öğrenirler) ve
  ayarlar klasörünün `tiles` klasöründe 30 gün saklanır (en fazla 300 MB). Bağlantı yokken harita o ana kadar
  saklanan karoları gösterir.

## Klasörleri eşitle

*Araçlar > Klasörleri eşitle...* iki klasörü karşılaştırır ve eşit hâle getirir; klasör karşılaştırması da budur.
Panellerin yerinde, kendi başına bir
sayfa olarak açılır; dosyalar sekmesinin yanında bir **Eşitle** sekmesi bulunur: dosyalar sekmesi karşılaştırma açık kalırken sizi panellere geri götürür; sekmenin `×` düğmesi,
sağ üstteki `×` veya Esc onu kapatır.

![Klasörleri eşitle](../screenshots/synchronize.png)

- **Klasörler** üsttedir, her birinin dosya sayısı ve boyutuyla; klasör düğmesi birini seçer, ⇄ onları değiştirir.
  Karşılaştırma pencere açıldığında ve **Karşılaştır** (F5) ile ya da bir seçenek değiştiğinde yeniden çalışır.
- **Karşılaştırma** iki dosyayı neyin aynı yaptığını belirler: *Tarih ve boyut*, *Tarih ve boyut, sonra baytlar*, *İçerik
  (baytlar)* (her çift okunur; tarih yalnızca farklı olduklarında hangisinin daha yeni olduğunu söyler) veya *Metin (karşılaştırma
  ayarları)*: metin dosyaları *İçeriğe göre karşılaştır* işleminin kendi ayarlarıyla yaptığı gibi karşılaştırılır; böylece yalnızca satır
  sonları, boşluklar veya satır süzgeçlerinin dışarıda bıraktığı kısımlar bakımından farklı dosyalar aynı sayılır.
- **Seçenekler** çiplerdir: *Alt klasörler*, *Tarihi yok say*, *Tek yönlü (sol → sağ)* (yalnızca sağdaki dosyalar geri kopyalanmaz),
  *Gizlileri atla*, *Düz liste* (her dosya tüm yoluyla, klasörsüz) ve bir dosya **Maskesi** (`*.cs *.md`).
- **Ön ayarlar** iki klasörü ve seçenekleri bir adla saklar (*Ön ayar olarak kaydet...*) ve bir
  tıkla geri getirir; **Dışa aktar** gösterilen listeyi HTML raporu, CSV dosyası veya farklı dosyaların tek bir **yaması** olarak
  kaydeder (sol klasör eski durum, sağ klasör yeni durum; ikili dosyalar yalnızca adlandırılır).
- **Araçlar > Yama uygula...** bir yamayı uygular (.patch / .diff, git'inkiler de): imleç bir yama dosyasındayken
  diğer panelin klasörüne uygular, aksi hâlde etkin panelin klasörü için bir yama seçilir. Bir liste yamanın her dosyasını ve
  değişikliklerinin kaçının uyduğunu gösterir (dosya ilerlemiş olsa bile değişiklikler bulunur); Enter bir dosyanın
  sonucunu karşılaştırma penceresinde gösterir, *Yamayı uygula* uyanları her dosyanın kendi kodlaması ve satır sonlarıyla yazar ve
  uymayanları bildirir.
- **Süzgeçler** sayılarıyla birlikte *Farklı*, *Yalnızca sol*, *Yalnızca sağ* ve *Aynı* dosyaları gösterir veya gizler;
  **Ada göre süz** listeyi daraltır.
- **Liste bir ağaçtır**: klasörler açılır ve kapanır, ve kaç değişiklik içerdiklerini gösterir. Her satırda iki tarafın boyutu ve
  tarihi (yeni olan tarih işaretlenir), durum (yalnızca sol, yalnızca sağ, sol daha yeni, sağ daha yeni,
  farklı, aynı) ve **eylem** vardır: uyan sonraki eyleme geçmek için tıklayın (sağa kopyala, sola
  kopyala, atla, sil); bir klasörde tüm dosyalarının eylemini ayarlar. ← / → ve Delete imlecin altındaki
  satır için aynısını yapar; çift tık (veya Enter) bir dosyanın içeriğini karşılaştırma penceresinde karşılaştırır. Orada
  Ctrl+Alt+↓ / ↑ listenin sonraki / önceki farklı dosyasına gider ve bir dosyayı kaydetmek buradaki satırını günceller.
- **Onay kutuları** dosyaları seçer (bir klasör: tüm dosyaları, Ctrl+A: hepsi). Dosyalar seçiliyken bir çubuk hepsi için *Kopyala →*,
  *Kopyala ←*, *Atla*, *Solda sil*, *Sağda sil* ve *İçeriğe göre karşılaştır* seçeneklerini sunar.
- Aşağıda plan, her tarafa ne kadarının gittiğini ve ne kadarının silindiğini söyler. **Eşitle** önce bir özet gösterir
  (silinen dosyaları Geri Dönüşüm Kutusu'na gönderme seçeneğiyle), işlemleri çalıştırır ve yeniden karşılaştırır; ardından
  aynı hâle gelen dosyalar gösterilir.
- Yapay zekâ özellikleri açıkken (Yapılandırma > İşlem > Yapay zekâ) özette **Riskleri özetle (yapay zekâ)** bulunur:
  veri kaybettirebilecekleri program sayar (kalıcı veya Geri Dönüşüm Kutusu'na silinen dosyalar; eskisiyle değiştirilen
  daha yeni dosyalar; yerine geçtiği dosyanın yarısından küçük kopyalar; aynı zamanlı ama içeriği farklı dosyalar) ve
  bunları göreli yollar, boyutlar ve tarihlerle gönderir (önce gösterilir, gönderebilir veya iptal edebilirsiniz);
  yanıt *Başlat*'tan önce neye bakmanız gerektiğini sade bir dille söyler.

## İçeriğe göre karşılaştır

*Dosya > İçeriğe göre karşılaştır...* iki dosyayı karşılaştırır: işaretli iki dosyayı veya iki paneldeki imlecin
altındaki dosyaları.

![İçeriğe göre karşılaştır](../screenshots/compare.png)

- Çubuk dosyayı, kaç fark olduğunu ve kaç satırın eklendiğini (+) ve kaldırıldığını (−) gösterir.
- **Bölünmüş** iki dosyayı yan yana gösterir (birlikte kayarlar); **Tek sütun** tek bir sütun gösterir, her farkın kaldırılan
  satırları eklenenlerin üstündedir. Sol dosya *Asıl*, sağ dosya *Güncel* olarak etiketlenir.
- Her satırın kendi dosyasındaki numarası ve bir − / + işareti vardır; kaldırılan satırlar kırmızı, eklenenler yeşildir, satır içindeki
  değişen karakterler işaretlenir, bir tarafta eksik olan satır taralıdır. Kod sözdizimi renklerini korur.
- Geçerli fark çerçevelenir; sayaç hangisi olduğunu gösterir (2 / 5). F2 / Shift+F2, Alt+↓ / Alt+↑ (veya metnin
  dışındayken j / k, ya da oklar) sonraki / önceki farka gider, sonuncudan ilkine döner. Bir farkın satırına tıklamak
  onu geçerli fark yapar. Benzer satırlar, üstlerine satır eklenmiş olsa bile yan yana durur.
- Sağ kenardaki şerit her farkı dosyadaki yerinde gösterir (yeşil eklenen, kırmızı kaldırılan, kehribar
  değişen); tıklamak oraya götürür.
- **Büyük/küçük harf yok say** ve **Boşlukları yok say** hemen yeniden karşılaştırır. *⋯* menüsünün *Karşılaştırma seçenekleri* ayrıca boş
  satırları, satır sonlarını (CRLF / LF) veya tüm boşlukları yok sayar, taşınan satırları işaretler (↕), benzer satırları yan yana koyar ve
  farkları sözcüklere göre işaretler. Bunlar Yapılandırma › İşlem › **Karşılaştır** (*Karşılaştırma ayarları...*) ayarlarıdır:
  sonraki pencere için de kalırlar. Orada ayrıca: satır süzgeçleri (tüm satırları bir düzenli ifadeyle eşleşen bir fark
  soluk gösterilir ve ziyaret edilmez, ör. yorum satırları için `^\s*//`), değiştirmeler (ör. sürüm numaralarının
  eşit sayılması), yazı tipi, ilk kayıtta bir yedek (`name.bak`) ve iki yerel dosya için *İçeriğe göre karşılaştır*
  yerine açılan harici bir karşılaştırma / birleştirme programı.
- İki taraf da yerinde düzenlenir: dosyalardan birine yazın, kısa bir duraklamadan sonra ikisi yeniden
  karşılaştırılır. Taralı satırlar diğer dosyanın satırlarını temsil eder ve üzerlerine yazılamaz.
- **Bir farkı diğer tarafa kopyalama**: Alt+→ (soldan sağa) / Alt+← (sağdan sola), çubuğun ok düğmeleri
  veya her farkın ilk satırındaki kenar boşluğundaki → / ← oku. *⋯* menüsü ayrıca tüm farkları
  bir seferde kopyalar, tarafları değiştirir, bir dosyayı yeniden yükler, metin bulur (Ctrl+F) ve bir satıra gider (Ctrl+G).
- **Geri al / Yinele** (Ctrl+Z / Ctrl+Y) iki dosya üzerinde birlikte ileri geri gider; bir yazma dizisi tek adımdır.
- **Kaydet** değişen dosyaları yazar (Ctrl+S düzenlenen tarafı, Ctrl+Shift+S ikisini), her biri kendi kodlaması,
  bayt sırası işareti ve satır sonlarıyla. Her dosya adının yanındaki düğme (*UTF-8 · CRLF*) nasıl yazılacağını değiştirir. Oraya
  yazılamayan bir dosya (örneğin bir arşivin içindeki) *Salt okunur* olarak işaretlenir. Kaydedilmemiş değişikliklerle kapatırken önce
  sorar; başka bir programın değiştirdiği dosya yeniden yüklenir (kaydedilmemiş değişiklikleri varsa önce sorulur).
- Her dosya adının yanındaki klasör düğmesi o taraf için başka bir dosya seçer.
- **Karşılaştır** (F5) kaydedilmemiş bir şey yokken dosyaları yeniden okur, aksi hâlde metinleri şu anki hâlleriyle karşılaştırır.
- *⋯* menüsü farkları bir **yama** (birleşik fark: sol dosya eski, sağ dosya
  yeni) veya **HTML raporu** (yan yana, değişen karakterler işaretli) olarak kaydeder.
- Yapay zekâ özellikleri açıkken *⋯* menüsündeki **Farkları açıkla (yapay zekâ)** farkları iki dosya adıyla birlikte
  yama olarak gönderir (önce gösterilir, gönderebilir veya iptal edebilirsiniz) ve neyin değiştiğini, neden önemli
  olduğunu sade bir dille söyler.
- Durum satırı iki dosyanın satır sayısını, imlecin satır ve sütununu, dili ve
  kodlamayı gösterir. Esc pencereyi (veya aramayı) kapatır.
- **İkili dosyalar** yan yana hex dökümü olarak gösterilir: iki tarafta aynı ofsette satır başına 16 bayt, farklı
  baytlar işaretli; farklı satırlar herhangi bir fark gibi ziyaret edilir (8 MB'tan büyük dosyalar oraya kadar
  gösterilir).
- **Belgeler** (Word, Excel, PowerPoint, OpenDocument, eski .doc / .xls / .ppt, PDF) metinleriyle karşılaştırılır:
  paragraflar, tablo satırları (hücreler sekmeyle ayrılır), PDF sayfaları `── n ──` ile işaretlenir. Salt okunur.
- **Resimler** (PNG, JPEG, BMP, GIF, WebP, ICO): yan yana, üst üste (sol ile sağ arasında bir kaydırıcı)
  veya farkları (farklı pikseller soluk sol resmin üzerinde kırmızı, küçük renk değişiklikleri için bir toleransla);
  durum satırı farklı pikselleri sayar.

## Dosyaları birleştir

*Araçlar > Dosyaları birleştir...* 3 yönlü bir birleştirmedir. Üç dosya işaretleyin (ortak ata ve ondan türeyen iki sürüm; bir
liste hangisinin ata olduğunu sorar): yalnızca bir tarafta yapılan değişiklikler kendiliğinden birleştirilir, iki
tarafın da farklı değiştirdiği yerler **çakışmalardır** ve sonuçta git'in işaretlediği gibi işaretlenir. Ya da imleci
çakışma işaretleri olan bir dosyaya (durmuş bir git birleştirmesi) getirip onları yerinde çözün.

**İki** dosya işaretliyken (veya her panelin imlecinin altındaki dosya) karşılaştırma penceresi açılır: ortak ata
olmadan bir satırı hangi tarafın değiştirdiğini kimse söyleyemez, bu yüzden her fark diğer tarafa elle kopyalanır (Alt+← /
Alt+→), iki taraf da düzenlenebilir ve *Kaydet* ikisini de yazar.

- Çubuk kaç çakışmanın kaldığını söyler. ↑ / ↓ (Alt+↑ / Alt+↓) değişiklikten değişikliğe gider ("Değişiklik 2 / 4"),
  **Sonraki çakışma** (F8) henüz çözülmemiş sonrakine gider.
- Üç dosya blok blok, hizalı gösterilir (bir tarafta olmayan satırlar taralıdır): sol tarafın değişiklikleri
  mavi, sağ tarafınkiler mor, iki tarafta aynı değişiklik yeşil, çakışmalar turuncu. Her değişiklik sonucun neyi aldığını söyler:
  *Otomatik* (birleştirmenin kendiliğinden aldığı) veya *Sol / Temel / Sağ / İkisi alındı*. Bir değişikliğe tıklamak onu
  geçerli yapar.
- Geçerli değişiklik için **Sol** (Ctrl+1), **Temel** (Ctrl+2), **Sağ** (Ctrl+3) tarafı veya **İkisini** (Ctrl+4, sol olan
  önce) **alın**; birleştirmenin kendiliğinden aldığı bir değişiklik için de; çözülen bir çakışma sonrakine geçer.
  **Geri al** (Ctrl+Z) bir seçimi geri alır.
- Aşağıdaki sonuç her bloğu geldiği yerin renginde gösterir; çözülmemiş bir çakışma işaretlerini korur.
- **Kaydet** (Ctrl+S) sonucu iki sürümün ilkine (veya işaretli dosyaya) kendi
  kodlaması ve satır sonlarıyla yazar; çözülmemiş çakışmalar işaretleriyle içinde kalır (ileti kaç tane olduğunu söyler). Kaydedilmemiş
  değişikliklerle kapatırken önce sorar. Birleştirmenin renkleri renk temalarındadır (`Merge.*` anahtarları).
- Git eklentisinin *Çakışmalar...* komutu çakışmalı bir dosyayı burada açar ve çakışmasız kaydedildiğinde onu hazırlar.

## Yinelenen dosyalar

*Araçlar > Yinelenen dosyalar...* birden fazla kez bulunan dosyaları bulur. Dosyalar sekmesinin yanında bir
**Yinelenenler** sekmesiyle kendi başına bir sayfa olarak açılır (*Klasörleri eşitle* gibi): dosyalar sekmesi açıkken sizi
panellere geri götürür; ✕ düğmesi, sekmesinin × düğmesi veya Esc onu kapatır. **Dosyaya git** ve **Panele aktar** dosyaları gösterir.

![Yinelenen dosyalar](../screenshots/duplicates.png)

- Aranacak klasörleri seçin (başlangıçta iki panelin klasörleri): her biri ✕ içeren bir çiptir; **Klasör ekle** ve
  **Panel klasörleri** daha fazlasını ekler.
- İçeriğe göre, ad ve boyuta göre veya yalnızca ada göre karşılaştırın; bir dosya maskesi ve en küçük boyut belirleyin.
- Aramadan sonra dört sayı özetler: yinelenen gruplar, yinelenen dosyalar, boşaltabileceğiniz alan ve
  taranan dosyalar.
- Sonuçlar gruplar hâlinde gelir, en çok alan harcayan grup ilk sırada. Her grup dosyanın boyutunu, kaç kopya
  olduğunu ve fazladan kapladıkları alanı gösterir; katlamak için başlığına tıklayın (veya Space / Enter) ya da **Tümünü kapat**.
- Dosyaları elle ya da **Akıllı işaretle** ile işaretleyin: her grupta en yeniyi, en eskiyi, en kısa yolu veya en uzun yolu
  tut gibi. Her dosya *Kalsın* veya *Kaldır* gösterir. Kurallar her dosyanın en az bir kopyasını her zaman bırakır; bir grubun
  tüm kopyalarını kendiniz işaretlediyseniz uyarılırsınız.
- Yapay zekâ özellikleri açıkken **Akıllı işaretle** menüsünde **Derleme çıktısı veya önbelleklerdeki kopyaları işaretle
  (yapay zekâ)...** de bulunur: kopyaları içeren klasörler (kaç kopya ve ne kadar yer tuttuklarıyla) gönderilir (önce
  gösterilir); yapay zekânın derleme çıktısı veya önbellek saydığı klasörlerdeki kopyalar işaretlenir, her gruptan bir
  kopya her zaman kalır ve bir pencere bu klasörleri nedenleriyle listeler. Siz silmeden hiçbir şey silinmez.
- Sonra **Çöp kutusuna taşı**, **Kalıcı sil**, **Klasöre taşı** veya **Panele aktar**.
- **Benzer resimler** (içerik ve adların yanında bir karşılaştırma yolu): aynı dosyalar yerine birbirine benzeyen
  fotoğrafları bulur (boyutu değişmiş, yeniden kaydedilmiş, art arda çekilmiş, biraz düzenlenmiş); *Akıllı işaretle*
  sonra en çok piksele ve en az sıkıştırmaya sahip resmi tutar.

## Klasör boyutları

*Araçlar > Klasör boyutları...* bir klasörde alanı neyin kapladığını gösterir; sunucularda ve bulut sürücülerinde de. Diğer panelin
yerinde açılır ve yanındaki panelin klasörünü gösterir: orada başka bir klasöre gidin, yeniden taranır. *Yeniden tara* (F5) onu yeniden okur; ✕ düğmesi veya Esc paneli geri getirir. Başlık satırındaki **Ekranı kapla** düğmesi onu, taramasıyla birlikte, sekmeli kendi
sayfasına taşır (yinelenen dosyalar gibi): iki panel de dosyalar sekmesinin altında geri gelir ve *Panele geri koy* (aynı yerdeki
düğme) onu yeniden diğer panelin üstüne koyar; sekmesinin ×, ✕ veya Esc düğmesi kapatır. Yanında panel olmayan kendi sayfasında *Klasör...* başka bir klasörü tarar (klasör ağacında seçilir, sunucularda da).

![Klasör boyutları](../screenshots/disk-usage.png)

- **En üstte:** gösterilen klasörün yolu (geri çıkmak için bir parçaya tıklayın), boyutu, dosyaları ve klasörleri, ada göre bir
  **süzgeç** (Ctrl+F; eşleşen adları ve onlara giden klasörleri tutar), *Klasör...* (kendi sayfasında)
  ve *Yeniden tara* / *Durdur*.
- **Altında:** seçili dosya veya klasör boyutu ve payıyla, ve onunla yapılabilecekler: **Haritada aç**
  (bir klasöre yakınlaş), **En büyüğe git** (içindeki en büyük dosya), **Panelde göster**, **Aç**, **Çöp kutusuna taşı**.
  Silme orada sorar (*Kalsın* / *Çöp kutusuna taşı*); Shift+Delete kalıcı olarak siler.
- **Ağaç:** klasörler ve dosyalar en büyükten en küçüğe. Bir sütun başlığına tıklamak ada, boyuta, dosya
  sayısına veya tarihe göre sıralar, yeniden tıklamak ters çevirir. Bir klasörün çubuğu içindeki türleri renkleriyle gösterir. ▸ / → bir
  klasörü açar, ← kapatır; çift tık veya Enter bir klasöre yakınlaşır (bir dosya: onu panelde gösterir), Backspace yukarı çıkar.
- **Dosya türleri** (sağda): kategoriler (video, ses, programlar, arşivler, resimler, belgeler, kod ve veri, diğer)
  boyutları ve paylarıyla; ▸ uzantılarını gösterir. Bir kategoriye veya uzantıya tıklamak dosyalarını
  haritada vurgular, *Tümünü göster* bunu sonlandırır.
- **Harita** (altta): her dosya, türünün renginde bir dikdörtgendir ve ne kadar büyük olduğuna göre boyutlandırılır; yeterince büyük klasörlerin
  adını ve boyutunu içeren bir şeridi vardır. Ağaçta bulmak için bir dikdörtgene tıklayın; çift tık
  klasörüne yakınlaşır, *Yukarı ...* geri gider. Araç ipucu ve alt bilgi işaretçinin altındaki öğeyi gösterir.
- **Derleme çıktısı ve önbellekleri bul (yapay zekâ)**, yapay zekâ özellikleri açıkken: gösterilen klasörün en büyük
  klasörleri (ona göre göreli yollar, boyutlar, dosya sayıları, tarihler) gönderilir (önce gösterilir, gönderebilir
  veya iptal edebilirsiniz). Yapay zekânın derleme çıktısı, önbellek, geçici dosya, günlük veya indirilmiş paket saydığı
  klasörler eylem çubuğunun altında nedeniyle listelenir ve haritada vurgulanır; tıklamak birini seçer. Silmek size
  kalır (*Çöp kutusuna taşı*, önce sorulur).

**Dosya listesinde:** *Yapılandırma > Seçenekler > Görünüm > Klasör boyutlarını göster* açıkken klasörler toplam
boyutlarını Boyut sütununda gösterir: [dosya indeksinden](#file-index) hemen, *İndeksin kapsamadığı klasörleri de
hesapla* ile de ötekiler arka planda toplanarak. Durum satırı ve boyuta göre sıralama bunları kullanır.

## Disk temizliği

*Araçlar > Disk temizliği...* Windows, Linux ve macOS'ta önbelleklerin, geçici dosyaların, günlüklerin ve çöp
kutusunun kapladığı yeri bulur ve boşaltır. Diğer panelin yerinde açılır (Büyüt ona ayrı bir sayfa verir) ve hemen
aramaya başlar; *Yeniden tara* düğmesi (ya da F5) yeniden arar, Esc taramayı durdurur, sonra kapatır. Üst satır ne kadar yer
boşaltılabileceğini ve diskte ne kadar boş yer olduğunu söyler; altındaki satır son temizliğin ne zaman yapıldığını,
ne kadar yer açtığını, nasıl başladığını (elle, kendiliğinden, program kapalıyken) ve son 30 günde ne kadar yer
açıldığını söyler. *Geçmiş* son 30 temizliği listeler.

![Disk temizliği](../screenshots/disk-cleanup.png)

- **Neleri bulur**, gruplar hâlinde: **çöp kutusu**; **NextCommander**'ın kendi artıkları (bir günden eski geçici
  kopyaları, küçük resimler, harita parçaları, 30 gündür yazılmamış günlükler, eski adı FileManager'ın ayar klasörü);
  **tarayıcıların** önbellekleri (Chrome, Edge, Brave, Firefox, Chromium, Safari: yalnızca önbellek; parolalar, geçmiş
  ve çerezler kalır; açık bir tarayıcı kapatılana kadar bırakılır); **Windows**: bir günden eski geçici dosyalar,
  İnternet önbelleği, küçük resim ve gölgelendirici önbellekleri, çökme dökümleri ve hata raporları; **macOS**:
  uygulama önbellekleri (~/Library/Caches), günlükler ve tanılama raporları (~/Library/Logs), Mail'in açılmış eklerin
  kopyaları; **Linux**: uygulama önbellekleri ve küçük resimler (~/.cache).
- **Her biri için bir anahtar.** Güvenli olanlar baştan açıktır; çöp kutusu, eski ayar klasörü ve Mail ekleri (*Önce
  bakın*) kapalıdır. Anahtarlar bir dahaki sefere saklanır. *Dosyaları göster* en büyük öğeleri listeler; birine
  tıklamak onu panelde gösterir.
- **Gruplar katlanmış gelir.** Katlanmış grup ne bulduğunu ve ne kadarının seçili olduğunu söyler; adına tıklamak onu
  açar (liste yeniden taranınca da açık kalır) ya da yeniden katlar. Başlığındaki anahtar grubun tüm kurallarını açar ya da kapatır (yalnızca bazıları açıkken ortadadır),
  son satırı da gruptan ne kadarının silineceğini söyler.
- **Temizle** önce alt satırda sorar. Önbellekler ve geçici dosyalar kalıcı olarak silinir (çöp kutusu yer açmazdı;
  programlar onları yeniden oluşturur); kullanıcının kendi dosyaları (*Çöpe*) çöp kutusuna gider ve Ctrl+Z onları geri
  getirir. Kullanımdaki dosyalar sorulmadan bırakılır. Temizlerken satırın altındaki çubuk seçilenlerin tamamı
  üzerinden ne kadar ilerlediğini gösterir ("20,4 G içinde 1,2 G"). Ardından kurallar yeniden ölçülür ve satır ne
  kadar yer boşaldığını söyler.
- **Sistemin kendi alanı** (*Yönetici* işaretli): **Windows**: sistemin geçici klasörü, Windows Update indirmeleri,
  Teslim İyileştirme önbelleği, bellek dökümleri ve sistemin hata raporları, Windows.old ve bir yükseltmenin kurulum
  klasörleri, bileşen deposu (DISM; boyutu önceden bilinmez) ve **eski sürücüler** (sürücü deposundaki bir sürücü
  paketinin eski sürümleri; en yenisi kalır, kullanımdaki bir sürücü hiç kaldırılmaz); **Linux**: paket önbellekleri
  (apt, dnf; pacman'in eski sürümleri, her paketin en yeni ikisi kalır), artık gerekmeyen paketler (`apt-get
  autoremove`) ve eski çekirdekler (elle kurulmuş olanlar da, modülleri ve başlık dosyalarıyla; çalışan ve en yeni
  çekirdek kalır), hiçbir uygulamanın kullanmadığı Flatpak çalışma ortamları (sistemin ve sizin;
  boyutları ancak sonra bilinir), iki haftadan eski arşivlenmiş günlük (journal), devre dışı snap sürümleri, /var/crash, döndürülmüş günlükler ve /var/tmp'de 30 günden eski
  dosyalar; **macOS**: /Library/Caches, döndürülmüş sistem günlükleri, indirilmiş güncellemeler ve Time Machine'in
  yerel anlık görüntüleri. *Listeyi göster* bir programın kaldıracağı paketleri, sürücüleri ya da anlık görüntüleri
  sayar. Temizlik hepsi için yönetici yetkisini bir kez ister; verilmezse kullanıcının kısmı yine temizlenir, sistemin
  kısmı kalır.
- **Eski aygıt desteği** (macOS): Xcode'un her aygıttan kopyaladığı iOS / watchOS / tvOS / visionOS DeviceSupport
  klasörleri; her birinin en yeni ikisi kalır.
- **Geliştirici dosyaları**: **eski projelerin derleme çıktıları** (package.json yanındaki node_modules ya da .next,
  .csproj yanındaki bin / obj, Cargo.toml ya da pom.xml yanındaki target, Gradle ve Flutter projelerinin build /
  .gradle klasörleri, pyproject.toml ya da requirements.txt yanındaki Python sanal ortamı (.venv / venv), Podfile
  yanındaki Pods, Python dosyalarının yanındaki __pycache__; yalnızca hiçbir dosyası 30 gündür değişmemiş
  projelerinkiler; projenin kendisi kalır); NuGet, npm, pnpm, Yarn, pip, Go (derlemeleri ve modülleri), Homebrew,
  Gradle, Cargo ve CocoaPods önbellekleri; yerini daha yenisinin aldığı JetBrains IDE sürümlerinin önbellekleri,
  Android'in derleme önbellekleri ve hiçbir sanal aygıtın kullanmadığı emülatör sistem görüntüleri; Xcode'un derleme verileri (DerivedData), arşivleri
  (çöpe gider), simülatör önbellekleri ve kullanılamayan simülatörler; Docker'ın kullanılmayan verileri (durdurulmuş
  kapsayıcılar, hiçbir kapsayıcının kullanmadığı imajlar, derleme önbelleği; birimler kalır). Projeler ev klasörünün
  alışılmış klasörlerinde aranır (Projects, Developer, src, source/repos ...); *Yapılandırma > Seçenekler > İşlem > Disk
  temizliği* başka klasörler ve gün sayısını belirler.
- **Büyük ve eski dosyalar**: İndirilenler'de 30 gündür duran kurulum dosyaları ve disk görüntüleri, ev klasöründe 180
  gündür değişmemiş 500 MB ve üzeri dosyalar (gizli klasörler, ~/Library / AppData, uygulamalar, fotoğraf arşivleri,
  sanal makineler ve yalnızca bulutta olan dosyalar dışarıda kalır) ve aygıtının adı ve tarihiyle gösterilen iPhone /
  iPad yedekleri. Bunlar çöpe gider ve baştan kapalıdır; listelerinde her dosyanın kendi anahtarı vardır, yalnızca
  seçilenler gider ve kapatılan bir dosya bir dahaki sefere de kapalı kalır. Büyük dosyalar, ev klasörünü kapsıyorsa
  programın dosya dizininden (hemen) gelir, yoksa klasörler okunur. *Kopyalarını ara*, Kopya dosyalar'ı ev klasörü
  üzerinde bu boyuttaki ve daha büyük dosyalar için açar ve aramayı hemen başlatır. Gün sayıları ve boyut aynı ayar
  sayfasında belirlenir.
- **Kendiliğinden**: *Yapılandırma > Seçenekler > İşlem > Disk temizliği* program çalışırken her gün, hafta veya ay
  temizlik yapabilir (program kapalıyken kaçırılan bir zaman, açılıştan birkaç dakika sonra yapılır). Böyle yalnızca
  açık olan, güvenli ve kalıcı silinen kurallar temizlenir (önbellekler, geçici dosyalar): çöp kutusu, önce bakılacak
  dosyalar, büyük dosyalar ve sistemin dosyaları asla. Komut satırının üstündeki bir şerit ne kadar yer açıldığını
  söyler; düğmesi disk temizliğini açar, × kapatır. *Program kapalıyken de* sisteme bir görev ekler (macOS'ta bir
  launchd aracısı, Linux'ta bir systemd kullanıcı zamanlayıcısı, Windows'ta bir Görev Zamanlayıcı görevi); bu görev
  programı saatte bir penceresiz başlatır, zamanı geldiyse temizler ve program açıkken hiçbir şey yapmaz. Açtığı yeri
  bir sonraki açılışta şerit söyler. Kapatıldığında (veya zamanlama *Hiçbir zaman* yapıldığında) görev kaldırılır.
  Görev yerindeyken program silinirse görev bir sonraki saatinde kendini kaldırır (macOS, Linux); Windows'ta onu
  kaldırma programı siler; geride kalan bir görev (elle silinen taşınabilir bir kopya) 30 gün içinde kendiliğinden
  biter: program yerinde oldukça görevin kendi çalışmaları ve programın açılışları süresini uzatır.
- **Dolmak üzere olan disk**: aynı şerit, ev klasörünün diski bir sınırdan (başta %90) daha doluyken bunu söyler;
  sınırın altına inene kadar bir kez. Baştan açıktır; aynı ayar sayfasından kapatılır.
- Bir kuralın klasörleri dışındaki hiçbir şey silinmez; ev klasörü, Belgeler, Resimler gibi klasörler ve bir sürücünün
  kökü de silinmez; bağlantılar izlenmez.

## Sağlama toplamları

*Dosya > Sağlama toplamı*:

- **Sağlama toplamı oluştur (MD5/SHA)...:** algoritma kartlardan seçilir: MD5, SHA-1, **SHA-256** (önerilen: indirme
  sayfalarının ve Linux imajlarının yayımladığı), SHA-512, BLAKE3 (en hızlısı), CRC32 (bir .sfv dosyası; yalnızca kopyalama hatalarını bulur)
  ve SHA-384 ve sistem destekliyorsa SHA-3. Kartların altındaki bir satır her birinin ne işe yaradığını söyler; eski olanlar
  işaretlidir. Sonuç **tek bir sağlama dosyasına** (adı algoritmanın uzantısını izler; **…** başka bir klasör seçer),
  **her dosyanın yanında bir dosyaya** veya **yalnızca panoya** (dosya yazılmaz) gider. **Önizleme**
  satırları *Standart* biçimde (`hash *name`, sha256sum ve çoğu araç okur) veya *BSD biçiminde*
  (`SHA256 (name) = hash`, macOS ve BSD) gösterir. **Oluştur** dosyaları iletişim kutusunda ilerlemesiyle okur, sonra
  sağlama toplamlarını gösterir (*Kopyala* kopyalar); **Bitti** kapatır. Önizlemenin altına yapıştırılan bir **beklenen sağlama toplamı**
  sonuçla karşılaştırılır (*Eşleşiyor* dosyayı adlandırır; başka uzunlukta olan, o algoritmayı önerir); önceden yapıştırılırsa
  yalnızca bir algoritmada o uzunluk varsa uzunluğuna göre algoritmayı seçer.
- **Sağlama toplamlarını doğrula:** seçili sağlama dosyalarını (md5sum / sha256sum, BSD ve SFV satırları) kendi
  penceresinde okur. En üstte **karar** ("Dosya sağlam", "12 dosyanın 2'sinde sorun var"; denetlenirken ilerleme,
  **Yeniden denetle** veya F5) algoritma, sağlama dosyası ve denetlendiği zamanla birlikte. Aşağıda her dosya için bir satır, önce
  sorunlular: **Bozuk** (sağlama toplamı farklı: beklenen ve gerçek olan, farklı basamaklar işaretli),
  **Eksik** (listede var, bulunamadı), **Okunamayan** (nedeniyle, ör. kullanımda) ve **Tamam**. Birden fazla dosyada
  çipler duruma göre, bir kutu ada göre süzer (Ctrl+F). Bir satırın düğmeleri dosyayı panelde gösterir, sağlama toplamını kopyalar
  veya yeniden denetler; bir tık satırları seçer (Ctrl+tık daha fazlasını). Ana düğme panelde seçili satırları seçer,
  yoksa sorunlu dosyaları, o da yoksa hepsini; **Raporu kaydet** her sonucun bir metin dosyasını yazar.

## Böl ve birleştir

*Dosya > Böl / birleştir*:

- **Dosyayı böl...** büyük bir dosyayı `.001`, `.002`, … parçalarına keser ve özgün
  adı, boyutu ve sağlama toplamını içeren küçük bir `.crc` dosyası ekler.
- **Parçaları birleştir...** parçaları yeniden birleştirir ve sonucu `.crc` dosyasıyla denetler.

## Diğer dosya araçları

- **Öznitelikleri değiştir...** (*Dosya*): salt okunur, gizli, sistem ve arşiv bayrakları ve değiştirilme zamanı,
  alt klasörler için de.
- **İzinler...** (*Dosya*): seçili öğelerle kimin ne yapabileceği.
  - Linux, macOS ve SFTP'de: sahip, grup ve diğerleri için okuma / yazma / çalıştırma, özel bitler, sekizlik değer,
    sahip ve grup, ve klasörlerde içindeki her şey de.
  - Bir Windows dosyası veya klasörü kendi penceresini açar. Solda erişimi olanlar vardır: öğenin kendi kuralları, sonra
    üstteki klasörden devralınanlar (her kullanıcı veya grup bir kez), *Değiştirme* veya *Reddet · Yazma* gibi bir düzeyle. Sağda
    seçili kural vardır: *İzin ver* veya *Reddet*, nerede geçerli olduğu (bu klasör, alt klasörler, dosyalar), erişim düzeyi,
    temel haklar onay kutuları olarak ve içerdikleri gelişmiş haklar. Devralınan bir kural üstteki klasörde değiştirilir
    (*Aç*), ya da devralma burada kapatılır: devralınan kurallar o zaman öğenin kendi kuralları olarak saklanır veya kaldırılır.
  - O pencerede ayrıca: *Ekle* (bir kullanıcı veya grup, yazarken önerilir; bilinmeyen bir ad bildirilir), *Kaldır*, sahip
    (*Değiştir*, yönetici hakları gerekir) ve oturum açmış kullanıcının etkin erişimi.
  - *Tüm alt klasörlerde ve dosyalarda da değiştir* içindeki her şeyin kendi kurallarını kaybetmesini ve klasörünkini almasını sağlar.
    *Uygula*'dan önce hiçbir şey değişmez; *Sıfırla* düzenlemeleri geri alır.

  ![Windows izinleri](../screenshots/permissions.png)

- **Özellikler...** (Alt+Enter): Windows'ta Gezgin'in özellikler penceresi; başka yerlerde NextCommander'ın kendi penceresi
  tarihler, öznitelikler, Unix izinleri ve klasör boyutuyla.
- **Kaplanan alanı hesapla...** (Ctrl+L): seçimin toplam boyutu ile dosya ve klasör sayısı.
- **Açıklama düzenle...** (Ctrl+Alt+Z): bir dosya için, diğer dosya yöneticilerinin de okuduğu 4DOS biçimindeki `descript.ion` dosyasında saklanan bir açıklama.
  *Göster > Görünüm > Açıklamalar* (Ctrl+Shift+F2) bunları gösterir.
- **Kodla / çöz:** MIME (Base64), UUE ve XXE.
- **Yazdır:** dosya listesini yazdırın ya da seçili dosyaları yazıcıya gönderin.
- **İlişkilendirmeler:** bir dosya türünü Enter ile hangi programın, ya da Lister'ın veya düzenleyicinin açacağını seçin.
  Shift+Enter (*Birlikte aç...*) bir program listesi sunar.
- **Arka plan aktarım yöneticisi...** (*Komutlar*): çalışan ve bekleyen işler hızları ve kalan süreleriyle;
  duraklat, geçerli dosyadan sonra durdur veya iptal et. *Önceliği artır / azalt* (F2 kuyruk penceresinde ▲ / ▼,
  Ctrl+↑ / Ctrl+↓) bekleyen bir işi öne ya da arkaya alır. Farklı disk ya da sunuculardaki işler yan yana çalışır
  (*Yapılandırma > Seçenekler > Kopyala ve sil > Aynı anda çalışan kuyruk işleri*, varsayılan 2); aynı diskteki işler
  birbirini bekler.
- **Kim kullanıyor?** (*Dosya*): seçili dosyayı açık tutan programlar (Windows'ta Restart Manager, macOS'ta `lsof`,
  Linux'ta `/proc`), *Programı sonlandır* ile.
- **Bağlantı oluştur...** (*Dosya*): imleçteki öğeye diğer panelin klasöründe bir sembolik bağlantı (mutlak ya da
  göreli), bir sabit bağlantı ya da Windows'ta bir bağlantı noktası (junction).
- **Sistem bilgisi...** (*Komutlar*): programın sürümü, işletim sistemi, bilgisayar, kullanıcı, işlemci
  çekirdekleri, bellek, çalışma süresi, ayarlar klasörü (kopyala veya aç) ve her sürücü ne kadar dolu olduğuyla. **Ayrıntıları kopyala**
  (Ctrl+C) bir sorun raporu için hepsini metin olarak kopyalar.
- **Dal görünümü** (Ctrl+B): tüm alt klasörlerin tüm dosyaları tek bir listede. Ctrl+Shift+B aynısını yalnızca seçili
  klasörler için yapar.

## Seçim havuzları

Seçim havuzu, her yerden (yerel klasörler, sunucular, arşivler, telefonlar) dosya ve klasörleri birlikte çalışmak
için tek bir listede toplar. Havuz yalnızca yollarını tutar: hiçbir şey kopyalanmaz.

![Dosyaları bir havuza ekleme](../screenshots/add-to-pool.png)

- **Havuza ekle...** (Alt+Insert, *İşaretle* menüsü ve dosya listesinin sağ tık menüsü) seçili öğeleri ekler. Hangi
  havuza ekleneceğini sorar: en son kullanılan en üsttedir, yani Alt+Insert, Enter yine oraya ekler; listenin sonundaki
  **Yeni havuz...** bir havuz daha oluşturur. *Dosya bul* ve *Yinelenen
  dosyalar* sonuçlar için bir **Havuza ekle** düğmesi sunar; havuz gösteren bir panele sürüklemek de, F5 ve F6 da
  havuza ekler.
- *Komutlar > Seçim havuzları* havuzları öğe sayılarıyla listeler, ardından **Havuzları göster** (havuzların
  listesi) ve **Yeni havuz...** (adı sorar ve yeni havuzu açar) gelir. Havuz panelde açılır (`pool:///ad`) ve bir
  **Konum** sütunu her öğenin geldiği klasörü gösterir. Farklı klasörlerden aynı adlı iki dosyanın ikisi de havuzda
  olur.
- Her komut gerçek dosyalar üzerinde çalışır: görüntüle, düzenle, başka yere kopyala ve taşı, paketle, çoklu
  yeniden adlandırma, sağlama toplamları ... NextCommander içinde yapılan taşıma ya da yeniden adlandırma öğeyi
  yeni yoluyla havuzda tutar. Aynı adlı iki dosya paketlenirken ikincisi arşivde `a (2).txt` adını alır.
- Havuzda **Del** / F8 öğeleri yalnızca havuzdan çıkarır (dosyalar kalır; Ctrl+Z geri koyar). **Dosyaları
  sil...** (sağ tık ya da Shift+Del) sorduktan sonra gerçek dosyaları siler. **Havuzu boşalt...** tüm öğeleri
  çıkarır.
- Havuzların listesinde (`pool:///`) F7 yeni havuz oluşturur, Shift+F6 yeniden adlandırır, Del havuzları siler
  (dosyaları kalır). Başka bir programın sildiği öğe bir sonraki listelemede havuzdan çıkar; yanıt vermeyen bir
  sunucudaki öğe havuzda kalır ve sonra yeniden görünür.
- Havuzlar ayarlar klasöründeki `pools.json` dosyasında tutulur.

## Dahili terminal

Terminali kendi başına bir sayfa olarak açmak için Ctrl+` tuşuna (veya *Komutlar > Dahili terminal* komutuna ya da düğme çubuğunun dahili terminal düğmesine) basın: dosyalar sekmesinin yanında bir **Terminal** sekmesi belirir. O sayfada Ctrl+` dosyalara geri döner (kabuklar çalışmaya devam eder) ve yeniden basınca terminale gider. Telnet, SSH, rsh ve seri oturumlar da orada açılır.

![İki sekmeli dahili terminal](../screenshots/terminal.png)

**Komut satırının** sonundaki terminal düğmesi onu bunun yerine panellerin altında, **pencerenin altında** açar;
orada odaktayken Ctrl+` onu gizler (kabuk çalışmaya devam eder).

Dosya listesinin sağ tık menüsündeki *Dahili terminalde aç*, panelin klasöründe yeni bir terminal sekmesi açar
(Ctrl+Alt+T orada yine sistemin terminalini açar).

- Terminalin **sekmeleri** başlığının yanında durur; sığandan fazla olduğunda yana kayar (fare
  tekerleğiyle; etkin sekme görünüme getirilir) ve sağdaki düğmeler yerinde kalır.

- Gerçek bir terminaldir: renkler ve vim, mc, top ve less gibi tam ekran programlar çalışır ve Ctrl+C çalışan
  programı durdurur.
- Etkin panelin klasöründe başlar. **Panel klasörü** onu geçerli panel klasörüne taşır, **Temizle**
  ekranı temizler, **Durdur** kabuğu yeniden başlatır.
- **Sekmeler:** `+` başka bir terminal açar, `▾` kurulu kabukları listeler (Windows'ta cmd, Windows PowerShell,
  PowerShell 7, Git Bash ve WSL; başka yerlerde kabuklarınız). `exit` veya sekmenin `×` düğmesi kapatır.
- *error*, *failed*, *warning*, *done* gibi sözcükler, program bunları kendi rengi olmadan yazdığında çıktıda renklendirilir (kırmızı, kehribar, yeşil).
  *Yapılandırma > Çeşitli > Dahili terminal* bunu kapatır ve sözcükleri
  ile renkleri düzenler (tam sözcükler, büyük/küçük harf yok sayılır; eşleşen ilk girdi kazanır).
- **Parçacıklar ▾** kayıtlı komutlarınızı listeler: bir tık birini etkin sekmeye yazar (Enter ile, ya da *Ardından Enter'a bas* kapalıysa
  satırı bitirmeniz için satırda bırakılır; *Hepsine yaz* ile işaretli her sekmeye). *Kayıtlı komutları düzenle...*
  listeyi Yapılandırma penceresinin *Çeşitli* sayfasında açar (menüdeki ad, komut, Enter).
- **AI ▾** (yapay zekâ özellikleri açıkken): *Komut öner...* tarifinizden sekmenin kabuğu için bir komut ister (önce
  gösterilir; yol gönderilmez) ve kabul ettiğinizi kontrol edip çalıştırmanız için sekmeye Enter'sız yazar; *Çıktıyı
  açıkla* sekmenin çıktısının sonunu gönderir (önce gösterilir) ve son hatanın ne anlama geldiğini, neyin denenebileceğini
  söyler.
- **İzle** (bir SSH sekmesi) sunucusunun işlemci, bellek ve kök disk kullanımını, ağ hızlarını, yükü
  ve çalışma süresini gösteren bir çubuk gösterir; oturumun oturum açma bilgisiyle ikinci bir SSH bağlantısı üzerinden her 3 saniyede okunur (Linux sunucuları:
  /proc okunur; diğerleri sayaç olmadığını söyler). Her SSH sekmesinin kendi çubuğu vardır; çubuk etkin sekmeyi izler.
- **Böl ▾** iki sekmeyi yan yana veya alt alta ya da dördünü (ikişer ikişer) gösterir: etkin sekme ve
  sonrakiler (yeterli sekme yoksa yeni kabuklar). Etkin bölme çerçevelenir ve tuşları ve düğmeleri alır;
  başka bir bölmeye tıklamak onu etkin yapar ve sekme çubuğundan seçilen bir sekme etkin bölmenin yerini alır.
  *Tek terminal* geri döner.
- **Hepsine yaz** aynı anda birkaç sekmeye yazar: açıkken (● Hepsine yaz) her sekmenin bir onay kutusu olur ve
  bir sekmede yazılan tuşlar, yapıştırılan metin ve komut satırları işaretli her sekmeye de gider (ör. aynı komut birkaç
  sunucuda). Terminalin kendi yanıtları kendi sekmesinde kalır; satır konsolu sekmesi tam satırları alır.
- **Bul** (terminalde Ctrl+Shift+F) çıktının üzerinde bir arama çubuğu açar: geri kaydırma belleğindeki ve
  ekrandaki eşleşmeler işaretlenir, en yenisi ilk gösterilir; Enter (↑) eskilere, Shift+Enter (↓) yenilere gider, uçlarda
  başa döner ve sayaç nerede olduğunuzu gösterir. **Aa** büyük/küçük harfi eşleştirir. Esc kapatır.
- **Kayıt** etkin sekmenin çıktısını şu andan itibaren bir metin dosyasına yazar (*Bu sekmeyi dosyaya kaydet*): renksiz ve denetim kodsuz
  düz metin, başta ve sonda oturumu ve zamanı içeren bir satır. Bir sekme kaydedilirken düğme kırmızı **● Kayıt**
  gösterir ve ipucu dosyayı adlandırır; *Kaydı durdur* dosyayı sonlandırır, sekmeyi kapatmak da. *Kayıt klasörünü aç* klasörü etkin panelde gösterir.
  Dosyalar sekmenin adından (bir SSH / Telnet oturumu için bağlantısından) ve zamandan adlandırılır; ayarlar klasörünün `logs/terminal` klasöründe
  ya da *Çeşitli* sayfasında belirlenen klasörde bulunur; o sayfa her yeni sekmeyi de kaydedebilir.
- Panellerin altındayken yüksekliğini değiştirmek için üst kenarını sürükleyin. □ düğmesi (veya başlığına çift tık) onu
  dosyalar sekmesinin yanında bir **Terminal** sekmesiyle kendi sayfası yapar; kabukları çalışmaya devam ederken dosyalar sekmesi sizi panellere geri götürür.
  Sekmenin `×` düğmesi (veya ❐) onu panellerin altına geri koyar.
- Terminal odaktayken tüm tuşlar kabuğa gider; yalnızca Ctrl+` dosyalara döner. Ctrl+Shift+C / Ctrl+Shift+V
  kopyalar ve yapıştırır, sağ tık seçimi kopyalar veya yapıştırır. Fare tekerleği ve Shift+Page Up / Page Down
  geri kaydırır.
- Varsayılan kabuk ve terminal yazı tipi, [Yapılandırma penceresinin](configuration.md) *Çeşitli* ve *Görünüm > Yazı tipi* sayfalarında ayarlanır. Açık terminal sekmeleri
  NextCommander'ı bir sonraki başlatışınızda geri gelir.

*Komutlar > Komut istemi penceresini aç* (Ctrl+Alt+T) bunun yerine sisteminizin kendi terminal penceresini geçerli
klasörde açar. Artık varsayılan düğme çubuğunda yok; *Yapılandırma > Düğme çubuğu...* onu ekleyebilir.

## Dosya indeksi

NextCommander dosyalarınızın kendi indeksini tutabilir; böylece aramalar, yinelenen dosyalar ve klasör boyutları
neredeyse anında yanıtlanır. Varsayılan olarak açıktır (*Yapılandırma > Seçenekler > İşlem > Dosya indeksi*).

- Windows'ta tüm sabit sürücüleri, Linux ve macOS'ta ana klasörünüzü indeksler; başka klasörler seçebilir ve
  bazılarını dışarıda bırakabilirsiniz (örneğin `node_modules`). Çöp kutusu ve sistem klasörleri her zaman dışarıda bırakılır.
- İlk tarama arka planda düşük öncelikle çalışır ve birkaç dakika sürebilir. Sonrasında yalnızca değişen
  klasörler okunur ve NextCommander çalışırken değişiklikler izlenir.
- NextCommander kapalıyken olan değişiklikleri bulma:
  - Varsayılan olarak bir klasör, zamanı değiştiğinde yeniden okunur. Bu, içine bir şey eklendiğinde,
    kaldırıldığında veya yeniden adlandırıldığında olur, ancak yalnızca bir dosyanın içeriği değiştiğinde olmaz; böyle bir dosya indekste eski boyutunu ve
    tarihini korur (ada göre aramalar etkilenmez).
  - **Başlangıçta NTFS değişiklik günlüğünü kullan** (Windows, varsayılan olarak açık): diskin kendi değişiklik listesi
    yeniden okunacak klasörleri, içeriği değişen dosyalar dahil, adlandırır. Yönetici hakları gerekmez. Liste
    söyleyemediğinde (başka bir dosya sistemi ya da listenin başa sarmasına yol açan çok sayıda değişiklik), klasör zamanları
    karşılaştırılır.
  - **Her klasörü yeniden denetle (saat)**: bu kadar saat sonra her klasör, herhangi bir sistemde yeniden okunur. Bu,
    ilk tarama kadar sürer; 0 (varsayılan) kapatır.
- Ayarlar sayfası indekslenen dosya ve klasör sayısını ile son güncellemeyi gösterir ve bir **Yeniden oluştur**
  düğmesi vardır.
- *Dosya bul* bunu **Dosya indeksini kullan** seçeneğiyle kullanır. Everything (Windows), plocate (Linux) veya
  Spotlight (macOS) varsa Dosya bul bunları da kullanabilir.

## PDF araçları

*Araçlar > PDF araçları* (ve bu bilgisayardaki PDF'ler seçiliyken dosya listesinin menüsü) seçili PDF'leri tek dosyada
birleştirir, böler, sayfalarını döndürür ya da siler.

- Bölme, döndürme ve sayfa silme sayfaları küçük resimler olarak gösterir: bir sayfayı seçmek için tıklayın, bir aralık
  için Shift+tık, tümü için Ctrl+A. **Sayfalar** kutusu (örneğin `1-3, 7`) ile küçük resimler birbirini izler;
  sayfaları yazabilirsiniz de. Bölme her aralık için bir dosya oluşturur (boş: her sayfa için bir dosya); döndürmek
  için dönüşü sayfaların üstünden seçin, sayfalar dönmüş olarak gösterilir.
- Birden fazla PDF seçiliyse aynı sayfalar hepsine uygulanır (ilki gösterilir).
- Parolalı bir PDF parolasını sorar (yanlışsa yeniden sorar); parolası girilmeyen dosya atlanır. Döndürülen, bölünen
  ve sayfası silinen dosyalar parolalarını korur; birleştirilen dosyanın parolası olmaz.
- Yerinde değiştirilen dosyanın yerini yenisi alır, orijinali Geri Dönüşüm Kutusu'na gider; Ctrl+Z onu geri getirir.
- **PDF'ye dönüştür...** (*Araçlar > PDF araçları*'nda ilk sırada): Word, Excel, PowerPoint, OpenDocument, RTF ve metin
  dosyaları LibreOffice ile PDF olur (eksikse [Ek programlar](#extra-programs)'dan kurulur); bir klasöre ya da her
  dosyanın yanına yazılır; var olan bir PDF atlanır, üzerine yazılır ya da yeni bir ad alır. Ctrl+Z yapılan PDF'leri
  kaldırır.

## Galeri (F11)

*Göster > Görünüm > Galeri* (F11), etkin panelin resimlerini, videolarını ve PDF'lerini imleçteki dosyadan başlayarak
tam ekranda gösterir (birden çok dosya işaretliyse yalnız işaretlileri).

- ← / → ya da tekerlek: önceki / sonraki; Home / End: ilk / son; alttaki şerit komşuları gösterir.
- **1 … 7** o sıradaki etiketi açar ya da kapatır (alttaki etiketler), **0** etiketleri temizler, **M** dosyayı panelde
  işaretler. **Delete** onu çöp kutusuna taşır (sunucudaki bir dosya bir sorudan sonra silinir); Ctrl+Z geri getirir.
- **R** / Shift+R bir resmi çeyrek tur döndürür (bir JPEG yalnız yön değeriyle, resmi yeniden kaydetmeden), **F**
  ekrana sığdırmakla gerçek pikseller arasında geçer, **I** fotoğrafın verilerini (fotoğraf makinesi, tarih, yer)
  gösterir.
- **Boşluk** bir videoyu oynatır, PgUp / PgDn bir PDF'nin sayfalarını çevirir.
- **C** resmi bir sonrakiyle (ya da işaretli ikisiyle) yan yana karşılaştırır; Ctrl+tekerlek ile yakınlaşın, ikisi
  birlikte kayar.
- Art arda çekilmiş benzer resimler gruplanır (şeritte bir çizgi), bulanık olanlarda turuncu bir ≈ vardır. **G**
  grubun en net olanını tutar, ötekileri sorduktan sonra çöp kutusuna taşır; **B** sonraki bulanık resme gider,
  Shift+B paneldeki bütün bulanıkları işaretler; **S** benzer resimleri yan yana getirir.
- Esc kapatır; panelin imleci gösterilen son resmin üzerindedir.

## Müzik etiketleri

*Araçlar > Müzik etiketlerini düzenle...* (ve dosya listesinin sağ tık menüsü) MP3, FLAC, Ogg, Opus, M4A, WAV, AIFF,
WMA, APE ve WavPack dosyalarının etiketlerini düzenler: başlık, sanatçı, albüm, albüm sanatçısı, yıl, parça ve disk
numaraları, tür, açıklama ve kapak.

- Şarkılar soldadır; sağdaki form seçilenleri birlikte düzenler (farklı oldukları bir alan *Karışık — korumak için
  boş bırakın* der ve siz yazmadıkça olduğu gibi kalır). Değişikliği olan şarkıda ve her değişen alanda turuncu bir
  nokta görünür.
- *Değiştir* başlık ile sanatçının yerini değiştirir; albüm sanatçısının yanındaki *Sanatçı* sanatçıyı kopyalar; tür
  düğmeleri tek tıkla tür verir.
- *Parçaları numarala* onları listedeki sırayla numaralar; *Dosya adından doldur...* alanları `[Track] - [Artist] -
  [Title]` gibi bir kalıpla adlardan alır (bir önizleme her şarkıyı gösterir); *Baş harfleri büyüt* sözcüklerin ilk
  harfini büyütür.
- Kapak: kareye bir resim bırakın ya da tıklayın (*Resim seç…*), *Kaldır*, *Farklı kaydet...*.
- *Kaydet*'ten (Ctrl+S) önce hiçbir şey yazılmaz; *Geri al* değişiklikleri atar; paneldeki Ctrl+Z eski etiketleri geri koyar. Sunuculardaki şarkılar
  yerel bir kopya üzerinden yazılır.
- Başka bir kod sayfasıyla yazılmış eski etiketler (Türkçe harfleri `Ý` ya da `Ä°` olarak görünen) doğru okunur ve
  doğru kaydedilir.

## Yedekleme işleri

*Araçlar > Yedeklemeler...* adlı yedekleme işlerini tutar: herhangi bir yerde (yerel klasör, disk, sunucu, bulut
sürücüsü) bir kaynak ve bir hedef klasör.

- **Yansıt** hedefi kaynakla aynı yapar (olmayanları da siler); **Yedekle** yalnızca ekler ve günceller. Dosyalar
  zaman ve boyuta ya da içeriğe göre karşılaştırılır.
- Klasörler ve dosyalar kalıplarla dışarıda bırakılabilir.
- **Değiştirilen ve silinen dosyaları** seçtiğiniz gün kadar hedefteki `.nc-versions/<tarih>` içinde sakla.
- Bir zamanlama (saatlik, her gün belli bir saatte, haftada bir gün) işi kendiliğinden çalıştırır; program kapalıyken
  kaçırılan bir zaman sonraki açılışta çalışır. *NextCommander kapalıyken de çalıştır* onu sisteme çalıştırtır
  (launchd, systemd, Görev Zamanlayıcı); kayıtlı parolalar kullanılır, bir şey sorulmaz.
- *Şimdi çalıştır* (F5), *Düzenle...* (Enter), *Geçmiş* (kapalıyken olanlarla birlikte son 20 çalışma) ve *Sil*.

## Önceki sürümler

*Dosya > Önceki sürümler...* (ve dosya listesinin sağ tık menüsü) imleçteki dosyanın ya da klasörün eski kopyalarını
en yenisi başta "Sürümler: ad" olarak panelde listeler: F3 birini görüntüler, şimdiki dosyayla karşılaştırabilir ya da
F5 ile geri kopyalayabilirsiniz.

- **macOS:** Time Machine yedekleri (yedekleme diski bağlıyken) ve başlangıç diskinin yerel anlık görüntüleri: bir
  sorudan sonra macOS yönetici parolası ister, sonra dosya her anlık görüntüden dışarı kopyalanır (bir klasör 2 GB'a
  kadar).
- **Windows:** gölge kopyalar (Sistem Koruması, geri yükleme noktaları).
- **Linux:** Snapper (Btrfs), ZFS ve Timeshift anlık görüntüleri.
- **SMB paylaşımları:** sunucunun tuttuğu anlık görüntüler (Windows'un "Önceki Sürümler"i, Samba'nın gölge kopyaları).

## Kişisel verileri kaldırma

*Dosya > Kişisel verileri kaldır...* (ve dosya listesinin sağ tık menüsü) seçili dosyaları ya da seçili klasörlerdeki
bu türden her dosyayı paylaşmadan önce temizler. *Yalnız konum* ya da *Tüm kişisel veriler* seçin:

- **Fotoğraflar** (JPEG, PNG, WebP): GPS konumu, ya da yön dışında fotoğraf makinesinin bütün verileri, açıklamalar ve
  metinler; HEIC, AVIF, TIFF ve fotoğraf makinesi RAW dosyaları exiftool ile.
- **Office ve OpenDocument dosyaları:** yazar, son düzenleyen, şirket, yönetici, açıklama ve düzeltme yazarları, özel
  özellikler, gömülü belgelerde de.
- **PDF'ler:** belge verilerindeki yazar, oluşturan ve diğer alanlar (başlık kalır); sıkıştırılmış bölümlerdeyse qpdf
  ile.

Asıllar Geri Dönüşüm Kutusu'na gider, Ctrl+Z onları geri getirir. Sunuculardaki dosyalar yerel bir kopya üzerinden
temizlenir. exiftool ve qpdf [Ek programlar](#extra-programs)'dan kurulabilir.

## Şifreleme ve kasalar

*Dosya > Şifreleme*:

- **Şifrele...** / **Şifreyi çöz...** seçili dosyaları [age](https://age-encryption.org) ile (ilk seferde yapılıp
  sistemin parola deposunda tutulan kendi anahtarınızla ya da başkalarının açık anahtarlarıyla) veya gpg ve bir
  parolayla. *Açık anahtarımı kopyala* sizinkini başkalarına vermek için panoya koyar.
- **Yeni şifreli kasa...** geçerli klasörde Cryptomator biçiminde bir kasa yapar; bir kasa klasörünün üzerinde Enter
  parolasını sorar ve onu panelde açar, içine kopyalanan dosyalar o sırada şifrelenir. *Kasaları kilitle* açık bütün
  kasaları kapatır.

## Resimlerdeki metin

*Dosya > Resimdeki metin* imleçteki resmin ya da taranmış PDF'nin metnini bu bilgisayarda okur (macOS'un Vision'ı,
Windows'un kendi OCR'ı ya da Tesseract) ve kopyalanabileceği Lister'da gösterir; Lister'ın sağ tık menüsünde de vardır.
*Dosya bul* bu metinde arayabilir (*Resimlerdeki metin (OCR)*).

## Arşivleri karşılaştırma

*Dosya > Arşiv > Arşivleri karşılaştır...* [Klasörleri eşitle](#synchronize-directories)'yi iki arşiv üzerinde açar
(işaretli iki arşiv, her panelde imleçteki bir arşiv ya da bir arşiv ile diğer panelin klasörü) ve içeriğe göre
karşılaştırır. Zip, 7z ve RAR dosyaları açılmadan, içlerinde sakladıkları sağlama toplamlarıyla karşılaştırılır.
Arşivler orada salt okunurdur: onlara doğru işlemler önerilmez.

## Ek programlar

*Araçlar > Ek programlar...* bazı özelliklerin kullandığı programları (7-Zip, VLC, FFmpeg, Tesseract, Git, rclone,
LibreOffice, exiftool, qpdf, age, gpg ...) ve her birinin bulunup bulunmadığını listeler; eksik olanı sistemin paket
yöneticisiyle (winget, apt, dnf, zypper, pacman ya da Homebrew) kurar.
